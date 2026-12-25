namespace soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;

/// <summary>Shifts that start in [<c>from</c>, <c>to</c>), with their rota, by start: a report counts each shift in one period only.</summary>
public sealed class ShiftsStartingSpec : Specification<Shift>
{
    public ShiftsStartingSpec(DateTimeOffset from, DateTimeOffset to) =>
        Query.Where(s => s.StartsAt >= from && s.StartsAt < to).Include(s => s.Members).OrderBy(s => s.StartsAt).ThenBy(s => s.Id);
}
