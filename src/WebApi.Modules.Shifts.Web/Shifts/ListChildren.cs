using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Children;

namespace soft.square.net.WebApi.Modules.Shifts.Web.Shifts;

/// <summary>GET /shifts/{id}/children: the shifts of the units below that this one gathers.</summary>
public sealed class ListChildren : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapGet("/shifts/{id:int}/children", HandleAsync)
            .RequirePermission(ShiftPermissions.View, ShiftPermissions.Manage)
            .WithName("Shifts_ListChildShifts")
            .WithSummary("The shifts of the units below that this shift gathers, in the order of the unit tree: those made with it (follows: they move, are published and are deleted with it) and others with exactly the same times. deletedWithParent says which ones deleting this shift would delete now.");

    private static async Task<Results<Ok<IReadOnlyList<ChildShiftDto>>, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new ListChildShiftsQuery(id), ct)).ToOkResult();
}
