using soft.square.net.WebApi.Modules.Shifts.UseCases.Reports;

namespace soft.square.net.WebApi.Modules.Shifts.Web.Reports;

/// <summary>
/// GET /reports/…: the shift reports. Each takes a period (<c>from</c>, <c>to</c>: shifts that start in it, tasks people
/// had in it) and optionally a unit, which includes the units below it. They need shifts.manage on that unit; without a
/// unit they cover the units the caller manages.
/// </summary>
public static class Reports
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var reports = app.MapGroup("/reports");

        reports.MapGet("/shifts", async Task<Results<Ok<ShiftsReport>, ProblemHttpResult>> (DateTimeOffset from, DateTimeOffset to, Guid? unitId,
                ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetShiftsReportQuery(new ReportFilter(from, to, unitId)), ct)).ToOkResult())
            .RequirePermission(ShiftPermissions.Manage)
            .WithName("Shifts_GetShiftsReport")
            .WithSummary("Each shift of the period: people planned and present, hours worked, and the tasks they got, finished and passed on during it.");

        reports.MapGet("/attendance", async Task<Results<Ok<AttendanceReport>, ProblemHttpResult>> (DateTimeOffset from, DateTimeOffset to, Guid? unitId,
                string? userId, string? status, ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetAttendanceReportQuery(new ReportFilter(from, to, unitId), Text(userId), Text(status)), ct)).ToOkResult())
            .RequirePermission(ShiftPermissions.Manage)
            .WithName("Shifts_GetAttendanceReport")
            .WithSummary("Each person on each published shift of the period: check-in, check-out, status, lateness and hours worked.");

        reports.MapGet("/hours", async Task<Results<Ok<HoursReport>, ProblemHttpResult>> (DateTimeOffset from, DateTimeOffset to, Guid? unitId,
                string? userId, ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetHoursReportQuery(new ReportFilter(from, to, unitId), Text(userId)), ct)).ToOkResult())
            .RequirePermission(ShiftPermissions.Manage)
            .WithName("Shifts_GetHoursReport")
            .WithSummary("Each person's published shifts in the period: planned and worked hours, late, absent and early leaves.");

        reports.MapGet("/editors", async Task<Results<Ok<EditorsReport>, ProblemHttpResult>> (DateTimeOffset from, DateTimeOffset to, Guid? unitId,
                string? userId, string? roleKey, ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetEditorsReportQuery(new ReportFilter(from, to, unitId), Text(userId), Text(roleKey)), ct)).ToOkResult())
            .RequirePermission(ShiftPermissions.Manage)
            .WithName("Shifts_GetEditorsReport")
            .WithSummary("Each person's tasks in the period: received, finished, passed on, still open, late, and how long they took on average.");

        reports.MapGet("/tasks", async Task<Results<Ok<TasksReport>, ProblemHttpResult>> (DateTimeOffset from, DateTimeOffset to, Guid? unitId,
                string? userId, string? outcome, ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetTasksReportQuery(new ReportFilter(from, to, unitId), Text(userId), Text(outcome)), ct)).ToOkResult())
            .RequirePermission(ShiftPermissions.Manage)
            .WithName("Shifts_GetTasksReport")
            .WithSummary("The tasks people had in the period, newest first. outcome: open, finished, passed-on or removed.");

        reports.MapGet("/shifts/{id:int}/tasks", async Task<Results<Ok<TasksReport>, ProblemHttpResult>> (int id, ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetShiftTasksReportQuery(id), ct)).ToOkResult())
            .RequirePermission(ShiftPermissions.Manage)
            .WithName("Shifts_GetShiftTasksReport")
            .WithSummary("The tasks the people of a shift had while they were checked in to it.");
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
