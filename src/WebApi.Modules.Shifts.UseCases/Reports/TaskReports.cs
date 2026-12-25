using soft.square.net.WebApi.Modules.Shifts.Core.TaskAggregate;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Tasks;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Reports;

/// <summary>The outcomes of the API: what became of a task while a person had it.</summary>
public static class TaskOutcomes
{
    public const string Open = "open";
    public const string Finished = "finished";
    public const string PassedOn = "passed-on";
    public const string Removed = "removed";

    public static IReadOnlyList<string> All { get; } = [Open, Finished, PassedOn, Removed];

    public static string Of(TaskOutcome outcome) => outcome switch
    {
        TaskOutcome.Open => Open,
        TaskOutcome.Finished => Finished,
        TaskOutcome.PassedOn => PassedOn,
        _ => Removed
    };
}

/// <summary>
/// One person's tasks in a period: got in it, finished or passed on in it, still open now (whenever they got them), and
/// late (past the deadline). <paramref name="AverageMinutes"/> is how long the finished and passed-on ones took.
/// </summary>
public sealed record EditorReportRow(string UserId, int Shifts, int WorkedMinutes, int Received, int Finished, int PassedOn, int Open, int Late,
    int? AverageMinutes);

/// <param name="LeftOut">Tasks of people on these shifts that are not shown: they belong to no unit, or to one outside the report.</param>
/// <param name="TasksSince">Tasks are known from this time on (null: none yet).</param>
public sealed record EditorsReport(IReadOnlyList<EditorReportRow> Rows, int LeftOut, DateTimeOffset? TasksSince);

/// <summary>Editors and their tasks. <paramref name="RoleKey"/>: only people planned in that role on a published shift of the period.</summary>
public sealed record GetEditorsReportQuery(ReportFilter Filter, string? UserId, string? RoleKey) : IQuery<Result<EditorsReport>>;

public sealed class GetEditorsReportHandler(ReportAreas areas, ReportShifts shifts, TaskPeriods tasks, ShiftCaller caller)
    : IQueryHandler<GetEditorsReportQuery, Result<EditorsReport>>
{
    public async ValueTask<Result<EditorsReport>> Handle(GetEditorsReportQuery query, CancellationToken ct)
    {
        var filter = query.Filter.Utc();
        var area = await areas.OfAsync(filter, ct);
        if (!area.IsSuccess) return area.As<ReportArea, EditorsReport>();

        var worked = (await shifts.ListAsync(filter, area.Value, ct)).Where(s => s.Shift.Published).SelectMany(s => s.People)
            .Where(p => query.UserId is null || p.UserId == query.UserId).ToLookup(p => p.UserId, StringComparer.Ordinal);
        bool Wanted(string userId) => query.RoleKey is null || worked[userId].Any(p => p.RoleKeys.Contains(query.RoleKey));

        var all = (await tasks.InAsync(filter.From, filter.To, query.UserId, ct)).Where(p => Wanted(p.UserId)).ToArray();
        var shown = all.Where(p => area.Value.Covers(p.Task.UnitId)).ToLookup(p => p.UserId, StringComparer.Ordinal);
        var now = caller.Now;
        var rows = worked.Select(g => g.Key).Union(shown.Select(g => g.Key), StringComparer.Ordinal).Where(Wanted)
            .Select(user => Row(user, [.. worked[user]], [.. shown[user]], filter, now))
            .OrderByDescending(r => r.Finished + r.PassedOn).ThenByDescending(r => r.Received).ThenBy(r => r.UserId, StringComparer.Ordinal).ToArray();
        return new EditorsReport(rows, TaskList.LeftOut(all, area.Value, worked.Contains), await tasks.RecordedSinceAsync(ct));
    }

    private static EditorReportRow Row(string userId, ShiftPerson[] worked, TaskPeriod[] periods, ReportFilter filter, DateTimeOffset now)
    {
        bool In(DateTimeOffset? at) => at >= filter.From && at < filter.To;
        var done = periods.Where(p => In(p.To) && (p.Outcome is TaskOutcome.Finished or TaskOutcome.PassedOn)).ToArray();
        return new EditorReportRow(userId, worked.Count(p => p.Member.CheckedInAt is not null), worked.Sum(p => p.WorkedMinutes),
            periods.Count(p => In(p.From)), done.Count(p => p.Outcome == TaskOutcome.Finished), done.Count(p => p.Outcome == TaskOutcome.PassedOn),
            periods.Count(p => p.Outcome == TaskOutcome.Open), periods.Count(p => p.IsLate(now)),
            done.Length == 0 ? null : (int)Math.Round(done.Average(p => (p.To!.Value - p.From).TotalMinutes)));
    }
}

/// <summary>
/// One person's time with one task. The titles are by language (<c>en</c>, <c>ar</c>) where the task's module gives them;
/// <paramref name="Page"/> is the task's page in the client app. <paramref name="State"/> is the module's own state name.
/// </summary>
public sealed record TaskReportRow(string UserId, string Module, string Type, string ItemId, string Title, IReadOnlyDictionary<string, string>? Titles,
    IReadOnlyDictionary<string, string>? TypeTitles, string State, IReadOnlyDictionary<string, string>? StateTitles, string? Page, Guid? UnitId,
    DateTimeOffset From, DateTimeOffset? To, string Outcome, DateTimeOffset? DueAt, bool Late);

/// <param name="Truncated">There are more than <see cref="TaskList.MaxRows"/> rows; the newest are shown.</param>
/// <param name="LeftOut">See <see cref="EditorsReport"/>.</param>
public sealed record TasksReport(IReadOnlyList<TaskReportRow> Rows, bool Truncated, int LeftOut, DateTimeOffset? TasksSince);

/// <summary>The tasks people had in a period, newest first; optionally one person's, or those with one outcome.</summary>
public sealed record GetTasksReportQuery(ReportFilter Filter, string? UserId, string? Outcome) : IQuery<Result<TasksReport>>;

/// <summary>The tasks the people of one shift had while they were checked in to it, by person.</summary>
public sealed record GetShiftTasksReportQuery(int ShiftId) : IQuery<Result<TasksReport>>;

public static class TaskList
{
    public const int MaxRows = 2000;

    /// <summary>
    /// How many tasks a report leaves out because its area does not cover them. Only of the people on the report's own
    /// shifts: how busy somebody else is, is not for its reader.
    /// </summary>
    public static int LeftOut(IEnumerable<TaskPeriod> periods, ReportArea area, Func<string, bool> onShift) =>
        periods.Count(p => !area.Covers(p.Task.UnitId) && onShift(p.UserId));

    public static TaskReportRow Row(TaskPeriod p, TaskTypes types, DateTimeOffset now)
    {
        var type = types.Of(p.Task);
        return new TaskReportRow(p.UserId, p.Task.Module, p.Task.Type, p.Task.ItemId, p.Task.Title, TaskTypes.TitlesOf(p.Task), type?.Titles, p.State,
            type?.StateTitles?.GetValueOrDefault(p.State), type?.PageOf(p.Task.ItemId), p.Task.UnitId, p.From, p.To, TaskOutcomes.Of(p.Outcome),
            p.DueAt, p.IsLate(now));
    }
}

public sealed class GetTasksReportHandler(ReportAreas areas, ReportShifts shifts, TaskPeriods tasks, ShiftCaller caller)
    : IQueryHandler<GetTasksReportQuery, Result<TasksReport>>
{
    public async ValueTask<Result<TasksReport>> Handle(GetTasksReportQuery query, CancellationToken ct)
    {
        if (query.Outcome is { } outcome && !TaskOutcomes.All.Contains(outcome))
            return Result<TasksReport>.Invalid(new ValidationError($"The outcome is one of: {string.Join(", ", TaskOutcomes.All)}."));
        var filter = query.Filter.Utc();
        var area = await areas.OfAsync(filter, ct);
        if (!area.IsSuccess) return area.As<ReportArea, TasksReport>();

        var all = (await tasks.InAsync(filter.From, filter.To, query.UserId, ct))
            .Where(p => query.Outcome is null || TaskOutcomes.Of(p.Outcome) == query.Outcome).ToArray();
        var people = area.Value.Units is null
            ? []
            : (await shifts.ListAsync(filter, area.Value, ct)).SelectMany(s => s.People).Select(p => p.UserId).ToHashSet(StringComparer.Ordinal);
        var shown = all.Where(p => area.Value.Covers(p.Task.UnitId)).Reverse().ToArray();
        var types = await tasks.TypesAsync(ct);
        return new TasksReport([.. shown.Take(TaskList.MaxRows).Select(p => TaskList.Row(p, types, caller.Now))], shown.Length > TaskList.MaxRows,
            TaskList.LeftOut(all, area.Value, people.Contains), await tasks.RecordedSinceAsync(ct));
    }
}

public sealed class GetShiftTasksReportHandler(ReportAreas areas, Authority.ShiftAuthority authority, ReportShifts shifts, TaskPeriods tasks, ShiftCaller caller)
    : IQueryHandler<GetShiftTasksReportQuery, Result<TasksReport>>
{
    public async ValueTask<Result<TasksReport>> Handle(GetShiftTasksReportQuery query, CancellationToken ct)
    {
        if (await shifts.FindAsync(query.ShiftId, ct) is not { } shift) return Shifts.ShiftDetails.NotFound<TasksReport>(query.ShiftId);
        var allowed = await authority.RequireManageAsync(shift.Shift.UnitId, ct);
        if (!allowed.IsSuccess) return allowed.As<TasksReport>();
        // The tasks of any unit the caller manages, not only the shift's own.
        var area = await areas.OfAsync(new ReportFilter(shift.Shift.StartsAt, shift.Shift.EndsAt, null), ct);
        if (!area.IsSuccess) return area.As<ReportArea, TasksReport>();

        var found = new List<TaskPeriod>();
        foreach (var person in shift.People.OrderBy(p => p.UserId, StringComparer.Ordinal))
            if (person.Time() is var (from, to) && to > from) found.AddRange(await tasks.InAsync(from, to, person.UserId, ct));
        var shown = found.Where(p => area.Value.Covers(p.Task.UnitId)).ToArray();
        var types = await tasks.TypesAsync(ct);
        return new TasksReport([.. shown.Take(TaskList.MaxRows).Select(p => TaskList.Row(p, types, caller.Now))], shown.Length > TaskList.MaxRows,
            found.Count - shown.Length, await tasks.RecordedSinceAsync(ct));
    }
}
