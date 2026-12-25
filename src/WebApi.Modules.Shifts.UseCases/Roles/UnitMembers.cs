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
/// Who may be on a unit's rota (decision D6): the people with a membership of the unit, of a unit above it or of a unit below it
/// (Organization's <c>MembersOf</c>, read as the caller), active at the shift's start, that have a sign-in identity (a
/// token subject: the rota's user ids are subjects). Lending people between other units comes later.
/// <para>Organization wants <c>org.read</c> on the unit read or above it. A unit's own manager holds it on their unit
/// only, so the unit's own members are required (Forbidden without them), and a unit above that Organization refuses
/// adds nobody: the check never reads with more than the caller's own rights. The units below are read only while someone
/// asked about is not found yet, since a unit high in the tree has many of them.</para>
/// </summary>
public sealed class UnitMembers(IOrganizationAccess organization, UnitCache units, ILogger<UnitMembers> log)
{
    /// <summary>
    /// The subjects that may be on the rota of <paramref name="unit"/> at <paramref name="at"/>, complete as far as
    /// <paramref name="asked"/> goes (others below the unit may be missing); Forbidden when the caller
    /// may not read the unit's own members, Unavailable when Organization cannot be read.
    /// </summary>
    public async Task<Result<RotaEligibility>> EligibleAsync(CachedUnit unit, IEnumerable<string> asked, DateTimeOffset at, CancellationToken ct)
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
                await AddMembersAsync(unitId);
            }
            catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.Forbidden && unitId != unit.Id)
            {
                unreadAbove = true;
            }
            catch (HttpRequestException e)
            {
                return e.StatusCode == HttpStatusCode.Forbidden
                    ? Result.Forbidden($"You may not read the members of {unit.NameEn} in Organization. Planning its rota needs org.read on this unit or on a unit above it (an Organization position on the unit gives it).")
                    : Unreadable(e, unitId);
            }
        }

        var missing = asked.Where(s => !subjects.Contains(s)).ToHashSet(StringComparer.Ordinal);
        if (missing.Count == 0) return new RotaEligibility(subjects, unreadAbove);
        foreach (var below in await units.BelowAsync(unit, ct))
        {
            try
            {
                await AddMembersAsync(below.Id);
            }
            catch (HttpRequestException e) when (e.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
            {
                continue; // not the caller's to read, or gone from Organization since the cache last heard: it adds nobody
            }
            catch (HttpRequestException e)
            {
                return Unreadable(e, below.Id);
            }
            missing.ExceptWith(subjects);
            if (missing.Count == 0) break;
        }
        return new RotaEligibility(subjects, unreadAbove);

        async Task AddMembersAsync(Guid unitId)
        {
            foreach (var member in await directory.MembersOfAsync(unitId, ct))
                if (!string.IsNullOrWhiteSpace(member.Subject) && member.From <= at && (member.To is null || member.To > at))
                    subjects.Add(member.Subject);
        }

        Result<RotaEligibility> Unreadable(HttpRequestException e, Guid unitId)
        {
            log.LogWarning(e, "Reading the members of unit {Unit} from Organization failed", unitId);
            return Result.Unavailable($"The members of {unit.NameEn} could not be read from Organization{Status(e)}. Try again later.");
        }
    }

    private static string Status(HttpRequestException e) => e.StatusCode is { } status ? $" (it answered {(int)status})" : "";
}
