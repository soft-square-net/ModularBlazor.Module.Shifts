using System.Net.Http.Json;
using soft.square.net.ModularBlazor.Abstractions.Lookups;

namespace soft.square.net.Module.Shifts.Model;

/// <summary>
/// The people of a unit and of every unit below it, from the Organization module
/// (<c>POST /api/organization/local/people/search</c>, which needs <c>org.read</c> on the unit or above it). A failure is
/// an <see cref="HttpRequestException"/>, which the lookup shows as "Could not load the list": the tenant's other
/// members are never offered instead.
/// </summary>
public static class UnitPeople
{
    public const string Route = "api/organization/local/people/search";

    private const string NoAccount = "NoAccount";
    private const string Suspended = "Suspended";
    private const int MaxTake = 50;         // the endpoint's own limits
    private const int MaxQueryLength = 100;

    private sealed record Request(string? Q, Guid UnitId, bool IncludeSubUnits, int Skip, int Take);

    private sealed record Person(string UserId, string DisplayName, string? Email, string Status, string? UnitNameEn, string? UnitNameAr);

    private sealed record Page(IReadOnlyList<Person> Items, bool HasMore);

    /// <summary>
    /// One page for the lookup. People of the org without an account in this tenant cannot be on a rota, so they are left
    /// out; the lookup counts only the people it was given, so the pages are read from the start and counted the same way.
    /// </summary>
    public static async Task<LookupPage> SearchAsync(HttpClient http, Guid unitId, LookupQuery query, bool arabic, string suspended, CancellationToken ct)
    {
        var q = query.Q?.Trim();
        q = string.IsNullOrEmpty(q) ? null : q.Length > MaxQueryLength ? q[..MaxQueryLength] : q;

        var wanted = query.Skip + query.Take;
        var found = new List<Person>();
        var read = 0;
        var more = true;
        while (more && found.Count <= wanted) // one more than asked tells whether another page follows
        {
            using var response = await http.PostAsJsonAsync(Route, new Request(q, unitId, true, read, MaxTake), ct);
            response.EnsureSuccessStatusCode();
            var page = await response.Content.ReadFromJsonAsync<Page>(ct);
            if (page is null || page.Items.Count == 0) break;
            read += page.Items.Count;
            more = page.HasMore;
            found.AddRange(page.Items.Where(p => p.Status != NoAccount));
        }
        return new LookupPage([.. found.Skip(query.Skip).Take(query.Take).Select(p => Item(p, arabic, suspended))], found.Count > wanted);
    }

    /// <summary>A person with, as the second line, the unit they belong to, their address (when the user may see it) and a suspended mark.</summary>
    private static LookupItem Item(Person person, bool arabic, string suspended)
    {
        var unit = arabic && !string.IsNullOrWhiteSpace(person.UnitNameAr) ? person.UnitNameAr : person.UnitNameEn;
        var detail = string.Join(" · ", new[] { unit, person.Email, person.Status == Suspended ? suspended : null }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return new LookupItem(person.UserId, person.DisplayName)
        {
            Extra = detail.Length == 0 ? null : new Dictionary<string, string?> { ["detail"] = detail }
        };
    }
}
