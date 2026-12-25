using System.Text;

namespace soft.square.net.Module.Shifts.Tests;

/// <summary>The Reports tab: its parameters, and the tables and CSV files it makes of the API's answers.</summary>
public class ReportTests
{
    private static readonly Guid Desk = Guid.NewGuid();
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    private static ReportNames Names(bool arabic = false) =>
        new(key => key, id => "@" + id, _ => "Desk", key => key.ToUpperInvariant(), id => id == Desk ? Cairo : TimeZoneInfo.Utc, arabic);

    private static DateTimeOffset At(int hour, int minute = 0) => new(2026, 12, 20, hour, minute, 0, TimeSpan.Zero);

    [Fact]
    public void A_report_starts_with_the_seven_days_up_to_today()
    {
        var p = ReportParameters.For(ReportKind.Hours, new DateOnly(2026, 12, 25));

        (p.From, p.To, p.Problem()).ShouldBe(("2026-12-19", "2026-12-25", null));
    }

    [Theory]
    [InlineData("2026-12-20", "2026-12-20", true)]
    [InlineData("2026-01-01", "2026-12-31", true)]
    [InlineData("2026-12-20", "2026-12-19", false)]
    [InlineData("", "2026-12-19", false)]
    [InlineData("2025-01-01", "2026-12-31", false)]
    public void The_period_is_checked_before_the_dialog_closes(string from, string to, bool good) =>
        (new ReportParameters { From = from, To = to }.Problem() is null).ShouldBe(good);

    [Fact]
    public void The_last_day_is_included_on_the_units_clock()
    {
        var (from, to) = new ReportParameters { From = "2026-12-20", To = "2026-12-20" }.Window(Cairo);

        from.ShouldBe(new DateTimeOffset(2026, 12, 19, 22, 0, 0, TimeSpan.Zero));
        (to - from).ShouldBe(TimeSpan.FromDays(1));
    }

    private static TasksReport Task(string title, string outcome = "finished", DateTimeOffset? to = null) => new()
    {
        Rows =
        [
            new TaskReportRow
            {
                UserId = "ali", Title = title, Type = "post-review", State = "InReview", UnitId = Desk, From = At(9), To = to, Outcome = outcome,
                DueAt = At(8), Late = true, Page = "contents/items/1", TypeTitles = new Dictionary<string, string> { ["en"] = "Review", ["ar"] = "مراجعة" }
            }
        ]
    };

    [Fact]
    public void A_task_shows_names_times_and_a_link()
    {
        var row = ReportTables.Of(Task("Story", to: At(11, 5)), Names(arabic: true)).Rows.Single();

        row.Select(c => c.Text).ShouldBe(["@ali", "Story", "مراجعة", "Desk", "2026-12-20 11:00", "2026-12-20 13:05", "2:05", "Finished", "in review", "2026-12-20 10:00"]);
        row[1].Href.ShouldBe("contents/items/1");
        row[^1].Warn.ShouldBeTrue();
        ReportTables.Of(Task("Story", "open"), Names()).Rows.Single().Select(c => c.Text).ToArray()[5..8].ShouldBe(["", "", "Still open"]);
    }

    [Fact]
    public void Every_table_is_as_wide_as_its_headings_and_uses_known_texts()
    {
        ReportTable[] tables =
        [
            ReportTables.Of(new ShiftsReport { Rows = [new() { ShiftId = 6, State = "ended", UnitId = Desk, People = 3, Late = 1, WorkedMinutes = 450 }, new() { ShiftId = 7, State = "draft", WorkedMinutes = 15 }] }, Names()),
            ReportTables.Of(new AttendanceReport { Rows = [new() { UserId = "ali", RoleKeys = ["desk", "editor"], Status = "late", LateMinutes = 30, WorkedMinutes = 450 }] }, Names()),
            ReportTables.Of(new HoursReport { Rows = [new() { UserId = "ali", Shifts = 2, WorkedMinutes = 600 }] }, Names()),
            ReportTables.Of(new EditorsReport { Rows = [new() { UserId = "ali", Received = 2, AverageMinutes = 61 }] }, Names()),
            ReportTables.Of(Task("Story"), Names())
        ];

        foreach (var table in tables)
        {
            table.Rows.ShouldAllBe(r => r.Count == table.Columns.Count);
            if (table.Totals is { } totals) totals.Count.ShouldBe(table.Columns.Count);
            table.Columns.Where(c => !ReportTables.Texts.Contains(c)).ShouldBeEmpty();
        }
        tables[0].Totals!.ShouldContain(c => c.Text == "7:45");
        tables[1].Rows[0][1].Text.ShouldBe("DESK, EDITOR");
        ReportTables.Of(new HoursReport { Rows = [] }, Names()).Totals.ShouldBeNull();
    }

    [Fact]
    public void The_csv_opens_in_a_spreadsheet_and_runs_nothing()
    {
        var table = ReportTables.Of(Task("=HYPERLINK(\"http://x\",\"خبر\")"), Names());

        var link = table.ToCsvLink();
        var csv = Encoding.UTF8.GetString(Convert.FromBase64String(link[(link.IndexOf(',') + 1)..]));

        csv[0].ShouldBe((char)0xFEFF);
        csv.Split("\r\n").Length.ShouldBe(3); // headings, one row, the end
        csv.ShouldContain("\"'=HYPERLINK(\"\"http://x\"\",\"\"خبر\"\")\"");
    }

    [Fact]
    public void An_empty_cell_stays_empty_in_the_csv() =>
        new ReportTable(["A"], [[new ReportCell("")]], null).ToCsv().ShouldBe((char)0xFEFF + "\"A\"\r\n\"\"\r\n");
}
