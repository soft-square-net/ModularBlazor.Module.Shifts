namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.StaffedUnits;

/// <summary>
/// The Organization units that have a shift running now with someone checked in: nothing but their ids, so any signed-in
/// user may ask (a writer waiting for a reviewer learns that nobody is on shift, not who is).
/// </summary>
public sealed record StaffedUnitsQuery : IQuery<Result<IReadOnlyList<Guid>>>;
