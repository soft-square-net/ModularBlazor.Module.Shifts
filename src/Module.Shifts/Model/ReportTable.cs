using System.Globalization;
using System.Text;
using soft.square.net.WebApi.Modules.Shifts.Client;

namespace soft.square.net.Module.Shifts.Model;

/// <param name="Ltr">A number, a time or a date: written left to right on an Arabic page too.</param>
/// <param name="Href">A page of the app the text leads to.</param>
/// <param name="Warn">Something to look at: late, absent.</param>
public sealed record ReportCell(string Text, bool Ltr = false, string? Href = null, bool Warn = false);

/// <summary>A report as the page shows it and the CSV file holds it. The headings are already in the user's language.</summary>
public sealed record ReportTable(IReadOnlyList<string> Columns, IReadOnlyList<IReadOnlyList<ReportCell>> Rows, IReadOnlyList<ReportCell>? Totals)
{
    /// <summary>The table as CSV with a byte order mark, so a spreadsheet reads the Arabic.</summary>
    public string ToCsv()
    {
        var csv = new StringBuilder().Append((char)0xFEFF);
        Line(Columns);
        foreach (var row in Rows) Line(row.Select(c => c.Text));
        if (Totals is not null) Line(Totals.Select(c => c.Text));
        return csv.ToString();

        void Line(IEnumerable<string> cells) => csv.AppendJoin(',', cells.Select(Field)).Append("\r\n");
    }

    /// <summary>
    /// Always quoted. A text that a spreadsheet would run as a formula (a task's title may start with "=") gets an
    /// apostrophe first, which makes it plain text.
    /// </summary>
    private static string Field(string text)
    {
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r') text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }

    public string ToCsvLink() => "data:text/csv;charset=utf-8;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(ToCsv()));
}

/// <summary>How the page names things: its texts, people, units, roles and the clock of a unit.</summary>
public sealed record ReportNames(Func<string, string> Text, Func<string, string> Person, Func<Guid?, string> Unit, Func<string, string> Role,
    Func<Guid?, TimeZoneInfo> Zone, bool Arabic);

/// <summary>Each report's rows as a table.</summary>
public static class ReportTables
{
    public static ReportTable Of(ShiftsReport report, ReportNames n) => new(
        Headings(n, "Shift", "Unit", "Starts", "Ends", "Status", "People", "Came", "Late", "Absent", "Hours worked", "Tasks received", "Finished", "Passed on", "Handover note"),
        [.. report.Rows.Select(r => Row(ShiftLink(r.ShiftId), Place(n, r.UnitId, r.Section), Stamp(r.StartsAt, r.UnitId, n), Stamp(r.EndsAt, r.UnitId, n),
            new(n.Text(ReportKind.StateText(r.State))), Number(r.People), Number(r.CheckedIn), Number(r.Late, true), Number(r.Absent, true),
            Hours(r.WorkedMinutes), Number(r.TasksReceived), Number(r.TasksFinished), Number(r.TasksPassedOn), new(n.Text(r.HasHandoverNote ? "Yes" : "No"))))],
        report.Rows.Count == 0 ? null : Row(new(n.Text("Total")), new(""), new(""), new(""), new(""), Number(report.Rows.Sum(r => r.People)),
            Number(report.Rows.Sum(r => r.CheckedIn)), Number(report.Rows.Sum(r => r.Late)), Number(report.Rows.Sum(r => r.Absent)),
            Hours(report.Rows.Sum(r => r.WorkedMinutes)), Number(report.Rows.Sum(r => r.TasksReceived)), Number(report.Rows.Sum(r => r.TasksFinished)),
            Number(report.Rows.Sum(r => r.TasksPassedOn)), new("")));

    public static ReportTable Of(AttendanceReport report, ReportNames n) => new(
        Headings(n, "Person", "Roles", "Shift", "Unit", "Starts", "Ends", "Status", "Checked in", "Checked out", "Late by", "Hours worked"),
        [.. report.Rows.Select(r => Row(new(n.Person(r.UserId)), new(string.Join(n.Arabic ? "، " : ", ", r.RoleKeys.Select(n.Role))), ShiftLink(r.ShiftId),
            Place(n, r.UnitId, r.Section), Stamp(r.StartsAt, r.UnitId, n), Stamp(r.EndsAt, r.UnitId, n),
            new(n.Text(ShiftState.AttendanceText(r.Status)), Warn: r.Status is "late" or "absent" or "left-early"),
            Stamp(r.CheckedInAt, r.UnitId, n), Stamp(r.CheckedOutAt, r.UnitId, n), r.LateMinutes > 0 ? Hours(r.LateMinutes) : new(""), Hours(r.WorkedMinutes)))],
        report.Rows.Count == 0 ? null : [new(n.Text("Total")), .. Enumerable.Repeat(new ReportCell(""), 9), Hours(report.Rows.Sum(r => r.WorkedMinutes))]);

    public static ReportTable Of(HoursReport report, ReportNames n) => new(
        Headings(n, "Person", "Shifts", "Attended", "Late", "Absent", "Left early", "Hours planned", "Hours worked"),
        [.. report.Rows.Select(r => Row(new(n.Person(r.UserId)), Number(r.Shifts), Number(r.Attended), Number(r.Late, true), Number(r.Absent, true),
            Number(r.LeftEarly, true), Hours(r.PlannedMinutes), Hours(r.WorkedMinutes)))],
        report.Rows.Count == 0 ? null : Row(new(n.Text("Total")), Number(report.Rows.Sum(r => r.Shifts)), Number(report.Rows.Sum(r => r.Attended)),
            Number(report.Rows.Sum(r => r.Late)), Number(report.Rows.Sum(r => r.Absent)), Number(report.Rows.Sum(r => r.LeftEarly)),
            Hours(report.Rows.Sum(r => r.PlannedMinutes)), Hours(report.Rows.Sum(r => r.WorkedMinutes))));

    public static ReportTable Of(EditorsReport report, ReportNames n) => new(
        Headings(n, "Person", "Shifts attended", "Hours worked", "Tasks received", "Finished", "Passed on", "Still open", "Late", "Average time per task"),
        [.. report.Rows.Select(r => Row(new(n.Person(r.UserId)), Number(r.Shifts), Hours(r.WorkedMinutes), Number(r.Received), Number(r.Finished),
            Number(r.PassedOn), Number(r.Open), Number(r.Late, true), r.AverageMinutes is { } average ? Hours(average) : new("")))],
        report.Rows.Count == 0 ? null : Row(new(n.Text("Total")), Number(report.Rows.Sum(r => r.Shifts)), Hours(report.Rows.Sum(r => r.WorkedMinutes)),
            Number(report.Rows.Sum(r => r.Received)), Number(report.Rows.Sum(r => r.Finished)), Number(report.Rows.Sum(r => r.PassedOn)),
            Number(report.Rows.Sum(r => r.Open)), Number(report.Rows.Sum(r => r.Late)), new("")));

    public static ReportTable Of(TasksReport report, ReportNames n) => new(
        Headings(n, "Person", "Task", "Type", "Unit", "From", "To", "Time taken", "Result", "Task state", "Deadline"),
        [.. report.Rows.Select(r => Row(new(n.Person(r.UserId)), new(Named(r.Titles, n.Arabic) ?? r.Title, Href: r.Page),
            new(Named(r.TypeTitles, n.Arabic) ?? Words(r.Type)), r.UnitId is null ? new("") : new(n.Unit(r.UnitId)),
            Stamp(r.From, r.UnitId, n), Stamp(r.To, r.UnitId, n), r.To is { } to ? Hours((int)Math.Round((to - r.From).TotalMinutes)) : new(""),
            new(n.Text(ReportKind.OutcomeText(r.Outcome))), new(Named(r.StateTitles, n.Arabic) ?? Words(r.State)),
            Stamp(r.DueAt, r.UnitId, n) with { Warn = r.Late }))],
        null);

    private static IReadOnlyList<string> Headings(ReportNames n, params string[] keys) => [.. keys.Select(n.Text)];

    /// <summary>Every heading, for the test that each has a translation.</summary>
    public static IReadOnlyList<string> Texts { get; } =
    [
        "Shift", "Unit", "Starts", "Ends", "Status", "People", "Came", "Late", "Absent", "Hours worked", "Tasks received", "Finished", "Passed on",
        "Handover note", "Person", "Roles", "Checked in", "Checked out", "Late by", "Shifts", "Attended", "Left early", "Hours planned", "Shifts attended",
        "Still open", "Average time per task", "Task", "Type", "From", "To", "Time taken", "Result", "Task state", "Deadline", "Total", "Yes", "No"
    ];

    private static IReadOnlyList<ReportCell> Row(params ReportCell[] cells) => cells;

    private static ReportCell ShiftLink(int id) => new($"#{id.ToString(CultureInfo.InvariantCulture)}", Ltr: true, Href: $"shifts/{id.ToString(CultureInfo.InvariantCulture)}");

    private static ReportCell Place(ReportNames n, Guid? unitId, string? section) => new(unitId is null ? section ?? "" : n.Unit(unitId));

    private static ReportCell Number(int value, bool warn = false) => new(value.ToString(CultureInfo.InvariantCulture), Ltr: true, Warn: warn && value > 0);

    private static ReportCell Stamp(DateTimeOffset? at, Guid? unitId, ReportNames n) => new(at is { } time ? ZoneTime.Stamp(time, n.Zone(unitId)) : "", Ltr: true);

    /// <summary>Minutes as hours and minutes: <c>7:05</c>.</summary>
    public static ReportCell Hours(int minutes) => new(string.Create(CultureInfo.InvariantCulture, $"{minutes / 60}:{minutes % 60:00}"), Ltr: true);

    private static string? Named(IDictionary<string, string>? titles, bool arabic) =>
        titles is null ? null
        : titles.TryGetValue(arabic ? "ar" : "en", out var mine) && !string.IsNullOrWhiteSpace(mine) ? mine
        : titles.TryGetValue("en", out var english) && !string.IsNullOrWhiteSpace(english) ? english : null;

    /// <summary>A module's own name for a type or a state, readable: <c>in-progress</c> and <c>InProgress</c> are "in progress".</summary>
    private static string Words(string name)
    {
        var words = new StringBuilder();
        foreach (var c in name)
        {
            if (char.IsUpper(c) && words.Length > 0 && words[^1] != ' ') words.Append(' ');
            words.Append(c is '-' or '_' or '.' ? ' ' : char.ToLowerInvariant(c));
        }
        return words.ToString();
    }
}
