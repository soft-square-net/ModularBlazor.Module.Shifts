using soft.square.net.WebApi.Modules.Shifts.Core.RoleAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.UnitAggregate;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Roles;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Units;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Templates;

/// <summary>A Draft made from a template, not saved yet, and what it still lacks.</summary>
public sealed record TemplateDraft(Shift Shift, IReadOnlyList<string> Warnings);

/// <summary>Drafts from templates: for a clone, and for the units below a new shift.</summary>
public sealed class TemplateClones(IReadRepository<SectionUnitMap> maps, UnitCache units, ShiftRoles roles, UnitMembers members)
{
    /// <summary>
    /// The template's shift in this window: its default members who may still be on the rota. Unfilled slots, a missing
    /// lead and members left out are warnings; it fails only when the members cannot be checked in Organization.
    /// </summary>
    public async Task<Result<TemplateDraft>> DraftAsync(ShiftTemplate template, CachedUnit unit, DateTimeOffset startsAt, DateTimeOffset endsAt, DateOnly date,
        CancellationToken ct)
    {
        var set = await roles.ForUnitAsync(unit.Id, ct);
        var eligible = template.DefaultMembers.Count == 0 ? null : await members.EligibleAsync(unit, template.DefaultMembers.Select(m => m.UserId), startsAt, ct);
        if (eligible is { IsSuccess: false }) return eligible.As<RotaEligibility, TemplateDraft>();

        var warnings = new List<string>();
        var rota = new List<RotaAssignment>();
        foreach (var member in template.DefaultMembers)
        {
            if (set.Find(member.RoleKey) is not { } role)
                warnings.Add($"{member.UserId} was left out: no role '{member.RoleKey}' holds for this unit any more.");
            else if (eligible?.Value.Subjects.Contains(member.UserId) != true)
                warnings.Add($"{member.UserId} was left out: not a member of the unit or of a unit above or below it on {date:yyyy-MM-dd}."
                    + (eligible?.Value.SomeUnitsAboveUnread == true ? " (You may not read the members of every unit above it.)" : ""));
            else if (role.IsLead && rota.Any(r => r.IsLead))
                warnings.Add($"{member.UserId} was left out: the shift has a lead already.");
            else
                rota.Add(new RotaAssignment(member.UserId, role.Key, role.IsLead));
        }
        foreach (var slot in template.Slots)
        {
            var filled = rota.Count(r => r.RoleKey == slot.RoleKey);
            if (filled < slot.Count) warnings.Add($"Slot '{slot.RoleKey}': {filled} of {slot.Count} filled.");
        }
        if (!rota.Any(r => r.IsLead)) warnings.Add("The shift has no lead yet: put someone in a lead role on the rota before publishing.");

        var map = (await maps.ListAsync(new SectionUnitMapByUnitSpec(unit.Id), ct)).FirstOrDefault();
        var shift = Shift.Create(map?.SectionId, startsAt, endsAt, rota, unit.Id);
        return new TemplateDraft(shift, warnings);
    }

    /// <summary>The unit's time zone, else the nearest one up its path; UTC, with a warning, when none is set or known.</summary>
    public async Task<(TimeZoneInfo Zone, string? Warning)> TimeZoneOfAsync(CachedUnit unit, CancellationToken ct)
    {
        var id = await units.TimeZoneIdOfAsync(unit, ct);
        if (id is null) return (TimeZoneInfo.Utc, "The unit has no time zone (nor any unit above it): the template's times were taken as UTC.");
        return TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone)
            ? (zone, null)
            : (TimeZoneInfo.Utc, $"The time zone '{id}' is not known on this server: the template's times were taken as UTC.");
    }
}
