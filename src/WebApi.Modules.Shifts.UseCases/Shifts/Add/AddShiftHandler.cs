using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Authority;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Roles;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Sections;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Children;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Add;

public sealed class AddShiftHandler(IReadRepository<Section> sections, ShiftUnits units, ShiftRota rota,
    ShiftAuthority authority, ChildShiftPlanner planner, ShiftDetails details) : ICommandHandler<AddShiftCommand, Result<ShiftDto>>
{
    public async ValueTask<Result<ShiftDto>> Handle(AddShiftCommand command, CancellationToken ct)
    {
        if (command.SectionId is { } named && await sections.GetByIdAsync(named, ct) is null) return SectionDto.NotFound<ShiftDto>(named);
        var unit = await units.ResolveAsync(command.SectionId, command.UnitId, ct);
        if (!unit.IsSuccess) return unit.As<Guid?, ShiftDto>();
        var allowed = await authority.RequireManageAsync(unit.Value, ct);
        if (!allowed.IsSuccess) return allowed.As<ShiftDto>();
        var assignments = await rota.ResolveAsync(unit.Value, command.Rota, command.StartsAt, ct);
        if (!assignments.IsSuccess) return assignments.As<IReadOnlyList<RotaAssignment>, ShiftDto>();

        // Planned for a unit only: it takes the section that moved there, if any. (ResolveAsync required a unit then.)
        var sectionId = command.SectionId ?? await units.SectionOfAsync(unit.Value!.Value, ct);
        var shift = Shift.Create(sectionId, command.StartsAt, command.EndsAt, assignments.Value, unit.Value);
        var children = await planner.SaveNewAsync(shift, ct);
        if (!children.IsSuccess) return children.As<IReadOnlyList<ChildShiftOutcome>, ShiftDto>();
        return (await details.ToDtosAsync([shift], ct))[0] with { Children = children.Value };
    }
}
