using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Delete;

namespace soft.square.net.WebApi.Modules.Shifts.Web.Shifts;

/// <summary>DELETE /shifts/{id}: delete a shift and its grants.</summary>
public sealed class Delete : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapDelete("/shifts/{id:int}", HandleAsync)
            .RequirePermission(ShiftPermissions.Manage)
            .WithName("Shifts_DeleteShift")
            .WithSummary("Deletes a shift and its grants, with the shifts that follow it. A child that has ended, that someone has checked in to, or whose unit the caller may not manage stays, on its own; so do all of them when the shift itself has ended.");

    private static async Task<Results<NoContent, ProblemHttpResult>> HandleAsync(int id, ISender sender, CancellationToken ct) =>
        (await sender.Send(new DeleteShiftCommand(id), ct)).ToNoContentResult();
}
