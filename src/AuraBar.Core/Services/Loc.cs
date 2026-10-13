using System.Globalization;

namespace AuraBar.Core.Services;

/// <summary>
/// The app's words in the user's language. English is written in the code and in the markup; a
/// language is a file with the same lines translated (<c>Assets/Lang/xx.txt</c>, line for line
/// against <c>en.txt</c>). Nothing loaded means English, so tests and a missing file need no care.
/// </summary>
public static class Loc
{
    /// <summary>Separates a line's id (used by the markup) from its English text in <c>en.txt</c>.</summary>
    public const char IdSeparator = '\t';

    private static Dictionary<string, string> byEnglish = new(StringComparer.Ordinal);
    private static Dictionary<string, string> byId = new(StringComparer.Ordinal);

    /// <summary>The languages that ship, as (code, name in its own script); "" follows Windows.</summary>
    public static IReadOnlyList<(string Code, string Name)> Languages { get; } =
    [
        ("en", "English"),
        ("hi", "हिन्दी"),
        ("es", "Español"),
        ("fr", "Français"),
        ("de", "Deutsch"),
        ("pt", "Português"),
        ("ru", "Русский"),
        ("ja", "日本語"),
    ];

    /// <summary>The language in use ("en", "hi"…).</summary>
    public static string Current { get; private set; } = "en";

    /// <summary>
    /// Picks the language for a setting ("" = follow Windows) and the languages Windows lists for
    /// the user ("hi-IN", "en-US"…): the setting if it ships, else the first Windows language
    /// that ships, else English.
    /// </summary>
    public static string Resolve(string? setting, IEnumerable<string> windowsLanguages)
    {
        if (!string.IsNullOrWhiteSpace(setting) && Languages.Any(l => l.Code == setting))
            return setting;

        foreach (var tag in windowsLanguages)
        {
            var code = tag.Split('-')[0].ToLowerInvariant();
            if (Languages.Any(l => l.Code == code))
                return code;
        }

        return "en";
    }

    /// <summary>
    /// Loads a language. <paramref name="english"/> is <c>en.txt</c> (each line "id⇥English", the
    /// id empty for text that only the code uses); <paramref name="translated"/> is the language's
    /// file, or <c>null</c> for English. A file whose length does not match is ignored whole —
    /// better English than every line shifted by one.
    /// </summary>
    /// <returns>False when the translation could not be used.</returns>
    public static bool Load(string code, IReadOnlyList<string> english, IReadOnlyList<string>? translated)
    {
        var usable = translated is null || translated.Count == english.Count;
        var english2 = new Dictionary<string, string>(english.Count, StringComparer.Ordinal);
        var ids = new Dictionary<string, string>(english.Count, StringComparer.Ordinal);
        for (var i = 0; i < english.Count; i++)
        {
            var line = english[i];
            var split = line.IndexOf(IdSeparator);
            var id = split < 0 ? "" : line[..split];
            var text = Unescape(split < 0 ? line : line[(split + 1)..]);
            var value = usable && translated is not null && translated[i].Trim().Length > 0 ? Unescape(translated[i]) : text;
            english2[text] = value;
            if (id.Length > 0)
                ids[id] = value;
        }

        byEnglish = english2;
        byId = ids;
        Current = usable ? code : "en";
        return usable;
    }

    /// <summary>Back to English (used by tests).</summary>
    public static void Reset()
    {
        byEnglish = new(StringComparer.Ordinal);
        byId = new(StringComparer.Ordinal);
        Current = "en";
    }

    /// <summary><paramref name="english"/> in the current language; itself when there is no translation.</summary>
    public static string T(string english) => byEnglish.GetValueOrDefault(english, english);

    /// <summary>
    /// A sentence with values in it: <c>T("End {0}?", name)</c>. The translation may put the
    /// values in another order.
    /// </summary>
    public static string T(string english, params object?[] values) =>
        string.Format(CultureInfo.InvariantCulture, T(english), values);

    /// <summary>
    /// A date in the current language: formatted the invariant way ("ddd d MMM" → "Tue 13 Oct"),
    /// then the short day and month names are replaced by their translations. (The app runs
    /// without culture data, so .NET cannot name days itself.)
    /// </summary>
    public static string Date(DateTime date, string format)
    {
        var text = date.ToString(format, CultureInfo.InvariantCulture);
        if (byEnglish.Count == 0)
            return text;

        var day = date.ToString("ddd", CultureInfo.InvariantCulture);
        var month = date.ToString("MMM", CultureInfo.InvariantCulture);
        if (format.Contains("ddd", StringComparison.Ordinal) && !format.Contains("dddd", StringComparison.Ordinal))
            text = text.Replace(day, T(day), StringComparison.Ordinal);
        if (format.Contains("MMM", StringComparison.Ordinal) && !format.Contains("MMMM", StringComparison.Ordinal))
            text = text.Replace(month, T(month), StringComparison.Ordinal);
        return text;
    }
    /// <summary>The text for a markup id; the id itself when it is unknown (so a typo shows).</summary>
    public static string Id(string id) => byId.GetValueOrDefault(id, id);

    // Files hold one text per line, so a line break inside a text is written as \n.
    private static string Unescape(string text) => text.Contains('\\') ? text.Replace("\\n", "\n") : text;
}
