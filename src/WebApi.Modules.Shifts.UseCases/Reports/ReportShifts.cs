using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Attendance;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Reports;

/// <summary>One person on one shift, all their roles together (attendance is per person, not per role).</summary>
public sealed record ShiftPerson(Shift Shift, string UserId, IReadOnlyList<string> RoleKeys, ShiftMember Member, AttendanceStatus Status, DateTimeOffset Now)
{
    /// <summary>
    /// Minutes worked: from the check-in to the check-out. Someone the clock checked out, or who is still in, counts to the
    /// shift's end at most: nobody confirmed that they stayed longer.
    /// </summary>
    public int WorkedMinutes => Time() is var (from, to) ? (int)Math.Round((to - from).TotalMinutes) : 0;

    public int PlannedMinutes => (int)(Shift.EndsAt - Shift.StartsAt).TotalMinutes;

    /// <summary>How long after the start they checked in, when that counts as late.</summary>
    public int LateMinutes => Status == AttendanceStatus.Late ? (int)(Member.CheckedInAt!.Value - Shift.StartsAt).TotalMinutes : 0;

    /// <summary>When they were on the shift, for matching their tasks; null when they never checked in.</summary>
    public (DateTimeOffset From, DateTimeOffset To)? Time()
    {
        if (Member.CheckedInAt is not { } from) return null;
        var to = Member is { CheckedOutAt: { } at, CheckedOutAutomatically: false } ? at : Shift.EndsAt < Now ? Shift.EndsAt : Now;
        return (from, to > from ? to : from);
    }

    public static IEnumerable<ShiftPerson> Of(Shift shift, AttendanceThresholds thresholds, DateTimeOffset now) => shift.Members
        .GroupBy(m => m.UserId, StringComparer.Ordinal)
        .Select(g => (g.Key, Roles: g.OrderByDescending(m => m.IsLead).ThenBy(m => m.RoleKey, StringComparer.Ordinal).ToArray()))
        .Select(g => new ShiftPerson(shift, g.Key, [.. g.Roles.Select(m => m.RoleKey)], g.Roles[0], g.Roles[0].StatusOn(shift, thresholds, now), now));
}

/// <summary>A shift of a report, with its section's name (shifts planned before the units) and its people.</summary>
public sealed record ReportShift(Shift Shift, string? Section, IReadOnlyList<ShiftPerson> People);

/// <summary>The shifts a report covers. Thresholds are read once per unit and section, not once per shift.</summary>
public sealed class ReportShifts(IReadRepository<Shift> shifts, IReadRepository<Section> sections, ShiftThresholds thresholds, ShiftCaller caller)
{
    public async Task<IReadOnlyList<ReportShift>> ListAsync(ReportFilter filter, ReportArea area, CancellationToken ct) =>
        await WithPeopleAsync([.. (await shifts.ListAsync(new ShiftsStartingSpec(filter.From, filter.To), ct)).Where(s => area.Covers(s.UnitId))], ct);

    public async Task<ReportShift?> FindAsync(int id, CancellationToken ct) =>
        await shifts.FirstOrDefaultAsync(new ShiftByIdSpec(id), ct) is { } shift ? (await WithPeopleAsync([shift], ct))[0] : null;

    private async Task<IReadOnlyList<ReportShift>> WithPeopleAsync(IReadOnlyList<Shift> list, CancellationToken ct)
    {
        var bySection = list.Any(s => s.SectionId is not null)
            ? (await sections.ListAsync(new SectionsWithCategoriesSpec(), ct)).ToDictionary(s => s.Id)
            : [];
        var known = new Dictionary<(Guid?, int?), AttendanceThresholds>();
        var now = caller.Now;
        var rows = new List<ReportShift>(list.Count);
        foreach (var shift in list)
        {
            var section = shift.SectionId is { } id ? bySection.GetValueOrDefault(id) : null;
            if (!known.TryGetValue((shift.UnitId, shift.SectionId), out var t))
                known[(shift.UnitId, shift.SectionId)] = t = await thresholds.ForAsync(shift, section, ct);
            rows.Add(new ReportShift(shift, section?.Name, [.. ShiftPerson.Of(shift, t, now)]));
        }
        return rows;
    }
}
