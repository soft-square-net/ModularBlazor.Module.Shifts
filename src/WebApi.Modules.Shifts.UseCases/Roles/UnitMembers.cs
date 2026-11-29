using System.Net;
using Microsoft.Extensions.Logging;
using soft.square.net.Organization.Contracts;
using soft.square.net.WebApi.Modules.Shifts.Core.UnitAggregate;
using soft.square.net.WebApi.Modules.Shifts.UseCases.Units;

namespace soft.square.net.WebApi.Modules.Shifts.UseCases.Roles;

/// <summary>
/// The sign-in subjects that may be on a unit's rota, as far as the caller may read them.
/// <paramref name="SomeUnitsAboveUnread"/>: Organization refused the caller the members of a unit above, so a person who
/// is not in <paramref name="Subjects"/> may belong there; they are refused all the same.
/// </summary>
public sealed record RotaEligibility(IReadOnlySet<string> Subjects, bool SomeUnitsAboveUnread);

/// <summary>
/// Who may be on a unit's rota (decision D6): the people with a membership of the unit or of one of its ancestors
/// (Organization's <c>MembersOf</c>, read as the caller), active at the shift's start, that have a sign-in identity (a
/// token subject: the rota's user ids are subjects). Lending people between units comes later.
/// <para>Organization wants <c>org.read</c> on the unit read or above it. A unit's own manager holds it on their unit
/// only, so the unit's own members are required (Forbidden without them), and a unit above that Organization refuses
/// adds nobody: the check never reads with more than the caller's own rights.</para>
/// </summary>
public sealed class UnitMembers(IOrganizationAccess organization, ILogger<UnitMembers> log)
{
    /// <summary>
    /// The subjects that may be on the rota of <paramref name="unit"/> at <paramref name="at"/>; Forbidden when the caller
    /// may not read the unit's own members, Unavailable when Organization cannot be read.
    /// </summary>
    public async Task<Result<RotaEligibility>> EligibleAsync(CachedUnit unit, DateTimeOffset at, CancellationToken ct)
    {
        if (!organization.Configured)
            return Result.Unavailable("Shifts:Organization:BaseUrl is not set: the module cannot read the unit's members to check the rota.");
        var directory = organization.DirectoryAsCaller();
        var subjects = new HashSet<string>(StringComparer.Ordinal);
        var unreadAbove = false;
        foreach (var id in UnitPaths.Ids(unit.Path))
        {
            if (!Guid.TryParseExact(id, "N", out var unitId)) continue;
            try
            {
                foreach (var member in await directory.MembersOfAsync(unitId, ct))
                    if (!string.IsNullOrWhiteSpace(member.Subject) && member.From <= at && (member.To is null || member.To > at))
                        subjects.Add(member.Subject);
            }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Forbidden && unitId != unit.Id)
            {
                unreadAbove = true;
            }
            catch (HttpRequestException e)
            {
                log.LogWarning(e, "Reading the members of unit {Unit} from Organization failed", unitId);
                return e.StatusCode == HttpStatusCode.Forbidden
                    ? Result.Forbidden($"You may not read the members of {unit.NameEn} in Organization. Planning its rota needs org.read on this unit or on a unit above it (an Organization position on the unit gives it).")
                    : Result.Unavailable($"The members of {unit.NameEn} could not be read from Organization{Status(e)}. Try again later.");
            }
        }
        return new RotaEligibility(subjects, unreadAbove);
    }

    private static string Status(HttpRequestException e) => e.StatusCode is { } status ? $" (it answered {(int)status})" : "";
}
