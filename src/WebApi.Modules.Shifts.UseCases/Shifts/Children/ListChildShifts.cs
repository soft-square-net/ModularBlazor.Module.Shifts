using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Units;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Children;

/// <summary>
/// The shifts a shift gathers: those made with it, at every level, and any other shift of a unit below with exactly the
/// same times. In the order of the unit tree.
/// </summary>
public sealed record ListChildShiftsQuery(int Id) : IQuery<Result<IReadOnlyList<ChildShiftDto>>>;

public sealed class ListChildShiftsHandler(IReadRepository<Shift> shifts, ShiftFollowers followers, UnitCache units, ShiftDetails details)
    : IQueryHandler<ListChildShiftsQuery, Result<IReadOnlyList<ChildShiftDto>>>
{
    public async ValueTask<Result<IReadOnlyList<ChildShiftDto>>> Handle(ListChildShiftsQuery query, CancellationToken ct)
    {
        var shift = await shifts.FirstOrDefaultAsync(new ShiftByIdSpec(query.Id), ct);
        if (shift is null) return ShiftDetails.NotFound<IReadOnlyList<ChildShiftDto>>(query.Id);
        if (shift.UnitId is not { } unitId) return Result.Success<IReadOnlyList<ChildShiftDto>>([]);

        var linked = await followers.BelowAsync(shift, ct);
        var gone = (await followers.DeletedWithAsync(shift, linked, ct)).Select(s => s.Id).ToHashSet();
        var follows = linked.Where(s => !s.Ended).Select(s => s.Id).ToHashSet();
        var order = await units.FindAsync(unitId, ct) is { } unit
            ? (await units.BelowAsync(unit, ct)).Select((u, index) => (u.Id, index)).ToDictionary(x => x.Id, x => x.index)
            : [];
        var others = order.Count == 0 ? [] : (await shifts.ListAsync(new ShiftsAtSpec(shift.StartsAt, shift.EndsAt), ct)).Where(s => order.ContainsKey(s.UnitId!.Value));
        var all = linked.Concat(others).DistinctBy(s => s.Id)
            .OrderBy(s => s.UnitId is { } id ? order.GetValueOrDefault(id, int.MaxValue) : int.MaxValue).ThenBy(s => s.Id).ToArray();
        var dtos = await details.ToDtosAsync(all, ct);
        return dtos.Select(d => new ChildShiftDto(d, follows.Contains(d.Id), gone.Contains(d.Id))).ToArray();
    }
}
