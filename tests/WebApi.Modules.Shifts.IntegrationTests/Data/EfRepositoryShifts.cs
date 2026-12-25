using soft.square.net.WebApi.Data;
using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate.Specifications;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.ShiftAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Shifts.IntegrationTests.Data;

/// <summary>The module's mappings and specifications through the platform's repository, on a real database.</summary>
public sealed class EfRepositoryShifts : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 11, 20, 9, 0, 0, TimeSpan.Zero);
    private readonly ShiftsDatabase _database = new();
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _database.Dispose();

    private async Task<(Section Section, Shift Shift)> SeedAsync(string tenant = "acme", DateTimeOffset? startsAt = null)
    {
        await using var context = _database.For(tenant);
        var section = await new EfRepository<Section>(context).AddAsync(Section.Create("Politics desk", ["politics", "economy"], 3, null), Ct);
        var shift = Shift.Create(section.Id, startsAt ?? Start, (startsAt ?? Start).AddHours(8),
            [new("manager-1", "manager", true), new("desk-1", "desk", false), new("desk-1", "editor", false)]);
        await new EfRepository<Shift>(context).AddAsync(shift, Ct);
        return (section, shift);
    }

    [Fact]
    public async Task StoresASectionWithItsCategoriesAndTenant()
    {
        var (saved, _) = await SeedAsync();

        await using var context = _database.For("acme");
        var section = await new EfRepository<Section>(context).FirstOrDefaultAsync(new SectionByIdSpec(saved.Id), Ct);

        section.ShouldNotBeNull();
        section.TenantId.ShouldBe("acme");
        section.AutoAssignDelayMinutes.ShouldBe(3);
        section.Categories.Select(c => c.CategoryId).ShouldBe(["politics", "economy"], ignoreOrder: true);
    }

    [Fact]
    public async Task StoresAShiftWithItsRotaRoleKeysAndLead()
    {
        var (_, saved) = await SeedAsync();

        await using var context = _database.For("acme");
        var shift = await new EfRepository<Shift>(context).FirstOrDefaultAsync(new ShiftByIdSpec(saved.Id), Ct);

        shift.ShouldNotBeNull();
        shift.GrantSource.ShouldBe($"shift:{saved.Id}");
        shift.Members.Select(m => (m.UserId, m.RoleKey, m.IsLead)).ShouldBe(
            [("manager-1", "manager", true), ("desk-1", "desk", false), ("desk-1", "editor", false)], ignoreOrder: true);
    }

    [Fact]
    public async Task AnotherTenantDoesNotSeeIt()
    {
        var (_, saved) = await SeedAsync();

        await using var other = _database.For("globex");
        (await new EfRepository<Shift>(other).FirstOrDefaultAsync(new ShiftByIdSpec(saved.Id), Ct)).ShouldBeNull();

        await using var none = _database.For(null);
        (await new EfRepository<Section>(none).CountAsync(Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task ARotaChangeAndACheckOutAreSaved()
    {
        var (_, saved) = await SeedAsync();

        await using (var context = _database.For("acme"))
        {
            var shifts = new EfRepository<Shift>(context);
            var shift = await shifts.FirstOrDefaultAsync(new ShiftByIdSpec(saved.Id), Ct);
            shift!.SetRota([new("manager-1", "manager", true), new("editor-2", "editor", false)]);
            shift.Publish();
            shift.CheckIn("editor-2", "editor-2", Start.AddMinutes(5), AttendanceThresholds.Default);
            shift.CheckOutMember("editor-2", "editor-2", Start.AddHours(2));
            shift.WriteHandover("manager-1", "All quiet.", Start.AddHours(2));
            await shifts.UpdateAsync(shift, Ct);
        }

        await using var reader = _database.For("acme");
        var reloaded = await new EfRepository<Shift>(reader).FirstOrDefaultAsync(new ShiftByIdSpec(saved.Id), Ct);
        reloaded!.Members.Select(m => m.UserId).ShouldBe(["manager-1", "editor-2"], ignoreOrder: true);
        var editor = reloaded.Members.Single(m => m.UserId == "editor-2");
        (editor.CheckedInAt, editor.CheckedInBy, editor.CheckedOutAt).ShouldBe((Start.AddMinutes(5), "editor-2", Start.AddHours(2)));
        reloaded.HandoverNote.ShouldBe("All quiet.");
    }

    [Fact]
    public async Task TheWindowAndMemberSpecsFindOverlappingShifts()
    {
        var (section, _) = await SeedAsync();
        await SeedAsync(startsAt: Start.AddDays(3));

        await using var context = _database.For("acme");
        var shifts = new EfRepository<Shift>(context);

        (await shifts.ListAsync(new ShiftsInWindowSpec(Start.AddHours(7), Start.AddHours(9)), Ct)).Count.ShouldBe(1);
        (await shifts.ListAsync(new ShiftsInWindowSpec(Start.AddHours(-1), sectionId: section.Id), Ct)).Count.ShouldBe(1);
        (await shifts.ListAsync(new MemberShiftsSpec("desk-1", Start, Start.AddDays(7)), Ct)).Count.ShouldBe(2);
        (await shifts.ListAsync(new MemberShiftsSpec("nobody", Start, Start.AddDays(7)), Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task OverdueMeansPublishedPastItsEndAndNotCheckedOut()
    {
        var (_, saved) = await SeedAsync();
        await using var context = _database.For("acme");
        var shifts = new EfRepository<Shift>(context);
        var afterEnd = Start.AddHours(9);

        (await shifts.ListAsync(new OverdueShiftsSpec(afterEnd), Ct)).ShouldBeEmpty(); // not published

        var shift = await shifts.FirstOrDefaultAsync(new ShiftByIdSpec(saved.Id), Ct);
        shift!.Publish();
        await shifts.UpdateAsync(shift, Ct);
        (await shifts.ListAsync(new OverdueShiftsSpec(afterEnd), Ct)).Select(s => s.Id).ShouldBe([saved.Id]);
        (await shifts.ListAsync(new OverdueShiftsSpec(Start.AddHours(7)), Ct)).ShouldBeEmpty(); // still running

        shift.CheckOut("workflow", afterEnd);
        await shifts.UpdateAsync(shift, Ct);
        (await shifts.ListAsync(new OverdueShiftsSpec(afterEnd), Ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task TheCrossingSpecFindsOnlyTheUnitsOpenShiftsThatReallyCross()
    {
        var (unit, other) = (Guid.NewGuid(), Guid.NewGuid());
        Shift Of(Guid u, int from, int to) => Shift.Create(null, Start.AddHours(from), Start.AddHours(to), [new("m", "manager", true)], u);
        var (before, night, ended, elsewhere) = (Of(unit, -8, 0), Of(unit, 8, 20), Of(unit, 0, 8), Of(other, 0, 8));
        ended.Publish();
        ended.CheckOut("m", Start.AddHours(1));
        await using (var context = _database.For("acme"))
            await new EfRepository<Shift>(context).AddRangeAsync([before, night, ended, elsewhere], Ct);

        await using var read = _database.For("acme");
        var shifts = new EfRepository<Shift>(read);
        async Task<int[]> Crossing(int from, int to, int except = 0) =>
            [.. (await shifts.ListAsync(new UnitShiftsCrossingSpec(unit, Start.AddHours(from), Start.AddHours(to), except), Ct)).Select(s => s.Id)];

        (await Crossing(0, 8)).ShouldBeEmpty(); // touches both neighbours; the third is checked out
        (await Crossing(-1, 9)).ShouldBe([before.Id, night.Id]);
        (await Crossing(-1, 9, except: night.Id)).ShouldBe([before.Id]);
    }
}
