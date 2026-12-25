namespace soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;

/// <summary>The shifts made with one of these parent shifts (one level down), with their rota.</summary>
public sealed class ShiftsOfParentsSpec : Specification<Shift>
{
    public ShiftsOfParentsSpec(IReadOnlyCollection<int> parentIds) =>
        Query.Where(s => s.ParentShiftId != null && parentIds.Contains(s.ParentShiftId.Value)).Include(s => s.Members).OrderBy(s => s.Id);
}

/// <summary>The shifts of units that start and end at exactly these instants, with their rota.</summary>
public sealed class ShiftsAtSpec : Specification<Shift>
{
    public ShiftsAtSpec(DateTimeOffset startsAt, DateTimeOffset endsAt) =>
        Query.Where(s => s.UnitId != null && s.StartsAt == startsAt && s.EndsAt == endsAt).Include(s => s.Members).OrderBy(s => s.Id);
}
