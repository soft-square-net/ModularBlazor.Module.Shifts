namespace soft.square.net.Module.Shifts.Tests;

/// <summary>The API's refusals about reading a unit's members, recognised by their words (UnitMembers and ShiftRota write them).</summary>
public class RotaRefusalTests
{
    [Fact]
    public void A_caller_who_may_not_read_the_unit() =>
        RotaRefusal.Of(403, "You may not read the members of Local News in Organization. Planning its rota needs org.read on this unit or on a unit above it (an Organization position on the unit gives it).")
            .ShouldBe((RotaRefusal.MayNotReadMembers, ""));

    [Fact]
    public void People_who_could_not_be_confirmed_are_named() =>
        RotaRefusal.Of(400, "Not a member of unit Local News or of a unit above or below it (with a sign-in identity): a1, b2. You may not read the members of every unit above it: adding someone who belongs only there needs org.read on that unit or above it.")
            .ShouldBe((RotaRefusal.NotConfirmed, "a1, b2"));

    [Fact]
    public void People_who_are_not_members_are_named() =>
        RotaRefusal.Of(400, "Not a member of unit Local News or of a unit above or below it (with a sign-in identity): a1, b2.")
            .ShouldBe((RotaRefusal.NotMembers, "a1, b2"));

    [Fact]
    public void A_refusal_lists_its_user_ids() => RotaRefusal.Ids("a1, b2").ShouldBe(["a1", "b2"]);

    [Fact]
    public void Organization_not_answering() =>
        RotaRefusal.Of(503, "The members of Local News could not be read from Organization (it answered 500). Try again later.")
            .ShouldBe((RotaRefusal.Unreadable, ""));

    [Theory]
    [InlineData(400, "Not a member of unit Local News or of a unit above or below it (with a sign-in identity): .")]
    [InlineData(403, "Managing unit 1 needs shifts.manage on it or on one of its parent units.")]
    [InlineData(503, "Shifts:Organization:BaseUrl is not set: the module cannot read the unit's members to check the rota.")]
    [InlineData(503, "The Organization unit directory could not be read: down")]
    [InlineData(403, null)]
    public void Other_answers_keep_their_own_words(int status, string? detail) => RotaRefusal.Of(status, detail).ShouldBeNull();
}
