using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Attendance;
using static soft.square.net.WebApi.Modules.Shifts.UnitTests.Scenarios.NewsroomDay;

namespace soft.square.net.WebApi.Modules.Shifts.UnitTests.Scenarios;

/// <summary>
/// The politics desk's day, step by step, as the newsroom lives it: a morning shift (06:00 to 14:00) hands over to an
/// evening shift (14:00 to 22:00). People come early, late or not at all, step out and come back; the lead writes the
/// handover note; the clock marks absences and ends the morning. At every step the test checks what the shift's page
/// shows and who may act on the desk's contents (the grants the host evaluates), so a gap in the desk's cover shows.
/// </summary>
public class DeskHandoverDay
{
    // Morning team: the lead (manager role), the desk, the editor.
    private const string Mona = "mona";
    private const string Dina = "dina";
    private const string Erin = "erin";

    // Evening team.
    private const string Magdi = "magdi";
    private const string Sami = "sami";
    private const string Wafa = "wafa";

    private const string Publish = "content.publish";
    private const string Review = "content.review";
    private const string Assign = "content.assign";

    private const string Note = "Tram story waits for legal; the clinic photos are in the Photo desk folder.";

    private readonly NewsroomDay _day = new();
    private readonly Shift _morning;
    private readonly Shift _evening;

    public DeskHandoverDay()
    {
        _morning = _day.Plan(6, 14, new(Mona, "manager", true), new(Dina, "desk", false), new(Erin, "editor", false));
        _evening = _day.Plan(14, 22, new(Magdi, "manager", true), new(Sami, "desk", false), new(Wafa, "editor", false));
    }

    private async Task PublishBothAt5()
    {
        _day.Go(5);
        await _day.PublishAsync(_morning);
        await _day.PublishAsync(_evening);
    }

    [Fact]
    public async Task TheMorningHandsOverToTheEveningAndTheDeskIsCoveredAtEveryStep()
    {
        await PublishBothAt5();
        _day.Holders(Publish).ShouldBeEmpty(); // published, but nobody has checked in: publishing gives no rights

        // 05:40 the desk comes 20 minutes early: in on time, and her rights start now.
        _day.Go(5, 40);
        StatusOf(await _day.As(Dina).CheckInAsync(_morning), Dina).ShouldBe(AttendanceStatuses.Present);
        _day.Holders(Publish).ShouldBe([Dina]);

        // 06:20 the lead is late (more than 10 minutes after the start).
        _day.Go(6, 20);
        StatusOf(await _day.As(Mona).CheckInAsync(_morning), Mona).ShouldBe(AttendanceStatuses.Late);
        _day.Holds(Mona, Assign).ShouldBeTrue();
        _day.Holds(Erin, Review).ShouldBeFalse();

        // 07:00 the clock marks the editor absent (an hour after the start), once.
        _day.Go(7);
        (await _day.TickAsync()).ShouldBe(new ClockTick(1, 0, 0));
        (await _day.TickAsync()).Changed.ShouldBeFalse();
        _morning.Members.Single(m => m.UserId == Erin).AbsentAt.ShouldBe(At(7));

        // 07:30 she arrives after all: late, not absent, and she may review from now on.
        _day.Go(7, 30);
        StatusOf(await _day.As(Erin).CheckInAsync(_morning), Erin).ShouldBe(AttendanceStatuses.Late);
        _day.Holds(Erin, Review).ShouldBeTrue();

        // 12:00 the desk steps out: her rights end at once and nobody on the desk may publish.
        _day.Go(12);
        StatusOf(await _day.As(Dina).CheckOutMemberAsync(_morning, Dina), Dina).ShouldBe(AttendanceStatuses.LeftEarly);
        _day.Go(12, 15);
        _day.Holders(Publish).ShouldBeEmpty();

        // 12:30 she comes back and checks in again: covered again, and on time for the day.
        _day.Go(12, 30);
        StatusOf(await _day.As(Dina).CheckInAsync(_morning), Dina).ShouldBe(AttendanceStatuses.Present);
        _day.Holders(Publish).ShouldBe([Dina]);

        // 13:30 the lead writes the handover note; only the lead may.
        _day.Go(13, 30);
        (await Should.ThrowAsync<ShouldAssertException>(() => _day.As(Dina).HandoverAsync(_morning, "not mine to write"))).Message.ShouldContain("writes the handover note");
        (await _day.As(Mona).HandoverAsync(_morning, Note)).HandoverNote.ShouldBe(Note);

        // 13:40 to 14:05 the evening team arrives; its lead checks the editor in.
        _day.Go(13, 40);
        await _day.As(Sami).CheckInAsync(_evening); // 20 minutes early is allowed (30 by default)
        _day.Go(13, 45);
        _day.Holders(Publish).ShouldBe([Dina, Sami]); // the hand-over overlap: two desks for a while
        _day.Go(13, 55);
        await _day.As(Magdi).CheckInAsync(_evening);
        _day.Go(14, 5);
        var evening = await _day.As(Magdi).CheckInAsync(_evening, Wafa);
        StatusOf(evening, Wafa).ShouldBe(AttendanceStatuses.Present); // within the 10 minutes
        evening.Rota.Single(m => m.UserId == Wafa).CheckedInBy.ShouldBe(Magdi);

        // 14:10 the morning is still in: their rights run on for the 15-minute check-out grace.
        _day.Go(14, 10);
        (await _day.TickAsync()).Changed.ShouldBeFalse();
        _day.Holders(Publish).ShouldBe([Dina, Sami]);

        // 14:16 the clock checks the morning out at 14:15 and ends it; the evening is left alone.
        _day.Go(14, 16);
        (await _day.TickAsync()).ShouldBe(new ClockTick(0, 3, 1));
        (await _day.TickAsync()).Changed.ShouldBeFalse();
        _day.Holders(Publish).ShouldBe([Sami]);
        _day.Holders(Review).ShouldBe([Wafa]);
        _day.Holders(Assign).ShouldBe([Magdi]);
        (_morning.EndedBy, _morning.CheckedOutAt).ShouldBe((ShiftsEvents.ClockActor, At(14, 15)));
        _evening.Ended.ShouldBeFalse();
    }

    [Fact]
    public async Task TheMorningsEventsTellTheWholeStoryAndTheEndedSnapshotCarriesTheHandover()
    {
        await PublishBothAt5();
        _day.Go(5, 40);
        await _day.As(Dina).CheckInAsync(_morning);
        _day.Go(6, 20);
        await _day.As(Mona).CheckInAsync(_morning);
        _day.Go(7);
        await _day.TickAsync();
        _day.Go(7, 30);
        await _day.As(Erin).CheckInAsync(_morning);
        _day.Go(12);
        await _day.As(Dina).CheckOutMemberAsync(_morning, Dina);
        _day.Go(12, 30);
        await _day.As(Dina).CheckInAsync(_morning);
        _day.Go(13, 30);
        await _day.As(Mona).HandoverAsync(_morning, Note);
        _day.Go(14, 16);
        await _day.TickAsync();

        _day.EventsOf(_morning).ShouldBe(
        [
            ShiftsEvents.Published,
            ShiftsEvents.CheckedIn, ShiftsEvents.CheckedIn, ShiftsEvents.CheckedIn, // desk, lead, editor (no event for the absence)
            ShiftsEvents.CheckedOut, ShiftsEvents.CheckedIn,                       // the desk steps out and back
            ShiftsEvents.Handover,
            ShiftsEvents.CheckedOut, ShiftsEvents.CheckedOut, ShiftsEvents.CheckedOut, // the clock, for everyone still in
            ShiftsEvents.Ended
        ]);
        _day.EventsOf<ShiftCheckedIn>(_morning, ShiftsEvents.CheckedIn).Select(e => (e.UserId, e.Status)).ShouldBe(
        [
            (Dina, AttendanceStatuses.Present), (Mona, AttendanceStatuses.Late), (Erin, AttendanceStatuses.Late), (Dina, AttendanceStatuses.Present)
        ]);
        var outs = _day.EventsOf<ShiftCheckedOut>(_morning, ShiftsEvents.CheckedOut);
        outs.First().ShouldBe(new ShiftCheckedOut(_morning.Id, null, Dina, At(12), Dina, false, AttendanceStatuses.LeftEarly));
        outs.Skip(1).ShouldAllBe(o => o.Automatic && o.At == At(14, 15) && o.By == ShiftsEvents.ClockActor);
        _day.EventsOf<ShiftHandover>(_morning, ShiftsEvents.Handover).Single()
            .ShouldBe(new ShiftHandover(_morning.Id, null, Note, Mona, At(13, 30)));

        var ended = _day.EventsOf<ShiftEnded>(_morning, ShiftsEvents.Ended).Single();
        (ended.By, ended.At).ShouldBe((ShiftsEvents.ClockActor, At(14, 16)));
        ended.Shift.HandoverNote.ShouldBe(Note);
        ended.Shift.EndedAt.ShouldBe(At(14, 16));
        ended.Shift.Members.Select(m => (m.UserId, m.Status, m.CheckedOutAt)).ShouldBe(
        [
            (Mona, AttendanceStatuses.Late, At(14, 15)), (Dina, AttendanceStatuses.Present, At(14, 15)), (Erin, AttendanceStatuses.Late, At(14, 15))
        ], ignoreOrder: true);
        ended.Shift.Members.Single(m => m.UserId == Erin).AbsentAt.ShouldBe(At(7)); // marked, then came: the record keeps both
        _day.EventsOf(_evening).ShouldBe([ShiftsEvents.Published]);
    }

    [Fact]
    public async Task TheLeadChecksTheMorningOutAtHandoverAndEveryMorningRightEndsThen()
    {
        await PublishBothAt5();
        _day.Go(6);
        foreach (var who in new[] { Mona, Dina, Erin }) await _day.As(who).CheckInAsync(_morning);
        _day.Go(13, 45);
        foreach (var who in new[] { Magdi, Sami, Wafa }) await _day.As(who).CheckInAsync(_evening);

        _day.Go(13, 50);
        await _day.As(Mona).HandoverAsync(_morning, Note);
        var done = await _day.As(Mona).CheckOutShiftAsync(_morning);

        (done.Ended, done.EndedBy, done.CheckedOutAt).ShouldBe((true, Mona, At(13, 50)));
        done.Rota.ShouldAllBe(m => m.Status == AttendanceStatuses.LeftEarly); // out before 14:00, by the lead's hand
        _day.Holders(Publish).ShouldBe([Sami]);
        _day.Holders(Review).ShouldBe([Wafa]);
        _day.EventsOf<ShiftEnded>(_morning, ShiftsEvents.Ended).Single().By.ShouldBe(Mona);

        // Nobody comes back into an ended shift, and the clock has nothing left to do for it.
        await Should.ThrowAsync<DomainException>(() => _day.As(Erin).CheckInAsync(_morning));
        _day.Go(14, 16);
        (await _day.TickAsync()).Changed.ShouldBeFalse();
        _day.EventsOf(_morning).Count(t => t == ShiftsEvents.Ended).ShouldBe(1);
    }

    [Fact]
    public async Task OnlyTheLeadOrAManagerChecksOthersInOrOut()
    {
        await PublishBothAt5();
        _day.Go(6);
        await _day.As(Dina).CheckInAsync(_morning);

        // A colleague on the same shift may not check the editor in, nor the desk out.
        (await Should.ThrowAsync<ShouldAssertException>(() => _day.As(Dina).CheckInAsync(_morning, Erin))).Message.ShouldContain("lead");
        (await Should.ThrowAsync<ShouldAssertException>(() => _day.As(Erin).CheckOutMemberAsync(_morning, Dina))).Message.ShouldContain("lead");
        // The evening's lead is not the morning's lead.
        (await Should.ThrowAsync<ShouldAssertException>(() => _day.As(Magdi).CheckInAsync(_morning, Erin))).Message.ShouldContain("lead");

        // The morning's lead and the tenant's shift admin may.
        await _day.As(Mona).CheckInAsync(_morning, Erin);
        await _day.As(Chief).CheckOutMemberAsync(_morning, Dina);
        _day.Holders(Review).ShouldBe([Erin]);
        _day.Holders(Publish).ShouldBeEmpty();
    }

    [Fact]
    public async Task CheckInOpensHalfAnHourBeforeTheStartAndClosesAtTheEnd()
    {
        await PublishBothAt5();

        _day.Go(13, 29);
        await Should.ThrowAsync<DomainException>(() => _day.As(Sami).CheckInAsync(_evening)); // 31 minutes early
        _day.Go(13, 30);
        await _day.As(Sami).CheckInAsync(_evening);

        _day.Go(14);
        await Should.ThrowAsync<DomainException>(() => _day.As(Erin).CheckInAsync(_morning)); // the morning is over
    }
}
