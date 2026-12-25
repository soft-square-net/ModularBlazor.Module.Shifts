using Ardalis.Specification;
using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.UnitTests.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Add;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Shifts.Update;
using static soft.square.net.WebApi.Modules.Shifts.UnitTests.UseCases.Units.OrgUnits;

namespace soft.square.net.WebApi.Modules.Shifts.UnitTests.UseCases.Shifts;

/// <summary>
/// A shift's unit during the move: optional on a section that has not moved, the section's unit (and no other) once it
/// has, always a cached one when named; required (and enough on its own) for a shift planned with no section.
/// </summary>
public class ShiftUnitsHandle
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly ShiftsFixture _fixture = new("admin-1");
    private readonly AddShiftHandler _add;

    public ShiftUnitsHandle()
    {
        _fixture.SectionReader.GetByIdAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(_fixture.Section);
        _fixture.Shifts.AddAsync(Arg.Any<Shift>(), Arg.Any<CancellationToken>()).Returns(c => c.Arg<Shift>());
        _fixture.ShiftAdmin();
        _fixture.Member(Department, "m"); // the rota's person belongs to the Department, so to both of its Sections (D6)
        _add = new AddShiftHandler(_fixture.SectionReader, _fixture.ShiftUnits, _fixture.Rota, _fixture.Authority, _fixture.Children, _fixture.Details);
    }

    private Task<Result<ShiftDto>> Add(Guid? unitId) => _add.Handle(new AddShiftCommand(1, _fixture.Clock.Now.AddHours(1), _fixture.Clock.Now.AddHours(9),
        [new RotaEntry("m", "manager")], unitId), Ct).AsTask();

    private void SectionMovedTo(Guid unitId) =>
        _fixture.Moved.FirstOrDefaultAsync(Arg.Any<ISpecification<SectionUnitMap>>(), Arg.Any<CancellationToken>())
            .Returns(new SectionUnitMap(1, unitId, _fixture.Clock.Now, "admin-1"));

    [Fact]
    public async Task ANewShiftInACachedUnitIsPlanned()
    {
        await _fixture.Units.ApplyAsync(State(SportUnit()), Ct);

        var result = await Add(Sport);

        result.IsSuccess.ShouldBeTrue();
        result.Value.UnitId.ShouldBe(Sport);
    }

    [Fact]
    public async Task ASectionThatHasNotMovedStillPlansShiftsWithoutAUnit()
    {
        var result = await Add(null);

        result.IsSuccess.ShouldBeTrue();
        result.Value.UnitId.ShouldBeNull();
        await _fixture.Shifts.Received(1).AddAsync(Arg.Is<Shift>(s => s.UnitId == null), Ct);
    }

    [Fact]
    public async Task ASectionThatHasNotMovedMayNameACachedUnit()
    {
        await _fixture.Units.ApplyAsync(State(SportUnit()), Ct);

        (await Add(Sport)).Value.UnitId.ShouldBe(Sport);
    }

    [Fact]
    public async Task AUnitTheModuleHasNotCachedIsRefused()
    {
        (await Add(Guid.NewGuid())).Status.ShouldBe(ResultStatus.Invalid);
        await _fixture.Shifts.DidNotReceiveWithAnyArgs().AddAsync(default!, Ct);
    }

    [Fact]
    public async Task AShiftWithoutAnExistingSectionIsRefused()
    {
        _fixture.SectionReader.GetByIdAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns((Section?)null);

        (await Add(null)).Status.ShouldBe(ResultStatus.NotFound);
        await _fixture.Shifts.DidNotReceiveWithAnyArgs().AddAsync(default!, Ct);
    }

    [Fact]
    public async Task ARemovedUnitIsRefused()
    {
        await _fixture.Units.ApplyAsync(State(SportUnit()), Ct);
        await _fixture.Units.RemoveAsync(new(Sport, Org, PathOf(Root, Department, Sport)), Ct);

        (await Add(Sport)).Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task AMovedSectionsShiftGoesToItsUnitByDefault()
    {
        await _fixture.Units.ApplyAsync(State(SportUnit()), Ct);
        SectionMovedTo(Sport);

        (await Add(null)).Value.UnitId.ShouldBe(Sport);
    }

    [Fact]
    public async Task AMovedSectionsShiftCannotNameAnotherUnit()
    {
        await _fixture.Units.ApplyAsync(State(SportUnit()), Ct);
        await _fixture.Units.ApplyAsync(State(SeoUnit()), Ct);
        SectionMovedTo(Sport);

        (await Add(Seo)).Status.ShouldBe(ResultStatus.Invalid);
    }

    [Fact]
    public async Task AnUpdateGivesAShiftWithoutAUnitItsUnitButNeverMovesOne()
    {
        await _fixture.Units.ApplyAsync(State(SportUnit()), Ct);
        await _fixture.Units.ApplyAsync(State(SeoUnit()), Ct);
        var shift = ShiftBuilder.Planned(_fixture.Clock.Now.AddHours(1));
        _fixture.Stored(shift);
        var update = new UpdateShiftHandler(_fixture.Changes, _fixture.ShiftUnits, _fixture.Rota, _fixture.Authority, _fixture.Overlaps, _fixture.Followers, _fixture.Notices);
        UpdateShiftCommand Command(Guid unitId) =>
            new(shift.Id, shift.SectionId!.Value, shift.StartsAt, shift.EndsAt, [new RotaEntry("m", "manager")], unitId);

        (await update.Handle(Command(Sport), Ct)).Value.UnitId.ShouldBe(Sport);
        (await update.Handle(Command(Seo), Ct)).Status.ShouldBe(ResultStatus.Conflict);
        shift.UnitId.ShouldBe(Sport);
    }

    private Task<Result<ShiftDto>> AddForUnit(Guid? unitId) => _add.Handle(new AddShiftCommand(null, _fixture.Clock.Now.AddHours(1),
        _fixture.Clock.Now.AddHours(9), [new RotaEntry("m", "manager")], unitId), Ct).AsTask();

    [Fact]
    public async Task AShiftIsPlannedForAUnitAlone()
    {
        await _fixture.Units.ApplyAsync(State(SportUnit()), Ct);

        var result = await AddForUnit(Sport);

        result.IsSuccess.ShouldBeTrue();
        result.Value.UnitId.ShouldBe(Sport);
        result.Value.SectionId.ShouldBeNull();
    }

    [Fact]
    public async Task AShiftForAUnitTakesTheSectionThatMovedThere()
    {
        await _fixture.Units.ApplyAsync(State(SportUnit()), Ct);
        _fixture.Moved.ListAsync(Arg.Any<ISpecification<SectionUnitMap>>(), Arg.Any<CancellationToken>())
            .Returns([new SectionUnitMap(1, Sport, _fixture.Clock.Now, "admin-1")]);

        (await AddForUnit(Sport)).Value.SectionId.ShouldBe(1);
    }

    [Fact]
    public async Task AShiftWithNeitherSectionNorUnitIsRefused()
    {
        (await AddForUnit(null)).Status.ShouldBe(ResultStatus.Invalid);
        await _fixture.Shifts.DidNotReceiveWithAnyArgs().AddAsync(default!, Ct);
    }

    [Fact]
    public async Task AnUpdateWithoutASectionKeepsTheShiftsSection()
    {
        var shift = ShiftBuilder.Planned(_fixture.Clock.Now.AddHours(1));
        _fixture.Stored(shift);
        var update = new UpdateShiftHandler(_fixture.Changes, _fixture.ShiftUnits, _fixture.Rota, _fixture.Authority, _fixture.Overlaps, _fixture.Followers, _fixture.Notices);

        var result = await update.Handle(new UpdateShiftCommand(shift.Id, null, shift.StartsAt, shift.EndsAt, [new RotaEntry("m", "manager")]), Ct);

        result.IsSuccess.ShouldBeTrue();
        shift.SectionId.ShouldBe(1);
    }
}
