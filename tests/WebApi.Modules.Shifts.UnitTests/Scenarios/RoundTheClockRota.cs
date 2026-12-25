using Ardalis.Specification;
using soft.square.net.Organization.Contracts;
using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.Shifts.UnitTests.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Templates;
using static soft.square.net.WebApi.Modules.Shifts.UnitTests.UseCases.Units.OrgUnits;

namespace soft.square.net.WebApi.Modules.Shifts.UnitTests.Scenarios;

/// <summary>
/// The Sport desk (a Section unit on Cairo time, categories football and tennis) planned from three templates, morning
/// 06:00, evening 14:00 and night 22:00, eight hours each: cloned for one day, published and worked through 24 hours of
/// the clock. The shifts follow one another without a gap, the night crosses midnight, and someone may publish the
/// desk's contents at every hour. Then the planning mistakes a manager meets: a template whose people have left.
/// </summary>
public class RoundTheClockRota
{
    private const string Football = "category:football";
    private const string Publish = "content.publish";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A day in late November: Cairo is UTC+2 (no summer time then).</summary>
    private static readonly DateOnly Day = DateOnly.FromDateTime(TestClock.Start.Date);

    private readonly NewsroomDay _day = new();
    private readonly List<ShiftTemplate> _templates = [];
    private readonly IReadRepository<ShiftTemplate> _templateReader = Substitute.For<IReadRepository<ShiftTemplate>>();
    private readonly IReadRepository<SectionUnitMap> _maps = Substitute.For<IReadRepository<SectionUnitMap>>();

    public RoundTheClockRota()
    {
        _templateReader.FirstOrDefaultAsync(Arg.Any<ISpecification<ShiftTemplate>>(), Arg.Any<CancellationToken>())
            .Returns(call => _templates.FirstOrDefault(t => call.Arg<ISpecification<ShiftTemplate>>().IsSatisfiedBy(t)));
        _maps.ListAsync(Arg.Any<ISpecification<SectionUnitMap>>(), Arg.Any<CancellationToken>()).Returns([]);
        foreach (var who in new[] { "mona", "dina", "magdi", "sami", "nour", "omar" }) _day.F.Member(Sport, who);
    }

    private async Task UnitsAsync()
    {
        await _day.F.Units.ApplyAsync(State(RootUnit()), Ct);
        await _day.F.Units.ApplyAsync(State(DepartmentUnit()), Ct);
        await _day.F.Units.ApplyAsync(State(SportUnit()), Ct); // Africa/Cairo
    }

    private ShiftTemplate Template(string name, int startHour, params (string UserId, string RoleKey)[] members)
    {
        var template = ShiftTemplate.Create(Sport, name, new TimeOnly(startHour, 0), TimeSpan.FromHours(8), [("manager", 1), ("desk", 1)], members)
            .WithId(_templates.Count + 1);
        _templates.Add(template);
        return template;
    }

    private async Task<TemplateCloneResult> CloneAsync(ShiftTemplate template, DateOnly date)
    {
        var result = await new CloneTemplateHandler(_templateReader, _maps, _day.F.Shifts, _day.F.Units, _day.F.Authority, _day.F.Roles,
            _day.F.UnitMembers, _day.F.Overlaps, _day.F.Details).Handle(new CloneTemplateCommand(template.Id, date), Ct);
        result.IsSuccess.ShouldBeTrue(string.Join("; ", result.Errors));
        return result.Value;
    }

    private Shift Stored(ShiftDto dto) => _day.Find(dto.Id);

    private static DateTimeOffset Utc(int day, int hour) => new(2026, 11, day, hour, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ThreeTemplatesCoverTheDayWithoutAGapAndTheNightCrossesMidnight()
    {
        await UnitsAsync();
        var morning = await CloneAsync(Template("Morning desk", 6, ("mona", "manager"), ("dina", "desk")), Day);
        var evening = await CloneAsync(Template("Evening desk", 14, ("magdi", "manager"), ("sami", "desk")), Day);
        var night = await CloneAsync(Template("Night desk", 22, ("nour", "manager"), ("omar", "desk")), Day);

        // Cairo is two hours ahead: 06:00, 14:00 and 22:00 on its clock.
        (morning.Shift.StartsAt, evening.Shift.StartsAt, night.Shift.StartsAt).ShouldBe((Utc(20, 4), Utc(20, 12), Utc(20, 20)));
        morning.Shift.EndsAt.ShouldBe(evening.Shift.StartsAt);
        evening.Shift.EndsAt.ShouldBe(night.Shift.StartsAt);
        night.Shift.EndsAt.ShouldBe(Utc(21, 4)); // 06:00 on the next day in Cairo
        new[] { morning, evening, night }.ShouldAllBe(c => c.Warnings.Count == 0 && !c.Shift.Published && c.Shift.UnitId == Sport);

        // The next day's morning starts where the night ends.
        (await CloneAsync(_templates[0], Day.AddDays(1))).Shift.StartsAt.ShouldBe(night.Shift.EndsAt);
    }

    [Fact]
    public async Task WorkedThroughTwentyFourHoursSomeoneMayPublishTheDesksContentsAtEveryHour()
    {
        await UnitsAsync();
        var plan = new[]
        {
            await CloneAsync(Template("Morning desk", 6, ("mona", "manager"), ("dina", "desk")), Day),
            await CloneAsync(Template("Evening desk", 14, ("magdi", "manager"), ("sami", "desk")), Day),
            await CloneAsync(Template("Night desk", 22, ("nour", "manager"), ("omar", "desk")), Day)
        };
        var shifts = plan.Select(p => Stored(p.Shift)).ToArray();
        foreach (var shift in shifts) await _day.PublishAsync(shift);
        string[] desks = ["dina", "sami", "omar"];

        var ended = 0;
        for (var at = Utc(20, 4); at < Utc(21, 4); at = at.AddHours(1))
        {
            _day.GoTo(at);
            foreach (var shift in shifts.Where(s => s.StartsAt == at))
                foreach (var member in shift.Members)
                    await _day.As(member.UserId).CheckInAsync(shift);
            ended += (await _day.TickAsync()).Ended;

            var onDuty = shifts.Single(s => s.StartsAt <= at && at < s.EndsAt);
            var desk = desks[Array.IndexOf(shifts, onDuty)];
            _day.Holders(Publish, Football).ShouldContain(desk, $"at {at:HH:mm} UTC");
            _day.Holds(desk, Publish, UnitScopes.Of(Sport)).ShouldBeTrue(); // on the unit's own scope too
        }

        ended.ShouldBe(2); // the morning and the evening, each a quarter of an hour after its end
        _day.GoTo(Utc(21, 4).AddMinutes(16));
        (await _day.TickAsync()).Ended.ShouldBe(1);
        _day.Holders(Publish, Football).ShouldBeEmpty(); // nobody planned the next morning
        shifts.ShouldAllBe(s => s.EndedBy == ShiftsEvents.ClockActor);
        shifts.SelectMany(s => s.Members).ShouldAllBe(m => m.CheckedOutAutomatically);
    }

    [Fact]
    public async Task ATemplateWhosePeopleHaveLeftClonesWithWarningsAndCannotBePublishedWithoutALead()
    {
        await UnitsAsync();
        // "rami" moved to another desk and "lina" was never a member of Sport.
        var clone = await CloneAsync(Template("Night desk", 22, ("rami", "manager"), ("lina", "desk")), Day);

        clone.Shift.Rota.ShouldBeEmpty();
        clone.Warnings.ShouldContain(w => w.StartsWith("rami was left out: not a member"));
        clone.Warnings.ShouldContain(w => w.StartsWith("lina was left out: not a member"));
        clone.Warnings.ShouldContain("Slot 'manager': 0 of 1 filled.");
        clone.Warnings.ShouldContain("Slot 'desk': 0 of 1 filled.");
        clone.Warnings.ShouldContain(w => w.StartsWith("The shift has no lead yet"));

        await Should.ThrowAsync<DomainException>(() => _day.PublishAsync(Stored(clone.Shift)));
    }
}
