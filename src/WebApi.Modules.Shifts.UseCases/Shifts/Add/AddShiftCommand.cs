namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Add;

/// <summary>
/// Plan a shift with its rota: role keys of definitions that hold for the unit, at most one person in a lead role (exactly
/// one to publish), and, for a shift of a unit, only members of the unit or of a unit above or below it. The caller needs
/// <c>shifts.manage</c> on the unit (or tenant-wide for a shift with no unit). Nothing is granted until it is published. Its Organization unit:
/// <paramref name="UnitId"/> (a cached unit), or, left out, the unit the section moved to; a section that has not moved
/// yet may plan shifts without a unit. A moved section refuses any other unit. With no <paramref name="SectionId"/> the
/// unit is required, and the shift takes the section that moved to it, if any. The units below that have a template with
/// the same times get their shifts with it (<see cref="Children.ChildShiftPlanner"/>).
/// </summary>
public sealed record AddShiftCommand(int? SectionId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, IReadOnlyList<RotaEntry> Rota, Guid? UnitId = null)
    : ICommand<Result<ShiftDto>>;
