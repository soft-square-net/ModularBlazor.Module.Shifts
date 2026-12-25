using soft.square.net.Organization.Contracts;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.TemplateAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.Core.UnitAggregate;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Authority;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Templates;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Units;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Children;

/// <summary>
/// Saves a new shift together with the shifts of the units below it. A parent unit's shift gathers its child units'
/// shifts: each unit below, at any level, that has a template with exactly the same start and end (as instants, on that
/// unit's own clock) gets a Draft from it, with the template's roles and people.
/// <list type="bullet">
/// <item>One shift per unit: of several matching templates the oldest (lowest id) is used.</item>
/// <item>A unit with a shift at that time already keeps it, on its own: it was somebody's plan, so it does not follow the
/// new one.</item>
/// <item>A child that cannot be made (rights, people, a crossing shift) is left out with the reason; the shift itself
/// and the other children are still made, all in one save.</item>
/// <item>A child follows the nearest shift above it that was made with it (<see cref="Shift.ParentShiftId"/>).</item>
/// </list>
/// </summary>
public sealed class ChildShiftPlanner(IRepository<Shift> shifts, IReadRepository<Shift> reader, IReadRepository<ShiftTemplate> templates, UnitCache units,
    TemplateClones clones, ShiftAuthority authority, ShiftOverlaps overlaps)
{
    private sealed record Candidate(CachedUnit Unit, Shift? Draft, IReadOnlyList<string> Warnings, ChildShiftOutcome? Outcome);

    /// <summary>Checks the overlap rule for <paramref name="shift"/> and saves it with its children; a refusal saves nothing.</summary>
    public async Task<Result<IReadOnlyList<ChildShiftOutcome>>> SaveNewAsync(Shift shift, CancellationToken ct)
    {
        // What asks Organization runs before the lock; what depends on the other shifts is decided under it.
        var candidates = await CandidatesAsync(shift, ct);
        await using var held = await overlaps.HoldAsync(shift.UnitId, ct);
        var free = await overlaps.CheckAsync(shift, was: null, ct);
        if (!free.IsSuccess) return free.As<IReadOnlyList<ChildShiftOutcome>>();
        if (candidates.Count == 0)
        {
            await shifts.AddAsync(shift, ct);
            return Result.Success<IReadOnlyList<ChildShiftOutcome>>([]);
        }

        var there = await ShiftsAtAsync(shift, ct);
        var made = new Dictionary<Guid, Shift> { [shift.UnitId!.Value] = shift };
        var outcomes = new List<Func<ChildShiftOutcome>>(); // the new shifts' ids are known after the save
        foreach (var (unit, draft, warnings, outcome) in candidates)
        {
            if (there.TryGetValue(unit.Id, out var existing))
            {
                outcomes.Add(() => Outcome(unit, ChildShiftStatuses.Existing, existing.Id));
                continue;
            }
            if (draft is null)
            {
                outcomes.Add(() => outcome!);
                continue;
            }
            var fits = await overlaps.CheckAsync(draft, was: null, ct);
            if (!fits.IsSuccess)
            {
                outcomes.Add(() => Outcome(unit, ChildShiftStatuses.Skipped, reason: ChildShiftReasons.Overlap, detail: fits.Errors.FirstOrDefault()));
                continue;
            }
            draft.Follow(NearestAbove(unit, made));
            made[unit.Id] = draft;
            outcomes.Add(() => Outcome(unit, ChildShiftStatuses.Created, draft.Id, warnings: warnings));
        }
        if (made.Count == 1) await shifts.AddAsync(shift, ct);
        else await shifts.AddRangeAsync(made.Values, ct);
        return outcomes.Select(o => o()).ToArray();
    }

    private async Task<IReadOnlyList<Candidate>> CandidatesAsync(Shift shift, CancellationToken ct)
    {
        if (shift.UnitId is not { } unitId || await units.FindAsync(unitId, ct) is not { } parent) return [];
        var below = await units.BelowAsync(parent, ct); // by path: a unit comes before the units below it
        if (below.Count == 0) return [];
        var byUnit = (await templates.ListAsync(new TemplatesSpec(), ct)).ToLookup(t => t.UnitId);
        var there = await ShiftsAtAsync(shift, ct);
        var (_, parentsWarning) = await clones.TimeZoneOfAsync(parent, ct);
        var candidates = new List<Candidate>();
        foreach (var unit in below)
        {
            if (!byUnit.Contains(unit.Id)) continue;
            var (zone, zoneWarning) = await clones.TimeZoneOfAsync(unit, ct);
            if (zoneWarning == parentsWarning) zoneWarning = null; // both on the same clock: nothing to look at
            var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(shift.StartsAt, zone).DateTime);
            var template = byUnit[unit.Id].Where(t => t.WindowOn(date, zone) == (shift.StartsAt, shift.EndsAt)).MinBy(t => t.Id);
            if (template is null) continue;

            if (there.ContainsKey(unit.Id)) candidates.Add(new Candidate(unit, null, [], null)); // nothing to make; confirmed under the lock
            else if (!await authority.CanManageAsync(unit.Id, ct))
                candidates.Add(Left(unit, ChildShiftReasons.Forbidden, (await authority.RequireManageAsync(unit.Id, ct)).Errors.FirstOrDefault()));
            else
            {
                var draft = await clones.DraftAsync(template, unit, shift.StartsAt, shift.EndsAt, date, ct);
                candidates.Add(draft.IsSuccess
                    ? new Candidate(unit, draft.Value.Shift, zoneWarning is null ? draft.Value.Warnings : [zoneWarning, .. draft.Value.Warnings], null)
                    : Left(unit, ChildShiftReasons.Members, draft.Errors.FirstOrDefault()));
            }
        }
        return candidates;
    }

    private static Candidate Left(CachedUnit unit, string reason, string? detail) =>
        new(unit, null, [], Outcome(unit, ChildShiftStatuses.Skipped, reason: reason, detail: detail));

    /// <summary>The shift each unit has at exactly these times, ended ones included (so planning again never doubles them).</summary>
    private async Task<IReadOnlyDictionary<Guid, Shift>> ShiftsAtAsync(Shift shift, CancellationToken ct) =>
        (await reader.ListAsync(new ShiftsAtSpec(shift.StartsAt, shift.EndsAt), ct)).GroupBy(s => s.UnitId!.Value).ToDictionary(g => g.Key, g => g.First());

    private static Shift NearestAbove(CachedUnit unit, Dictionary<Guid, Shift> made) =>
        UnitPaths.Ids(unit.Path).Reverse().Skip(1)
            .Select(id => Guid.TryParseExact(id, "N", out var above) ? made.GetValueOrDefault(above) : null)
            .First(s => s is not null)!; // the parent's unit is above every candidate

    internal static ChildShiftOutcome Outcome(CachedUnit unit, string status, int? shiftId = null, string? reason = null, string? detail = null,
        IReadOnlyList<string>? warnings = null) =>
        new(unit.Id, unit.NameEn, unit.NameAr, shiftId, status, reason, detail, warnings ?? []);
}
