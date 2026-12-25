using Ardalis.Specification;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.Shifts.UnitTests.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.UnitTests.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Add;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Publish;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Update;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Templates;
using static soft.square.net.WebApi.Modules.Shifts.UnitTests.UseCases.Units.OrgUnits;

namespace soft.square.net.WebApi.Modules.Shifts.UnitTests.UseCases.Shifts;

/// <summary>
/// The shifts of one unit do not cross in time, however they come about: planned, cloned from a template, or edited.
/// The Sport desk (Africa/Cairo, UTC+2 in winter) has shift #9 from 09:00 to 17:00 UTC.
/// </summary>
public class UnitShiftsDoNotOverlap
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly ShiftsFixture _fixture = new("admin-1");
    private readonly Shift _existing = Row(9, At(9), At(17), Sport);

    public UnitShiftsDoNotOverlap()
    {
        _fixture.ShiftAdmin();
        _fixture.Shifts.AddAsync(Arg.Any<Shift>(), Arg.Any<CancellationToken>()).Returns(c => c.Arg<Shift>());
        foreach (var unit in new[] { RootUnit(), DepartmentUnit(), SportUnit(), SeoUnit() })
            _fixture.Units.ApplyAsync(State(unit), Ct).GetAwaiter().GetResult();
        _fixture.Member(Root, "m");
        _fixture.ShiftRows.Add(_existing);
    }

    private static DateTimeOffset At(int hour) => new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero).AddHours(hour);

    private static Shift Row(int id, DateTimeOffset from, DateTimeOffset to, Guid? unit) =>
        Shift.Create(unit is null ? 1 : null, from, to, [ShiftBuilder.Lead("m")], unit).WithId(id);

    private Task<Result<ShiftDto>> Add(DateTimeOffset from, DateTimeOffset to, Guid? unit = null) =>
        new AddShiftHandler(_fixture.Shifts, _fixture.SectionReader, _fixture.ShiftUnits, _fixture.Rota, _fixture.Authority, _fixture.Overlaps, _fixture.Details)
            .Handle(new AddShiftCommand(null, from, to, [new RotaEntry("m", "manager")], unit ?? Sport), Ct).AsTask();

    private Task<Result<ShiftDto>> Update(Shift shift, DateTimeOffset from, DateTimeOffset to, Guid? unit = null)
    {
        _fixture.Stored(shift);
        return new UpdateShiftHandler(_fixture.Changes, _fixture.ShiftUnits, _fixture.Rota, _fixture.Authority, _fixture.Overlaps, _fixture.Notices)
            .Handle(new UpdateShiftCommand(shift.Id, null, from, to, [new RotaEntry("m", "manager")], unit), Ct).AsTask();
    }

    private Task<Result<TemplateCloneResult>> Clone(DateOnly date, int startHour, int hours)
    {
        var template = ShiftTemplate.Create(Sport, "Desk", new TimeOnly(startHour, 0), TimeSpan.FromHours(hours), [("manager", 1)], [("m", "manager")]).WithId(5);
        var templates = Substitute.For<IReadRepository<ShiftTemplate>>();
        templates.FirstOrDefaultAsync(Arg.Any<ISpecification<ShiftTemplate>>(), Arg.Any<CancellationToken>()).Returns(template);
        return new CloneTemplateHandler(templates, _fixture.Moved, _fixture.Shifts, _fixture.Units, _fixture.Authority, _fixture.Roles, _fixture.UnitMembers,
            _fixture.Overlaps, _fixture.Details).Handle(new CloneTemplateCommand(5, date), Ct).AsTask();
    }

    [Theory]
    [InlineData(9, 17)] // the same time
    [InlineData(8, 10)]
    [InlineData(16, 20)]
    [InlineData(10, 11)] // inside
    [InlineData(1, 23)]  // around
    [InlineData(-6, 10)] // from the evening before, across midnight
    public async Task ACrossingShiftIsRefusedAndNamesTheOther(int from, int to)
    {
        var result = await Add(At(from), At(to));

        result.Status.ShouldBe(ResultStatus.Conflict);
        result.Errors.Single().ShouldStartWith("The time crosses shift #9 of the same unit (2026-12-26T09:00:00Z to 2026-12-26T17:00:00Z).");
        await _fixture.Shifts.DidNotReceiveWithAnyArgs().AddAsync(default!, Ct);
    }

    [Theory]
    [InlineData(1, 9)]
    [InlineData(17, 25)]
    public async Task AShiftMayTouchAnother(int from, int to) => (await Add(At(from), At(to))).IsSuccess.ShouldBeTrue();

    [Fact]
    public async Task InstantsAreComparedNotClockText()
    {
        var cairo = TimeSpan.FromHours(2);
        (await Add(At(17).ToOffset(cairo), At(20).ToOffset(cairo))).IsSuccess.ShouldBeTrue(); // 19:00 there, when #9 ends
        (await Add(At(16).ToOffset(cairo), At(20).ToOffset(cairo))).Status.ShouldBe(ResultStatus.Conflict); // 18:00 there: later than "17:00"
    }

    [Fact]
    public async Task OtherUnitsPlanOnTheirOwnEvenAboveAndBeside()
    {
        (await Add(At(9), At(17), Department)).IsSuccess.ShouldBeTrue();
        (await Add(At(9), At(17), Seo)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task ACheckedOutShiftNoLongerHoldsItsTime()
    {
        _existing.Publish();
        (await Add(At(12), At(18))).Status.ShouldBe(ResultStatus.Conflict);

        _existing.CheckOut("m", At(12));

        (await Add(At(12), At(18))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task ATemplateIsNotClonedOverAShift()
    {
        var day = new DateOnly(2026, 12, 26);

        (await Clone(day, 11, 8)).Status.ShouldBe(ResultStatus.Conflict);  // 11:00 in Cairo is 09:00 UTC
        (await Clone(day.AddDays(-1), 22, 14)).Status.ShouldBe(ResultStatus.Conflict); // the night before, until 10:00 UTC
        await _fixture.Shifts.DidNotReceiveWithAnyArgs().AddAsync(default!, Ct);
        (await Clone(day, 19, 8)).IsSuccess.ShouldBeTrue(); // 17:00 UTC, when #9 ends
    }

    [Fact]
    public async Task AnEditMayNotMoveAShiftOntoAnother()
    {
        var evening = Row(10, At(17), At(23), Sport);
        _fixture.ShiftRows.Add(evening);

        (await Update(evening, At(16), At(23))).Status.ShouldBe(ResultStatus.Conflict);
        await _fixture.Shifts.DidNotReceiveWithAnyArgs().UpdateAsync(default!, Ct);
    }

    [Fact]
    public async Task AnEditIsNotComparedWithTheShiftItself() => (await Update(_existing, At(10), At(18))).IsSuccess.ShouldBeTrue();

    [Fact]
    public async Task AShiftGivenAUnitMustFitThere()
    {
        var sectionOnly = Row(10, At(10), At(12), null);

        (await Update(sectionOnly, At(10), At(12), Sport)).Status.ShouldBe(ResultStatus.Conflict);
        (await Update(Row(11, At(10), At(12), null), At(10), At(12), Seo)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task ShiftsThatOverlapAlreadyCanBeWorkedEditedAndTakenApart()
    {
        var twin = Row(10, At(9), At(17), Sport);
        _fixture.ShiftRows.Add(twin);

        (await Update(twin, At(9), At(17))).IsSuccess.ShouldBeTrue(); // the rota only
        (await new PublishShiftHandler(_fixture.Changes, _fixture.Authority, _fixture.Notices).Handle(new PublishShiftCommand(10), Ct)).IsSuccess.ShouldBeTrue();
        (await Update(twin, At(9), At(18))).IsSuccess.ShouldBeTrue(); // longer, but it crosses #9 no more than before
        (await Update(twin, At(13), At(18))).IsSuccess.ShouldBeTrue(); // less
        (await Update(twin, At(12), At(18))).Status.ShouldBe(ResultStatus.Conflict); // more again
    }

    [Fact]
    public async Task TheUnitIsHeldFromTheCheckUntilTheSave()
    {
        var steps = new List<string>();
        var held = Substitute.For<IAsyncDisposable>();
        held.When(h => h.DisposeAsync()).Do(_ => steps.Add("release"));
        _fixture.Planning.AcquireAsync(Sport, Arg.Any<CancellationToken>()).Returns(_ => { steps.Add("hold"); return held; });
        _fixture.ShiftReader.When(r => r.ListAsync(Arg.Any<UnitShiftsCrossingSpec>(), Arg.Any<CancellationToken>())).Do(_ => steps.Add("check"));
        _fixture.Shifts.When(r => r.AddAsync(Arg.Any<Shift>(), Arg.Any<CancellationToken>())).Do(_ => steps.Add("save"));
        _fixture.Shifts.When(r => r.UpdateAsync(Arg.Any<Shift>(), Arg.Any<CancellationToken>())).Do(_ => steps.Add("save"));
        string[] expected = ["hold", "check", "save", "release"];

        (await Add(At(17), At(20))).IsSuccess.ShouldBeTrue();
        steps.ShouldBe(expected);

        steps.Clear();
        (await Update(_existing, At(8), At(16))).IsSuccess.ShouldBeTrue();
        steps.ShouldBe(expected);

        steps.Clear();
        (await Clone(new DateOnly(2026, 12, 27), 11, 8)).IsSuccess.ShouldBeTrue();
        steps.ShouldBe(expected);

        steps.Clear();
        (await Add(At(10), At(12))).Status.ShouldBe(ResultStatus.Conflict);
        steps.ShouldBe(["hold", "check", "release"]); // a refusal lets go too
    }
}
