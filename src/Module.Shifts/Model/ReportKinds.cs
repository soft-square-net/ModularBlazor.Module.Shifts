using System.Globalization;

namespace soft.square.net.Module.Shifts.Model;

/// <summary>What a report's dialog asks for besides the period and the unit.</summary>
[Flags]
public enum ReportFields
{
    None = 0,
    Person = 1,
    Role = 2,
    Status = 4,
    Outcome = 8,
    /// <summary>One shift, picked among those of the period and the unit.</summary>
    Shift = 16
}

/// <summary>A report of the Reports tab. The texts are keys of the module's translations.</summary>
public sealed record ReportKind(string Key, string Title, string Help, ReportFields Fields)
{
    public const string Shifts = "shifts";
    public const string Attendance = "attendance";
    public const string Hours = "hours";
    public const string Editors = "editors";
    public const string Tasks = "tasks";
    public const string ShiftTasks = "shift-tasks";

    public static readonly IReadOnlyList<ReportKind> All =
    [
        new(Shifts, "Shifts summary", "Each shift: who was planned and who came, hours worked, and the tasks its people got and finished.", ReportFields.None),
        new(Attendance, "Attendance", "Each person on each shift: check-in, check-out, late, absent.", ReportFields.Person | ReportFields.Status),
        new(Hours, "Hours per person", "Planned and worked hours, late arrivals and absences of each person.", ReportFields.Person),
        new(Editors, "Editors and their tasks", "For each editor: tasks received, finished, passed on, still open and late.", ReportFields.Person | ReportFields.Role),
        new(Tasks, "Task list", "Every task people had: who, from when to when, and what became of it.", ReportFields.Person | ReportFields.Outcome),
        new(ShiftTasks, "Tasks of one shift", "What each person worked on while checked in to a shift you choose.", ReportFields.Shift)
    ];

    public static ReportKind Of(string key) => All.First(k => k.Key == key);

    public bool Asks(ReportFields field) => Fields.HasFlag(field);

    /// <summary>The API's outcomes of a task with their texts.</summary>
    public static readonly (string Key, string Text)[] Outcomes =
        [("open", "Still open"), ("finished", "Finished"), ("passed-on", "Passed on"), ("removed", "Deleted")];

    public static string OutcomeText(string outcome) => Outcomes.FirstOrDefault(o => o.Key == outcome).Text ?? outcome;

    /// <summary>The API's shift states with their texts.</summary>
    public static readonly (string Key, string Text)[] States =
        [("draft", "Draft"), ("published", "Published"), ("running", "Running"), ("ended", "Ended")];

    public static string StateText(string state) => States.FirstOrDefault(s => s.Key == state).Text ?? state;
}

/// <summary>
/// What the dialog "Module.Shifts/report" is opened with and closes with. The dates are <c>yyyy-MM-dd</c> on the clock of
/// the unit, both included; an empty text means "all".
/// </summary>
public sealed record ReportParameters
{
    public string Report { get; init; } = "";
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    public Guid? UnitId { get; init; }
    public string? UserId { get; init; }
    public string? RoleKey { get; init; }
    public string? Status { get; init; }
    public string? Outcome { get; init; }
    public int? ShiftId { get; init; }

    public const int MaxDays = 366;

    /// <summary>A report's first parameters: the seven days up to today.</summary>
    public static ReportParameters For(string report, DateOnly today) =>
        new() { Report = report, From = ZoneTime.Date(today.AddDays(-6)), To = ZoneTime.Date(today) };

    /// <summary>Why the period cannot be used, as a key of the module's texts; null when it can.</summary>
    public string? Problem() =>
        !TryDate(From, out var from) || !TryDate(To, out var to) ? "Choose the first and the last day."
        : to < from ? "The last day is before the first."
        : to.DayNumber - from.DayNumber >= MaxDays ? "A report covers at most 366 days."
        : null;

    /// <summary>The period as instants: from the first day's midnight to the midnight after the last day.</summary>
    public (DateTimeOffset From, DateTimeOffset To) Window(TimeZoneInfo zone) =>
        TryDate(From, out var from) && TryDate(To, out var to)
            ? (ZoneTime.ToUtc(from.ToDateTime(TimeOnly.MinValue), zone), ZoneTime.ToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue), zone))
            : throw new InvalidOperationException("The period has no dates.");

    private static bool TryDate(string text, out DateOnly date) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
