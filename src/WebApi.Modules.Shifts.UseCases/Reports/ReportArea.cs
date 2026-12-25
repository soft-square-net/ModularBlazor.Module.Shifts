using soft.square.net.WebApi.Modules.Shifts.UseCases.Authority;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Units;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Reports;

/// <summary>What a report covers: a period by when shifts start, and optionally a unit with the units below it.</summary>
public sealed record ReportFilter(DateTimeOffset From, DateTimeOffset To, Guid? UnitId)
{
    public const int MaxDays = 366;

    /// <summary>Invalid when the period is empty or longer than <see cref="MaxDays"/>.</summary>
    public Result Check() =>
        To <= From ? Result.Invalid(new ValidationError("The report's end must be after its start."))
        : To - From > TimeSpan.FromDays(MaxDays) + TimeSpan.FromHours(2) // the clocks may change on the way
            ? Result.Invalid(new ValidationError($"A report covers at most {MaxDays} days."))
            : Result.Success();

    public ReportFilter Utc() => this with { From = From.ToUniversalTime(), To = To.ToUniversalTime() };
}

/// <summary>The units a report may show; null units: the whole tenant, with what has no unit.</summary>
public sealed record ReportArea(IReadOnlySet<Guid>? Units)
{
    public bool Covers(Guid? unitId) => Units is null || (unitId is { } id && Units.Contains(id));
}

/// <summary>
/// Reports are for the people who manage shifts: they show who was late or absent and what each person worked on. So they
/// need <see cref="ShiftPermissions.Manage"/> on the unit asked for; without one, they cover the units the caller manages.
/// </summary>
public sealed class ReportAreas(ShiftAuthority authority, UnitCache units)
{
    public async Task<Result<ReportArea>> OfAsync(ReportFilter filter, CancellationToken ct)
    {
        var valid = filter.Check();
        if (!valid.IsSuccess) return valid.As<ReportArea>();
        if (filter.UnitId is { } id)
        {
            var allowed = await authority.RequireManageAsync(id, ct);
            if (!allowed.IsSuccess) return allowed.As<ReportArea>();
            if (await units.FindAsync(id, ct) is not { } unit) return Result<ReportArea>.NotFound($"Unit {id} was not found.");
            return new ReportArea((await units.BelowAsync(unit, ct)).Select(u => u.Id).Append(id).ToHashSet());
        }

        if (await authority.CanManageAsync(null, ct)) return new ReportArea((IReadOnlySet<Guid>?)null);
        var mine = new HashSet<Guid>();
        foreach (var unit in await units.ListAsync(ct))
            if (await authority.CanManageAsync(unit.Id, ct)) mine.Add(unit.Id);
        return mine.Count > 0
            ? new ReportArea(mine)
            : Result<ReportArea>.Forbidden($"Reports need {ShiftPermissions.Manage} on a unit or for the whole tenant.");
    }
}
