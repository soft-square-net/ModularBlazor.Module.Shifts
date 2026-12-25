using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using soft.square.net.Module.Shifts.Components;
using soft.square.net.ModularBlazor.Abstractions.Lookups;
using soft.square.net.ModularBlazor.Abstractions.MudTail;
using soft.square.net.ModularBlazor.Abstractions.Users;

namespace soft.square.net.Module.Shifts.Tests;

/// <summary>A template's default members: the lookup offers the people of the unit and of the units below it, no one else.</summary>
public class MemberFieldTests
{
    private static readonly Guid News = Guid.Parse("0d000000-0000-0000-0000-000000000001");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Organization's people search over a fixed list, a page at a time; records what it was asked.</summary>
    private sealed class Organization(IReadOnlyList<object> people, HttpStatusCode status = HttpStatusCode.OK, bool? unitInTenant = true) : HttpMessageHandler
    {
        // unitInTenant: false: the unit is above the tenant's root; null: Organization does not know it (any more).
        public List<(string Path, JsonElement Body)> Asked { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Get)
                return unitInTenant is null || status != HttpStatusCode.OK
                    ? new HttpResponseMessage(HttpStatusCode.NotFound)
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(new { id = News, inTenant = unitInTenant }) };
            var body = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            Asked.Add((request.RequestUri!.AbsolutePath, body));
            var skip = body.GetProperty("skip").GetInt32();
            var take = body.GetProperty("take").GetInt32();
            if (unitInTenant != true && body.GetProperty("unitId").ValueKind != JsonValueKind.Null)
                return new HttpResponseMessage(HttpStatusCode.NotFound);
            return new HttpResponseMessage(status)
            {
                Content = JsonContent.Create(new { items = people.Skip(skip).Take(take), hasMore = people.Count > skip + take, emailsIncluded = false })
            };
        }

        public HttpClient Client => new(this) { BaseAddress = new Uri("https://gateway.test/") };
    }

    private static object Person(string id, string status = "Active", string? email = null) =>
        new { userId = id, displayName = $"Name {id}", email, status, unitId = News, unitNameEn = "News", unitNameAr = "الأخبار" };

    private static Task<LookupPage> Search(Organization organization, LookupQuery query, bool arabic = false) =>
        UnitPeople.SearchAsync(organization.Client, News, query, arabic, "Suspended", Ct);

    [Theory]
    [InlineData(null, null)]
    [InlineData("  ", null)]
    [InlineData(" mona ", "mona")]
    public async Task The_search_is_for_the_unit_and_the_units_below_it(string? typed, string? sent)
    {
        var organization = new Organization([Person("a")]);

        var page = await Search(organization, new LookupQuery { Q = typed });

        var (path, body) = organization.Asked.ShouldHaveSingleItem();
        path.ShouldBe("/api/organization/local/people/search");
        body.GetProperty("unitId").GetGuid().ShouldBe(News);
        body.GetProperty("includeSubUnits").GetBoolean().ShouldBeTrue();
        body.GetProperty("q").GetString().ShouldBe(sent);
        page.Items.Single().Key.ShouldBe("a");
        page.HasMore.ShouldBeFalse();
    }

    [Fact]
    public async Task A_person_shows_their_unit_in_the_pages_language()
    {
        var organization = new Organization([Person("a", "Suspended", "a@x.test")]);

        (await Search(organization, new LookupQuery())).Items.Single().Extra!["detail"].ShouldBe("News · a@x.test · Suspended");
        (await Search(organization, new LookupQuery(), arabic: true)).Items.Single().Extra!["detail"].ShouldBe("الأخبار · a@x.test · Suspended");
    }

    [Fact]
    public async Task People_without_an_account_are_left_out_and_paging_skips_and_repeats_nobody()
    {
        // 120 people; every third has no account here, so 80 can be picked.
        var organization = new Organization([.. Enumerable.Range(0, 120).Select(i => Person($"p{i:000}", i % 3 == 0 ? "NoAccount" : "Active"))]);
        var shown = new List<string>();
        LookupPage page;

        do
        {
            page = await Search(organization, new LookupQuery { Skip = shown.Count, Take = 20 });
            shown.AddRange(page.Items.Select(i => i.Key));
        } while (page.HasMore);

        shown.ShouldBe(Enumerable.Range(0, 120).Where(i => i % 3 != 0).Select(i => $"p{i:000}"));
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)] // no org.read on the unit
    [InlineData(HttpStatusCode.NotFound)]  // Organization is not installed
    public async Task When_the_units_people_cannot_be_read_the_list_fails_and_offers_nobody_else(HttpStatusCode status)
    {
        await Should.ThrowAsync<HttpRequestException>(() => Search(new Organization([], status), new LookupQuery()));
    }

    [Fact]
    public async Task A_unit_above_the_tenants_root_offers_the_people_of_all_the_tenants_units()
    {
        var organization = new Organization([.. Enumerable.Range(0, 60).Select(i => Person($"p{i:00}"))], unitInTenant: false);

        var page = await Search(organization, new LookupQuery { Q = "name", Skip = 40, Take = 20 });

        page.Items.Count.ShouldBe(20);
        page.HasMore.ShouldBeFalse();
        organization.Asked.Skip(1).ShouldAllBe(a => a.Body.GetProperty("unitId").ValueKind == JsonValueKind.Null && a.Body.GetProperty("q").GetString() == "name");
    }

    [Fact]
    public async Task A_unit_organization_no_longer_has_fails_and_does_not_widen_the_list() =>
        await Should.ThrowAsync<HttpRequestException>(() => Search(new Organization([Person("a")], unitInTenant: null), new LookupQuery()));

    [Fact]
    public async Task A_saved_person_from_outside_the_unit_stays_by_name()
    {
        var html = await Render("outsider");

        html.ShouldContain("Mona Ali");
        html.ShouldContain("Change");
        html.ShouldNotContain("mud-lookup-autocomplete");
    }

    [Fact]
    public async Task An_empty_row_shows_the_lookup_and_no_tenant_wide_picker()
    {
        var html = await Render(null);

        html.ShouldContain("mud-lookup-autocomplete");
        html.ShouldNotContain("Browse");
    }

    private static async Task<string> Render(string? value)
    {
        var users = Substitute.For<IUserSearchService>();
        users.ResolveAsync(Arg.Any<IEnumerable<string?>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<string, UserItem> { ["outsider"] = new("outsider", "Mona Ali") });
        var l = Substitute.For<IStringLocalizer>();
        l[Arg.Any<string>()].Returns(c => new LocalizedString((string)c[0], (string)c[0]));
        l[Arg.Any<string>(), Arg.Any<object[]>()].Returns(c => new LocalizedString((string)c[0], string.Format((string)c[0], (object[])c[1])));
        var texts = Substitute.For<IStringLocalizerFactory>();
        texts.Create(Arg.Any<Type>()).Returns(l);
        await using var services = new ServiceCollection()
            .AddSingleton(users).AddSingleton(texts)
            .AddSingleton(Substitute.For<IHttpClientFactory>()).AddSingleton(Substitute.For<ILookupService>())
            .AddSingleton(new MudTailRuntime(Substitute.For<IJSRuntime>()))
            .BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, NullLoggerFactory.Instance);
        return await renderer.Dispatcher.InvokeAsync(async () => (await renderer.RenderComponentAsync<MemberField>(ParameterView.FromDictionary(
            new Dictionary<string, object?> { ["Label"] = "Member 1", ["UnitId"] = News, ["Value"] = value }))).ToHtmlString());
    }
}
