using soft.square.net.WebApi.Modules.Shifts.Core.RoleAggregate;
using soft.square.net.WebApi.Modules.Shifts.Core.RoleAggregate.Specifications;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Roles;

/// <summary>
/// The tenant-wide role definitions every tenant starts with: the three roles the rota had before roles became data,
/// with the same content permissions. The permission names belong to the content module (its ContentPermissions); they
/// are plain strings, so neither module references the other. They are seeded once per tenant (when it has no role
/// definitions at all, see <see cref="SeedShiftRoles"/>); after that they are ordinary rows an admin may change.
/// All three hold <c>content.richtext.full</c>; the <c>RichTextRoleDefaults</c> migration added it once to tenants
/// seeded earlier whose tenant-wide roles were still unchanged.
/// </summary>
public static class DefaultShiftRoles
{
    public const string Manager = "manager";
    public const string Desk = "desk";
    public const string Editor = "editor";

    /// <summary>The role the newsroom workflows hand content tasks to (its Content role).</summary>
    public const string Writer = "writer";

    /// <summary>The role the newsroom workflows ask to review a post: their "Assign a reviewer" step looks for this key.</summary>
    public const string Reviewer = "reviewer";

    /// <summary>The two keys the shipped newsroom workflows look up. Without them nothing is assigned and the run only waits.</summary>
    public static readonly string[] WorkflowKeys = [Writer, Reviewer];

    public static IReadOnlyList<ShiftRoleDefinition> Create() =>
    [
        ShiftRoleDefinition.Create(Manager, "Manager", "مدير الوردية", ["content.accept", "content.assign", "content.transfer", "content.return", "content.richtext.full"], isLead: true, null),
        ShiftRoleDefinition.Create(Desk, "Desk", "الديسك", ["content.publish", "content.publish-override", "content.return", "content.richtext.full"], isLead: false, null),
        ShiftRoleDefinition.Create(Editor, "Editor", "محرر", ["content.review", "content.richtext.full"], isLead: false, null),
        ..CreateWorkflowRoles()
    ];

    /// <summary>The writer and the reviewer, the roles the shipped newsroom workflows look up by key.</summary>
    public static IReadOnlyList<ShiftRoleDefinition> CreateWorkflowRoles() =>
    [
        ShiftRoleDefinition.Create(Writer, "Writer", "كاتب", ["content.author"], isLead: false, null),
        ShiftRoleDefinition.Create(Reviewer, "Reviewer", "مراجع", ["content.review", "content.richtext.full"], isLead: false, null)
    ];
}

/// <summary>
/// Seeds <see cref="DefaultShiftRoles"/> into a tenant that has no role definitions yet (at tenant start). A tenant that
/// already has roles gets only the tenant-wide <c>writer</c> and <c>reviewer</c> it lacks: the shipped newsroom workflows
/// look those two keys up, and without them they assign nothing and only wait.
/// </summary>
public sealed class SeedShiftRoles(IRepository<ShiftRoleDefinition> roles)
{
    /// <summary>True when the defaults were added.</summary>
    public async Task<bool> SeedAsync(CancellationToken ct)
    {
        if (!await roles.AnyAsync(ct))
        {
            await roles.AddRangeAsync(DefaultShiftRoles.Create(), ct);
            return true;
        }

        var tenantWide = (await roles.ListAsync(new AllRoleDefinitionsSpec(), ct) ?? [])
            .Where(r => r.UnitId is null).Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        var missing = DefaultShiftRoles.CreateWorkflowRoles().Where(r => !tenantWide.Contains(r.Key)).ToArray();
        if (missing.Length == 0) return false;
        await roles.AddRangeAsync(missing, ct);
        return true;
    }
}
