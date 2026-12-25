using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Localization;
using soft.square.net.ModularBlazor.Abstractions.Users;

namespace soft.square.net.Module.Shifts.Tests;

/// <summary>
/// People by name, never by raw id: pages label user ids with the Platform's names (IUserNameService), and the forms
/// pick people with the Platform's UserField, or, for a template, with a field that offers its unit's people only.
/// </summary>
public partial class UserNamesTests
{
    private sealed class Page : ShiftsPageBase
    {
        public Page(IUserNameService names, string? me)
        {
            var texts = Substitute.For<IStringLocalizerFactory>();
            var l = Substitute.For<IStringLocalizer>();
            l[Arg.Any<string>()].Returns(c => new LocalizedString((string)c[0], (string)c[0]));
            l[Arg.Any<string>(), Arg.Any<object[]>()].Returns(c =>
                new LocalizedString((string)c[0], string.Format((string)c[0], (object[])c[1])));
            texts.Create(Arg.Any<Type>()).Returns(l);
            Texts = texts;
            Set("UserNames", names);
            Set("Me", me);
        }

        private void Set(string name, object? value) =>
            typeof(ShiftsPageBase).GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
                .SetValue(this, value);

        public Task Load(params string?[] ids) => LoadNamesAsync(ids);
        public string Label(string? id) => Who(id);
    }

    private static IUserNameService Names(Dictionary<string, string> known, List<string[]>? calls = null)
    {
        var names = Substitute.For<IUserNameService>();
        names.ResolveAsync(Arg.Any<IEnumerable<string?>>(), Arg.Any<CancellationToken>()).Returns(c =>
        {
            var asked = ((IEnumerable<string?>)c[0]).OfType<string>().ToArray();
            calls?.Add(asked);
            return (IReadOnlyDictionary<string, string>)asked.Where(known.ContainsKey).ToDictionary(id => id, id => known[id]);
        });
        return names;
    }

    [Fact]
    public async Task Members_show_by_name_and_the_signed_in_user_as_you()
    {
        var page = new Page(Names(new() { ["u-1"] = "Mona Ali", ["me"] = "Sami" }), me: "me");

        await page.Load("u-1", "me");

        page.Label("u-1").ShouldBe("Mona Ali");
        page.Label("me").ShouldBe("Sami (you)");
        page.Label(null).ShouldBe("");
        page.Label("shifts:clock").ShouldBe("the shift clock");
    }

    [Fact]
    public async Task An_id_that_is_not_a_member_shows_as_an_unknown_user_never_the_whole_id()
    {
        var page = new Page(Names([]), me: "me");

        await page.Load("0f8fad5b-d9cb-469f-a165-70867728950e", "me");

        page.Label("0f8fad5b-d9cb-469f-a165-70867728950e").ShouldBe($"unknown user ({(char)0x2066}0f8fad5b…{(char)0x2069})");
        page.Label("me").ShouldBe("you");
    }

    [Fact]
    public async Task Names_are_asked_once_per_id_and_never_for_the_clock()
    {
        var calls = new List<string[]>();
        var page = new Page(Names(new() { ["u-1"] = "Mona Ali" }, calls), me: null);

        await page.Load("u-1", "u-1", null, "shifts:clock", " ");
        await page.Load("u-1");

        calls.ShouldHaveSingleItem().ShouldBe(["u-1"]);
    }

    [Fact]
    public void The_shift_form_picks_people_with_the_user_field_in_the_unit()
    {
        var text = File.ReadAllText(Path.Combine(ModuleDir(), "Components/ShiftEditor.razor"));

        text.ShouldNotContain("@bind=\"row.UserId\"");
        UserFieldTag().Match(text).Value.ShouldContain("UnitId=\"@Form.UnitId");
    }

    [Fact]
    public void The_template_form_offers_only_its_units_people()
    {
        var text = File.ReadAllText(Path.Combine(ModuleDir(), "Pages/Templates.razor"));

        text.ShouldNotContain("<UserField"); // it searches the whole tenant
        text.ShouldContain("<MemberField ");
        text.ShouldContain("UnitId=\"_form.UnitId\"");
    }

    [GeneratedRegex(@"<UserField\b.*?/>", RegexOptions.Singleline)]
    private static partial Regex UserFieldTag();

    private static string ModuleDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "ModularBlazor.Module.Shifts.slnx")))
                return Path.Combine(dir.FullName, "src", "Module.Shifts");
        throw new InvalidOperationException("The repository root was not found.");
    }
}
