using System.Numerics;
using AuraBar.App.Shell;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using VirtualKey = Windows.System.VirtualKey;

namespace AuraBar.App.Controls;

public sealed partial class HoldTile : UserControl
{
    public static readonly DependencyProperty KindProperty = Register<string>(nameof(Kind), "");
    public static readonly DependencyProperty LabelProperty = Register<string>(nameof(Label), "");
    public static readonly DependencyProperty HintProperty = Register<string>(nameof(Hint), "");
    public static readonly DependencyProperty ToneProperty = Register<SolidColorBrush?>(nameof(Tone), null);
    public static readonly DependencyProperty RequiresHoldProperty = Register(nameof(RequiresHold), true);

    private static string HoldingHint => AuraBar.Core.Services.Loc.T("Keep holding…");

    private readonly DispatcherQueueTimer _holdTimer;
    private Brush? _hintBrush;
    private CompositionEllipseGeometry? _circle; // its TrimEnd is the progress
    private CompositionSpriteShape? _arc;
    private ShapeVisual? _ring;
    private bool _holding;

    public HoldTile()
    {
        InitializeComponent();

        // One-shot, and only ever running while the tile is physically held down.
        _holdTimer = DispatcherQueue.CreateTimer();
        _holdTimer.IsRepeating = false;
        _holdTimer.Interval = TimeSpan.FromMilliseconds(Tokens.Number("Motion.HoldToConfirmMs"));
        _holdTimer.Tick += (_, _) => Complete();

        // The button marks pointer and key events handled, so listen to handled ones too.
        TileButton.AddHandler(PointerPressedEvent, new PointerEventHandler(OnPointerPressed), true);
        TileButton.AddHandler(PointerReleasedEvent, new PointerEventHandler(OnPointerEnded), true);
        TileButton.AddHandler(PointerCanceledEvent, new PointerEventHandler(OnPointerEnded), true);
        TileButton.AddHandler(PointerCaptureLostEvent, new PointerEventHandler(OnPointerEnded), true);
        TileButton.AddHandler(PointerExitedEvent, new PointerEventHandler(OnPointerEnded), true);
        TileButton.AddHandler(KeyDownEvent, new KeyEventHandler(OnKeyDown), true);
        TileButton.AddHandler(KeyUpEvent, new KeyEventHandler(OnKeyUp), true);
        TileButton.LostFocus += (_, _) => CancelHold();

        // Hidden through its composition visual — the same property the fade animates. (An
        // Opacity="0" in XAML would win over the animation and keep the tint invisible.)
        ElementCompositionPreview.GetElementVisual(Tint).Opacity = 0;
    }

    /// <summary>Raised once the action is confirmed (a full hold, or a click when no hold is required).</summary>
    public event EventHandler? Confirmed;

    /// <summary>Icon name (see <see cref="Icon"/>).</summary>
    public string Kind
    {
        get => (string)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>Caption under the label, e.g. "Hold 1 s".</summary>
    public string Hint
    {
        get => (string)GetValue(HintProperty);
        set => SetValue(HintProperty, value);
    }

    /// <summary>The action's colour: icon, ring, and the tile's tint while holding.</summary>
    public SolidColorBrush? Tone
    {
        get => (SolidColorBrush?)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    /// <summary>False for harmless actions (Lock) that fire on a plain click.</summary>
    public bool RequiresHold
    {
        get => (bool)GetValue(RequiresHoldProperty);
        set => SetValue(RequiresHoldProperty, value);
    }

    /// <summary>Abandons a hold in progress (the tab or panel is going away).</summary>
    public void CancelHold()
    {
        if (!_holding)
            return;
        _holding = false;
        _holdTimer.Stop();
        ShowHolding(false, animate: true);
    }

    private static DependencyProperty Register<T>(string name, T defaultValue) =>
        DependencyProperty.Register(
            name,
            typeof(T),
            typeof(HoldTile),
            new PropertyMetadata(defaultValue, static (d, _) => ((HoldTile)d).Apply()));

    private void Apply()
    {
        Icon.SetKind(Glyph, Kind);
        LabelText.Text = Label;
        if (!_holding)
            HintText.Text = Hint;
        AutomationProperties.SetName(TileButton, RequiresHold ? $"{Label}, hold to confirm" : Label);

        if (Tone is not { } tone)
            return;
        Glyph.Stroke = tone;
        Tint.Background = new SolidColorBrush(tone.Color) { Opacity = Tokens.Number("Tone.TintOpacity") };
        Tint.BorderBrush = new SolidColorBrush(tone.Color) { Opacity = Tokens.Number("Tone.StrokeOpacity") };
        if (_arc is not null)
            _arc.StrokeBrush = _arc.Compositor.CreateColorBrush(tone.Color);
    }

    // ── Input ───────────────────────────────────────────────────────────────

    private void OnClick(object sender, RoutedEventArgs e)
    {
        if (!RequiresHold)
            Confirmed?.Invoke(this, EventArgs.Empty);
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(TileButton);
        if (point.PointerDeviceType != PointerDeviceType.Mouse || point.Properties.IsLeftButtonPressed)
            BeginHold();
    }

    private void OnPointerEnded(object sender, PointerRoutedEventArgs e) => CancelHold();

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Space or VirtualKey.Enter && !e.KeyStatus.WasKeyDown)
            BeginHold();
    }

    private void OnKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Space or VirtualKey.Enter)
            CancelHold();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) => CancelHold();

    // ── Hold ────────────────────────────────────────────────────────────────

    private void BeginHold()
    {
        if (!RequiresHold || _holding)
            return;
        _holding = true;
        ShowHolding(true, animate: true);
        _holdTimer.Start();
    }

    private void Complete()
    {
        if (!_holding)
            return;
        _holding = false;
        ShowHolding(false, animate: false);
        Confirmed?.Invoke(this, EventArgs.Empty);
    }

    private void ShowHolding(bool holding, bool animate)
    {
        EnsureRing();

        _hintBrush ??= HintText.Foreground;
        HintText.Text = holding ? HoldingHint : Hint;
        HintText.Foreground = holding && Tone is { } tone ? tone : _hintBrush;

        var tint = ElementCompositionPreview.GetElementVisual(Tint);
        var compositor = tint.Compositor;
        var hold = TimeSpan.FromMilliseconds(Tokens.Number("Motion.HoldToConfirmMs"));

        if (!animate)
        {
            _circle!.StopAnimation("TrimEnd");
            _circle.TrimEnd = 0;
            _ring!.Opacity = 0;
            tint.StopAnimation("Opacity");
            tint.Opacity = 0;
            return;
        }

        // The ring always animates — it is the progress indicator, not decoration.
        var fill = compositor.CreateScalarKeyFrameAnimation();
        fill.InsertKeyFrame(1, holding ? 1 : 0, compositor.CreateLinearEasingFunction());
        fill.Duration = holding ? hold : Motion.Fast;
        _circle!.StartAnimation("TrimEnd", fill);

        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, holding ? 1 : 0, Motion.Easing(compositor));
        fade.Duration = Motion.Fast;
        tint.StartAnimation("Opacity", fade);

        // The ring appears at once but fades out with the tint when the hold is abandoned.
        if (holding)
        {
            _ring!.StopAnimation("Opacity");
            _ring.Opacity = 1;
        }
        else
        {
            _ring!.StartAnimation("Opacity", fade);
        }
    }

    private void EnsureRing()
    {
        if (_arc is not null)
            return;

        var compositor = ElementCompositionPreview.GetElementVisual(RingHost).Compositor;
        var size = (float)Tokens.Number("Power.RingSize");
        var thickness = (float)Tokens.Number("Power.RingThickness");
        var center = new Vector2(size / 2);

        var circle = _circle = compositor.CreateEllipseGeometry();
        circle.Center = center;
        circle.Radius = new Vector2((size - thickness) / 2);
        circle.TrimEnd = 0;

        _arc = compositor.CreateSpriteShape(circle);
        _arc.StrokeThickness = thickness;
        _arc.StrokeStartCap = CompositionStrokeCap.Round;
        _arc.StrokeEndCap = CompositionStrokeCap.Round;
        _arc.CenterPoint = center;
        // No rotation needed: a composition ellipse already starts at 12 o'clock, going clockwise.
        if (Tone is { } tone)
            _arc.StrokeBrush = compositor.CreateColorBrush(tone.Color);

        _ring = compositor.CreateShapeVisual();
        _ring.Size = new Vector2(size);
        _ring.Opacity = 0; // a zero-length arc with round caps would still draw a dot
        _ring.Shapes.Add(_arc);
        ElementCompositionPreview.SetElementChildVisual(RingHost, _ring);
    }
}
