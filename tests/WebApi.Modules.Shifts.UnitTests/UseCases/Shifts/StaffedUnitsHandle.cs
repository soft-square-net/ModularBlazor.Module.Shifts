using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.StaffedUnits;

namespace soft.square.net.WebApi.Modules.Shifts.UnitTests.UseCases.Shifts;

public class StaffedUnitsHandle
{
    private static readonly DateTimeOffset Start = TestClock.Start;
    private static readonly Guid Sport = Guid.NewGuid(), News = Guid.NewGuid();

    private static RotaMemberDto Member(string user, bool checkedIn, bool checkedOut = false) =>
        new(user, "desk", false, checkedIn ? "present" : "expected", checkedIn ? Start : null, null, checkedOut ? Start.AddHours(1) : null,
            null, false, null, null, null);

    private static ShiftDto Shift(Guid? unit, bool published = true, bool running = true, bool ended = false, params RotaMemberDto[] rota) =>
        new(1, null, "Sport", [], Start, Start.AddHours(8), published, running, null, null, "rota", rota, unit, ended, Start,
            null, null, null, null!, null, null, null, null);

    [Fact]
    public void ListsTheUnitsWithSomeoneCheckedIn()
    {
        var shifts = new[]
        {
            Shift(Sport, rota: [Member("a", checkedIn: false), Member("b", checkedIn: true)]),
            Shift(News, rota: [Member("c", checkedIn: false)]),
        };

        StaffedUnitsHandler.Staffed(shifts).ShouldBe([Sport]);
    }

    [Fact]
    public void LeavesOutShiftsThatAreNotRunningNotPublishedEndedOrWithoutAUnit()
    {
        var present = new[] { Member("a", checkedIn: true) };
        var shifts = new[]
        {
            Shift(Sport, running: false, rota: present),
            Shift(Sport, published: false, rota: present),
            Shift(Sport, ended: true, rota: present),
            Shift(null, rota: present),
            Shift(News, rota: [Member("d", checkedIn: true, checkedOut: true)]),
        };

        StaffedUnitsHandler.Staffed(shifts).ShouldBeEmpty();
    }

    [Fact]
    public void NamesAUnitOnceWhateverTheShiftsItHas()
    {
        var present = new[] { Member("a", checkedIn: true) };

        StaffedUnitsHandler.Staffed([Shift(Sport, rota: present), Shift(Sport, rota: present)]).ShouldBe([Sport]);
    }
}
