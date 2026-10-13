using System.Globalization;
using AuraBar.Core.Services;

namespace AuraBar.Core.Models;

/// <summary>What kind of thing was copied.</summary>
public enum ClipKind
{
    /// <summary>Plain text.</summary>
    Text,

    /// <summary>A web address.</summary>
    Link,

    /// <summary>Source code or a command.</summary>
    Code,

    /// <summary>A picture (kept as a PNG file beside the index).</summary>
    Image,

    /// <summary>Files or folders copied in Explorer (their paths).</summary>
    Files,
}

/// <summary>Which part of the list an item is shown under.</summary>
public enum ClipGroup
{
    /// <summary>Pinned by the user; never expires.</summary>
    Pinned,

    /// <summary>Copied today.</summary>
    Today,

    /// <summary>Copied yesterday.</summary>
    Yesterday,

    /// <summary>Anything before that.</summary>
    Older,
}

/// <summary>One entry of the clipboard history.</summary>
public sealed record ClipItem
{
    /// <summary>Stable id; also the name of an image's file.</summary>
    public string Id { get; init; } = Guid.NewGuid().ToString("N");

    /// <summary>What it is.</summary>
    public ClipKind Kind { get; init; }

    /// <summary>The text, link or code; for files, one path per line; empty for an image.</summary>
    public string Text { get; init; } = "";

    /// <summary>Pixel size of an image; 0 otherwise.</summary>
    public int Width { get; init; }

    /// <inheritdoc cref="Width"/>
    public int Height { get; init; }

    /// <summary>When it was copied.</summary>
    public DateTimeOffset CopiedAt { get; init; }

    /// <summary>The app it was copied from ("chrome"), when Windows could tell.</summary>
    public string Source { get; init; } = "";

    /// <summary>Kept at the top and never deleted automatically.</summary>
    public bool Pinned { get; init; }
}

/// <summary>The clipboard history's rules, kept free of Windows and UI so they can be tested.</summary>
public static class ClipMath
{
    private static readonly string[] CodeApps = ["code", "devenv", "rider64", "windowsterminal", "powershell", "pwsh", "cmd", "idea64", "sublime_text", "notepad++"];
    private static readonly string[] CodeWords = ["function ", "public ", "private ", "class ", "import ", "const ", "var ", "let ", "def ", "return ", "#include", "SELECT ", "</", "=>", "::", "&&", "||"];
    private static readonly string[] Commands = ["npm ", "npx ", "yarn ", "pnpm ", "git ", "dotnet ", "pip ", "python ", "docker ", "kubectl ", "cd ", "curl ", "ssh ", "sudo ", "winget ", "choco "];

    /// <summary>Decides whether copied text is a link, code or plain text.</summary>
    /// <param name="text">The copied text.</param>
    /// <param name="sourceApp">Process name it came from, if known — editors and terminals lean towards "code".</param>
    public static ClipKind Classify(string text, string? sourceApp = null)
    {
        var trimmed = text.Trim();
        if (IsLink(trimmed))
            return ClipKind.Link;

        var lines = trimmed.Split('\n');
        var fromCodeApp = CodeApps.Contains((sourceApp ?? "").ToLowerInvariant());
        var signals = 0;
        if (trimmed.Contains('{', StringComparison.Ordinal) && trimmed.Contains('}', StringComparison.Ordinal))
            signals++;
        if (lines.Count(l => l.TrimEnd().EndsWith(';')) >= Math.Max(1, lines.Length / 3))
            signals++;
        if (lines.Length > 1 && lines.Count(l => l.StartsWith("    ", StringComparison.Ordinal) || l.StartsWith('\t')) >= 2)
            signals++;
        if (CodeWords.Any(w => trimmed.Contains(w, StringComparison.Ordinal)))
            signals++;
        if (lines.Length == 1 && Commands.Any(c => trimmed.StartsWith(c, StringComparison.OrdinalIgnoreCase)))
            signals += 2;

        return signals >= (fromCodeApp ? 1 : 2) ? ClipKind.Code : ClipKind.Text;
    }

    /// <summary>A single web address, with nothing else around it.</summary>
    public static bool IsLink(string text)
    {
        if (text.Length is < 4 or > 2048 || text.Any(char.IsWhiteSpace))
            return false;
        if (text.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            return text.IndexOf('.', 4) > 4;
        return Uri.TryCreate(text, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https"
            && uri.Host.Contains('.', StringComparison.Ordinal);
    }

    /// <summary>The one line an item shows in the list.</summary>
    public static string Title(ClipItem item)
    {
        switch (item.Kind)
        {
            case ClipKind.Image:
                return string.Create(CultureInfo.InvariantCulture, $"Image · {item.Width} × {item.Height}");
            case ClipKind.Files:
                var paths = item.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                var first = paths.Length > 0 ? Path.GetFileName(paths[0].TrimEnd('\\', '/')) : "";
                return paths.Length <= 1 ? first : string.Create(CultureInfo.InvariantCulture, $"{first} + {paths.Length - 1} more");
            default:
                // First line that says something, with runs of spaces closed up.
                var line = item.Text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
                return string.Join(' ', line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }
    }

    /// <summary>"now", "4m", "1h", "2d" — how long ago, short enough for the list.</summary>
    public static string Age(DateTimeOffset copiedAt, DateTimeOffset now)
    {
        var age = now - copiedAt;
        if (age < TimeSpan.FromMinutes(1))
            return "now";
        if (age < TimeSpan.FromHours(1))
            return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalMinutes}m");
        if (age < TimeSpan.FromDays(1))
            return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalHours}h");
        return string.Create(CultureInfo.InvariantCulture, $"{(int)age.TotalDays}d");
    }

    /// <summary>"64 characters · 12 words", "1920 × 1080", "3 files".</summary>
    public static string SizeText(ClipItem item)
    {
        switch (item.Kind)
        {
            case ClipKind.Image:
                return string.Create(CultureInfo.InvariantCulture, $"{item.Width} × {item.Height}");
            case ClipKind.Files:
                var count = item.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
                return count == 1 ? "1 file" : string.Create(CultureInfo.InvariantCulture, $"{count} files");
            default:
                var characters = item.Text.Length;
                var words = item.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
                return string.Create(
                    CultureInfo.InvariantCulture,
                    $"{characters} {(characters == 1 ? "character" : "characters")} · {words} {(words == 1 ? "word" : "words")}");
        }
    }

    /// <summary>"Today, 20:46 · from WhatsApp" (or without the app when it is unknown).</summary>
    public static string CopiedText(ClipItem item, DateTimeOffset now, bool use24Hour)
    {
        var local = item.CopiedAt.ToLocalTime();
        var days = (now.ToLocalTime().Date - local.Date).Days;
        var day = days switch
        {
            0 => Loc.T("Today"),
            1 => Loc.T("Yesterday"),
            _ => Loc.Date(local.DateTime, "d MMM"),
        };
        var when = $"{day}, {local.ToString(use24Hour ? "HH:mm" : "h:mm tt", CultureInfo.InvariantCulture)}";
        return item.Source.Length > 0 ? $"{when} · from {item.Source}" : when;
    }

    /// <summary>The list section an item belongs to.</summary>
    public static ClipGroup GroupOf(ClipItem item, DateTimeOffset now)
    {
        if (item.Pinned)
            return ClipGroup.Pinned;
        return (now.ToLocalTime().Date - item.CopiedAt.ToLocalTime().Date).Days switch
        {
            <= 0 => ClipGroup.Today,
            1 => ClipGroup.Yesterday,
            _ => ClipGroup.Older,
        };
    }

    /// <summary>Whether an item passes the type filter (<c>null</c> = all) and contains the search text.</summary>
    public static bool Matches(ClipItem item, ClipKind? filter, string? search)
    {
        if (filter is { } kind)
        {
            // "Text" also covers copied files — they have no chip of their own.
            var same = kind == ClipKind.Text ? item.Kind is ClipKind.Text or ClipKind.Files : item.Kind == kind;
            if (!same)
                return false;
        }

        var query = (search ?? "").Trim();
        return query.Length == 0
            || item.Text.Contains(query, StringComparison.OrdinalIgnoreCase)
            || item.Source.Contains(query, StringComparison.OrdinalIgnoreCase)
            || (item.Kind == ClipKind.Image && "image screenshot picture".Contains(query, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Puts a new copy at the top. Copying the same thing again does not make a second entry — the
    /// old one moves up (and keeps its pin). Unpinned entries beyond <paramref name="maxItems"/>
    /// fall off the end. Returns what was dropped, so their image files can be deleted.
    /// </summary>
    public static IReadOnlyList<ClipItem> Add(List<ClipItem> items, ClipItem added, int maxItems)
    {
        var dropped = new List<ClipItem>();
        if (added.Kind != ClipKind.Image)
        {
            var same = items.FindIndex(i => i.Kind == added.Kind && i.Text == added.Text);
            if (same >= 0)
            {
                added = added with { Pinned = items[same].Pinned, Id = items[same].Id };
                items.RemoveAt(same);
            }
        }

        items.Insert(0, added);

        var unpinned = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].Pinned || ++unpinned <= maxItems)
                continue;
            dropped.Add(items[i]);
            items.RemoveAt(i--);
        }

        return dropped;
    }

    /// <summary>Removes unpinned entries older than <paramref name="keepDays"/> (0 = never). Returns what was removed.</summary>
    public static IReadOnlyList<ClipItem> Expire(List<ClipItem> items, DateTimeOffset now, int keepDays)
    {
        if (keepDays <= 0)
            return [];
        var limit = now - TimeSpan.FromDays(keepDays);
        var expired = items.Where(i => !i.Pinned && i.CopiedAt < limit).ToList();
        items.RemoveAll(i => !i.Pinned && i.CopiedAt < limit);
        return expired;
    }
}
