using Microsoft.UI.Xaml;
using Windows.UI;

namespace AuraBar.App.Shell;

/// <summary>Code-side access to the design tokens in <c>Themes/Tokens.xaml</c>.</summary>
internal static class Tokens
{
    /// <summary>A numeric token (size, spacing, duration in ms…).</summary>
    public static double Number(string key) => (double)Application.Current.Resources[key];

    /// <summary>A whole-number token (how many of something).</summary>
    public static int Count(string key) => (int)Application.Current.Resources[key];

    /// <summary>A string token (easing spline…).</summary>
    public static string Text(string key) => (string)Application.Current.Resources[key];

    /// <summary>A style from <c>Themes/Controls.xaml</c>.</summary>
    public static Style Style(string key) => (Style)Application.Current.Resources[key];

    /// <summary>
    /// A theme-dependent color for an explicit theme. A plain resource lookup from code would
    /// answer for the app's theme, which can differ from the element's.
    /// </summary>
    public static Color ThemeColor(string key, ElementTheme theme) => (Color)ThemeValue(key, theme);

    /// <summary>A theme-dependent number (e.g. glass tint opacity) for an explicit theme.</summary>
    public static double ThemeNumber(string key, ElementTheme theme) => (double)ThemeValue(key, theme);

    private static object ThemeValue(string key, ElementTheme theme)
    {
        var themeKey = theme == ElementTheme.Light ? "Light" : "Default";
        foreach (var dictionary in Application.Current.Resources.MergedDictionaries)
        {
            if (dictionary.ThemeDictionaries.TryGetValue(themeKey, out var themed)
                && themed is ResourceDictionary values
                && values.TryGetValue(key, out var value))
            {
                return value;
            }
        }

        throw new KeyNotFoundException($"Theme token '{key}' is not defined for theme '{themeKey}'.");
    }
}
