using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Authority;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Children;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Delete;

/// <summary>
/// Deletes a shift and every grant of it, with the shifts that follow it (<see cref="ShiftFollowers.DeletedWithAsync"/>);
/// each published one is reported as <c>shifts.cancelled.v1</c>. A child that stays stands on its own from then on.
/// </summary>
public sealed class DeleteShiftHandler(IRepository<Shift> shifts, ShiftFollowers followers, ShiftGrants grants, ShiftAuthority authority,
    ShiftNotices notices, ShiftCaller caller) : ICommandHandler<DeleteShiftCommand, Result>
{
    public async ValueTask<Result> Handle(DeleteShiftCommand command, CancellationToken ct)
    {
        var shift = await shifts.FirstOrDefaultAsync(new ShiftByIdSpec(command.Id), ct);
        if (shift is null) return Result.NotFound($"Shift {command.Id} was not found.");
        var allowed = await authority.RequireManageAsync(shift.UnitId, ct);
        if (!allowed.IsSuccess) return allowed;

        var below = await followers.BelowAsync(shift, ct);
        Shift[] gone = [shift, .. await followers.DeletedWithAsync(shift, below, ct)];
        var ids = gone.Select(s => s.Id).ToHashSet();
        foreach (var kept in below.Where(s => !ids.Contains(s.Id) && ids.Contains(s.ParentShiftId!.Value))) kept.Unfollow();

        foreach (var one in gone.Where(s => s.Published))
            await notices.PublishAsync(one, ShiftsEvents.Cancelled,
                new ShiftCancelled(await notices.SnapshotAsync(one, await followers.SectionOfAsync(one, ct), ct), caller.Me, caller.Now), ct);
        foreach (var one in gone) await grants.ClearAsync(one, ct);
        if (gone.Length == 1) await shifts.DeleteAsync(shift, ct); // saves the outbox rows, and the children that stay, with the delete
        else await shifts.DeleteRangeAsync(gone, ct);
        foreach (var one in gone.Where(s => s.Published)) await notices.NudgeAsync(one, ct, one.Members.Select(m => m.UserId).ToArray());
        return Result.Success();
    }
}
