namespace soft.square.net.Module.Shifts.Model;

/// <summary>
/// The API's refusals about reading a unit's members in Organization, as texts of this module (so they show in the
/// page's language). The API's detail is English; these are recognised by the status and stable words in it. The texts
/// are English: they are the keys of the module's translations.
/// </summary>
public static class RotaRefusal
{
    public const string MayNotReadMembers =
        "403: you may not read this unit's members in Organization. Planning its rota needs org.read on the unit or on a unit above it.";

    public const string NotConfirmed =
        "400: not saved. These people are not members of this unit: {0}. You may not read the members of every unit above it, so adding someone who belongs only there needs org.read on that unit.";

    public const string NotMembers =
        "400: not saved. These people are not members of this unit or of a unit above or below it: {0}.";

    public const string Unreadable = "503: the unit's members could not be read from Organization. Try again later.";

    private const string Permission = "org.read";
    private const string ListStart = "(with a sign-in identity): ";
    private const string ListEnd = ". You may not read";

    /// <summary>
    /// The text for this refusal, with the user ids it names as the API wrote them (", " between them; empty when it names
    /// none), or null for another one. Pages show the people by name (<see cref="Ids"/>).
    /// </summary>
    public static (string Text, string People)? Of(int status, string? detail)
    {
        if (detail is null) return null;
        if (status == 400 && detail.StartsWith("Not a member of unit ", StringComparison.Ordinal)
            && !detail.Contains(Permission, StringComparison.Ordinal))
        {
            var start = detail.IndexOf(ListStart, StringComparison.Ordinal);
            return start >= 0 && detail.EndsWith('.') && detail.Length - 1 > start + ListStart.Length
                ? (NotMembers, detail[(start + ListStart.Length)..^1])
                : null;
        }
        if (status == 503)
            return detail.StartsWith("The members of ", StringComparison.Ordinal)
                   && detail.Contains("could not be read from Organization", StringComparison.Ordinal)
                ? (Unreadable, "")
                : null;
        if (!detail.Contains(Permission, StringComparison.Ordinal)) return null;
        if (status == 403)
            return detail.StartsWith("You may not read the members of ", StringComparison.Ordinal) ? (MayNotReadMembers, "") : null;
        if (status != 400) return null;
        var from = detail.IndexOf(ListStart, StringComparison.Ordinal);
        var to = detail.IndexOf(ListEnd, StringComparison.Ordinal);
        return from >= 0 && to > from + ListStart.Length ? (NotConfirmed, detail[(from + ListStart.Length)..to]) : null;
    }

    /// <summary>The user ids in a refusal's people list.</summary>
    public static IReadOnlyList<string> Ids(string people) =>
        people.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}
