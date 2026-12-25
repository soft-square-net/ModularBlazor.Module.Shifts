namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Delete;

/// <summary>Deletes a shift and its grants, and the shifts of the units below that follow it.</summary>
public sealed record DeleteShiftCommand(int Id) : ICommand<Result>;
