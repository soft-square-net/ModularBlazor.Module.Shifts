using Ardalis.Result;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using soft.square.net.Organization.Contracts;
using soft.square.net.WebApi.Contracts.Messaging;
using soft.square.net.WebApi.Contracts.Security;
using soft.square.net.WebApi.Contracts.WorkItems;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.UnitAggregate;
using soft.square.net.WebApi.Modules.Shifts.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Shifts.UseCases;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Attendance;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Authority;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Reports;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Tasks;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Units;

namespace soft.square.net.WebApi.Modules.Shifts.IntegrationTests.Data;

/// <summary>
/// The reports from the events and shifts up, through the real handlers and context. News has the section Sport below
/// it; Archive is another tree. On Sport's shift, 09:00 to 17:00: Mona on time and out at 16:00, Ali 30 minutes late
/// and checked out by the clock, Nour absent.
/// </summary>
public sealed class ShiftReports : IDisposable
{
    private static readonly Guid News = Id(1), Sport = Id(2), Archive = Id(3);
    private readonly ShiftsDatabase _database = new();
    /// <summary>Units the caller manages; null: the whole tenant.</summary>
    private Guid[]? _manages;
    private readonly DateTimeOffset _now = At(20);
    private readonly int _shift;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static Guid Id(int n) => Guid.Parse($"0b000000-0000-0000-0000-00000000000{n}");
    private static DateTimeOffset At(double hour) => new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero).AddHours(hour);
    private static ReportFilter Day(Guid? unit = null) => new(At(0), At(24), unit);

    public void Dispose() => _database.Dispose();

    public ShiftReports()
    {
        using var db = _database.For("acme");
        var root = UnitPaths.Root(News);
        db.AddRange(Unit(News, null, root), Unit(Sport, News, UnitPaths.Child(root, Sport)), Unit(Archive, null, UnitPaths.Root(Archive)));
        var shift = Shift.Create(null, At(9), At(17), [new("mona", "manager", true), new("mona", "editor", false), new("ali", "editor", false), new("nour", "editor", false)], Sport);
        db.Add(shift);
        db.SaveChanges();
        _shift = shift.Id;
        shift.Publish();
        var t = AttendanceThresholds.Default;
        shift.CheckIn("mona", "mona", At(9), t);
        shift.CheckIn("ali", "ali", At(9.5), t);
        shift.MarkAbsences(At(10.5), t);
        shift.CheckOutMember("mona", "mona", At(16));
        shift.EndOnTheClock("shifts:clock", At(17.25), t);
        db.SaveChanges();

        static CachedUnit Unit(Guid id, Guid? parent, string path) =>
            CachedUnit.From(new UnitState(id, Guid.Empty, parent, "section", path, "Unit", "", [], null, [], 1));
    }

    private static readonly ModuleWorkItemTypes[] Types =
    [
        new("content", [new WorkItemTypeDefinition("content")
        {
            ClosedStates = ["accepted"], PagePattern = "contents/items/{id}", Titles = new Dictionary<string, string> { ["en"] = "Content", ["ar"] = "محتوى" }
        }])
    ];

    /// <summary>One event of the content <paramref name="id"/>, handled and saved as the platform's inbox does.</summary>
    private async Task Event(string id, double hour, string? state, string? user, Guid? unit = null, DateTimeOffset? due = null, string type = "content")
    {
        await using var db = _database.For("acme");
        var handler = new WorkItemEventsHandler(new EfTrackedTaskStore(db), Options.Create(new ShiftOptions()), NullLogger<WorkItemEventsHandler>.Instance);
        var item = new WorkItemRef(type == "notice" ? "impersonation" : "content", type, id);
        var (name, data) = state is null
            ? (WorkItemEvents.Removed(item.Module), (object)new WorkItemRemoved(item))
            : (WorkItemEvents.StateChanged(item.Module), new WorkItemStateChanged(new WorkItemSnapshot(item, "Title " + id, state,
                user is null ? null : WorkItemAssignee.User(user), due, unit?.ToString("N")), ""));
        await handler.HandleAsync(new IntegrationEnvelope(Guid.NewGuid(), name, "acme", item.ToString(), At(hour), "c", item.Module,
            System.Text.Json.JsonSerializer.SerializeToElement(data, IntegrationEnvelope.JsonOptions)), Ct);
        await db.SaveChangesAsync(Ct);
    }

    private async Task<T> Run<T>(Func<Handlers, ValueTask<Result<T>>> act, ResultStatus expected = ResultStatus.Ok)
    {
        await using var db = _database.For("acme");
        var result = await act(new Handlers(db, _manages, _now));
        result.Status.ShouldBe(expected);
        return result.Value;
    }

    private sealed class Handlers
    {
        private readonly ReportAreas _areas;
        private readonly ReportShifts _shifts;
        private readonly TaskPeriods _tasks;
        private readonly ShiftAuthority _authority;
        private readonly ShiftCaller _caller;

        public Handlers(ShiftsDbContext db, Guid[]? manages, DateTimeOffset now)
        {
            var access = Substitute.For<IAccessScopes>();
            access.UserId.Returns("chief");
            access.HasPermissionAsync(Arg.Any<string>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
                .Returns(c => manages is null || manages.Any(m => c.Arg<IReadOnlyCollection<string>>().Contains(UnitScopes.Of(m))));
            var clock = Substitute.For<TimeProvider>();
            clock.GetUtcNow().Returns(now);
            var catalog = Substitute.For<IWorkItemTypeCatalog>();
            catalog.ListAsync(Arg.Any<CancellationToken>()).Returns(Types);
            var units = new UnitCache(new EfUnitCacheStore(db));
            _caller = new ShiftCaller(access, clock);
            _authority = new ShiftAuthority(access, units);
            _areas = new ReportAreas(_authority, units);
            _shifts = new ReportShifts(new EfRepository<Shift>(db), new EfRepository<Section>(db),
                new ShiftThresholds(new EfRepository<UnitAttendance>(db), units, Options.Create(new ShiftOptions())), _caller);
            _tasks = new TaskPeriods(new EfTrackedTaskStore(db), catalog);
        }

        public ValueTask<Result<ShiftsReport>> Shifts(ReportFilter f) => new GetShiftsReportHandler(_areas, _shifts, _tasks, _caller).Handle(new(f), Ct);
        public ValueTask<Result<AttendanceReport>> Attendance(ReportFilter f, string? user = null, string? status = null) =>
            new GetAttendanceReportHandler(_areas, _shifts).Handle(new(f, user, status), Ct);
        public ValueTask<Result<HoursReport>> Hours(ReportFilter f) => new GetHoursReportHandler(_areas, _shifts).Handle(new(f, null), Ct);
        public ValueTask<Result<EditorsReport>> Editors(ReportFilter f, string? user = null, string? role = null) =>
            new GetEditorsReportHandler(_areas, _shifts, _tasks, _caller).Handle(new(f, user, role), Ct);
        public ValueTask<Result<TasksReport>> Tasks(ReportFilter f, string? user = null, string? outcome = null) =>
            new GetTasksReportHandler(_areas, _shifts, _tasks, _caller).Handle(new(f, user, outcome), Ct);
        public ValueTask<Result<TasksReport>> ShiftTasks(int id) =>
            new GetShiftTasksReportHandler(_areas, _authority, _shifts, _tasks, _caller).Handle(new(id), Ct);
    }

    [Fact]
    public async Task AttendanceHasOneRowPerPersonWithTheirHours()
    {
        var rows = (await Run(h => h.Attendance(Day()))).Rows;

        rows.Select(r => (r.UserId, r.Status, r.LateMinutes, r.WorkedMinutes)).ShouldBe(
            [("mona", "left-early", 0, 420), ("ali", "late", 30, 450), ("nour", "absent", 0, 0)], ignoreOrder: true); // ali: to 17:00, not the clock's 17:15
        rows.Single(r => r.UserId == "mona").RoleKeys.ShouldBe(["manager", "editor"]);
        (await Run(h => h.Attendance(Day(), status: "absent"))).Rows.Single().UserId.ShouldBe("nour");
        (await Run(h => h.Attendance(Day(), user: "ali"))).Rows.Single().UserId.ShouldBe("ali");
    }

    [Fact]
    public async Task HoursAddUpPerPersonOverPublishedShiftsOnly()
    {
        await using (var db = _database.For("acme"))
        {
            db.Add(Shift.Create(null, At(18), At(20), [new("mona", "manager", true)], Sport)); // a draft
            await db.SaveChangesAsync(Ct);
        }

        var rows = (await Run(h => h.Hours(Day()))).Rows;

        rows[0].ShouldBe(new HoursReportRow("ali", 1, 1, 1, 0, 0, 480, 450));
        rows.Single(r => r.UserId == "nour").ShouldBe(new HoursReportRow("nour", 1, 0, 0, 1, 0, 480, 0));
        rows.Single(r => r.UserId == "mona").Shifts.ShouldBe(1);
    }

    [Fact]
    public async Task AShiftCountsWhatItsPeopleDidWhileTheyWereIn()
    {
        await Event("1", 8, "assigned", "mona", Sport);      // before the shift
        await Event("1", 10, "accepted", "mona", Sport);     // finished in it
        await Event("2", 11, "assigned", "ali");             // no unit: a count shows no title, so it counts
        await Event("2", 12, "in-progress", "ali");          // the same task, still his
        await Event("2", 13, "submitted", null);             // passed on to the desk
        await Event("3", 16.5, "assigned", "mona", Sport);   // she had left

        var row = (await Run(h => h.Shifts(Day()))).Rows.Single();

        (row.State, row.People, row.CheckedIn, row.Late, row.Absent, row.WorkedMinutes).ShouldBe(("ended", 3, 2, 1, 1, 870));
        (row.TasksReceived, row.TasksFinished, row.TasksPassedOn).ShouldBe((1, 1, 1));
    }

    [Fact]
    public async Task EditorsShowWhatEachPersonGotAndDid()
    {
        await Event("1", 9, "assigned", "ali", Sport);
        await Event("1", 10, "submitted", null, Sport);
        await Event("2", 10, "assigned", "ali", Sport, due: At(12));
        await Event("2", 13, "accepted", "ali", Sport);        // three hours, an hour late
        await Event("3", 14, "assigned", "ali", Sport, due: At(18)); // still open, past its deadline
        await Event("4", 14, "assigned", "mona", Sport);
        await Event("4", 15, null, null);                      // deleted

        var report = await Run(h => h.Editors(Day()));

        report.TasksSince.ShouldBe(At(9));
        report.Rows[0].ShouldBe(new EditorReportRow("ali", 1, 450, 3, 1, 1, 1, 2, 120));
        report.Rows.Single(r => r.UserId == "mona").ShouldBe(new EditorReportRow("mona", 1, 420, 1, 0, 0, 0, 0, null));
        report.Rows.Single(r => r.UserId == "nour").Received.ShouldBe(0); // on the rota, without tasks
        (await Run(h => h.Editors(Day(), role: "manager"))).Rows.Single().UserId.ShouldBe("mona");
        (await Run(h => h.Editors(Day(), user: "nour"))).Rows.Single().UserId.ShouldBe("nour");
    }

    [Fact]
    public async Task ATaskHandedFromOnePersonToAnotherIsTwoRowsAndAReopenedOneCountsAgain()
    {
        await Event("1", 9, "assigned", "ali", Sport);
        await Event("1", 11, "assigned", "mona", Sport);
        await Event("1", 12, "accepted", "mona", Sport);
        await Event("1", 13, "in-progress", "mona", Sport);

        var rows = (await Run(h => h.Tasks(Day()))).Rows;

        rows.Select(r => (r.UserId, r.From, r.To, r.Outcome, r.State)).ShouldBe(
        [
            ("mona", At(13), null, TaskOutcomes.Open, "in-progress"),
            ("mona", At(11), At(12), TaskOutcomes.Finished, "accepted"),
            ("ali", At(9), At(11), TaskOutcomes.PassedOn, "assigned")
        ]);
        rows[0].Page.ShouldBe("contents/items/1");
        rows[0].TypeTitles!["ar"].ShouldBe("محتوى");
        (await Run(h => h.Tasks(Day(), outcome: "passed-on"))).Rows.Single().UserId.ShouldBe("ali");
        await Run(h => h.Tasks(Day(), outcome: "lost"), ResultStatus.Invalid);
    }

    [Fact]
    public async Task ThePeriodKeepsWhatWasHeldInItAndDropsTheRest()
    {
        await Event("old", -30, "assigned", "ali", Sport);
        await Event("old", -10, "accepted", "ali", Sport);      // over before the day, and still his by name
        await Event("long", -30, "assigned", "ali", Sport);     // got before it, still open
        await Event("later", 26, "assigned", "ali", Sport);

        (await Run(h => h.Tasks(Day()))).Rows.Single().ItemId.ShouldBe("long");
        var row = (await Run(h => h.Editors(Day(), user: "ali"))).Rows.Single();
        (row.Received, row.Finished, row.Open).ShouldBe((0, 0, 1));
    }

    [Fact]
    public async Task EventsThatArriveLateChangeNothingAndNoticesAreNotTasks()
    {
        await Event("1", 9, "assigned", "ali", Sport);
        await Event("1", 11, "accepted", "ali", Sport);
        await Event("1", 10, "in-progress", "mona", Sport); // older than what is known
        await Event("9", 10, "Unread", "ali", type: "notice");

        var row = (await Run(h => h.Tasks(Day()))).Rows.Single();
        (row.UserId, row.To, row.Outcome).ShouldBe(("ali", At(11), TaskOutcomes.Finished));
    }

    [Fact]
    public async Task ADeletedTaskIsRemovedAndARestoredOneStartsAgain()
    {
        await Event("1", 9, "assigned", "ali", Sport);
        await Event("1", 10, null, null);
        await Event("1", 12, "assigned", "ali", Sport);

        (await Run(h => h.Tasks(Day()))).Rows.Select(r => (r.From, r.To, r.Outcome)).ShouldBe(
            [(At(12), null, TaskOutcomes.Open), (At(9), At(10), TaskOutcomes.Removed)]);
    }

    [Fact]
    public async Task AManagerSeesTheirUnitsAndHowManyTasksOfTheirPeopleAreNotShown()
    {
        await Event("1", 10, "assigned", "ali", Sport);
        await Event("2", 10, "assigned", "ali", Archive);
        await Event("3", 10, "assigned", "ali");
        await Event("4", 10, "assigned", "stranger", Archive); // not on their shifts: not even counted

        _manages = [News]; // Sport is below it
        var tasks = await Run(h => h.Tasks(Day()));
        (tasks.Rows.Single().ItemId, tasks.LeftOut).ShouldBe(("1", 2));
        (await Run(h => h.Editors(Day(News)))).LeftOut.ShouldBe(2);
        var ofShift = await Run(h => h.ShiftTasks(_shift));
        (ofShift.Rows.Single().ItemId, ofShift.LeftOut).ShouldBe(("1", 2));
        await Run(h => h.Tasks(Day(Archive)), ResultStatus.Forbidden);

        _manages = [Archive];
        (await Run(h => h.Attendance(Day()))).Rows.ShouldBeEmpty();
        await Run(h => h.ShiftTasks(_shift), ResultStatus.Forbidden);

        _manages = [];
        await Run(h => h.Shifts(Day()), ResultStatus.Forbidden);

        _manages = null;
        (await Run(h => h.Tasks(Day()))).Rows.Count.ShouldBe(4);
        await Run(h => h.ShiftTasks(999), ResultStatus.NotFound);
    }

    [Fact]
    public async Task TheTasksOfAShiftAreThoseHeldWhileCheckedIn()
    {
        await Event("1", 8, "assigned", "mona", Sport);     // brought along
        await Event("2", 16.5, "assigned", "mona", Sport);  // after she left
        await Event("3", 9.25, "assigned", "ali", Sport);
        await Event("3", 9.4, "submitted", null, Sport);    // before he came in

        (await Run(h => h.ShiftTasks(_shift))).Rows.Select(r => r.ItemId).ShouldBe(["1"]);
    }

    [Fact]
    public async Task APeriodIsForwardAndAtMostAYear()
    {
        await Run(h => h.Shifts(new ReportFilter(At(5), At(5), null)), ResultStatus.Invalid);
        await Run(h => h.Shifts(new ReportFilter(At(0), At(24 * 400), null)), ResultStatus.Invalid);
        (await Run(h => h.Shifts(new ReportFilter(At(0), At(24 * 366), null)))).Rows.Count.ShouldBe(1);
        (await Run(h => h.Shifts(new ReportFilter(At(10), At(24), null)))).Rows.ShouldBeEmpty(); // it started before
    }
}
