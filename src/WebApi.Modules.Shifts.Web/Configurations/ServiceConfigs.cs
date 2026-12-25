using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using soft.square.net.WebApi.Modules.Shifts.Infrastructure;
using soft.square.net.WebApi.Modules.Shifts.Infrastructure.Organization;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Attendance;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Authority;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Reports;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Roles;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Tasks;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Templates;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Children;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Units;

namespace soft.square.net.WebApi.Modules.Shifts.Web.Configurations;

public static class ServiceConfigs
{
    /// <summary>
    /// Everything the module registers, in the module's own container (never the host's): settings, data access, the
    /// services the use cases share, and the mediator with every handler.
    /// </summary>
    public static IServiceCollection AddServiceConfigs(this IServiceCollection services, IConfiguration settings)
    {
        services.Configure<ShiftOptions>(settings.GetSection("Shifts"));
        services.Configure<OrganizationOptions>(settings.GetSection("Shifts:Organization"));
        services.AddHttpContextAccessor();
        services.AddInfrastructureServices();

        // The unit cache (Organization's units, as this module follows them).
        services.AddScoped<UnitCache>();

        // Shared by the use cases.
        services.AddScoped<ShiftCaller>();
        services.AddScoped<ShiftGrants>();
        services.AddScoped<ShiftDetails>();
        services.AddScoped<ShiftChanges>();
        services.AddScoped<ShiftUnits>();
        services.AddScoped<ShiftAuthority>();
        services.AddScoped<ShiftNotices>();
        services.AddScoped<ShiftOverlaps>();
        services.AddScoped<ShiftFollowers>();
        services.AddScoped<ChildShiftPlanner>();

        // Attendance: thresholds (module settings, unit overrides) and the clock's tick.
        services.AddScoped<ShiftThresholds>();
        services.AddScoped<ShiftClockRun>();

        // Roles as data, the rota's checks, and templates.
        services.AddScoped<ShiftRoles>();
        services.AddScoped<UnitMembers>();
        services.AddScoped<ShiftRota>();
        services.AddScoped<RoleUsage>();
        services.AddScoped<RoleGrants>();
        services.AddScoped<RolePermissions>();
        services.AddScoped<SeedShiftRoles>();
        services.AddScoped<TemplateRules>();
        services.AddScoped<TemplateClones>();

        // Reports: the units they may cover, their shifts, and people's recorded tasks.
        services.AddScoped<ReportAreas>();
        services.AddScoped<ReportShifts>();
        services.AddScoped<TaskPeriods>();

        services.AddMediatorSourceGen();
        return services;
    }
}
