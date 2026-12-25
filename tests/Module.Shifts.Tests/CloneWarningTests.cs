namespace soft.square.net.Module.Shifts.Tests;

/// <summary>A clone's warnings, recognised by the words TemplateClones writes.</summary>
public class CloneWarningTests
{
    [Theory]
    [InlineData("The unit has no time zone (nor any unit above it): the template's times were taken as UTC.", CloneWarning.NoZone, null, null)]
    [InlineData("The time zone 'Mars/One' is not known on this server: the template's times were taken as UTC.", CloneWarning.UnknownZone, null, null, "Mars/One")]
    [InlineData("The shift has no lead yet: put someone in a lead role on the rota before publishing.", CloneWarning.NoLead, null, null)]
    [InlineData("Slot 'desk': 1 of 2 filled.", CloneWarning.Slot, null, "desk", "1", "2")]
    [InlineData("u-1 was left out: no role 'video' holds for this unit any more.", CloneWarning.RoleGone, "u-1", "video")]
    [InlineData("u-1 was left out: not a member of the unit or of a unit above or below it on 2026-12-26.", CloneWarning.NotMember, "u-1", null, "2026-12-26")]
    [InlineData("u-1 was left out: not a member of the unit or of a unit above or below it on 2026-12-26. (You may not read the members of every unit above it.)", CloneWarning.NotConfirmed, "u-1", null, "2026-12-26")]
    [InlineData("u-1 was left out: the shift has a lead already.", CloneWarning.SecondLead, "u-1", null)]
    [InlineData("Something new.", "Something new.", null, null)]
    public void Each_is_recognised(string warning, string text, string? user, string? role, params string[] values)
    {
        var read = CloneWarning.Of(warning);

        (read.Text, read.UserId, read.RoleKey).ShouldBe((text, user, role));
        read.Values.ShouldBe(values);
    }
}
