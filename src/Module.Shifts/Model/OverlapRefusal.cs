using System.Globalization;
using System.Text.RegularExpressions;

namespace soft.square.net.Module.Shifts.Model;

/// <summary>
/// The API's refusal of a time that crosses another shift of the same unit, as a text of this module: recognised by the
/// status and stable words of the English detail (ShiftOverlaps writes it), which carries the other shift's id and its
/// two instants.
/// </summary>
public static partial class OverlapRefusal
{
    /// <summary>The key of the module's text: {0} is the other shift's id, {1} its start and end on the unit's clock.</summary>
    public const string Text =
        "409: not saved. This time crosses shift #{0} of the same unit: {1}. Shifts of one unit cannot overlap; one may start exactly when another ends.";

    /// <summary>The shift the refusal names, or null for another answer.</summary>
    public static (int Id, DateTimeOffset StartsAt, DateTimeOffset EndsAt)? Of(int status, string? detail)
    {
        if (status != 409 || detail is null || Named().Match(detail) is not { Success: true } named) return null;
        return int.TryParse(named.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
               && At(named.Groups[2].Value) is { } from && At(named.Groups[3].Value) is { } to
            ? (id, from, to)
            : null;
    }

    private static DateTimeOffset? At(string text) =>
        DateTimeOffset.TryParseExact(text, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at) ? at : null;

    [GeneratedRegex(@"^The time crosses shift #(\d+) of the same unit \((\S+) to (\S+)\)\.")]
    private static partial Regex Named();
}
