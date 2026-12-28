using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.StaffedUnits;

namespace soft.square.net.WebApi.Modules.Shifts.Web.Shifts;

/// <summary>GET /shifts/staffed-units: the ids of the units that have someone on shift now (any signed-in user).</summary>
public sealed class StaffedUnits : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/shifts/staffed-units", HandleAsync)
            .WithName("Shifts_ListStaffedUnits")
            .WithSummary("The ids of the units with a shift running now and someone checked in. Ids only, so anyone signed in may ask.");

    private static async Task<Results<Ok<IReadOnlyList<Guid>>, ProblemHttpResult>> HandleAsync(ISender sender, CancellationToken ct) =>
        (await sender.Send(new StaffedUnitsQuery(), ct)).ToOkResult();
}
