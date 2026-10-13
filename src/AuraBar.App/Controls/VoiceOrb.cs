using System.Numerics;
using AuraBar.App.Shell;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AuraBar.App.Controls;

/// <summary>
/// The picture of voice mode: particles fly in from the left and right edges, gather in the
/// middle, then open into an infinity loop they keep travelling along. It swells with the voice.
/// Each particle is a small sprite the GPU moves — composition animations, on the compositor
/// thread, nothing redrawn per frame — and they exist only while <see cref="IsActive"/> is true.
/// </summary>
public sealed partial class VoiceOrb : Grid
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(VoiceOrb), new PropertyMetadata(false, static (d, _) => ((VoiceOrb)d).Rebuild()));

    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(double), typeof(VoiceOrb), new PropertyMetadata(0.0, static (d, _) => ((VoiceOrb)d).ShowLevel()));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(Brush), typeof(VoiceOrb), new PropertyMetadata(null, static (d, _) => ((VoiceOrb)d).Rebuild()));

    public static readonly DependencyProperty SecondToneProperty = DependencyProperty.Register(
        nameof(SecondTone), typeof(Brush), typeof(VoiceOrb), new PropertyMetadata(null, static (d, _) => ((VoiceOrb)d).Rebuild()));

    // Points of the loop a particle passes per lap; straight lines between them read as a curve.
    private const int LoopSteps = 32;

    // The soft dot every particle is drawn with (tinted per particle). Loaded once.
    private static LoadedImageSurface? dot;

    private ContainerVisual? _visual;
    private float _lastScale = 1;
    private float _swell;
    private TimeSpan _swellTime;

    public VoiceOrb()
    {
        SizeChanged += (_, _) => Rebuild();
        Unloaded += (_, _) => Clear();
        Loaded += (_, _) => Rebuild();
    }

    /// <summary>True while voice mode is on: the particles come in and loop.</summary>
    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    /// <summary>How loud the voice is, 0 to 1: the loop swells with it.</summary>
    public double Level
    {
        get => (double)GetValue(LevelProperty);
        set => SetValue(LevelProperty, value);
    }

    /// <summary>Main colour of the particles.</summary>
    public Brush? Tone
    {
        get => (Brush?)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    /// <summary>Second colour, mixed in.</summary>
    public Brush? SecondTone
    {
        get => (Brush?)GetValue(SecondToneProperty);
        set => SetValue(SecondToneProperty, value);
    }

    private void Clear()
    {
        if (_visual is null)
            return;
        ElementCompositionPreview.SetElementChildVisual(this, null);
        _visual.Dispose();
        _visual = null;
    }

    private void Rebuild()
    {
        Clear();
        var (width, height) = ((float)ActualWidth, (float)ActualHeight);
        if (!IsActive || !IsLoaded || width <= 0 || height <= 0)
            return;

        var compositor = ElementCompositionPreview.GetElementVisual(this).Compositor;
        var root = compositor.CreateContainerVisual();
        root.Size = new Vector2(width, height);
        root.CenterPoint = new Vector3(width / 2, height / 2, 0);

        var count = Tokens.Count("Voice.ParticleCount");
        var loopWidth = (float)Tokens.Number("Voice.LoopWidth");
        var spread = (float)Tokens.Number("Voice.LoopSpread");
        var blob = (float)Tokens.Number("Voice.GatherRadius");
        var minSize = (float)Tokens.Number("Voice.ParticleMin");
        var maxSize = (float)Tokens.Number("Voice.ParticleMax");
        var loop = TimeSpan.FromMilliseconds(Tokens.Number("Voice.LoopMs"));
        var intro = TimeSpan.FromMilliseconds(Tokens.Number("Voice.IntroMs"));
        var stagger = Tokens.Number("Voice.IntroStaggerMs");
        var gatherAt = (float)Tokens.Number("Voice.GatherAt");
        var animate = Motion.Enabled;

        var first = (Tone as SolidColorBrush)?.Color ?? Color.FromArgb(255, 255, 255, 255);
        var second = (SecondTone as SolidColorBrush)?.Color ?? first;
        // A few shared brushes instead of one per particle: the dot's shape, filled with a colour.
        dot ??= LoadedImageSurface.StartLoadFromUri(new Uri(Path.Combine(AppContext.BaseDirectory, "Assets", "Particle.png")));
        var shape = compositor.CreateSurfaceBrush(dot);
        CompositionBrush[] brushes =
        [
            Tinted(compositor, shape, first),
            Tinted(compositor, shape, second),
            Tinted(compositor, shape, Color.FromArgb(170, first.R, first.G, first.B)),
            Tinted(compositor, shape, Color.FromArgb(120, second.R, second.G, second.B)),
        ];

        var centre = new Vector2(width / 2, height / 2);
        var linear = compositor.CreateLinearEasingFunction();
        var arrive = compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0.7f), new Vector2(0.2f, 1f));
        var open = compositor.CreateCubicBezierEasingFunction(new Vector2(0.6f, 0f), new Vector2(0.2f, 1f));
        var random = new Random(7); // the same picture every time

        for (var i = 0; i < count; i++)
        {
            var phase = MathF.Tau * i / count;
            // Each particle keeps its own small distance from the line, so the loop is a ribbon.
            var away = new Vector2((random.NextSingle() - 0.5f) * 2 * spread, (random.NextSingle() - 0.5f) * 2 * spread);
            var home = centre + OnLoop(phase, loopWidth) + away;

            // Two visuals per particle, so two movements can run at once: the outer one arrives,
            // the inner one travels the loop.
            var arrival = compositor.CreateContainerVisual();
            var particle = compositor.CreateSpriteVisual();
            var size = minSize + (maxSize - minSize) * random.NextSingle() * random.NextSingle();
            particle.Size = new Vector2(size);
            particle.AnchorPoint = new Vector2(0.5f);
            particle.Brush = brushes[i % brushes.Length];
            particle.Offset = new Vector3(home, 0);
            arrival.Children.InsertAtTop(particle);
            root.Children.InsertAtTop(arrival);
            if (!animate)
                continue;

            var delay = TimeSpan.FromMilliseconds(random.NextDouble() * stagger);

            // Travelling along the loop, for ever — held at its first point until the particle has arrived.
            var travel = compositor.CreateVector3KeyFrameAnimation();
            for (var step = 0; step <= LoopSteps; step++)
            {
                var at = centre + OnLoop(phase + MathF.Tau * step / LoopSteps, loopWidth) + away;
                travel.InsertKeyFrame((float)step / LoopSteps, new Vector3(at, 0), linear);
            }

            travel.Duration = loop;
            travel.IterationBehavior = AnimationIterationBehavior.Forever;
            travel.DelayTime = intro + delay;
            travel.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            particle.StartAnimation("Offset", travel);

            // Arriving: from the left or right edge to a cluster in the middle, then out to its place.
            var fromLeft = i % 2 == 0;
            var edge = new Vector2(fromLeft ? -maxSize * 2 : width + maxSize * 2, random.NextSingle() * height);
            var gather = centre + new Vector2((random.NextSingle() - 0.5f) * 2 * blob, (random.NextSingle() - 0.5f) * 2 * blob);
            var fly = compositor.CreateVector3KeyFrameAnimation();
            fly.InsertKeyFrame(0, new Vector3(edge - home, 0));
            fly.InsertKeyFrame(gatherAt, new Vector3(gather - home, 0), arrive);
            fly.InsertKeyFrame(1, Vector3.Zero, open);
            fly.Duration = intro;
            fly.DelayTime = delay;
            fly.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            arrival.StartAnimation("Offset", fly);
        }

        // Nothing shows outside the control while the particles are still on their way in.
        root.Clip = compositor.CreateInsetClip();
        _visual = root;
        _lastScale = 1;
        _swell = (float)Tokens.Number("Voice.Swell");
        _swellTime = TimeSpan.FromMilliseconds(Tokens.Number("Voice.SwellMs"));
        ElementCompositionPreview.SetElementChildVisual(this, root);
        ShowLevel();
    }

    private static CompositionBrush Tinted(Compositor compositor, CompositionBrush shape, Color color)
    {
        var brush = compositor.CreateMaskBrush();
        brush.Source = compositor.CreateColorBrush(color);
        brush.Mask = shape;
        return brush;
    }

    /// <summary>A point of the figure eight (a lemniscate), <paramref name="width"/> wide, around the origin.</summary>
    private static Vector2 OnLoop(float angle, float width)
    {
        var (sin, cos) = MathF.SinCos(angle);
        var scale = width / 2 / (1 + sin * sin);
        return new Vector2(scale * cos, scale * sin * cos);
    }

    private void ShowLevel()
    {
        if (_visual is null)
            return;

        // In steps, so a steady voice does not start a new animation every few milliseconds.
        var scale = 1 + MathF.Round((float)Math.Clamp(Level, 0, 1) * 20) / 20 * _swell;
        if (scale == _lastScale)
            return;
        _lastScale = scale;

        var target = new Vector3(scale, scale, 1);
        if (!Motion.Enabled)
        {
            _visual.Scale = target;
            return;
        }

        var swell = _visual.Compositor.CreateVector3KeyFrameAnimation();
        swell.InsertKeyFrame(1, target);
        swell.Duration = _swellTime;
        _visual.StartAnimation("Scale", swell);
    }
}
