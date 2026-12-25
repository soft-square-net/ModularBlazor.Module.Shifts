using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Update;

namespace soft.square.net.WebApi.Modules.Shifts.Web.Shifts;

/// <summary>PUT /shifts/{id}: reschedule a shift and replace its rota.</summary>
public sealed class Update : IEndpoint
{
    public static RouteHandlerBuilder Map(IEndpointRouteBuilder app) =>
        app.MapPut("/shifts/{id:int}", HandleAsync)
            .RequirePermission(ShiftPermissions.Manage)
            .WithName("Shifts_UpdateShift")
            .WithSummary("Changes a shift's times and rota. New times apply to the shifts that follow it too, at every level below; when one of them cannot take them, nothing is changed (409, or 403 without the right to its unit). A shift that follows another and gets times of its own stops following it.");

    private static async Task<Results<Ok<ShiftDto>, ProblemHttpResult>> HandleAsync(int id, ShiftRequest r, ISender sender, CancellationToken ct) =>
        (await sender.Send(new UpdateShiftCommand(id, r.SectionId, r.StartsAt, r.EndsAt, r.Rota, r.UnitId), ct)).ToOkResult();
}
