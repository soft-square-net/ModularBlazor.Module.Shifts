namespace soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;

/// <summary>
/// The shifts of one unit (not of the units above or below it) that cross [<c>from</c>, <c>to</c>), drafts included,
/// by start. One that ends when the window starts, or starts when it ends, does not cross it. A shift that has ended
/// (checked out) holds its time no more.
/// </summary>
public sealed class UnitShiftsCrossingSpec : Specification<Shift>
{
    public UnitShiftsCrossingSpec(Guid unitId, DateTimeOffset from, DateTimeOffset to, int exceptId = 0) =>
        Query.Where(s => s.UnitId == unitId && s.CheckedOutAt == null && s.EndsAt > from && s.StartsAt < to && s.Id != exceptId)
            .OrderBy(s => s.StartsAt).ThenBy(s => s.Id);
}
