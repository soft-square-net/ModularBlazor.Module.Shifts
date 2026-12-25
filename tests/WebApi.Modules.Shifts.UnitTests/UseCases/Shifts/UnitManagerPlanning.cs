using System.Net;
using Ardalis.Specification;
using soft.square.net.Organization.Contracts;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Add;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Delete;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.ListMine;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Update;
using static soft.square.net.WebApi.Modules.Shifts.UnitTests.UseCases.Units.OrgUnits;

namespace soft.square.net.WebApi.Modules.Shifts.UnitTests.UseCases.Shifts;

/// <summary>
/// A unit's manager holds shifts.manage and org.read on their unit only, so Organization refuses them the members of the
/// units above it: they still plan with their unit's own people, nobody they cannot confirm gets on a rota, and other
/// units stay closed. And what a rota member without any shifts permission gets: their shift with its unit's names and
/// clock, and a live nudge on their own user topic.
/// </summary>
public class UnitManagerPlanning
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly ShiftsFixture _fixture = new("sport-manager");
    private readonly AddShiftHandler _add;

    public UnitManagerPlanning()
    {
        _fixture.SectionReader.GetByIdAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(_fixture.Section);
        _fixture.Shifts.AddAsync(Arg.Any<Shift>(), Arg.Any<CancellationToken>()).Returns(c => c.Arg<Shift>());
        _add = new AddShiftHandler(_fixture.SectionReader, _fixture.ShiftUnits, _fixture.Rota, _fixture.Authority, _fixture.Children, _fixture.Details);
        foreach (var unit in new[] { RootUnit(), DepartmentUnit(), SportUnit(), SeoUnit() })
            _fixture.Units.ApplyAsync(State(unit), Ct).GetAwaiter().GetResult();

        _fixture.Manages(Sport);
        _fixture.Member(Sport, "reporter");
        _fixture.Member(Department, "department-desk");
        _fixture.Member(Seo, "seo-only");
    }

    private void Refuses(params Guid[] units)
    {
        foreach (var unit in units) Answers(unit, HttpStatusCode.Forbidden);
    }

    private void Answers(Guid unit, HttpStatusCode status) =>
        _fixture.Directory.MembersOfAsync(unit, Arg.Any<CancellationToken>())
            .Returns<IReadOnlyList<DirectoryMemberDto>>(_ => throw new HttpRequestException("Response status code does not indicate success.", null, status));

    private Task<Result<ShiftDto>> Add(Guid unitId, params RotaEntry[] rota) =>
        _add.Handle(new AddShiftCommand(1, _fixture.Clock.Now.AddHours(1), _fixture.Clock.Now.AddHours(9), rota, unitId), Ct).AsTask();

    [Fact]
    public async Task TheManagerPlansWithTheirUnitsPeopleThoughTheUnitsAboveAreRefused()
    {
        Refuses(Root, Department);

        (await Add(Sport, new RotaEntry("reporter", "manager"))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task SomeoneOnlyAUnitAboveCouldConfirmIsRefused()
    {
        Refuses(Root, Department);

        var result = await Add(Sport, new RotaEntry("reporter", "manager"), new RotaEntry("department-desk", "desk"));

        result.Status.ShouldBe(ResultStatus.Invalid);
        var message = result.ValidationErrors.Single().ErrorMessage;
        message.ShouldContain("(with a sign-in identity): department-desk. You may not read");
        message.ShouldContain("org.read");
        await _fixture.Shifts.DidNotReceive().AddAsync(Arg.Any<Shift>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AMemberOfAUnitAboveCountsWhenThatUnitMayBeRead()
    {
        Refuses(Root);

        (await Add(Sport, new RotaEntry("department-desk", "manager"))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task AnotherUnitIsRefusedBeforeItsMembersAreRead()
    {
        var result = await Add(Seo, new RotaEntry("seo-only", "manager"));

        result.Status.ShouldBe(ResultStatus.Forbidden);
        await _fixture.Directory.DidNotReceive().MembersOfAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WithoutOrgReadOnTheUnitTheRefusalNamesTheUnitNotItsId()
    {
        Refuses(Root, Department, Sport);

        var result = await Add(Sport, new RotaEntry("reporter", "manager"));

        result.Status.ShouldBe(ResultStatus.Forbidden);
        var message = result.Errors.Single();
        message.ShouldStartWith($"You may not read the members of {_fixture.UnitStore.Rows[Sport].NameEn} in Organization.");
        message.ShouldContain("org.read");
        message.ShouldNotContain(Sport.ToString());
        message.ShouldNotContain(Sport.ToString("N"));
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.Unauthorized)]
    public async Task AnotherFailureOnAUnitAboveStillStopsTheCheck(HttpStatusCode status)
    {
        Answers(Department, status);

        var result = await Add(Sport, new RotaEntry("reporter", "manager"));

        result.Status.ShouldBe(ResultStatus.Unavailable);
        var message = result.Errors.Single();
        message.ShouldStartWith("The members of ");
        message.ShouldContain($"could not be read from Organization (it answered {(int)status})");
        message.ShouldNotContain("Response status code");
    }

    [Fact]
    public async Task EditingAShiftKeepsTheRefusalForbidden()
    {
        var shift = Shift.Create(1, _fixture.Clock.Now.AddHours(1), _fixture.Clock.Now.AddHours(9), [], Sport);
        _fixture.Stored(shift);
        Refuses(Root, Department, Sport);
        var update = new UpdateShiftHandler(_fixture.Changes, _fixture.ShiftUnits, _fixture.Rota, _fixture.Authority, _fixture.Overlaps, _fixture.Followers, _fixture.Notices);

        var result = await update.Handle(new UpdateShiftCommand(shift.Id, null, shift.StartsAt, shift.EndsAt, [new RotaEntry("reporter", "manager")], null), Ct);

        result.Status.ShouldBe(ResultStatus.Forbidden);
    }

    [Fact]
    public async Task ARotaChangeNudgesThePeopleOnItAndThoseTakenOff()
    {
        var shift = Shift.Create(1, _fixture.Clock.Now.AddHours(1), _fixture.Clock.Now.AddHours(9),
            [new RotaAssignment("leaver", "manager", true)], Sport);
        _fixture.Stored(shift);
        var update = new UpdateShiftHandler(_fixture.Changes, _fixture.ShiftUnits, _fixture.Rota, _fixture.Authority, _fixture.Overlaps, _fixture.Followers, _fixture.Notices);

        (await update.Handle(new UpdateShiftCommand(shift.Id, null, shift.StartsAt, shift.EndsAt, [new RotaEntry("reporter", "manager")], null), Ct))
            .IsSuccess.ShouldBeTrue();

        await _fixture.Live.Received(1).ChangedAsync(shift.Id, Arg.Any<string?>(),
            Arg.Is<IReadOnlyCollection<string>>(p => p.Order().SequenceEqual(new[] { "leaver", "reporter" })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeletingAPublishedShiftNudgesItsRota()
    {
        var shift = Shift.Create(1, _fixture.Clock.Now.AddHours(1), _fixture.Clock.Now.AddHours(9),
            [new RotaAssignment("reporter", "manager", true)], Sport);
        shift.Publish();
        _fixture.Stored(shift);
        var delete = new DeleteShiftHandler(_fixture.Shifts, _fixture.Followers, _fixture.ShiftGrants, _fixture.Authority, _fixture.Notices,
            _fixture.Caller);

        (await delete.Handle(new DeleteShiftCommand(shift.Id), Ct)).IsSuccess.ShouldBeTrue();

        await _fixture.Live.Received(1).ChangedAsync(shift.Id, Arg.Any<string?>(),
            Arg.Is<IReadOnlyCollection<string>>(p => p.SequenceEqual(new[] { "reporter" })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MyShiftsCarryTheirUnitsNamesAndClockAndNothingElseNeedsAPermission()
    {
        await _fixture.Units.ApplyAsync(State(DepartmentUnit()) with { TimeZone = "Africa/Cairo", Version = 2 }, Ct);
        var shift = Shift.Create(null, _fixture.Clock.Now, _fixture.Clock.Now.AddHours(8), [new RotaAssignment("sport-manager", "manager", true)], Sport);
        _fixture.ShiftReader.ListAsync(Arg.Any<ISpecification<Shift>>(), Arg.Any<CancellationToken>()).Returns([shift]);
        _fixture.Access.ClearReceivedCalls();

        var mine = (await new ListMyShiftsHandler(_fixture.Details, _fixture.Caller).Handle(new ListMyShiftsQuery(), Ct)).Value.Single();

        var unit = _fixture.UnitStore.Rows[Sport];
        mine.UnitInfo.ShouldBe(new ShiftUnitDto(unit.NameEn, unit.NameAr, "Africa/Cairo")); // the zone comes from above
        mine.Section.ShouldBe(unit.NameEn);
        _fixture.Access.ReceivedCalls().ShouldNotContain(c => c.GetMethodInfo().Name == nameof(IAccessScopes.HasPermissionAsync));
    }
}
