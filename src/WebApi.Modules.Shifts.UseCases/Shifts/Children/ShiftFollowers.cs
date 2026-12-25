using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Authority;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Units;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Children;

/// <summary>
/// The shifts made with a shift, at every level below it, and what a change of that shift does to them: they take its
/// new times, are published and are deleted with it. Their rota, attendance and notes stay their own, and a shift that
/// has ended is never touched. Nothing here saves; the caller does, with its own change, in one save.
/// </summary>
public sealed class ShiftFollowers(IRepository<Shift> shifts, IReadRepository<Section> sections, UnitCache units, ShiftAuthority authority,
    ShiftOverlaps overlaps, ShiftNotices notices)
{
    /// <summary>Every shift linked below this one, nearest level first, ended ones included.</summary>
    public async Task<IReadOnlyList<Shift>> BelowAsync(Shift shift, CancellationToken ct)
    {
        var (all, seen, level) = (new List<Shift>(), new HashSet<int> { shift.Id }, new[] { shift.Id });
        while (level.Length > 0)
        {
            var next = (await shifts.ListAsync(new ShiftsOfParentsSpec(level), ct)).Where(s => seen.Add(s.Id)).ToArray();
            all.AddRange(next);
            level = [.. next.Select(s => s.Id)];
        }
        return all;
    }

    /// <summary>
    /// Gives the shifts below the parent's new times. All or nothing: when one may not be managed by the caller, or would
    /// cross another shift of its unit, the whole change is refused, so a parent and its children never drift apart.
    /// </summary>
    public async Task<Result> MoveAsync(ShiftChange change, CancellationToken ct)
    {
        foreach (var child in (await BelowAsync(change.Shift, ct)).Where(s => !s.Ended))
        {
            var allowed = await authority.RequireManageAsync(child.UnitId, ct);
            if (!allowed.IsSuccess)
                return Result.Forbidden($"{Following(child)} {allowed.Errors.FirstOrDefault()}");
            var was = (child.StartsAt, child.EndsAt);
            child.Reschedule(change.Shift.StartsAt, change.Shift.EndsAt);
            if (was == (child.StartsAt, child.EndsAt)) continue;
            var free = await overlaps.CheckAsync(child, was, ct);
            if (!free.IsSuccess) return Result.Conflict($"{Following(child)} {free.Errors.FirstOrDefault()}");

            var section = await SectionOfAsync(child, ct);
            if (child.Published)
                await notices.PublishAsync(child, ShiftsEvents.Updated, new ShiftUpdated(await notices.SnapshotAsync(child, section, ct)), ct);
            await ChangedAsync(change, child, section, ChildShiftStatuses.Moved, ct);
        }
        return Result.Success();
    }

    /// <summary>
    /// Publishes the drafts below. One that cannot be published (no lead yet, or no right to its unit) stays a draft, with
    /// the reason: it can be published on its own later, so it does not hold up the parent.
    /// </summary>
    public async Task PublishAsync(ShiftChange change, CancellationToken ct)
    {
        foreach (var child in (await BelowAsync(change.Shift, ct)).Where(s => s is { Ended: false, Published: false }))
        {
            if (!await authority.CanManageAsync(child.UnitId, ct))
                await LeftAsync(ChildShiftReasons.Forbidden, "You may not manage this unit's shifts.");
            else if (child.Members.Count(m => m.IsLead) != 1)
                await LeftAsync(ChildShiftReasons.NoLead, "The shift has no lead yet.");
            else
            {
                child.Publish();
                var section = await SectionOfAsync(child, ct);
                await notices.PublishAsync(child, ShiftsEvents.Published, new ShiftPublished(await notices.SnapshotAsync(child, section, ct)), ct);
                await ChangedAsync(change, child, section, ChildShiftStatuses.Published, ct);
            }

            async Task LeftAsync(string reason, string detail)
            {
                if (await units.FindAsync(child.UnitId!.Value, ct) is { } unit)
                    change.Outcomes.Add(ChildShiftPlanner.Outcome(unit, ChildShiftStatuses.NotPublished, child.Id, reason, detail));
            }
        }
    }

    /// <summary>
    /// The shifts below that go when this one is deleted: those that have not ended and that nobody has worked on yet, on
    /// units the caller may manage. None when this shift itself has ended: that only tidies up a finished shift.
    /// </summary>
    public async Task<IReadOnlyList<Shift>> DeletedWithAsync(Shift shift, IReadOnlyList<Shift> below, CancellationToken ct)
    {
        if (shift.Ended) return [];
        var gone = new List<Shift>();
        foreach (var child in below)
            if (!child.Ended && child.Members.All(m => m.CheckedInAt is null) && await authority.CanManageAsync(child.UnitId, ct)) gone.Add(child);
        return gone;
    }

    public async Task<Section?> SectionOfAsync(Shift shift, CancellationToken ct) =>
        shift.SectionId is { } id ? await sections.FirstOrDefaultAsync(new SectionByIdSpec(id), ct) : null;

    private async Task ChangedAsync(ShiftChange change, Shift child, Section? section, string status, CancellationToken ct)
    {
        change.Followers.Add((child, section));
        if (child.UnitId is { } id && await units.FindAsync(id, ct) is { } unit) change.Outcomes.Add(ChildShiftPlanner.Outcome(unit, status, child.Id));
    }

    /// <summary>The pages read the shift and its unit out of this (OverlapRefusal in Module.Shifts): keep them in step.</summary>
    private static string Following(Shift child) => $"Shift #{child.Id} of unit {child.UnitId} changes with this one.";
}
