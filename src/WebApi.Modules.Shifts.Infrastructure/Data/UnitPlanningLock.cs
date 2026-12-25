using soft.square.net.WebApi.Contracts.Tenancy;
using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts;

namespace soft.square.net.WebApi.Modules.Shifts.Infrastructure.Data;

/// <summary>
/// <see cref="IUnitPlanningLock"/> in the tenant's own database: the platform's advisory lock (as for migrations and the
/// shift clock), on a connection of its own. A crash releases it with the connection.
/// </summary>
public sealed class UnitPlanningLock(TenantDatabases databases, ITenantContext context) : IUnitPlanningLock
{
    public Task<IAsyncDisposable> AcquireAsync(Guid unitId, CancellationToken ct)
    {
        var tenant = context.Tenant ?? throw new InvalidOperationException("Planning a unit's shifts needs a tenant.");
        var server = databases.ServerOf(tenant);
        var connection = server.Adapter.LockConnectionString(server.ConnectionString, databases.ConnectionString(tenant));
        return server.Adapter.LockAsync(connection, $"{tenant.DatabaseName}:shifts:plan:{unitId:N}", ct);
    }
}
