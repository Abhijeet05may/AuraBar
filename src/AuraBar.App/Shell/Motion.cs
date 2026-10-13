using System.Globalization;
using System.Numerics;
using Microsoft.UI.Composition;
using Windows.UI.ViewManagement;

namespace AuraBar.App.Shell;

/// <summary>Motion tokens for composition animations (which run off the UI thread).</summary>
internal static class Motion
{
    private static readonly UISettings UiSettings = new();

    /// <summary>AuraBar's own "Reduce motion" setting; set by the shell when settings change.</summary>
    public static bool Reduce { get; set; }

    /// <summary>False when animations are off in Windows or in AuraBar's settings — then nothing animates.</summary>
    public static bool Enabled => !Reduce && UiSettings.AnimationsEnabled;

    public static TimeSpan Fast => Duration("Motion.FastMs");

    public static TimeSpan Normal => Duration("Motion.NormalMs");

    public static TimeSpan Slow => Duration("Motion.SlowMs");

    public static TimeSpan PanelClose => Duration("Motion.PanelCloseMs");

    /// <summary>The single "spring-ish" easing used everywhere.</summary>
    public static CompositionEasingFunction Easing(Compositor compositor)
    {
        var p = Tokens.Text("Motion.Easing").Split(',');
        return compositor.CreateCubicBezierEasingFunction(
            new Vector2(Parse(p[0]), Parse(p[1])),
            new Vector2(Parse(p[2]), Parse(p[3])));

        static float Parse(string value) => float.Parse(value, CultureInfo.InvariantCulture);
    }

    private static TimeSpan Duration(string key) => TimeSpan.FromMilliseconds(Tokens.Number(key));
}
