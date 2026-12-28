using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.StaffedUnits;

public sealed class StaffedUnitsHandler(ShiftDetails details, ShiftCaller caller) : IQueryHandler<StaffedUnitsQuery, Result<IReadOnlyList<Guid>>>
{
    public async ValueTask<Result<IReadOnlyList<Guid>>> Handle(StaffedUnitsQuery query, CancellationToken ct)
    {
        var now = caller.Now;
        // A shift that runs now started at most a day or two ago; the window is the one the workflow's own check reads.
        var shifts = await details.ListAsync(new ShiftsInWindowSpec(now.AddDays(-2), now.AddDays(1), null), ct);
        return Result.Success(Staffed(shifts));
    }

    /// <summary>The units with a published shift that runs and has not ended, where someone is in (checked in, not out).</summary>
    public static IReadOnlyList<Guid> Staffed(IEnumerable<ShiftDto> shifts) =>
    [
        .. shifts
            .Where(s => s is { UnitId: not null, Published: true, Running: true, Ended: false }
                        && s.Rota.Any(m => m is { CheckedInAt: not null, CheckedOutAt: null }))
            .Select(s => s.UnitId!.Value)
            .Distinct()
    ];
}
