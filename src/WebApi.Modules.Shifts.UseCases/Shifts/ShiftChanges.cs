using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Sections;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Children;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts;

/// <summary>What a change sees: the shift and its section (null for a shift with no section).</summary>
public sealed record ShiftChange(Shift Shift, Section? Section)
{
    /// <summary>Shifts of the units below that the change also changed: saved, granted and announced with it.</summary>
    public List<(Shift Shift, Section? Section)> Followers { get; } = [];

    /// <summary>What the change did to them, for the caller.</summary>
    public List<ChildShiftOutcome> Outcomes { get; } = [];
}

/// <summary>
/// The shape of every change to a shift: load it and its section, apply the change (a rights check, the aggregate's
/// method, and the change's events through <see cref="ShiftNotices"/>), save (the outbox rows go in the same save),
/// rewrite its grants when it is published, send the live nudge, and return it as the caller now sees it.
/// </summary>
public sealed class ShiftChanges(IRepository<Shift> shifts, IReadRepository<Section> sections, ShiftGrants grants, ShiftDetails details,
    ShiftNotices notices)
{
    public async Task<Result<ShiftDto>> ChangeWithSectionAsync(int id, Func<ShiftChange, Task<Result>> change, CancellationToken ct)
    {
        var shift = await shifts.FirstOrDefaultAsync(new ShiftByIdSpec(id), ct);
        if (shift is null) return ShiftDetails.NotFound<ShiftDto>(id);
        Section? section = null;
        if (shift.SectionId is { } sectionId)
        {
            section = await sections.FirstOrDefaultAsync(new SectionByIdSpec(sectionId), ct);
            if (section is null) return SectionDto.NotFound<ShiftDto>(sectionId);
        }

        string[] rotaBefore = [.. shift.Members.Select(m => m.UserId)];
        var made = new ShiftChange(shift, section);
        var changed = await change(made);
        if (!changed.IsSuccess) return changed.As<ShiftDto>();

        if (made.Followers.Count == 0) await shifts.UpdateAsync(shift, ct);
        else await shifts.UpdateRangeAsync([shift, .. made.Followers.Select(f => f.Shift)], ct);
        await grants.WriteAsync(shift, section, ct);
        foreach (var (follower, itsSection) in made.Followers) await grants.WriteAsync(follower, itsSection, ct);
        await notices.NudgeAsync(shift, ct, rotaBefore);
        foreach (var (follower, _) in made.Followers) await notices.NudgeAsync(follower, ct);
        return (await details.ToDtosAsync([shift], ct))[0] with { Children = made.Outcomes };
    }

    public Task<Result<ShiftDto>> ChangeAsync(int id, Func<Shift, Task<Result>> change, CancellationToken ct) =>
        ChangeWithSectionAsync(id, c => change(c.Shift), ct);

    public Task<Result<ShiftDto>> ChangeAsync(int id, Action<Shift> change, CancellationToken ct) =>
        ChangeWithSectionAsync(id, c => { change(c.Shift); return Task.FromResult(Result.Success()); }, ct);
}
