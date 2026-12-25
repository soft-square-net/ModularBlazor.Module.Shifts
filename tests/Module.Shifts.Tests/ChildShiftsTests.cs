using soft.square.net.WebApi.Modules.Shifts.Client;

namespace soft.square.net.Module.Shifts.Tests;

/// <summary>What the pages say about the shifts of the units below a shift.</summary>
public class ChildShiftsTests
{
    private static readonly Guid News = Guid.NewGuid(), Sport = Guid.NewGuid(), Football = Guid.NewGuid(), Other = Guid.NewGuid();
    private static readonly DateTimeOffset Nine = new(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
    private const string Overlap = "The time crosses shift #9 of the same unit (2026-12-26T09:00:00Z to 2026-12-26T17:00:00Z). Shifts of one unit cannot overlap; one may start exactly when another ends.";

    private static ShiftDto Shift(int id, Guid unit, int? parent = null, int late = 0) =>
        new() { Id = id, UnitId = unit, ParentShiftId = parent, StartsAt = Nine.AddHours(late), EndsAt = Nine.AddHours(8 + late), Rota = [] };

    [Fact]
    public void The_planner_counts_linked_shifts_of_every_level_and_others_below_at_the_same_time()
    {
        var units = UnitTree.Build([
            new UnitDto { Id = News, Path = "/a", NameEn = "News" },
            new UnitDto { Id = Sport, ParentId = News, Path = "/a/b", NameEn = "Sport" },
            new UnitDto { Id = Football, ParentId = Sport, Path = "/a/b/c", NameEn = "Football" },
            new UnitDto { Id = Other, Path = "/d", NameEn = "Other" }]);
        // Listed child before parent; #5 is unlinked, #6 at another time, #7 of a unit that is not below, #8 of the same unit.
        ShiftDto[] all = [Shift(3, Football, 2), Shift(1, News), Shift(2, Sport, 1), Shift(5, Sport), Shift(6, Sport, late: 1), Shift(7, Other), Shift(8, News)];

        ChildShifts.Below(all[1], all, units).Select(s => s.Id).ShouldBe([3, 2, 5]);
        ChildShifts.Below(all[2], all, units).Select(s => s.Id).ShouldBe([3]);
        ChildShifts.Below(all[0], all, units).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("created", null, null, ChildShifts.Created, 4)]
    [InlineData("existing", null, null, ChildShifts.Existing, 4)]
    [InlineData("moved", null, null, ChildShifts.Moved, 4)]
    [InlineData("published", null, null, ChildShifts.Published, 4)]
    [InlineData("not-published", "no-lead", null, ChildShifts.NoLead, 4)]
    [InlineData("not-published", "forbidden", null, ChildShifts.NotYoursToPublish, 4)]
    [InlineData("skipped", "overlap", Overlap, ChildShifts.OverlapNamed, 9)]
    [InlineData("skipped", "overlap", "other words", ChildShifts.Overlap, null)]
    [InlineData("skipped", "forbidden", null, ChildShifts.Forbidden, null)]
    [InlineData("skipped", "members", null, ChildShifts.Members, null)]
    [InlineData("skipped", "something new", null, ChildShifts.Skipped, null)]
    public void Every_outcome_has_a_text(string status, string? reason, string? detail, string text, int? shiftId)
    {
        var outcome = new ChildShiftOutcome { UnitId = Sport, ShiftId = 4, Status = status, Reason = reason, Detail = detail };

        ChildShifts.Text(outcome).ShouldBe((text, shiftId));
        ChildShifts.Texts.ShouldContain(text);
        ChildShifts.NeedsAttention(outcome).ShouldBe(status is "skipped" or "not-published");
    }

    [Fact]
    public void A_refused_move_names_the_child_shift_and_keeps_the_reason()
    {
        var refusal = ChildShifts.Refusal(409, $"Shift #4 of unit {Sport} changes with this one. {Overlap}")!.Value;

        (refusal.ShiftId, refusal.UnitId).ShouldBe((4, Sport));
        OverlapRefusal.Of(409, refusal.Reason)!.Value.Id.ShouldBe(9);
        ChildShifts.Refusal(409, Overlap).ShouldBeNull();
        ChildShifts.Refusal(400, $"Shift #4 of unit {Sport} changes with this one. x").ShouldBeNull();
        ChildShifts.Refusal(403, null).ShouldBeNull();
    }
}
