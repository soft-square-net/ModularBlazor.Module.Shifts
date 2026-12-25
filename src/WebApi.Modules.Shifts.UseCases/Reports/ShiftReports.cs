using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.TaskAggregate;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Attendance;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Tasks;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Reports;

/// <summary>
/// One shift: how many people were planned and came, how long they worked, and the tasks they got, finished and passed on
/// while they were in. <paramref name="State"/>: <c>draft</c>, <c>published</c>, <c>running</c> or <c>ended</c>.
/// </summary>
public sealed record ShiftReportRow(int ShiftId, Guid? UnitId, string? Section, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string State,
    int People, int CheckedIn, int Late, int Absent, int WorkedMinutes, int TasksReceived, int TasksFinished, int TasksPassedOn, bool HasHandoverNote);

/// <param name="TasksSince">Tasks are known from this time on (null: none yet).</param>
public sealed record ShiftsReport(IReadOnlyList<ShiftReportRow> Rows, DateTimeOffset? TasksSince);

public sealed record GetShiftsReportQuery(ReportFilter Filter) : IQuery<Result<ShiftsReport>>;

public sealed class GetShiftsReportHandler(ReportAreas areas, ReportShifts shifts, TaskPeriods tasks, ShiftCaller caller)
    : IQueryHandler<GetShiftsReportQuery, Result<ShiftsReport>>
{
    public async ValueTask<Result<ShiftsReport>> Handle(GetShiftsReportQuery query, CancellationToken ct)
    {
        var filter = query.Filter.Utc();
        var area = await areas.OfAsync(filter, ct);
        if (!area.IsSuccess) return area.As<ReportArea, ShiftsReport>();
        var list = await shifts.ListAsync(filter, area.Value, ct);

        // Counts only, so every task of the shift's people counts, whichever unit it belongs to.
        var times = list.SelectMany(s => s.People).Select(p => p.Time()).OfType<(DateTimeOffset From, DateTimeOffset To)>().ToArray();
        var periods = (times.Length == 0 ? [] : await tasks.InAsync(times.Min(t => t.From), times.Max(t => t.To), null, ct))
            .ToLookup(p => p.UserId, StringComparer.Ordinal);
        var now = caller.Now;
        return new ShiftsReport([.. list.Select(s => Row(s, periods, now))], await tasks.RecordedSinceAsync(ct));
    }

    private static ShiftReportRow Row(ReportShift s, ILookup<string, TaskPeriod> periods, DateTimeOffset now)
    {
        var shift = s.Shift;
        int received = 0, finished = 0, passedOn = 0;
        foreach (var person in s.People)
        {
            if (person.Time() is not var (from, to)) continue;
            foreach (var period in periods[person.UserId])
            {
                if (period.From >= from && period.From < to) received++;
                if (period.To is not { } end || end <= from || end > to) continue;
                if (period.Outcome == TaskOutcome.Finished) finished++;
                else if (period.Outcome == TaskOutcome.PassedOn) passedOn++;
            }
        }
        var state = shift.Ended ? "ended" : !shift.Published ? "draft" : shift.StartsAt <= now ? "running" : "published";
        return new ShiftReportRow(shift.Id, shift.UnitId, s.Section, shift.StartsAt, shift.EndsAt, state, s.People.Count,
            s.People.Count(p => p.Member.CheckedInAt is not null), s.People.Count(p => p.Status == AttendanceStatus.Late),
            s.People.Count(p => p.Status == AttendanceStatus.Absent), s.People.Sum(p => p.WorkedMinutes), received, finished, passedOn,
            !string.IsNullOrWhiteSpace(shift.HandoverNote));
    }
}

/// <summary>One person on one published shift. <paramref name="Status"/> is one of <see cref="AttendanceStatuses"/>.</summary>
public sealed record AttendanceReportRow(int ShiftId, Guid? UnitId, string? Section, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string UserId,
    IReadOnlyList<string> RoleKeys, string Status, DateTimeOffset? CheckedInAt, DateTimeOffset? CheckedOutAt, bool CheckedOutAutomatically,
    int LateMinutes, int WorkedMinutes);

public sealed record AttendanceReport(IReadOnlyList<AttendanceReportRow> Rows);

/// <summary>Attendance on the published shifts of a period, optionally of one person and one status.</summary>
public sealed record GetAttendanceReportQuery(ReportFilter Filter, string? UserId, string? Status) : IQuery<Result<AttendanceReport>>;

public sealed class GetAttendanceReportHandler(ReportAreas areas, ReportShifts shifts) : IQueryHandler<GetAttendanceReportQuery, Result<AttendanceReport>>
{
    public async ValueTask<Result<AttendanceReport>> Handle(GetAttendanceReportQuery query, CancellationToken ct)
    {
        var filter = query.Filter.Utc();
        var area = await areas.OfAsync(filter, ct);
        if (!area.IsSuccess) return area.As<ReportArea, AttendanceReport>();
        return new AttendanceReport([.. (await shifts.ListAsync(filter, area.Value, ct)).Where(s => s.Shift.Published)
            .SelectMany(s => s.People.Select(p => new AttendanceReportRow(s.Shift.Id, s.Shift.UnitId, s.Section, s.Shift.StartsAt, s.Shift.EndsAt, p.UserId,
                p.RoleKeys, AttendanceNames.Of(p.Status), p.Member.CheckedInAt, p.Member.CheckedOutAt, p.Member.CheckedOutAutomatically,
                p.LateMinutes, p.WorkedMinutes)))
            .Where(r => (query.UserId is null || r.UserId == query.UserId) && (query.Status is null || r.Status == query.Status))]);
    }
}

/// <summary>One person's published shifts and hours in a period.</summary>
public sealed record HoursReportRow(string UserId, int Shifts, int Attended, int Late, int Absent, int LeftEarly, int PlannedMinutes, int WorkedMinutes);

public sealed record HoursReport(IReadOnlyList<HoursReportRow> Rows);

public sealed record GetHoursReportQuery(ReportFilter Filter, string? UserId) : IQuery<Result<HoursReport>>;

public sealed class GetHoursReportHandler(ReportAreas areas, ReportShifts shifts) : IQueryHandler<GetHoursReportQuery, Result<HoursReport>>
{
    public async ValueTask<Result<HoursReport>> Handle(GetHoursReportQuery query, CancellationToken ct)
    {
        var filter = query.Filter.Utc();
        var area = await areas.OfAsync(filter, ct);
        if (!area.IsSuccess) return area.As<ReportArea, HoursReport>();
        return new HoursReport([.. (await shifts.ListAsync(filter, area.Value, ct)).Where(s => s.Shift.Published).SelectMany(s => s.People)
            .Where(p => query.UserId is null || p.UserId == query.UserId)
            .GroupBy(p => p.UserId, StringComparer.Ordinal)
            .Select(g => new HoursReportRow(g.Key, g.Count(), g.Count(p => p.Member.CheckedInAt is not null),
                g.Count(p => p.Status == AttendanceStatus.Late), g.Count(p => p.Status == AttendanceStatus.Absent),
                g.Count(p => p.Status == AttendanceStatus.LeftEarly), g.Sum(p => p.PlannedMinutes), g.Sum(p => p.WorkedMinutes)))
            .OrderByDescending(r => r.WorkedMinutes).ThenBy(r => r.UserId, StringComparer.Ordinal)]);
    }
}
