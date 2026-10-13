using AuraBar.Core.Models;
using AuraBar.Core.Services;

namespace AuraBar.Core.Tests;

public sealed class LauncherTests
{
    private static readonly AppEntry[] Apps =
    [
        new("Visual Studio Code", "vscode"),
        new("Command Prompt", "cmd"),
        new("Control Panel", "control"),
        new("Computer Management", "compmgmt"),
        new("Google Chrome", "chrome"),
        new("Microsoft Edge", "edge"),
        new("Notepad", "notepad"),
        new("Snipping Tool", "snip"),
    ];

    private static readonly Dictionary<string, int> NoLaunches = [];

    [Fact]
    public void Prefix_beats_word_start_beats_middle_beats_scattered_letters()
    {
        var prefix = LauncherMath.Score("co", "Command Prompt");
        var wordStart = LauncherMath.Score("co", "Visual Studio Code");
        var middle = LauncherMath.Score("oo", "Google Chrome");
        var fuzzy = LauncherMath.Score("ntp", "Notepad");

        Assert.True(prefix > wordStart && wordStart > middle && middle > fuzzy && fuzzy > 0);
        Assert.Equal(0, LauncherMath.Score("xyz", "Notepad"));
        Assert.Equal(0, LauncherMath.Score("", "Notepad"));
        Assert.True(LauncherMath.Score("NOTE", "notepad") > 100); // case does not matter
        Assert.True(LauncherMath.Score("vsc", "Visual Studio Code") > fuzzy); // initials
        Assert.True(LauncherMath.Score("notepad", "Notepad") > LauncherMath.Score("note", "Notepad")); // a fuller match is better
    }

    [Fact]
    public void Apps_are_ranked_and_limited()
    {
        var results = LauncherMath.RankApps(Apps, "co", [], NoLaunches, limit: 4);

        Assert.Equal(4, results.Count);
        // Three prefix matches (the shortest name is the closest match), then a word-start match.
        Assert.Equal(["Control Panel", "Command Prompt", "Computer Management", "Visual Studio Code"], results.Select(r => r.Title));
        Assert.All(results, r => Assert.Equal(LauncherKind.App, r.Kind));
        Assert.Empty(LauncherMath.RankApps(Apps, "zzz", [], NoLaunches, 5));
    }

    [Fact]
    public void Starred_and_often_used_apps_win_ties()
    {
        var launches = new Dictionary<string, int> { ["control"] = 12 };

        var byUse = LauncherMath.RankApps(Apps, "co", [], launches, 3);
        Assert.Equal("Control Panel", byUse[0].Title);

        var byStar = LauncherMath.RankApps(Apps, "co", ["cmd"], launches, 3);
        Assert.Equal("Command Prompt", byStar[0].Title);
        Assert.True(byStar[0].IsStarred);

        // Usage never makes an app appear for a query it does not match.
        Assert.DoesNotContain(LauncherMath.RankApps(Apps, "note", [], launches, 5), r => r.Title == "Control Panel");
    }

    [Fact]
    public void With_nothing_typed_the_starred_and_most_used_apps_are_suggested()
    {
        var launches = new Dictionary<string, int> { ["chrome"] = 40, ["notepad"] = 2 };

        var suggested = LauncherMath.Suggest(Apps, ["snip"], launches, 5);

        Assert.Equal(["Snipping Tool", "Google Chrome", "Notepad"], suggested.Select(r => r.Title));
        Assert.Empty(LauncherMath.Suggest(Apps, [], NoLaunches, 5));
    }

    [Fact]
    public void Snippets_and_pinned_folders_match_by_name()
    {
        Snippet[] snippets = [new() { Key = "@email", Text = "abhijeet@example.com" }, new() { Key = "@address", Text = "221B Baker Street,\nLondon" }];
        PinnedFolder[] folders = [new() { Path = @"D:\Study", Alias = "College" }, new() { Path = @"D:\Projects\", Alias = "" }];

        var found = LauncherMath.RankSnippets(snippets, "@em", 5);
        Assert.Equal("@email", Assert.Single(found).Title);
        Assert.Equal("abhijeet@example.com", found[0].Target);
        Assert.Single(LauncherMath.RankSnippets(snippets, "addr", 5)); // the @ is optional
        Assert.Equal("221B Baker Street, London", LauncherMath.RankSnippets(snippets, "addr", 5)[0].Detail);
        Assert.Empty(LauncherMath.RankSnippets(snippets, "", 5));

        var college = Assert.Single(LauncherMath.RankFolders(folders, "col"));
        Assert.Equal((LauncherKind.Folder, "College", @"D:\Study"), (college.Kind, college.Title, college.Target));
        Assert.Equal("Projects", Assert.Single(LauncherMath.RankFolders(folders, "proj")).Title);
        Assert.Single(LauncherMath.RankFolders(folders, "study")); // by folder name too, not only the alias
    }

    [Theory]
    [InlineData("college_notes", "college_notes")]
    [InlineData("  sem 6  ", "sem 6")]
    [InlineData("it's", "it''s")]                    // quotes are doubled
    [InlineData("100%_[x]", "100_x")]                 // LIKE wildcards are dropped (an underscore still matches itself)
    [InlineData("a'; DROP TABLE x --", "a'' DROP TABLE x --")]
    [InlineData("%%", "")]
    public void Typed_text_is_made_safe_for_the_search_query(string typed, string expected) =>
        Assert.Equal(expected, LauncherMath.SearchTerm(typed));

    [Fact]
    public void Tiles_get_a_letter_and_a_stable_colour()
    {
        Assert.Equal("V", LauncherMath.Initial("Visual Studio Code"));
        Assert.Equal("7", LauncherMath.Initial("7-Zip"));
        Assert.Equal("E", LauncherMath.Initial("@email"));

        var index = LauncherMath.ColorIndex("Visual Studio Code", 6);
        Assert.InRange(index, 0, 5);
        Assert.Equal(index, LauncherMath.ColorIndex("VISUAL STUDIO CODE", 6));
        Assert.True(Apps.Select(a => LauncherMath.ColorIndex(a.Name, 6)).Distinct().Count() > 2); // it spreads
    }

    [Fact]
    public void The_app_cache_goes_stale_after_an_hour()
    {
        var now = new DateTimeOffset(2026, 10, 13, 12, 0, 0, TimeSpan.Zero);
        var cache = new AppCache { ScannedAt = now, Apps = [new AppEntry("Notepad", "notepad")] };

        Assert.False(cache.IsStale(now.AddMinutes(59)));
        Assert.True(cache.IsStale(now.AddMinutes(60)));
        Assert.True(cache.IsStale(now.AddMinutes(-1)));          // the clock was set back
        Assert.True(new AppCache { ScannedAt = now }.IsStale(now)); // never scanned
    }

    [Fact]
    public async Task The_catalog_reads_windows_app_list_and_caches_it()
    {
        using var temp = new TempDirectory();
        var catalog = new AppCatalog(directory: temp.Path);
        Assert.Empty(catalog.Apps);

        Assert.True(await catalog.RefreshIfStaleAsync());

        Assert.True(catalog.Apps.Count > 5, "every Windows installation lists more than a handful of apps");
        Assert.All(catalog.Apps, a => Assert.False(string.IsNullOrWhiteSpace(a.Name) || string.IsNullOrWhiteSpace(a.Id)));
        Assert.True(File.Exists(Path.Combine(temp.Path, "apps.json")));

        // A second catalog starts from the file, and a fresh cache means no second scan.
        var again = new AppCatalog(directory: temp.Path);
        Assert.Equal(catalog.Apps.Count, again.Apps.Count);
        Assert.False(await again.RefreshIfStaleAsync());
    }

    [Fact]
    public async Task File_search_never_throws_and_ignores_short_queries()
    {
        var search = new FileSearchService();

        Assert.Empty(await search.SearchAsync("a", 5, CancellationToken.None));
        Assert.Empty(await search.SearchAsync("%%", 5, CancellationToken.None));

        // Whether the index is on or off on this PC, the call comes back with a (possibly empty) list.
        var results = await search.SearchAsync("windows", 5, CancellationToken.None);
        Assert.InRange(results.Count, 0, 5);
        Assert.All(results, r => Assert.True(r.Kind is LauncherKind.File or LauncherKind.Folder && r.Target.Length > 0));
    }
}
