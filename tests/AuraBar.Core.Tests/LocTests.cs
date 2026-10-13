using System.Text.RegularExpressions;
using AuraBar.Core.Services;
using Xunit;

namespace AuraBar.Core.Tests;

/// <summary>
/// <see cref="Loc"/> is static, so these tests must not run while others read English text.
/// </summary>
[CollectionDefinition("Loc", DisableParallelization = true)]
public sealed class LocCollection;

[Collection("Loc")]
public sealed partial class LocTests : IDisposable
{
    private static readonly string[] English = ["Greeting\tHello", "\tEnd {0}?", "\tTue", "\tOct", "Two\tLine one\\nLine two"];

    public void Dispose() => Loc.Reset();

    [Fact]
    public void With_nothing_loaded_everything_is_english()
    {
        Assert.Equal("Hello", Loc.T("Hello"));
        Assert.Equal("End Chrome?", Loc.T("End {0}?", "Chrome"));
        Assert.Equal("Greeting", Loc.Id("Greeting")); // an unknown id shows itself
        Assert.Equal("Tue 13 Oct", Loc.Date(new DateTime(2026, 10, 13), "ddd d MMM"));
        Assert.Equal("en", Loc.Current);
    }

    [Fact]
    public void A_language_translates_text_ids_values_and_dates()
    {
        Assert.True(Loc.Load("de", English, ["Hallo", "{0} beenden?", "Di", "Okt", "Zeile eins\\nZeile zwei"]));

        Assert.Equal("de", Loc.Current);
        Assert.Equal("Hallo", Loc.T("Hello"));
        Assert.Equal("Hallo", Loc.Id("Greeting"));
        Assert.Equal("Chrome beenden?", Loc.T("End {0}?", "Chrome"));
        Assert.Equal("Di 13 Okt", Loc.Date(new DateTime(2026, 10, 13), "ddd d MMM"));
        Assert.Equal("Zeile eins\nZeile zwei", Loc.Id("Two"));
        Assert.Equal("Not in the file", Loc.T("Not in the file"));
    }

    [Fact]
    public void English_alone_resolves_the_markup_ids()
    {
        Assert.True(Loc.Load("en", English, null));

        Assert.Equal("Hello", Loc.Id("Greeting"));
        Assert.Equal("Line one\nLine two", Loc.Id("Two"));
    }

    [Fact]
    public void A_file_of_the_wrong_length_is_ignored_whole_and_an_empty_line_falls_back()
    {
        Assert.False(Loc.Load("de", English, ["Hallo"]));
        Assert.Equal("en", Loc.Current);
        Assert.Equal("Hello", Loc.Id("Greeting"));

        Assert.True(Loc.Load("de", English, ["", "{0} beenden?", "Di", "Okt", "x"]));
        Assert.Equal("Hello", Loc.T("Hello"));
    }

    [Theory]
    [InlineData("de", new[] { "hi-IN" }, "de")]          // the setting wins
    [InlineData("", new[] { "hi-IN", "en-US" }, "hi")]   // else the first Windows language that ships
    [InlineData(null, new[] { "ta-IN", "ja-JP" }, "ja")]
    [InlineData("xx", new[] { "ta-IN" }, "en")]          // else English
    [InlineData("", new string[0], "en")]
    public void The_language_follows_the_setting_then_windows_then_english(string? setting, string[] windows, string expected) =>
        Assert.Equal(expected, Loc.Resolve(setting, windows));

    [Fact]
    public void Every_shipped_language_file_lines_up_with_the_english_one()
    {
        var folder = Path.Combine(FindRepositoryRoot(), "src", "AuraBar.App", "Assets", "Lang");
        var english = File.ReadAllLines(Path.Combine(folder, "en.txt"));
        Assert.NotEmpty(english);
        Assert.Equal(english.Length, english.Select(l => l[(l.IndexOf(Loc.IdSeparator) + 1)..]).Distinct().Count()); // no text twice

        foreach (var (code, _) in Loc.Languages.Where(l => l.Code != "en"))
        {
            var lines = File.ReadAllLines(Path.Combine(folder, code + ".txt"));
            Assert.True(english.Length == lines.Length, $"{code}.txt has {lines.Length} lines, en.txt has {english.Length}");
            for (var i = 0; i < lines.Length; i++)
            {
                Assert.False(string.IsNullOrWhiteSpace(lines[i]), $"{code}.txt line {i + 1} is empty");
                Assert.True(
                    Placeholders(english[i]).SequenceEqual(Placeholders(lines[i])),
                    $"{code}.txt line {i + 1} does not keep the placeholders of \"{english[i]}\"");
            }
        }
    }

    private static IEnumerable<string> Placeholders(string text) => Placeholder().Matches(text).Select(m => m.Value).Order();

    private static string FindRepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "AuraBar.sln")))
            folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("AuraBar.sln was not found above the test folder.");
    }

    [GeneratedRegex(@"\{\d\}")]
    private static partial Regex Placeholder();
}
