using System.Globalization;
using System.Text.RegularExpressions;
using soft.square.net.WebApi.Modules.Shifts.Client;

namespace soft.square.net.Module.Shifts.Model;

/// <summary>
/// A unit's shift gathers the shifts of the units below it: those made with it (they follow it) and others with exactly
/// the same times. This is what the pages say about them.
/// </summary>
public static partial class ChildShifts
{
    /// <summary>
    /// Of the loaded <paramref name="shifts"/>, those the planner counts under <paramref name="shift"/>: linked to it at any
    /// level, or of a unit below at exactly the same times.
    /// </summary>
    public static IReadOnlyList<ShiftDto> Below(ShiftDto shift, IReadOnlyList<ShiftDto> shifts, UnitTree units)
    {
        if (shift.UnitId is not { } unitId) return [];
        var linked = new HashSet<int> { shift.Id };
        while (shifts.Count(s => s.ParentShiftId is { } parent && linked.Contains(parent) && linked.Add(s.Id)) > 0) { }
        var below = units.SelfAndBelow(unitId);
        return [.. shifts.Where(s => s.Id != shift.Id && (linked.Contains(s.Id)
            || (s.UnitId is { } id && id != unitId && below.Contains(id) && s.StartsAt == shift.StartsAt && s.EndsAt == shift.EndsAt)))];
    }

    public const string Created = "Draft shift #{0} was made from the unit's template.";
    public const string Existing = "Shift #{0} was there already: it is left as it is and does not follow this one.";
    public const string Moved = "Shift #{0} has the new times too.";
    public const string Published = "Shift #{0} is published too.";
    public const string NoLead = "Shift #{0} stays a draft: it needs one lead before it can be published.";
    public const string NotYoursToPublish = "Shift #{0} stays a draft: you may not manage this unit's shifts.";
    public const string Overlap = "No shift was made: the time crosses another shift of this unit.";
    public const string OverlapNamed = "No shift was made: the time crosses shift #{0} of this unit.";
    public const string Forbidden = "No shift was made: you may not manage this unit's shifts.";
    public const string Members = "No shift was made: the template's people could not be checked in Organization. Try again later.";
    public const string Skipped = "No shift was made for this unit.";

    /// <summary>Every text <see cref="Text"/> may return, for the translations.</summary>
    public static IReadOnlyList<string> Texts { get; } =
        [Created, Existing, Moved, Published, NoLead, NotYoursToPublish, Overlap, OverlapNamed, Forbidden, Members, Skipped, NotFollowed, NotFollowedOverlap, NotFollowedForbidden];

    /// <summary>What an outcome says: a text of the module, and the shift it names (none for some).</summary>
    public static (string Text, int? ShiftId) Text(ChildShiftOutcome outcome) => (outcome.Status, outcome.Reason) switch
    {
        ("created", _) => (Created, outcome.ShiftId),
        ("existing", _) => (Existing, outcome.ShiftId),
        ("moved", _) => (Moved, outcome.ShiftId),
        ("published", _) => (Published, outcome.ShiftId),
        ("not-published", "forbidden") => (NotYoursToPublish, outcome.ShiftId),
        ("not-published", _) => (NoLead, outcome.ShiftId),
        (_, "overlap") => OverlapRefusal.Of(409, outcome.Detail) is { } other ? (OverlapNamed, other.Id) : (Overlap, null),
        (_, "forbidden") => (Forbidden, null),
        (_, "members") => (Members, null),
        _ => (Skipped, null),
    };

    /// <summary>Whether the outcome asks for something to be done (no shift, or one that is still a draft).</summary>
    public static bool NeedsAttention(ChildShiftOutcome outcome) => outcome.Status is "skipped" or "not-published";

    /// <summary>{0} is the child shift's id, {1} its unit, {2} the API's reason.</summary>
    public const string NotFollowed = "Nothing was changed. Shift #{0} of {1} changes with this one: {2}";
    /// <summary>{0} is the child shift's id, {1} its unit, {2} the shift in the way, {3} its start and end.</summary>
    public const string NotFollowedOverlap =
        "409: nothing was changed. Shift #{0} of {1} changes with this one, and there the new time crosses shift #{2}: {3}.";
    public const string NotFollowedForbidden =
        "403: nothing was changed. Shift #{0} of {1} changes with this one, and you may not manage that unit's shifts.";

    /// <summary>
    /// The API's refusal of new times because a shift that follows this one cannot take them (ShiftFollowers writes it):
    /// that shift, its unit, and the reason in the API's words.
    /// </summary>
    public static (int ShiftId, Guid UnitId, string Reason)? Refusal(int status, string? detail)
    {
        if (status is not (403 or 409) || detail is null || Follower().Match(detail) is not { Success: true } named) return null;
        return int.TryParse(named.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && Guid.TryParse(named.Groups[2].ValueSpan, out var unit)
            ? (id, unit, named.Groups[3].Value)
            : null;
    }

    [GeneratedRegex(@"^Shift #(\d+) of unit (\S+) changes with this one\. (.*)$", RegexOptions.Singleline)]
    private static partial Regex Follower();
}
