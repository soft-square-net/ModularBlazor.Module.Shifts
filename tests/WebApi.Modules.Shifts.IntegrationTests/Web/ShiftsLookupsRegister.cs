using System.Linq.Expressions;
using soft.square.net.WebApi.Contracts.Lookups;
using soft.square.net.WebApi.Modules.Shifts.Core.RoleAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.SectionAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.TemplateAggregate;
using soft.square.net.WebApi.Modules.Shifts.UseCases;
using soft.square.net.WebApi.Modules.Shifts.Web;

namespace soft.square.net.WebApi.Modules.Shifts.IntegrationTests.Web;

/// <summary>
/// What Shifts declares in its lookups (<c>shifts.sections</c>, <c>.departments</c>, <c>.roles</c>, <c>.templates</c>),
/// and that their expressions read the right fields. The host's engine (search, paging, keys, the permission check) is
/// the platform's and is tested there.
/// </summary>
public sealed class ShiftsLookupsRegister
{
    private readonly Recorder _lookups = new();

    public ShiftsLookupsRegister() => new ShiftsLookups().Register(_lookups);

    private Definition Named(string name) => _lookups.Definitions.Single(d => d.Name == name);

    [Fact]
    public void DeclaresTheFourLookups() =>
        _lookups.Definitions.Select(d => d.Name).ShouldBe(["sections", "departments", "roles", "templates"]);

    [Fact]
    public void EveryLookupNeedsTheModulesReadPermission()
    {
        // The sections are internal: a signed-in user of another module does not see them without shifts.view.
        _lookups.Definitions.ShouldAllBe(d => d.Permission == ShiftPermissions.View);
        // The manifest declares it (ShiftsModule's Permissions = ShiftPermissions.All).
        ShiftPermissions.All.Select(p => p.Name).ShouldContain(ShiftPermissions.View);
    }

    [Fact]
    public void SectionsListEveryKindAndDepartmentsOnlyTheDepartments()
    {
        var sections = Named("sections");
        sections.Entity.ShouldBe(typeof(Section));
        sections.SearchOn.ShouldBe(["Name"]);
        sections.Filters.ShouldBe([("Kind", null)]);
        sections.Columns.ShouldBe(["Kind"]);
        sections.Where.ShouldBeNull();

        var departments = Named("departments");
        var desk = Section.Create("Sports desk", ["sports"], null, null);
        var multimedia = Section.CreateDepartment("Multimedia");
        departments.Where!.Compile().DynamicInvoke(desk).ShouldBe(false);
        departments.Where!.Compile().DynamicInvoke(multimedia).ShouldBe(true);
        departments.Text!.Compile().DynamicInvoke(multimedia).ShouldBe("Multimedia");
        // A section has one name: no Arabic text to give.
        departments.Cultures.ShouldBeEmpty();
    }

    [Fact]
    public void RolesAreKeyedByTheRoleKeyWithEnglishAndArabicNames()
    {
        var roles = Named("roles");
        roles.Entity.ShouldBe(typeof(ShiftRoleDefinition));
        roles.SearchOn.ShouldBe(["NameEn", "NameAr", "Key"]);
        roles.Filters.ShouldBe([("IsLead", null)]);
        roles.Columns.ShouldBe(["IsLead"]);
        roles.Label.ShouldBe("Shift roles");

        var manager = ShiftRoleDefinition.Create("manager", "Manager", "مدير", ["content.publish"], isLead: true, unitId: null);
        roles.Key!.Compile().DynamicInvoke(manager).ShouldBe("manager");
        roles.Text!.Compile().DynamicInvoke(manager).ShouldBe("Manager");
        roles.Cultures.Keys.ShouldBe(["ar"]);
        roles.Cultures["ar"].Compile().DynamicInvoke(manager).ShouldBe("مدير");
        roles.Order!.Compile().DynamicInvoke(manager).ShouldBe("manager");
    }

    [Fact]
    public void RolesListTheTenantWideDefinitionsOnly()
    {
        // A unit's definition overrides a key further down the tree: one item per key, the tenant's.
        var roles = Named("roles");
        var tenant = ShiftRoleDefinition.Create("desk", "Desk", "ديسك", [], false, null);
        var unitOverride = ShiftRoleDefinition.Create("desk", "Sports desk", "ديسك الرياضة", [], false, Guid.NewGuid());

        roles.Where!.Compile().DynamicInvoke(tenant).ShouldBe(true);
        roles.Where!.Compile().DynamicInvoke(unitOverride).ShouldBe(false);
    }

    [Fact]
    public void TemplatesCascadeUnderAUnitPickedFromOrganization()
    {
        var templates = Named("templates");
        templates.Entity.ShouldBe(typeof(ShiftTemplate));
        templates.SearchOn.ShouldBe(["Name"]);
        templates.Parent.ShouldBe("UnitId");
        // A filter over keys says which lookup its values are picked from.
        templates.Filters.ShouldBe([("UnitId", ShiftsLookups.UnitsLookup)]);
        templates.Columns.ShouldBe(["UnitId", "StartLocal"]);
        templates.Where.ShouldBeNull();
        templates.Cultures.ShouldBeEmpty();

        var morning = ShiftTemplate.Create(Guid.NewGuid(), "Morning", new TimeOnly(8, 0), TimeSpan.FromHours(8), [("desk", 2)], []);
        templates.Text!.Compile().DynamicInvoke(morning).ShouldBe("Morning");
        templates.Order!.Compile().DynamicInvoke(morning).ShouldBe("Morning");
    }

    [Fact]
    public void ValueLookupsUseTheCatalogKeyShape() =>
        ShiftsLookups.UnitsLookup.ShouldBe("organization.units");

    public sealed class Definition(string name, Type entity)
    {
        public string Name { get; } = name;
        public Type Entity { get; } = entity;
        public LambdaExpression? Key { get; set; }
        public LambdaExpression? Text { get; set; }
        public Dictionary<string, LambdaExpression> Cultures { get; } = [];
        public LambdaExpression? Where { get; set; }
        public LambdaExpression? Order { get; set; }
        public string[] SearchOn { get; set; } = [];
        public string? Parent { get; set; }
        public List<(string Property, string? ValueLookup)> Filters { get; } = [];
        public string[] Columns { get; set; } = [];
        public string? Permission { get; set; }
        public string? Label { get; set; }
    }

    /// <summary>Records the builder calls (the host's builder is internal to the platform).</summary>
    private sealed class Recorder : ILookupBuilder
    {
        public List<Definition> Definitions { get; } = [];

        public ILookupDefinitionBuilder<T> For<T>(string name) where T : class
        {
            var definition = new Definition(name, typeof(T));
            Definitions.Add(definition);
            return new Builder<T>(definition);
        }
    }

    private sealed class Builder<T>(Definition d) : ILookupDefinitionBuilder<T> where T : class
    {
        public ILookupDefinitionBuilder<T> Key<TKey>(Expression<Func<T, TKey>> key) { d.Key = key; return this; }
        public ILookupDefinitionBuilder<T> Text(Expression<Func<T, string>> text) { d.Text = text; return this; }
        public ILookupDefinitionBuilder<T> Text(string culture, Expression<Func<T, string>> text) { d.Cultures[culture] = text; return this; }
        public ILookupDefinitionBuilder<T> TextField(string property) => this;
        public ILookupDefinitionBuilder<T> Render(Func<LookupItem, string> render) => this;
        public ILookupDefinitionBuilder<T> SearchOn(params string[] properties) { d.SearchOn = properties; return this; }
        public ILookupDefinitionBuilder<T> Where(Expression<Func<T, bool>> predicate) { d.Where = predicate; return this; }
        public ILookupDefinitionBuilder<T> OrderBy<TValue>(Expression<Func<T, TValue>> order, bool descending = false) { d.Order = order; return this; }
        public ILookupDefinitionBuilder<T> ParentField(string property) { d.Parent = property; return this; }
        public ILookupDefinitionBuilder<T> Hierarchy(string parentProperty, string? leafProperty = null) => this;
        public ILookupDefinitionBuilder<T> FilterOn(string property, string? label = null, string? valueLookup = null) { d.Filters.Add((property, valueLookup)); return this; }
        public ILookupDefinitionBuilder<T> Columns(params string[] properties) { d.Columns = properties; return this; }
        public ILookupDefinitionBuilder<T> Permission(string permission) { d.Permission = permission; return this; }
        public ILookupDefinitionBuilder<T> Label(string label, string? description = null) { d.Label = label; return this; }
        public ILookupDefinitionBuilder<T> Source(Func<IServiceProvider, IQueryable<T>> source) => this;
        public ILookupDefinitionBuilder<T> FieldLabel(string property, string culture, string label) => this;
        public ILookupDefinitionBuilder<T> ColumnDisplay(string property, string display) => this;
    }
}
