using System.Text.RegularExpressions;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace AuraBar.App.Controls;

/// <summary>
/// AuraBar's icon set: thin rounded line icons on a 24 × 24 grid, taken from the design v2 mockup
/// (<c>docs/design-v2/mockup-source.html</c>). They are vector paths, not images or a font, so
/// they look the same on Windows 10 and 11 and cost almost nothing.
/// Usage: <c>&lt;Path Style="{StaticResource IconPathStyle}" controls:Icon.Kind="folder" /&gt;</c>
/// inside a <c>Viewbox</c> of the wanted size.
/// </summary>
public static partial class Icon
{
    /// <summary>Name of the icon to draw into a <see cref="Path"/>.</summary>
    public static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached(
        "Kind", typeof(string), typeof(Icon), new PropertyMetadata(null, OnKindChanged));

    // SVG path data. Circles and rounded rectangles of the originals are written out as arcs.
    private static readonly Dictionary<string, string> Paths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["folder"] = "M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z",
        ["chat"] = "M21 12a8 8 0 0 1-11.6 7.1L4 20l1-4.6A8 8 0 1 1 21 12z",
        ["music"] = "M9 18V6l11-2v12M3 18a3 3 0 1 0 6 0a3 3 0 1 0-6 0M14 16a3 3 0 1 0 6 0a3 3 0 1 0-6 0",
        ["speed"] = "M12 14l4-4M3.5 18a9 9 0 1 1 17 0",
        ["chip"] = "M8 6h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H8a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2zM9 2v4M15 2v4M9 18v4M15 18v4M2 9h4M2 15h4M18 9h4M18 15h4",
        ["brush"] = "M3 12a9 9 0 1 0 18 0a9 9 0 1 0-18 0M6.8 10a1.2 1.2 0 1 0 2.4 0a1.2 1.2 0 1 0-2.4 0M10.8 7.5a1.2 1.2 0 1 0 2.4 0a1.2 1.2 0 1 0-2.4 0M14.8 10a1.2 1.2 0 1 0 2.4 0a1.2 1.2 0 1 0-2.4 0M12 21a3 3 0 0 1 0-6h1.5",
        ["power"] = "M12 3v9M6.4 6.6a8 8 0 1 0 11.2 0",
        ["gear"] = "M9 12a3 3 0 1 0 6 0a3 3 0 1 0-6 0M19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1z",
        ["search"] = "M4 11a7 7 0 1 0 14 0a7 7 0 1 0-14 0M20 20l-3.5-3.5",
        ["plus"] = "M12 5v14M5 12h14",
        ["terminal"] = "M5 7l5 5-5 5M12 17h7",
        ["copy"] = "M11 9h7a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2h-7a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2zM5 15V6a2 2 0 0 1 2-2h8",
        ["monitor"] = "M5 4h14a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2zM8 20h8M12 16v4",
        ["down"] = "M12 5v14M6 13l6 6 6-6",
        ["lock"] = "M7 11h10a2 2 0 0 1 2 2v6a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2v-6a2 2 0 0 1 2-2zM8 11V7a4 4 0 0 1 8 0v4",
        ["moon"] = "M20 14.5A8 8 0 1 1 9.5 4a6.5 6.5 0 0 0 10.5 10.5z",
        ["snow"] = "M12 2v20M4 7l16 10M20 7L4 17",
        ["logout"] = "M15 4h3a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2h-3M10 17l-5-5 5-5M5 12h11",
        ["restart"] = "M3 12a9 9 0 1 0 3-6.7M3 3v5h5",
        ["clock"] = "M3 12a9 9 0 1 0 18 0a9 9 0 1 0-18 0M12 7v5l3 2",
        ["sparkle"] = "M12 3l1.8 5.2L19 10l-5.2 1.8L12 17l-1.8-5.2L5 10l5.2-1.8z",
        ["globe"] = "M3 12a9 9 0 1 0 18 0a9 9 0 1 0-18 0M3 12h18M12 3a14 14 0 0 1 0 18M12 3a14 14 0 0 0 0 18",
        ["up"] = "M12 19V5M6 11l6-6 6 6",
        ["stop"] = "M7 7h10v10H7z",
        ["mic"] = "M12 3a3 3 0 0 0-3 3v6a3 3 0 0 0 6 0V6a3 3 0 0 0-3-3zM5 11a7 7 0 0 0 14 0M12 18v3",
        ["sun"] = "M8 12a4 4 0 1 0 8 0a4 4 0 1 0-8 0M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4",
        ["wifi"] = "M5 12.5a10 10 0 0 1 14 0M8.5 16a5 5 0 0 1 7 0M2 9a15 15 0 0 1 20 0M11.2 19.5a.8 .8 0 1 0 1.6 0a.8 .8 0 1 0-1.6 0",
        ["prev"] = "M19 6v12L9 12zM5 5v14",
        ["next"] = "M5 6v12l10-6zM19 5v14",
        ["pause"] = "M9 5v14M15 5v14",
        ["play"] = "M8 5v14l11-7z",
        ["bt"] = "m7 7 10 10-5 5V2l5 5L7 17",
        ["contrast"] = "M3 12a9 9 0 1 0 18 0a9 9 0 1 0-18 0M12 3v18M12 7.5h6.5M12 12h8.5M12 16.5h6.5",
        ["hotspot"] = "M10 12a2 2 0 1 0 4 0a2 2 0 1 0-4 0M8.5 15.5a5 5 0 0 1 0-7M15.5 8.5a5 5 0 0 1 0 7M5.6 18.4a9 9 0 0 1 0-12.8M18.4 5.6a9 9 0 0 1 0 12.8",
        ["cloud"] = "M7 18a5 5 0 1 1 1-9.9A6 6 0 0 1 19.5 10 4 4 0 0 1 18 18z",
        ["rain"] = "M7 15a5 5 0 1 1 1-9.9A6 6 0 0 1 19.5 7 4 4 0 0 1 18 15zM8 18.5v2.5M12 18.5v2.5M16 18.5v2.5",
        ["bolt"] = "M13 2 4 14h7l-1 8 9-12h-7z",
        ["arrow"] = "M5 12h14M13 6l6 6-6 6",
        ["text"] = "M4 6h16M4 12h16M4 18h10",
        ["link"] = "M10 14a4 4 0 0 0 5.7 0l3-3a4 4 0 0 0-5.7-5.7l-1 1M14 10a4 4 0 0 0-5.7 0l-3 3a4 4 0 0 0 5.7 5.7l1-1",
        ["code"] = "m8 8-4 4 4 4M16 8l4 4-4 4M14 5l-4 14",
        ["img"] = "M5 4h14a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2zM7 10a2 2 0 1 0 4 0a2 2 0 1 0-4 0M21 16l-5-5-9 9",
        ["pin"] = "M12 17v5M5 17h14l-2-4V6a2 2 0 0 0-2-2H9a2 2 0 0 0-2 2v7z",
        ["file"] = "M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8zM14 3v5h5",
        ["star"] = "m12 3 2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1L3.2 9.5l6.1-.9z",
        ["chev"] = "m6 9 6 6 6-6",
        ["check"] = "m5 12 5 5 9-10",
        ["close"] = "M6 6l12 12M18 6L6 18",
        ["vol"] = "M11 5L6 9H3v6h3l5 4zM15.5 8.5a5 5 0 0 1 0 7M18.5 5.5a9 9 0 0 1 0 13",    };

    /// <summary>Gets the icon name set on <paramref name="path"/>.</summary>
    public static string? GetKind(Path path) => (string?)path.GetValue(KindProperty);

    /// <summary>Sets the icon to draw into <paramref name="path"/>.</summary>
    public static void SetKind(Path path, string? value) => path.SetValue(KindProperty, value);

    private static void OnKindChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not Path path)
            return;
        path.Data = e.NewValue is string kind && Paths.TryGetValue(kind, out var data) ? Parse(data) : null;
    }

    private static Geometry Parse(string svgPath)
    {
        // SVG lets numbers run together ("2-2", ".3.1"); XAML's path syntax wants them separated.
        var data = CompactNegative().Replace(svgPath, " -");
        data = CompactDecimal().Replace(data, "$1 ");
        return (Geometry)XamlReader.Load(
            $"<Geometry xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">{data}</Geometry>");
    }

    [GeneratedRegex(@"(?<=[\d.])-")]
    private static partial Regex CompactNegative();

    [GeneratedRegex(@"(\.\d+)(?=\.)")]
    private static partial Regex CompactDecimal();
}
