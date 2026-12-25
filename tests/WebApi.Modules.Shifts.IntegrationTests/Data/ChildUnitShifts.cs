using Ardalis.Result;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using soft.square.net.Organization.Contracts;
using soft.square.net.Shifts.Contracts;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Data.Messaging;
using soft.square.net.WebApi.Modules.Shifts.Core;
using soft.square.net.WebApi.Modules.Shifts.Core.RoleAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.UnitAggregate;
using soft.square.net.WebApi.Modules.Shifts.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Shifts.UseCases;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Attendance;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Authority;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Roles;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Add;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Children;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Delete;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Publish;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Update;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Templates;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Units;

namespace soft.square.net.WebApi.Modules.Shifts.IntegrationTests.Data;

/// <summary>
/// A unit's shift and the shifts of the units below it, through the real handlers and context, each call in a scope of
/// its own as a request would be. The tree: News → Sport → Football, and News → Economy; all on Cairo time (UTC+2 on
/// this day). Every unit below News has a 09:00 to 17:00 template.
/// </summary>
public sealed class ChildUnitShifts : IDisposable
{
    private static readonly DateOnly Day = new(2026, 12, 27);
    private static readonly Guid News = Id(1), Sport = Id(2), Football = Id(3), Economy = Id(4);

    private readonly ShiftsDatabase _database = new();
    /// <summary>The units whose shifts the caller may not manage.</summary>
    private readonly HashSet<Guid> _denied = [];
    private readonly HashSet<Guid> _unreadable = [];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private static Guid Id(int n) => Guid.Parse($"0a000000-0000-0000-0000-00000000000{n}");
    private static DateTimeOffset At(int hour) => new DateTimeOffset(2026, 12, 27, 0, 0, 0, TimeSpan.Zero).AddHours(hour);

    public ChildUnitShifts()
    {
        using var db = _database.For("acme");
        db.AddRange(DefaultShiftRoles.Create());
        var path = UnitPaths.Root(News);
        db.AddRange(Unit(News, null, path, "News"), Unit(Sport, News, UnitPaths.Child(path, Sport), "Sport"),
            Unit(Football, Sport, UnitPaths.Child(UnitPaths.Child(path, Sport), Football), "Football"),
            Unit(Economy, News, UnitPaths.Child(path, Economy), "Economy"));
        db.SaveChanges();
        Template(Sport, "sport-lead");
        Template(Football, "football-lead");
        Template(Economy, null);

        static CachedUnit Unit(Guid id, Guid? parent, string path, string name) => CachedUnit.From(
            new UnitState(id, Guid.Empty, parent, parent is null ? "department" : "section", path, name, name + " (ar)", [], "Africa/Cairo", [], 1));
    }

    private int Template(Guid unit, string? lead, int startHour = 9, int hours = 8)
    {
        using var db = _database.For("acme");
        var template = ShiftTemplate.Create(unit, "Day", new TimeOnly(startHour, 0), TimeSpan.FromHours(hours), [("manager", 1), ("desk", 1)],
            lead is null ? [] : [(lead, "manager")]);
        db.Add(template);
        db.SaveChanges();
        return template.Id;
    }

    private sealed class Scope : IAsyncDisposable
    {
        public Scope(ShiftsDbContext db, HashSet<Guid> denied, HashSet<Guid> unreadable)
        {
            Db = db;
            var access = Substitute.For<IAccessScopes>();
            access.UserId.Returns("chief");
            access.HasPermissionAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(true);
            access.HasPermissionAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
                .Returns(c => !denied.Any(d => c.Arg<IReadOnlyCollection<string>>().Contains(UnitScopes.Of(d))));
            var caller = new ShiftCaller(access, TimeProvider.System);
            var units = new UnitCache(new EfUnitCacheStore(db));
            var thresholds = new ShiftThresholds(new EfRepository<UnitAttendance>(db), units, Options.Create(new ShiftOptions()));
            var shifts = new EfRepository<Shift>(db);
            var sections = new EfRepository<Section>(db);
            var maps = new EfRepository<SectionUnitMap>(db);
            var templates = new EfRepository<ShiftTemplate>(db);
            var roles = new ShiftRoles(new EfRepository<ShiftRoleDefinition>(db), units);
            var grants = new ShiftGrants(Substitute.For<IGrantStore>(), units, roles, thresholds, maps);
            var notices = new ShiftNotices(new IntegrationEvents<ShiftsDbContext>(db, new IntegrationEventContext(),
                new IntegrationEventsSettings<ShiftsDbContext>(new IntegrationEventsOptions { Source = "shifts" })), Substitute.For<IShiftLive>(), units,
                thresholds, caller);
            var details = new ShiftDetails(shifts, sections, units, caller, thresholds);
            var changes = new ShiftChanges(shifts, sections, grants, details, notices);
            var authority = new ShiftAuthority(access, units);
            var overlaps = new ShiftOverlaps(shifts, Substitute.For<IShiftPlanningLock>());

            var directory = Substitute.For<IUnitDirectory>();
            directory.MembersOfAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(c =>
            {
                if (unreadable.Count > 0) throw new HttpRequestException("down");
                return (IReadOnlyList<DirectoryMemberDto>)[.. new[] { "chief", "sport-lead", "football-lead" }.Select(s =>
                    new DirectoryMemberDto(Guid.NewGuid(), Guid.NewGuid(), "https://id.test", s, s, c.Arg<Guid>(), null, null, [],
                        new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero), null, true))];
            });
            var organization = Substitute.For<IOrganizationAccess>();
            organization.Configured.Returns(true);
            organization.DirectoryAsCaller().Returns(directory);
            var members = new UnitMembers(organization, units, NullLogger<UnitMembers>.Instance);
            var rota = new ShiftRota(roles, units, members);

            var clones = new TemplateClones(maps, units, roles, members);
            var followers = new ShiftFollowers(shifts, sections, units, authority, overlaps, notices);
            var planner = new ChildShiftPlanner(shifts, shifts, templates, units, clones, authority, overlaps);
            Add = new AddShiftHandler(sections, new ShiftUnits(maps, units), rota, authority, planner, details);
            Clone = new CloneTemplateHandler(templates, units, authority, clones, planner, details);
            Update = new UpdateShiftHandler(changes, new ShiftUnits(maps, units), rota, authority, overlaps, followers, notices);
            Publish = new PublishShiftHandler(changes, authority, followers, notices);
            Delete = new DeleteShiftHandler(shifts, followers, grants, authority, notices, caller);
            Children = new ListChildShiftsHandler(shifts, followers, units, details);
        }

        public ShiftsDbContext Db { get; }
        public AddShiftHandler Add { get; }
        public CloneTemplateHandler Clone { get; }
        public UpdateShiftHandler Update { get; }
        public PublishShiftHandler Publish { get; }
        public DeleteShiftHandler Delete { get; }
        public ListChildShiftsHandler Children { get; }

        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }

    private async Task<T> Run<T>(Func<Scope, ValueTask<T>> act)
    {
        await using var scope = new Scope(_database.For("acme"), _denied, _unreadable);
        return await act(scope);
    }

    private Task<Result<ShiftDto>> Add(Guid? unit = null, int from = 7, int to = 15) =>
        Run(s => s.Add.Handle(new AddShiftCommand(null, At(from), At(to), [new RotaEntry("chief", "manager")], unit ?? News), Ct));

    private Task<Result<ShiftDto>> Move(int id, int from, int to) => Run(async s =>
    {
        var rota = (await s.Db.Shifts.AsNoTracking().Include(x => x.Members).SingleAsync(x => x.Id == id, Ct)).Members
            .Select(m => new RotaEntry(m.UserId, m.RoleKey)).ToArray();
        return await s.Update.Handle(new UpdateShiftCommand(id, null, At(from), At(to), rota, null), Ct);
    });

    private Task<Result<ShiftDto>> Publish(int id) => Run(s => s.Publish.Handle(new PublishShiftCommand(id), Ct));
    private Task<Result> Delete(int id) => Run(s => s.Delete.Handle(new DeleteShiftCommand(id), Ct));
    private async Task<IReadOnlyList<ChildShiftDto>> Children(int id) => (await Run(s => s.Children.Handle(new ListChildShiftsQuery(id), Ct))).Value;

    private async Task<IReadOnlyList<Shift>> Stored()
    {
        await using var db = _database.For("acme");
        return await db.Shifts.AsNoTracking().Include(s => s.Members).OrderBy(s => s.Id).ToListAsync(Ct);
    }

    private async Task<Shift> Of(Guid unit) => (await Stored()).Single(s => s.UnitId == unit);

    private async Task Change(int id, Action<Shift> change)
    {
        await using var db = _database.For("acme");
        change(await db.Shifts.Include(s => s.Members).SingleAsync(s => s.Id == id, Ct));
        await db.SaveChangesAsync(Ct);
    }

    private async Task<int> Events(string type)
    {
        await using var db = _database.For("acme");
        return await db.Set<OutboxMessage>().CountAsync(m => m.Type == type, Ct);
    }

    private static IEnumerable<(Guid, string, string?)> Outcomes(ShiftDto shift) => shift.Children!.Select(c => (c.UnitId, c.Status, c.Reason));

    [Fact]
    public async Task ANewShiftBringsTheShiftsOfEveryLevelBelow()
    {
        var parent = (await Add()).Value;

        parent.Children!.ShouldAllBe(c => c.Status == ChildShiftStatuses.Created && c.ShiftId != null);
        parent.Children!.Select(c => c.UnitId).ShouldBe([Sport, Football, Economy], ignoreOrder: true);
        var (sport, football, economy) = (await Of(Sport), await Of(Football), await Of(Economy));
        foreach (var child in new[] { sport, football, economy }) (child.StartsAt, child.EndsAt, child.Published).ShouldBe((At(7), At(15), false));
        sport.Members.Single().UserId.ShouldBe("sport-lead"); // from its own template
        football.Members.Single().UserId.ShouldBe("football-lead");
        (sport.ParentShiftId, football.ParentShiftId, economy.ParentShiftId).ShouldBe((parent.Id, sport.Id, parent.Id));
        parent.Children!.Single(c => c.UnitId == Economy).Warnings.ShouldNotBeEmpty(); // nobody in the template
    }

    [Fact]
    public async Task CloningATemplateDoesTheSame()
    {
        var template = Template(News, "chief");
        var clone = (await Run(s => s.Clone.Handle(new CloneTemplateCommand(template, Day), Ct))).Value;

        clone.Shift.Children!.Count.ShouldBe(3);
        (await Stored()).Count.ShouldBe(4);
        (await Run(s => s.Clone.Handle(new CloneTemplateCommand(template, Day), Ct))).Status.ShouldBe(ResultStatus.Conflict);
        (await Stored()).Count.ShouldBe(4);
    }

    [Fact]
    public async Task OnlyExactlyTheSameTimesMatchAndTheOldestTemplateWins()
    {
        Template(Economy, "chief"); // a second one with the same times, newer
        Template(Football, "chief", 22, 8);

        (await Add(from: 7, to: 14)).Value.Children.ShouldBeEmpty(); // the same start, another end
        var night = (await Add(from: 20, to: 28)).Value; // 22:00 to 06:00 in Cairo, over midnight
        Outcomes(night).ShouldBe([(Football, ChildShiftStatuses.Created, null)]);
        (await Of(Football)).ParentShiftId.ShouldBe(night.Id); // Sport has no shift then: the nearest above is News
        (await Delete((await Stored())[0].Id)).IsSuccess.ShouldBeTrue();
        await Add();
        (await Stored()).Single(s => s.UnitId == Economy).Members.ShouldBeEmpty(); // from the first template
    }

    [Fact]
    public async Task AUnitWithAShiftThenKeepsItOnItsOwn()
    {
        var own = (await Add(Economy)).Value;

        var parent = (await Add()).Value;

        parent.Children!.Single(c => c.UnitId == Economy).ShouldSatisfyAllConditions(
            c => c.Status.ShouldBe(ChildShiftStatuses.Existing), c => c.ShiftId.ShouldBe(own.Id));
        (await Of(Economy)).ParentShiftId.ShouldBeNull();
        var shown = (await Children(parent.Id)).Single(c => c.Shift.UnitId == Economy);
        (shown.Follows, shown.DeletedWithParent).ShouldBe((false, false));

        (await Move(parent.Id, 8, 16)).IsSuccess.ShouldBeTrue();
        (await Delete(parent.Id)).IsSuccess.ShouldBeTrue();
        (await Of(Economy)).StartsAt.ShouldBe(At(7)); // neither moved nor deleted
    }

    [Fact]
    public async Task AChildThatCannotBeMadeIsLeftOutWithTheReason()
    {
        await Add(Economy, 10, 12);
        _denied.Add(Football);

        var parent = (await Add()).Value;

        Outcomes(parent).ShouldBe([(Sport, ChildShiftStatuses.Created, null), (Football, ChildShiftStatuses.Skipped, ChildShiftReasons.Forbidden),
            (Economy, ChildShiftStatuses.Skipped, ChildShiftReasons.Overlap)], ignoreOrder: true);
        (await Stored()).Count.ShouldBe(3); // Economy's own, News, Sport
    }

    [Fact]
    public async Task WhenOrganizationIsDownOnlyTemplatesWithPeopleAreLeftOut()
    {
        var parent = (await Add(Economy, 20, 21)).Value;
        _unreadable.Add(News);
        var clone = (await Run(s => s.Clone.Handle(new CloneTemplateCommand(Template(News, null), Day), Ct))).Value.Shift;

        parent.Children.ShouldBeEmpty();
        clone.Children!.Where(c => c.Status == ChildShiftStatuses.Skipped).ShouldAllBe(c => c.Reason == ChildShiftReasons.Members);
        clone.Children!.Single(c => c.UnitId == Sport).Status.ShouldBe(ChildShiftStatuses.Skipped);
    }

    [Fact]
    public async Task MovingTheShiftMovesEveryLevelAndKeepsTheirPeople()
    {
        var parent = (await Add()).Value;

        var moved = (await Move(parent.Id, 8, 17)).Value;

        moved.Children!.ShouldAllBe(c => c.Status == ChildShiftStatuses.Moved);
        moved.Children!.Count.ShouldBe(3);
        (await Stored()).ShouldAllBe(s => s.StartsAt == At(8) && s.EndsAt == At(17));
        (await Of(Football)).Members.Single().UserId.ShouldBe("football-lead");
        (await Move(parent.Id, 8, 17)).Value.Children.ShouldBeEmpty(); // nothing changed
    }

    [Fact]
    public async Task AMoveThatOneChildCannotFollowChangesNothing()
    {
        var parent = (await Add()).Value;
        await Add(Football, 15, 18);

        var crossing = await Move(parent.Id, 8, 16);

        crossing.Status.ShouldBe(ResultStatus.Conflict);
        crossing.Errors.Single().ShouldContain($"of unit {Football}");
        _denied.Add(Economy);
        (await Move(parent.Id, 6, 14)).Status.ShouldBe(ResultStatus.Forbidden);
        (await Stored()).Where(s => s.StartsAt != At(15)).ShouldAllBe(s => s.StartsAt == At(7) && s.EndsAt == At(15));
    }

    [Fact]
    public async Task AChildWithTimesOfItsOwnStopsFollowingButOneWithAnotherRotaDoesNot()
    {
        var parent = (await Add()).Value;
        var (sport, economy) = (await Of(Sport), await Of(Economy));

        (await Move(sport.Id, 9, 16)).IsSuccess.ShouldBeTrue(); // Football follows Sport
        (await Run(s => s.Update.Handle(new UpdateShiftCommand(economy.Id, null, At(7), At(15), [new RotaEntry("chief", "manager")], null), Ct))).IsSuccess.ShouldBeTrue();
        (await Move(parent.Id, 6, 14)).Value.Children!.Select(c => c.UnitId).ShouldBe([Economy]);

        (await Of(Sport)).ShouldSatisfyAllConditions(s => s.ParentShiftId.ShouldBeNull(), s => s.StartsAt.ShouldBe(At(9)));
        (await Of(Football)).ShouldSatisfyAllConditions(s => s.ParentShiftId.ShouldBe(sport.Id), s => s.StartsAt.ShouldBe(At(9)));
    }

    [Fact]
    public async Task PublishingPublishesTheChildrenThatHaveALead()
    {
        var parent = (await Add()).Value;

        var published = (await Publish(parent.Id)).Value;

        Outcomes(published).ShouldBe([(Sport, ChildShiftStatuses.Published, null), (Football, ChildShiftStatuses.Published, null),
            (Economy, ChildShiftStatuses.NotPublished, ChildShiftReasons.NoLead)], ignoreOrder: true);
        (await Events(ShiftsEvents.Published)).ShouldBe(3);
        (await Of(Economy)).Published.ShouldBeFalse();
    }

    [Fact]
    public async Task DeletingTheShiftDeletesEveryLevel()
    {
        var parent = (await Add()).Value;
        await Publish(parent.Id);
        (await Children(parent.Id)).ShouldAllBe(c => c.Follows && c.DeletedWithParent);

        (await Delete(parent.Id)).IsSuccess.ShouldBeTrue();

        (await Stored()).ShouldBeEmpty();
        (await Events(ShiftsEvents.Cancelled)).ShouldBe(3); // Economy was a draft
    }

    [Fact]
    public async Task ShiftsThatWereWorkedAreNeverMovedOrDeletedWithTheParent()
    {
        var parent = (await Add()).Value;
        await Publish(parent.Id);
        var (sport, football) = (await Of(Sport), await Of(Football));
        await Change(sport.Id, s => s.CheckOut("sport-lead", At(9)));     // ended
        await Change(football.Id, s => s.CheckIn("football-lead", "football-lead", At(7), AttendanceThresholds.Default)); // at work

        (await Children(parent.Id)).ToDictionary(c => c.Shift.UnitId!.Value, c => (c.Follows, c.DeletedWithParent)).ShouldBe(
            new Dictionary<Guid, (bool, bool)> { [Sport] = (false, false), [Football] = (true, false), [Economy] = (true, true) }, ignoreOrder: true);
        (await Move(parent.Id, 7, 16)).Value.Children!.Select(c => c.UnitId).ShouldBe([Football, Economy], ignoreOrder: true);
        (await Of(Sport)).EndsAt.ShouldBe(At(15));

        (await Delete(parent.Id)).IsSuccess.ShouldBeTrue();

        (await Stored()).Select(s => (s.Id, s.ParentShiftId)).ShouldBe([(sport.Id, null), (football.Id, (int?)sport.Id)], ignoreOrder: true);
    }

    [Fact]
    public async Task DeletingAFinishedShiftLeavesItsChildrenAlone()
    {
        var parent = (await Add()).Value;
        await Publish(parent.Id);
        await Change(parent.Id, s => s.CheckOut("chief", At(9)));

        (await Delete(parent.Id)).IsSuccess.ShouldBeTrue();

        (await Stored()).Count.ShouldBe(3);
        (await Of(Sport)).ParentShiftId.ShouldBeNull();
    }

    [Fact]
    public async Task AChildUnitsShiftDoesNotMakeItsParents()
    {
        (await Add(Football)).Value.Children.ShouldBeEmpty();
        (await Stored()).Count.ShouldBe(1);
    }
}
