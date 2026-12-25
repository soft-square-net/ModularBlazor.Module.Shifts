using System.Text.RegularExpressions;

namespace soft.square.net.Module.Shifts.Model;

/// <summary>
/// A warning of a draft made from a template as a text of this module: recognised by the English words the API writes
/// (TemplateClones). One it does not know is shown as it came.
/// </summary>
/// <param name="Text">The key of the module's text.</param>
/// <param name="UserId">The person it is about, for {0}.</param>
/// <param name="RoleKey">The role it is about: {1} after a person, else {0}.</param>
/// <param name="Values">The rest, in order.</param>
public sealed partial record CloneWarning(string Text, string? UserId, string? RoleKey, IReadOnlyList<string> Values)
{
    public const string NoZone = "The unit has no time zone (nor any unit above it): the template's times were taken as UTC.";
    public const string UnknownZone = "The time zone {0} is not known on the server: the template's times were taken as UTC.";
    public const string NoLead = "The shift has no lead yet: put someone in a lead role on the rota before publishing.";
    public const string Slot = "{0}: {1} of {2} places filled.";
    public const string RoleGone = "{0} was left out: the role {1} no longer holds for this unit.";
    public const string NotMember = "{0} was left out: not a member of the unit, or of a unit above or below it, on {1}.";
    public const string NotConfirmed = "{0} was left out: not found among the members on {1}, and you may not read the members of every unit above.";
    public const string SecondLead = "{0} was left out: the shift has a lead already.";

    public static IReadOnlyList<string> Texts { get; } = [NoZone, UnknownZone, NoLead, Slot, RoleGone, NotMember, NotConfirmed, SecondLead];

    public static CloneWarning Of(string warning)
    {
        if (warning is NoZone or NoLead) return new(warning, null, null, []);
        if (Zone().Match(warning) is { Success: true } zone) return new(UnknownZone, null, null, [zone.Groups[1].Value]);
        if (SlotLine().Match(warning) is { Success: true } slot) return new(Slot, null, slot.Groups[1].Value, [slot.Groups[2].Value, slot.Groups[3].Value]);
        if (LeftOut().Match(warning) is not { Success: true } left) return new(warning, null, null, []);
        var (user, why) = (left.Groups[1].Value, left.Groups[2].Value);
        if (why == "the shift has a lead already.") return new(SecondLead, user, null, []);
        if (Role().Match(why) is { Success: true } role) return new(RoleGone, user, role.Groups[1].Value, []);
        if (Member().Match(why) is { Success: true } member) return new(member.Groups[2].Length > 0 ? NotConfirmed : NotMember, user, null, [member.Groups[1].Value]);
        return new(warning, null, null, []);
    }

    [GeneratedRegex(@"^The time zone '(.+)' is not known on this server: the template's times were taken as UTC\.$")]
    private static partial Regex Zone();

    [GeneratedRegex(@"^Slot '(.+)': (\d+) of (\d+) filled\.$")]
    private static partial Regex SlotLine();

    [GeneratedRegex(@"^(\S+) was left out: (.+)$")]
    private static partial Regex LeftOut();

    [GeneratedRegex(@"^no role '(.+)' holds for this unit any more\.$")]
    private static partial Regex Role();

    [GeneratedRegex(@"^not a member of the unit or of a unit above or below it on (\d{4}-\d{2}-\d{2})\.( \(You may not read .+)?$")]
    private static partial Regex Member();
}
