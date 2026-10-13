using Microsoft.UI.Xaml;
using AuraBar.Core.Services;

namespace AuraBar.App.Shell;

/// <summary>An accent theme: its dictionary in <c>Themes/Accents</c> and how to present it.</summary>
/// <param name="Name">Dictionary and settings name ("Amber").</param>
/// <param name="Description">Shown under the swatches ("violet to cyan").</param>
/// <param name="From">Swatch gradient start, <c>#RRGGBB</c>.</param>
/// <param name="To">Swatch gradient end.</param>
internal sealed record AccentTheme(string Name, string Description, string From, string To);

/// <summary>
/// Swaps the accent dictionary at runtime. The colours themselves live in
/// <c>Themes/Accents/*.xaml</c>; the pairs below only paint the swatches that choose between them.
/// </summary>
internal static class AccentService
{
    private const string Prefix = "ms-appx:///Themes/Accents/";

    public static IReadOnlyList<AccentTheme> Themes { get; } =
    [
        new("Amber", Loc.T("warm gold"), "#E6B869", "#E6B869"),
        new("Blue", Loc.T("sky blue"), "#7CB8F5", "#7CB8F5"),
        new("Green", Loc.T("fresh green"), "#8FD67E", "#8FD67E"),
        new("Pink", Loc.T("rose pink"), "#F07FB0", "#F07FB0"),
        new("Violet", Loc.T("soft violet"), "#C9A2F5", "#C9A2F5"),
    ];

    /// <summary>The accent in effect.</summary>
    public static string Current { get; private set; } = "Amber";

    /// <summary>
    /// Replaces the merged accent dictionary with <paramref name="name"/>'s. Returns <c>false</c>
    /// when nothing changed (same accent, or an unknown name). The caller then refreshes the
    /// windows, because elements only re-read theme resources when their theme changes.
    /// </summary>
    public static bool Apply(string name)
    {
        var theme = Themes.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (theme is null || theme.Name == Current)
            return false;

        var merged = Application.Current.Resources.MergedDictionaries;
        for (var i = 0; i < merged.Count; i++)
        {
            if (merged[i].Source?.OriginalString.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) == true)
            {
                merged[i] = new ResourceDictionary { Source = new Uri($"{Prefix}{theme.Name}.xaml") };
                Current = theme.Name;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Makes <paramref name="root"/> and everything in it pick up swapped theme resources, by
    /// flipping its theme away and back.
    /// </summary>
    public static void Refresh(FrameworkElement root)
    {
        var requested = root.RequestedTheme;
        root.RequestedTheme = root.ActualTheme == ElementTheme.Light ? ElementTheme.Dark : ElementTheme.Light;
        root.RequestedTheme = requested;
    }
}
