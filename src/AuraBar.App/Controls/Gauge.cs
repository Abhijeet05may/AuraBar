using System.Numerics;
using AuraBar.App.Shell;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI;

namespace AuraBar.App.Controls;

/// <summary>
/// The Speed tab's 270° arc: a track, and a value arc in the accent gradient with a soft glow.
/// Drawn with composition shapes and animated on the compositor thread, so following a live
/// measurement costs the UI thread nothing.
/// </summary>
public sealed partial class Gauge : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(Gauge),
        new PropertyMetadata(0d, static (d, _) => ((Gauge)d).ShowValue(animate: true)));

    // The arc covers three quarters of the circle, opening downwards. A composition ellipse is
    // drawn clockwise from 12 o'clock, so turning it 225° puts the start at the lower left.
    private const float Sweep = 0.75f;
    private const float StartAngle = 225f;

    private readonly Border _host = new();
    private CompositionEllipseGeometry? _valueArc;
    private CompositionEllipseGeometry? _glowArc;
    private CompositionSpriteShape? _track;
    private CompositionSpriteShape? _value;
    private CompositionSpriteShape? _glow;

    public Gauge()
    {
        Width = Height = Tokens.Number("Gauge.Size");
        IsHitTestVisible = false;
        Content = _host;
        Loaded += (_, _) => Build();
        ActualThemeChanged += (_, _) => Colorize();
    }

    /// <summary>How much of the arc is filled, 0 to 1.</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    private void Build()
    {
        if (_value is not null)
            return;

        var compositor = ElementCompositionPreview.GetElementVisual(_host).Compositor;
        var size = (float)Tokens.Number("Gauge.Size");
        var stroke = (float)Tokens.Number("Gauge.StrokeThickness");
        var glowStroke = (float)Tokens.Number("Gauge.GlowThickness");
        var center = new Vector2(size / 2);
        var radius = new Vector2((size - glowStroke) / 2); // leaves room for the glow inside the bounds

        CompositionSpriteShape Arc(CompositionEllipseGeometry geometry, float thickness)
        {
            geometry.Center = center;
            geometry.Radius = radius;
            var shape = compositor.CreateSpriteShape(geometry);
            shape.StrokeThickness = thickness;
            shape.StrokeStartCap = shape.StrokeEndCap = CompositionStrokeCap.Round;
            shape.CenterPoint = center;
            shape.RotationAngleInDegrees = StartAngle;
            return shape;
        }

        var trackArc = compositor.CreateEllipseGeometry();
        trackArc.TrimEnd = Sweep;
        _track = Arc(trackArc, stroke);

        _glowArc = compositor.CreateEllipseGeometry();
        _glow = Arc(_glowArc, glowStroke);

        _valueArc = compositor.CreateEllipseGeometry();
        _value = Arc(_valueArc, stroke);

        var visual = compositor.CreateShapeVisual();
        visual.Size = new Vector2(size);
        visual.Shapes.Add(_track);
        visual.Shapes.Add(_glow);
        visual.Shapes.Add(_value);
        ElementCompositionPreview.SetElementChildVisual(_host, visual);

        Colorize();
        ShowValue(animate: false);
    }

    /// <summary>Takes the track and accent colours of the current theme.</summary>
    private void Colorize()
    {
        if (_value is null || _track is null || _glow is null)
            return;

        var compositor = _value.Compositor;
        var theme = ActualTheme;
        var accent = Tokens.ThemeColor("Accent.Color", theme);
        var accent2 = Tokens.ThemeColor("Accent2.Color", theme);
        var text = Tokens.ThemeColor("Text.PrimaryColor", theme);

        _track.StrokeBrush = compositor.CreateColorBrush(Color.FromArgb(0x14, text.R, text.G, text.B)); // 8%, like Surface.Track

        // Along the arc the gradient runs from the second accent (start) to the first (end).
        CompositionLinearGradientBrush Gradient(byte alpha)
        {
            var brush = compositor.CreateLinearGradientBrush();
            brush.StartPoint = new Vector2(0, 0.5f);
            brush.EndPoint = new Vector2(1, 0.5f);
            brush.ColorStops.Add(compositor.CreateColorGradientStop(0, Color.FromArgb(alpha, accent2.R, accent2.G, accent2.B)));
            brush.ColorStops.Add(compositor.CreateColorGradientStop(1, Color.FromArgb(alpha, accent.R, accent.G, accent.B)));
            return brush;
        }

        _value.StrokeBrush = Gradient(0xFF);
        _glow.StrokeBrush = Gradient((byte)(255 * Tokens.Number("Gauge.GlowOpacity")));
    }

    private void ShowValue(bool animate)
    {
        if (_valueArc is null || _glowArc is null || _value is null || _glow is null)
            return;

        var share = double.IsFinite(Value) ? (float)Math.Clamp(Value, 0, 1) : 0f;
        var end = share * Sweep;

        // An empty arc with round caps would still draw a dot; shapes have no visibility, so an
        // empty one is scaled to nothing instead.
        _value.Scale = _glow.Scale = share > 0.001f ? Vector2.One : Vector2.Zero;

        if (!animate || !Motion.Enabled)
        {
            _valueArc.TrimEnd = _glowArc.TrimEnd = end;
            return;
        }

        var compositor = _valueArc.Compositor;
        var glide = compositor.CreateScalarKeyFrameAnimation();
        glide.InsertKeyFrame(1, end, Motion.Easing(compositor));
        glide.Duration = Motion.Slow;
        _valueArc.StartAnimation("TrimEnd", glide);
        _glowArc.StartAnimation("TrimEnd", glide);
    }
}

