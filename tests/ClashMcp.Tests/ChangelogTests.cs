using System.Text.Json;
using ClashMcp.Core;

namespace ClashMcp.Tests;

/// <summary>The list of what is new: read from CHANGELOG.md inside the library, kept up to date with the version.</summary>
public class ChangelogTests
{
    const string Sample =
        "# Novità\n\nIntro.\n\n" +
        "## 1.0.0 - 10/01/2027\n\n- Uno.\n- Due, che va\n  a capo.\n\n" +
        "## 1.0.0-beta.10 - 05/01/2027\n\n- Tre.\n\n" +
        "## 1.0.0-beta.9 - 01/01/2027\n\n- Quattro.\n\n" +
        "## Note\n\n- Non e' una versione.\n";

    static JsonElement Shape(object value) => JsonDocument.Parse(JsonSerializer.Serialize(value)).RootElement;

    [Fact]
    public void Sample_is_read_in_order_with_wrapped_points()
    {
        IReadOnlyList<Release> r = Changelog.Parse(Sample);
        Assert.Equal(new[] { "1.0.0", "1.0.0-beta.10", "1.0.0-beta.9" }, r.Select(x => x.Version));
        Assert.Equal("10/01/2027", r[0].Date);
        Assert.Equal(new[] { "Uno.", "Due, che va a capo." }, r[0].News);
    }

    [Fact]
    public void Versions_compare_like_releases()
    {
        Assert.True(Changelog.Compare("1.0.0", "1.0.0-beta.10") > 0);
        Assert.True(Changelog.Compare("1.0.0-beta.10", "1.0.0-beta.9") > 0);
        Assert.True(Changelog.Compare("0.10.0-beta.1", "0.9.0-beta.1") > 0);
        Assert.Equal(0, Changelog.Compare("v0.9.0-beta.1", "0.9.0-beta.1"));
        Assert.Null(Changelog.Compare("ieri", "0.9.0"));
    }

    [Fact]
    public void Whats_new_gives_the_installed_version_or_everything_after_since()
    {
        IReadOnlyList<Release> r = Changelog.Parse(Sample);
        JsonElement only = Shape(Changelog.WhatsNew(null, r, "1.0.0-beta.10"));
        Assert.Equal("1.0.0-beta.10", only.GetProperty("releases")[0].GetProperty("version").GetString());
        Assert.Equal(1, only.GetProperty("releases").GetArrayLength());

        JsonElement since = Shape(Changelog.WhatsNew("1.0.0-beta.9", r, "1.0.0"));
        Assert.Equal(new[] { "1.0.0", "1.0.0-beta.10" }, since.GetProperty("releases").EnumerateArray().Select(x => x.GetProperty("version").GetString()));

        // Versions after the installed one are not offered.
        JsonElement older = Shape(Changelog.WhatsNew("1.0.0-beta.9", r, "1.0.0-beta.10"));
        Assert.Equal(1, older.GetProperty("releases").GetArrayLength());

        JsonElement none = Shape(Changelog.WhatsNew("1.0.0", r, "1.0.0"));
        Assert.Equal(0, none.GetProperty("releases").GetArrayLength());
        Assert.Contains("Nothing is newer", none.GetProperty("note").GetString());

        JsonElement bad = Shape(Changelog.WhatsNew("ieri", r, "1.0.0"));
        Assert.Equal(1, bad.GetProperty("releases").GetArrayLength());
        Assert.NotNull(bad.GetProperty("note").GetString());
    }

    [Fact]
    public void Built_in_list_starts_with_this_version_and_every_version_has_news()
    {
        Assert.NotEmpty(Changelog.All);
        Assert.Equal(BuildInfo.Version, Changelog.All[0].Version);
        Assert.All(Changelog.All, r => Assert.NotEmpty(r.News));
        // Most recent first, no version twice.
        for (int i = 1; i < Changelog.All.Count; i++)
            Assert.True(Changelog.Compare(Changelog.All[i - 1].Version, Changelog.All[i].Version) > 0, Changelog.All[i].Version);
    }

    [Fact]
    public void Router_answers_fixed_text_with_no_Revit_open()
    {
        bool sent = false;
        var router = new SessionRouter((pipe, tool, args, progress) => { sent = true; return new ToolAnswer("{}"); });
        using JsonDocument args = JsonDocument.Parse("{}");
        JsonElement news = JsonDocument.Parse(router.Call("whats_new", args.RootElement, null).Json).RootElement;
        Assert.Equal(BuildInfo.Version, news.GetProperty("installed").GetString());
        JsonElement can = JsonDocument.Parse(router.Call("what_can_you_do", args.RootElement, null).Json).RootElement;
        Assert.True(can.GetProperty("abilities").GetArrayLength() > 0);
        Assert.False(sent);
    }
}
