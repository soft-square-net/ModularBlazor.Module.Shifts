using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using soft.square.net.Module.Shifts.Components;
using soft.square.net.Module.Shifts.Model;
using soft.square.net.ModularBlazor.Abstractions;
using soft.square.net.ModularBlazor.Abstractions.Live;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.ModularBlazor.Abstractions.Users;
using soft.square.net.WebApi.Modules.Shifts.Client;

namespace soft.square.net.Module.Shifts;

/// <summary>
/// What every Shifts Management page shares: the Shifts API client on the host's "WebApi" HttpClient (the gateway,
/// with the access token), the signed-in user's id, the module's texts, the cached units as a tree, live nudges,
/// one-call-at-a-time state and readable error messages.
/// </summary>
public abstract class ShiftsPageBase : ComponentBase, IAsyncDisposable
{
    [Inject] protected IHttpClientFactory HttpClients { get; set; } = default!;
    [Inject] protected MudTailRuntime MudTail { get; set; } = default!;
    [Inject] protected NavigationManager Nav { get; set; } = default!;
    [Inject] protected IStringLocalizerFactory Texts { get; set; } = default!;
    [Inject] protected AuthenticationStateProvider Auth { get; set; } = default!;
    [Inject] private IServiceProvider Services { get; set; } = default!;
    [Inject] private IUserNameService UserNames { get; set; } = default!;

    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);

    private IStringLocalizer? _l;
    private ShiftLiveTopics? _live;

    /// <summary>This module's texts (its embedded i18n/{culture}.json); the keys are the English texts.</summary>
    protected IStringLocalizer L => _l ??= Texts.Create(typeof(ShiftsPageBase));

    /// <summary>Shifts routes (/api/shifts/...) reach the pool that runs the module through the gateway.</summary>
    protected ShiftsClient Api => new(HttpClients.CreateClient(HttpClientNames.WebApi));

    protected bool Busy { get; private set; }
    protected string? Error { get; set; }

    /// <summary>The signed-in user's id (the token's <c>sub</c>): what the rota and the API's check-out rules use.</summary>
    protected string? Me { get; private set; }

    /// <summary>The Organization units the module caches (GET /units), as a tree; empty until <see cref="LoadUnitsAsync"/>.</summary>
    protected UnitTree Units { get; private set; } = UnitTree.Empty;

    protected static bool Arabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    protected override async Task OnInitializedAsync()
    {
        var user = (await Auth.GetAuthenticationStateAsync()).User;
        Me = user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value;
    }

    protected async Task LoadUnitsAsync() => Units = UnitTree.Build(await Api.ListUnitsAsync());

    protected string UnitName(Guid? id) => Units.Find(id) is { } unit ? UnitTree.NameOf(unit, Arabic) : L["an unknown unit"];

    /// <summary>
    /// The clock a shift or the planner shows: the unit's time zone (or the nearest above it), else UTC for a unit and
    /// the browser's own zone without a unit. <c>Name</c> says which, for the page.
    /// </summary>
    protected (TimeZoneInfo Zone, string Name) ClockOf(Guid? unitId)
    {
        if (unitId is null) return (TimeZoneInfo.Local, L["your browser's time"]);
        return UnitClock(Units.TimeZoneIdOf(unitId));
    }

    /// <summary>The clock of a unit whose time zone (its own or an ancestor's) is <paramref name="id"/>.</summary>
    protected (TimeZoneInfo Zone, string Name) UnitClock(string? id)
    {
        var (zone, known) = ZoneTime.Find(id);
        if (known) return (zone, id!);
        return (zone, id is null ? L["UTC (the unit has no time zone)"] : L["UTC (this browser does not know {0})", id]);
    }

    /// <summary>The unit whose shifts the page is planning: a refusal shows the other shift's times on its clock.</summary>
    protected virtual Guid? PlannedUnit => null;

    // ───────── live ─────────

    /// <summary>The page's live subscriptions; <see cref="OnShiftChangedAsync"/> runs when a topic nudges.</summary>
    protected ShiftLiveTopics Live => _live ??= new ShiftLiveTopics(Services.GetService<ILiveChannel>(), () => InvokeAsync(OnShiftChangedAsync));

    /// <summary>A shift changed on one of the page's topics: reload, quietly.</summary>
    protected virtual Task OnShiftChangedAsync() => Task.CompletedTask;

    /// <summary>A reload nobody asked for: no busy state, and a failure leaves the page as it was.</summary>
    protected async Task QuietlyAsync(Func<Task> load)
    {
        if (Busy) return; // the running call loads the page again itself
        try { await load(); }
        catch (AccessTokenNotAvailableException ex) { ex.Redirect(); }
        catch (Exception e) when (e is ShiftsApiException or HttpRequestException) { await LoadNamesOfAsync(e); Error = Describe(e); }
        StateHasChanged();
    }

    public virtual async ValueTask DisposeAsync()
    {
        if (_live is not null) await _live.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    // ───────── calls and errors ─────────

    /// <summary>Runs one API call: busy flag, error message and toast, and <paramref name="then"/> when it succeeded.</summary>
    protected async Task<bool> RunAsync(Func<Task> call, Func<Task>? then = null, bool toast = true)
    {
        Busy = true;
        Error = null;
        StateHasChanged();
        try
        {
            await call();
        }
        catch (AccessTokenNotAvailableException ex)
        {
            ex.Redirect(); // the session ended: sign in again and come back
            return false;
        }
        catch (Exception ex)
        {
            await LoadNamesOfAsync(ex);
            Error = Describe(ex);
            if (toast) await MudTail.ToastAsync(Error, "error");
            return false;
        }
        finally
        {
            Busy = false;
            StateHasChanged();
        }

        if (then is not null) await then();
        StateHasChanged();
        return true;
    }

    protected string Describe(Exception ex) => ex switch
    {
        ShiftFormException form => L[form.Message],
        ShiftsApiException api when RotaRefusal.Of(api.StatusCode, ProblemDetail(api)) is var (text, people) => L[text, People(people)],
        ShiftsApiException api when OverlapRefusal.Of(api.StatusCode, ProblemDetail(api)) is var (id, startsAt, endsAt) =>
            L[OverlapRefusal.Text, id, Window(startsAt, endsAt, PlannedUnit)],
        ShiftsApiException api when ChildShifts.Refusal(api.StatusCode, ProblemDetail(api)) is var (child, unit, reason) =>
            OverlapRefusal.Of(api.StatusCode, reason) is var (other, startsAt, endsAt)
                ? L[ChildShifts.NotFollowedOverlap, child, UnitName(unit), other, Window(startsAt, endsAt, unit)]
                : api.StatusCode == 403 ? L[ChildShifts.NotFollowedForbidden, child, UnitName(unit)]
                : L[ChildShifts.NotFollowed, child, UnitName(unit), reason],
        ShiftsApiException { StatusCode: 400 } api when Mentions(api, "no tenant") =>
            L["400: no tenant. Shifts belong to a tenant: sign in to one (your organisation) to manage its shifts."],
        ShiftsApiException { StatusCode: 401 } => L["401: the gateway did not accept the access token. Sign in again."],
        ShiftsApiException { StatusCode: 403 } api =>
            $"403: {ProblemDetail(api) ?? L["your account lacks the shifts permission for this (shifts.view or shifts.manage in this tenant)."]}",
        ShiftsApiException { StatusCode: 404 } api => $"404: {ProblemDetail(api) ?? L["not found, or not visible to you."]}",
        ShiftsApiException { StatusCode: 409 } api => $"409: {ProblemDetail(api) ?? L["the shift does not allow this now. Reload and try again."]}",
        ShiftsApiException { StatusCode: 503 } api => $"503: {ProblemDetail(api) ?? L["Organization is not available. Try again later."]}",
        ShiftsApiException api => $"{api.StatusCode}: {ProblemDetail(api) ?? FirstLine(api.Response) ?? FirstLine(api.Message)}",
        HttpRequestException http => L["The gateway is not reachable ({0}).", http.Message],
        _ => ex.Message,
    };

    /// <summary>A shift's date and times on a unit's clock, as a left-to-right run of its own.</summary>
    private string Window(DateTimeOffset startsAt, DateTimeOffset endsAt, Guid? unitId)
    {
        var zone = ClockOf(unitId).Zone;
        return $"{LeftToRight}{ZoneTime.Date(ZoneTime.DateOf(startsAt, zone))} {ZoneTime.Range(startsAt, endsAt, zone)}{PopDirection}";
    }

    /// <summary>The names of the people a rota refusal lists, so <see cref="Describe"/> can show them (never throws).</summary>
    private async Task LoadNamesOfAsync(Exception ex)
    {
        if (ex is ShiftsApiException api && RotaRefusal.Of(api.StatusCode, ProblemDetail(api)) is { People.Length: > 0 } refusal)
        {
            try { await LoadNamesAsync(RotaRefusal.Ids(refusal.People)); }
            catch (Exception) { } // the message then shows them as unknown users
        }
    }

    /// <summary>A refusal's people by name, in the page's language.</summary>
    private string People(string people) => string.Join(Arabic ? "، " : ", ", RotaRefusal.Ids(people).Select(Who));

    /// <summary>The "detail" (else "title") of a problem-details response body, if it is one.</summary>
    protected static string? ProblemDetail(ShiftsApiException api)
    {
        if (string.IsNullOrWhiteSpace(api.Response) || !api.Response.TrimStart().StartsWith('{')) return null;
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(api.Response);
            foreach (var name in new[] { "detail", "title" })
                if (json.RootElement.TryGetProperty(name, out var value) && value.GetString() is { Length: > 0 } text)
                    return text;
        }
        catch (System.Text.Json.JsonException) { }
        return null;
    }

    private static bool Mentions(ShiftsApiException api, string word) =>
        (api.Response ?? "").Contains(word, StringComparison.OrdinalIgnoreCase);

    private static string? FirstLine(string? text)
        => string.IsNullOrWhiteSpace(text) ? null : text.Split('\n', 2)[0].Trim();

    /// <summary>
    /// Looks up the display names of these user ids (one call per page load; the host keeps answers for a few minutes),
    /// so <see cref="Who"/> can show people by name. Never throws: an id without an answer shows as an unknown user.
    /// </summary>
    protected async Task LoadNamesAsync(IEnumerable<string?> userIds)
    {
        var wanted = userIds.Where(id => !string.IsNullOrWhiteSpace(id) && id != ClockActor && !_names.ContainsKey(id!)).Distinct().ToList();
        if (wanted.Count == 0) return;
        foreach (var (id, name) in await UserNames.ResolveAsync(wanted)) _names[id] = name;
    }

    /// <summary>The actor the shift clock records for what it does by itself.</summary>
    private const string ClockActor = "shifts:clock";

    /// <summary>
    /// A person's label: their name (from <see cref="LoadNamesAsync"/>), "you" for the signed-in user, or "unknown
    /// user" with the start of the id for an id that is not (any more) a member of the tenant.
    /// </summary>
    protected string Who(string? userId) => userId switch
    {
        null => "",
        ClockActor => L["the shift clock"],
        _ when userId == Me => _names.TryGetValue(userId, out var mine) ? L["{0} (you)", mine] : L["you"],
        _ => _names.TryGetValue(userId, out var name) ? name : L["unknown user ({0})", Short(userId)]
    };

    /// <summary>A form's user id as <c>UserField</c> takes it: none for an empty row.</summary>
    protected static string? NullIfEmpty(string id) => string.IsNullOrWhiteSpace(id) ? null : id;

    private const char LeftToRight = (char)0x2066, PopDirection = (char)0x2069; // Unicode LRI and PDI

    /// <summary>The start of an id, as a left-to-right run of its own (so "…" stays after it in Arabic too).</summary>
    private static string Short(string id) => LeftToRight + (id.Length > 8 ? id[..8] + "…" : id) + PopDirection;
}
