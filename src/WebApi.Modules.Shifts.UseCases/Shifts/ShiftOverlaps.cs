using System.Globalization;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts;

/// <summary>
/// One change at a time to the times of a tenant's shifts, across every replica that serves it. One lock for the tenant,
/// not one per unit: a shift is planned and moved together with the shifts of the units below it.
/// </summary>
public interface IShiftPlanningLock
{
    /// <summary>Waits for the lock; it is held until disposed.</summary>
    Task<IAsyncDisposable> AcquireAsync(CancellationToken ct);
}

/// <summary>
/// The shifts of one unit do not cross in time. Everything that plans a shift or changes its times holds the lock
/// (<see cref="HoldAsync"/>) from the check until the save, so two requests at once cannot both pass.
/// <list type="bullet">
/// <item>Drafts and published shifts count until they are checked out; a deleted shift is gone.</item>
/// <item>Instants are compared, so midnight and daylight-saving changes need nothing special; a shift may start at the
/// very moment another ends.</item>
/// <item>Only the unit itself: the units above and below it plan on their own. A shift without a unit is not checked.</item>
/// </list>
/// </summary>
public sealed class ShiftOverlaps(IReadRepository<Shift> shifts, IShiftPlanningLock planning)
{
    /// <summary>Holds the planning until disposed (nothing to hold for a shift without a unit).</summary>
    public async Task<IAsyncDisposable?> HoldAsync(Guid? unitId, CancellationToken ct) =>
        unitId is null ? null : await planning.AcquireAsync(ct);

    /// <summary>
    /// Refuses (Conflict) when <paramref name="shift"/>, as it is now, crosses another shift of its unit.
    /// <paramref name="was"/> is the time it had in this unit before an edit: shifts that crossed already may keep
    /// crossing or cross less (so an older overlap can still be edited, and undone in steps), never more.
    /// </summary>
    public async Task<Result> CheckAsync(Shift shift, (DateTimeOffset StartsAt, DateTimeOffset EndsAt)? was, CancellationToken ct)
    {
        if (shift.UnitId is not { } unitId) return Result.Success();
        var crossing = await shifts.ListAsync(new UnitShiftsCrossingSpec(unitId, shift.StartsAt, shift.EndsAt, shift.Id), ct);
        var other = crossing.FirstOrDefault(o => was is not { } before || CrossesMore(shift, before, o));
        return other is null ? Result.Success() : Result.Conflict(Refusal(other));
    }

    private static bool CrossesMore(Shift shift, (DateTimeOffset StartsAt, DateTimeOffset EndsAt) was, Shift other) =>
        Later(shift.StartsAt, other.StartsAt) < Later(was.StartsAt, other.StartsAt)
        || Earlier(shift.EndsAt, other.EndsAt) > Earlier(was.EndsAt, other.EndsAt);

    private static DateTimeOffset Later(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
    private static DateTimeOffset Earlier(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    /// <summary>The pages read the id and the two instants out of this (OverlapRefusal in Module.Shifts): keep them in step.</summary>
    private static string Refusal(Shift other) =>
        $"The time crosses shift #{other.Id} of the same unit ({Utc(other.StartsAt)} to {Utc(other.EndsAt)}). "
        + "Shifts of one unit cannot overlap; one may start exactly when another ends.";

    private static string Utc(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
}
