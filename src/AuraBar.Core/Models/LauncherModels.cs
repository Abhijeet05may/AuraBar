namespace AuraBar.Core.Models;

/// <summary>An installed app, as Windows lists it under "All apps".</summary>
/// <param name="Name">Display name.</param>
/// <param name="Id">AppUserModelID or path; <c>shell:AppsFolder\{Id}</c> starts it.</param>
public sealed record AppEntry(string Name, string Id);

/// <summary>The cached app list (<c>apps.json</c>).</summary>
public sealed record AppCache
{
    /// <summary>When the list was read from Windows.</summary>
    public DateTimeOffset ScannedAt { get; init; }

    /// <summary>The apps, by name.</summary>
    public List<AppEntry> Apps { get; init; } = [];

    /// <summary>How long a scan is trusted before the next one (in the background, when the tab opens).</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(1);

    /// <summary>Whether a new scan is due at <paramref name="now"/>.</summary>
    public bool IsStale(DateTimeOffset now) => Apps.Count == 0 || now < ScannedAt || now - ScannedAt >= MaxAge;
}

/// <summary>A text expansion: choosing "@email" pastes the address.</summary>
public sealed record Snippet
{
    /// <summary>What to type to find it ("@email").</summary>
    public string Key { get; init; } = "";

    /// <summary>What gets pasted.</summary>
    public string Text { get; init; } = "";
}

/// <summary>What a launcher result is.</summary>
public enum LauncherKind
{
    /// <summary>An installed app.</summary>
    App,

    /// <summary>A folder (pinned, or from Windows Search).</summary>
    Folder,

    /// <summary>A file from Windows Search.</summary>
    File,

    /// <summary>A text snippet.</summary>
    Snippet,
}

/// <summary>One thing the launcher can open.</summary>
/// <param name="Kind">What it is.</param>
/// <param name="Title">Name shown.</param>
/// <param name="Detail">The small text on the right: "Application", a folder path, the snippet's text.</param>
/// <param name="Target">App id, path, or the snippet's text.</param>
/// <param name="Score">Match quality; higher is better.</param>
/// <param name="IsStarred">Starred by the user.</param>
public sealed record LauncherResult(LauncherKind Kind, string Title, string Detail, string Target, double Score, bool IsStarred = false);

/// <summary>The launcher's matching and ranking, kept free of Windows so it can be tested.</summary>
public static class LauncherMath
{
    /// <summary>
    /// How well <paramref name="name"/> matches what was typed: a prefix beats the start of a later
    /// word, which beats a match in the middle, which beats the letters merely appearing in order.
    /// 0 means no match.
    /// </summary>
    public static double Score(string query, string name)
    {
        query = query.Trim();
        if (query.Length == 0 || name.Length == 0)
            return 0;

        if (name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            return 100 + 10.0 * query.Length / name.Length; // the closer to the whole name, the better

        var index = name.IndexOf(query, StringComparison.OrdinalIgnoreCase);
        if (index > 0)
            return !char.IsLetterOrDigit(name[index - 1]) ? 75 : 50;

        // Initials: "vsc" finds "Visual Studio Code".
        var initials = string.Concat(name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(w => w[0]));
        if (initials.Length > 1 && initials.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            return 65;

        // Fuzzy: the typed letters appear in order.
        var at = 0;
        foreach (var c in name)
        {
            if (at < query.Length && char.ToUpperInvariant(c) == char.ToUpperInvariant(query[at]))
                at++;
        }

        return at == query.Length && query.Length >= 3 ? 25 : 0;
    }

    /// <summary>
    /// The apps that match <paramref name="query"/>, best first. Starred apps and ones launched
    /// often get a boost, so the app you actually use wins a tie.
    /// </summary>
    public static IReadOnlyList<LauncherResult> RankApps(
        IEnumerable<AppEntry> apps,
        string query,
        IReadOnlyCollection<string> starred,
        IReadOnlyDictionary<string, int> launches,
        int limit)
    {
        return [.. apps
            .Select(app =>
            {
                var score = Score(query, app.Name);
                var isStarred = starred.Contains(app.Id);
                return new LauncherResult(LauncherKind.App, app.Name, "Application", app.Id, score > 0 ? score + Boost(app.Id, isStarred, launches) : 0, isStarred);
            })
            .Where(r => r.Score > 0)
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase)
            .Take(limit)];
    }

    /// <summary>What to show before anything is typed: starred apps, then the most launched.</summary>
    public static IReadOnlyList<LauncherResult> Suggest(
        IEnumerable<AppEntry> apps,
        IReadOnlyCollection<string> starred,
        IReadOnlyDictionary<string, int> launches,
        int limit)
    {
        return [.. apps
            .Select(app =>
            {
                var isStarred = starred.Contains(app.Id);
                return new LauncherResult(LauncherKind.App, app.Name, "Application", app.Id, Boost(app.Id, isStarred, launches), isStarred);
            })
            .Where(r => r.Score > 0)
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase)
            .Take(limit)];
    }

    /// <summary>Snippets whose key (or text) matches; with nothing typed, none.</summary>
    public static IReadOnlyList<LauncherResult> RankSnippets(IEnumerable<Snippet> snippets, string query, int limit)
    {
        var typed = query.Trim().TrimStart('@');
        return [.. snippets
            .Select(s => new LauncherResult(
                LauncherKind.Snippet, s.Key, Preview(s.Text), s.Text, typed.Length == 0 ? 0 : Score(typed, s.Key.TrimStart('@'))))
            .Where(r => r.Score > 0)
            .OrderByDescending(r => r.Score)
            .Take(limit)];
    }

    /// <summary>Folders the user pinned that match, as results.</summary>
    public static IReadOnlyList<LauncherResult> RankFolders(IEnumerable<PinnedFolder> folders, string query) =>
        [.. folders
            .Select(f => new LauncherResult(
                LauncherKind.Folder,
                f.Alias.Length > 0 ? f.Alias : Path.GetFileName(f.Path.TrimEnd('\\', '/')),
                f.Path,
                f.Path,
                Math.Max(Score(query, f.Alias), Score(query, Path.GetFileName(f.Path.TrimEnd('\\', '/'))))))
            .Where(r => r.Score > 0)
            .OrderByDescending(r => r.Score)];

    /// <summary>The letter on an entry's coloured square.</summary>
    public static string Initial(string title)
    {
        foreach (var c in title)
        {
            if (char.IsLetterOrDigit(c))
                return char.ToUpperInvariant(c).ToString();
        }

        return "•";
    }

    /// <summary>A stable colour slot (0 to <paramref name="count"/> − 1) for a name, so an app keeps its colour.</summary>
    public static int ColorIndex(string title, int count)
    {
        // Not string.GetHashCode: that changes from run to run.
        var hash = 17u;
        foreach (var c in title)
            hash = hash * 31 + char.ToUpperInvariant(c);
        return (int)(hash % (uint)Math.Max(1, count));
    }

    /// <summary>A snippet's text on one line, shortened.</summary>
    public static string Preview(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= 60 ? line : line[..57] + "…";
    }

    /// <summary>
    /// Makes typed text safe to put inside a Windows Search query: its SQL has no parameters, so
    /// quotes are doubled and LIKE's wildcards and anything that is not a normal file-name character
    /// are dropped (an underscore stays: as LIKE's "any one character" it still matches itself). Returns an
    /// empty string when nothing searchable is left.
    /// </summary>
    public static string SearchTerm(string query)
    {
        var kept = query.Trim().Where(c => !char.IsControl(c) && c is not ('%' or '[' or ']' or '"' or ';' or '\\' or '/' or '*' or '?'));
        return string.Concat(kept).Replace("'", "''", StringComparison.Ordinal).Trim();
    }

    private static double Boost(string id, bool starred, IReadOnlyDictionary<string, int> launches) =>
        (starred ? 30 : 0) + Math.Min(20, 6 * Math.Log2(1 + launches.GetValueOrDefault(id)));
}
