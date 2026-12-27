using soft.square.net.WebApi.Modules.Shifts.Core.RoleAggregate.Specifications;
using soft.square.net.Organization.Contracts;
using soft.square.net.WebApi.Modules.Shifts.Core.RoleAggregate;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Roles;
using static soft.square.net.WebApi.Modules.Shifts.UnitTests.UseCases.Units.OrgUnits;

namespace soft.square.net.WebApi.Modules.Shifts.UnitTests.UseCases.Roles;

/// <summary>For each key, the definition nearest to the unit up its path wins; the tenant's holds where no unit overrides it.</summary>
public class RoleResolution
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ShiftRoleDefinition Desk(Guid? unitId, params string[] permissions) =>
        ShiftRoleDefinition.Create("desk", "Desk", "", permissions, false, unitId);

    [Fact]
    public void TheNearestDefinitionUpThePathWins()
    {
        var tenant = Desk(null, "content.publish");
        var department = Desk(Department, "content.publish", "content.return");
        var sport = Desk(Sport, "content.review");
        var definitions = new[] { sport, tenant, department };

        RoleSet.Resolve(definitions, UnitPaths.Ids(PathOf(Root, Department, Sport))).Find("desk").ShouldBeSameAs(sport);
        RoleSet.Resolve(definitions, UnitPaths.Ids(PathOf(Root, Department, Seo))).Find("desk").ShouldBeSameAs(department);
        RoleSet.Resolve(definitions, UnitPaths.Ids(PathOf(Root, OtherDepartment))).Find("desk").ShouldBeSameAs(tenant);
        RoleSet.Resolve(definitions, []).Find("desk").ShouldBeSameAs(tenant); // a shift with no unit
    }

    [Fact]
    public void AUnitsOwnRoleHoldsOnlyThereAndBelow()
    {
        var photo = ShiftRoleDefinition.Create("photo-editor", "Photo editor", "", ["content.review"], false, Department);

        RoleSet.Resolve([photo], UnitPaths.Ids(PathOf(Root, Department, Sport))).Find("photo-editor").ShouldBeSameAs(photo);
        RoleSet.Resolve([photo], UnitPaths.Ids(PathOf(Root, OtherDepartment))).Find("photo-editor").ShouldBeNull();
        RoleSet.Resolve([photo], []).Find("photo-editor").ShouldBeNull();
    }

    [Fact]
    public async Task ShiftRolesResolvesThroughTheUnitCache()
    {
        var fixture = new ShiftsFixture("admin-1");
        await fixture.Units.ApplyAsync(State(DepartmentUnit()), Ct);
        await fixture.Units.ApplyAsync(State(SportUnit()), Ct);
        fixture.RoleRows.Add(Desk(Department, "content.review"));

        (await fixture.Roles.ForUnitAsync(Sport, Ct)).PermissionsOf("desk").ShouldBe(["content.review"]);
        (await fixture.Roles.ForUnitAsync(null, Ct)).PermissionsOf("desk").ShouldBe(["content.publish", "content.publish-override", "content.return", "content.richtext.full"]);
        (await fixture.Roles.ForUnitAsync(Guid.NewGuid(), Ct)).PermissionsOf("desk").ShouldBe(["content.publish", "content.publish-override", "content.return", "content.richtext.full"]); // not cached
        (await fixture.Roles.ForUnitAsync(null, Ct)).PermissionsOf("gone").ShouldBeEmpty();
    }

    [Fact]
    public void KeysAreSlugs()
    {
        ShiftRoleDefinition.Create(" Photo-Editor ", "Photo editor", "", [], false, null).Key.ShouldBe("photo-editor");
        Should.Throw<DomainException>(() => ShiftRoleDefinition.Create("1st", "x", "", [], false, null));
        Should.Throw<DomainException>(() => ShiftRoleDefinition.Create("a b", "x", "", [], false, null));
        Should.Throw<DomainException>(() => ShiftRoleDefinition.Create("desk", " ", "", [], false, null));
        ShiftRoleDefinition.Create("desk", "Desk", "", [], false, null).NameAr.ShouldBe("Desk"); // falls back to the English name
    }

    [Fact]
    public async Task TheDefaultsAreSeededOnceIntoATenantWithNoRoles()
    {
        var repository = Substitute.For<IRepository<ShiftRoleDefinition>>();
        var seed = new SeedShiftRoles(repository);

        (await seed.SeedAsync(Ct)).ShouldBeTrue();
        var added = (IEnumerable<ShiftRoleDefinition>)repository.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(repository.AddRangeAsync)).GetArguments()[0]!;
        added.Select(d => (d.Key, d.IsLead, d.UnitId)).ShouldBe([("manager", true, null), ("desk", false, null), ("editor", false, null), ("writer", false, null), ("reviewer", false, null)]);

        repository.ClearReceivedCalls();
        repository.AnyAsync(Arg.Any<CancellationToken>()).Returns(true);
        repository.ListAsync(Arg.Any<AllRoleDefinitionsSpec>(), Arg.Any<CancellationToken>()).Returns([.. DefaultShiftRoles.Create()]);
        (await seed.SeedAsync(Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task ATenantWithRolesGetsOnlyTheWriterAndReviewerItLacks()
    {
        var repository = Substitute.For<IRepository<ShiftRoleDefinition>>();
        var seed = new SeedShiftRoles(repository);
        repository.AnyAsync(Arg.Any<CancellationToken>()).Returns(true);
        // An older tenant: the three first roles, plus a writer of one unit only (that does not count as tenant-wide).
        List<ShiftRoleDefinition> old =
        [
            .. DefaultShiftRoles.Create().Where(r => r.Key is "manager" or "desk" or "editor"),
            ShiftRoleDefinition.Create("writer", "Writer", "", ["content.author"], false, Guid.NewGuid()),
        ];
        repository.ListAsync(Arg.Any<AllRoleDefinitionsSpec>(), Arg.Any<CancellationToken>()).Returns(old);

        (await seed.SeedAsync(Ct)).ShouldBeTrue();
        var added = (IEnumerable<ShiftRoleDefinition>)repository.ReceivedCalls().Single(c => c.GetMethodInfo().Name == nameof(repository.AddRangeAsync)).GetArguments()[0]!;
        added.Select(d => (d.Key, d.UnitId)).ShouldBe([("writer", (Guid?)null), ("reviewer", (Guid?)null)]);
        added.Single(d => d.Key == "reviewer").Permissions.ShouldContain("content.review");
    }

    [Fact]
    public void TheSeededRolesHaveTheirContentPermissions()
    {
        var roles = DefaultShiftRoles.Create().ToDictionary(r => r.Key);

        roles["manager"].Permissions.ShouldBe(["content.accept", "content.assign", "content.return", "content.richtext.full", "content.transfer"]);
        roles["desk"].Permissions.ShouldBe(["content.publish", "content.publish-override", "content.return", "content.richtext.full"]);
        roles["editor"].Permissions.ShouldBe(["content.review", "content.richtext.full"]);
        roles["writer"].Permissions.ShouldBe(["content.author"]);
        roles["reviewer"].Permissions.ShouldBe(["content.review", "content.richtext.full"]);
        roles.Values.Count(r => r.IsLead).ShouldBe(1);
    }
}
