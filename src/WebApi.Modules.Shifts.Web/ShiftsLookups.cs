using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Contracts.Lookups;
using soft.square.net.WebApi.Modules.Shifts.Core.RoleAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.Shifts.Infrastructure.Data;
using soft.square.net.WebApi.Modules.Shifts.UseCases;

namespace soft.square.net.WebApi.Modules.Shifts.Web;

/// <summary>
/// The module's lookups (the host serves them under <c>/api/shifts/lookups/{name}</c>), for pickers and server-side
/// checks in other modules (Content's section of a content, the workflow's routing, Elsa's "grant permission"):
/// <list type="bullet">
/// <item><c>shifts.sections</c>: every section; the column and filter <c>Kind</c> (Category, Department).</item>
/// <item><c>shifts.departments</c>: only the departments, the sections that serve every category.</item>
/// <item><c>shifts.roles</c>: the tenant's rota roles, keyed by the role key rotas and templates store
/// (<c>manager</c>, <c>desk</c>); English and Arabic names; the column and filter <c>IsLead</c>.</item>
/// <item><c>shifts.templates</c>: the recurring shifts, by id; a cascade under a unit (<c>?parent={unitId}</c>), and the
/// columns <c>UnitId</c> and <c>StartLocal</c>.</item>
/// </list>
/// Every one needs <see cref="ShiftPermissions.View"/>, as the module's own read endpoints do: the sections are internal.
/// Sections and templates have one name (no Arabic name to give). "Which sections serve category X" (its own sections
/// plus the departments) is <c>GET /api/shifts/sections/serving?category=X</c>; a lookup filters on one entity's own
/// columns, and departments have no category rows to filter on.
/// </summary>
public sealed class ShiftsLookups : ILookupModule
{
    /// <summary>The Organization lookup that unit ids are picked from.</summary>
    public const string UnitsLookup = "organization.units";

    public void Register(ILookupBuilder lookups)
    {
        lookups.For<Section>("sections")
            .Key(s => s.Id)
            .Text(s => s.Name)
            .SearchOn(nameof(Section.Name))
            .FilterOn(nameof(Section.Kind), "Kind")
            .Columns(nameof(Section.Kind))
            .OrderBy(s => s.Name)
            .Permission(ShiftPermissions.View)
            .Label("Sections", "Shift sections: category desks and departments.")
            .Source(Sections);

        lookups.For<Section>("departments")
            .Key(s => s.Id)
            .Text(s => s.Name)
            .SearchOn(nameof(Section.Name))
            .Where(s => s.Kind == SectionKind.Department)
            .OrderBy(s => s.Name)
            .Permission(ShiftPermissions.View)
            .Label("Departments", "Sections that serve every category (Multimedia, SEO).")
            .Source(Sections);

        // The key is the role key, what rotas, templates and routing rules store. A key can also have definitions on
        // units (overrides further down the tree), so the list is the tenant-wide definitions: one item per key.
        lookups.For<ShiftRoleDefinition>("roles")
            .Key(r => r.Key)
            .Text(r => r.NameEn)
            .Text("ar", r => r.NameAr)
            .SearchOn(nameof(ShiftRoleDefinition.NameEn), nameof(ShiftRoleDefinition.NameAr), nameof(ShiftRoleDefinition.Key))
            .Where(r => r.UnitId == null)
            .FilterOn(nameof(ShiftRoleDefinition.IsLead), "Lead")
            .Columns(nameof(ShiftRoleDefinition.IsLead))
            .OrderBy(r => r.Key)
            .Permission(ShiftPermissions.View)
            .Label("Shift roles", "The tenant's rota roles (manager, desk, ...), by key.")
            .Source(services => Db(services).Roles.AsNoTracking());

        lookups.For<ShiftTemplate>("templates")
            .Key(t => t.Id)
            .Text(t => t.Name)
            .SearchOn(nameof(ShiftTemplate.Name))
            .ParentField(nameof(ShiftTemplate.UnitId))
            .FilterOn(nameof(ShiftTemplate.UnitId), "Unit", UnitsLookup)
            .Columns(nameof(ShiftTemplate.UnitId), nameof(ShiftTemplate.StartLocal))
            .OrderBy(t => t.Name)
            .Permission(ShiftPermissions.View)
            .Label("Shift templates", "Recurring shifts of a unit; pick the unit first.")
            .Source(services => Db(services).Templates.AsNoTracking());
    }

    private static IQueryable<Section> Sections(IServiceProvider services) => Db(services).Sections.AsNoTracking();

    private static ShiftsDbContext Db(IServiceProvider services) => services.GetRequiredService<ShiftsDbContext>();
}
