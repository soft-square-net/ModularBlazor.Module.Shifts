namespace soft.square.net.Module.Shifts.Tests;

/// <summary>The API's refusal of an overlapping shift, recognised by its words (ShiftOverlaps writes it).</summary>
public class OverlapRefusalTests
{
    private const string Detail = "The time crosses shift #9 of the same unit (2026-12-26T09:00:00Z to 2026-12-26T17:00:00Z). "
        + "Shifts of one unit cannot overlap; one may start exactly when another ends.";

    [Fact]
    public void It_names_the_other_shift_and_its_times() =>
        OverlapRefusal.Of(409, Detail).ShouldBe((9, new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 26, 17, 0, 0, TimeSpan.Zero)));

    [Theory]
    [InlineData(400, Detail)]
    [InlineData(409, "A shift cannot move to another unit; delete it and plan a new one.")]
    [InlineData(409, "The time crosses shift #9 of the same unit (yesterday to today).")]
    [InlineData(409, null)]
    public void Other_answers_keep_their_own_words(int status, string? detail) => OverlapRefusal.Of(status, detail).ShouldBeNull();
}
