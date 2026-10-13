using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using AuraBar.App.Pages;
using AuraBar.App.Shell;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Interop;
using AuraBar.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Composition;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using WinRT.Interop;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using Icon = AuraBar.App.Controls.Icon;

namespace AuraBar.App;

/// <summary>What a tap on the closed notch asks for, besides opening the panel.</summary>
public enum NotchCommand
{
    /// <summary>Previous track.</summary>
    Previous,

    /// <summary>Play or pause.</summary>
    PlayPause,

    /// <summary>Next track.</summary>
    Next,

    /// <summary>Cancel the shutdown timer.</summary>
    CancelTimer,
}

/// <summary>
/// The shell (docs/design-v3/DESIGN-V3.md §1, §6): one window and one shape. Closed, it is the
/// dewdrop notch hanging from the top screen edge; opened, the same shape grows into the panel.
/// The window is created once and never resized — only the shape, and the region the window is
/// clipped to, change. Closed it never takes focus and is idle unless something visibly changes:
/// one wake-up per minute while a clock shows, one per second only during a countdown or while
/// the hover card is open. Pages are created on first use and cached.
/// </summary>
public sealed partial class ShellWindow : Window
{
    private enum NotchState
    {
        Idle,
        Clock,
        Media,
        Hover,
        Focus,
        Answer,
        Copied,
        Timer,
        Voice,
    }

    private const VirtualKey CommaKey = (VirtualKey)188;

    // How often the pointer's position is re-checked while it is over the notch.
    private static readonly TimeSpan HoverWatchInterval = TimeSpan.FromMilliseconds(250);

    private readonly ModuleRegistry _modules;
    private readonly ISettingsService _settings;
    private readonly IAppLogger _logger;
    private readonly IServiceProvider _services;
    private readonly IDisposable _frame;        // kept alive: the frameless window hook
    private readonly IDisposable _transparency; // kept alive: the see-through background hook
    private readonly WindowSubclass _messages;
    private readonly Dictionary<string, Page> _pages = [];
    private readonly List<RadioButton> _tabButtons = [];
    private readonly DispatcherQueueTimer _clockTimer;
    private readonly DispatcherQueueTimer _secondTimer;
    private readonly DispatcherQueueTimer _hoverTimer;
    private readonly DispatcherQueueTimer _copiedTimer;
    private readonly SpriteVisual _shadowVisual;
    private readonly DropShadow _shadow;

    // The shape's outline; its points are moved, never rebuilt, while it morphs.
    private readonly PathFigure _figure = new() { IsClosed = true, IsFilled = true };
    private readonly LineSegment _top = new();
    private readonly QuadraticBezierSegment _rightShoulder = new();
    private readonly LineSegment _rightSide = new();
    private readonly ArcSegment _bottomRight = new() { SweepDirection = SweepDirection.Clockwise };
    private readonly LineSegment _bottom = new();
    private readonly ArcSegment _bottomLeft = new() { SweepDirection = SweepDirection.Clockwise };
    private readonly LineSegment _leftSide = new();
    private readonly QuadraticBezierSegment _leftShoulder = new();
    private readonly RectangleGeometry _notchClip = new();
    private readonly RectangleGeometry _panelClip = new();

    // Panel
    private IFeatureModule? _active;
    private bool _syncingTabs;
    private bool _thumbPlaced; // false until the tab strip has been measured once
    private bool _tabRowHovered;
    private DispatcherQueueTimer? _toastTimer;
    private int _autoHideSuspensions;
    private int _transition; // bumped on every open/close so a stale completion is ignored
    private nint _previousForeground;

    // Notch
    private PillPosition _position;
    private bool _notchWanted;
    private bool _showClock;
    private bool _hovered;
    private bool _answerReady;
    private bool _copied;
    private DateTimeOffset? _shutdownAt;
    private DateTimeOffset? _focusEndsAt;
    private TimeSpan _focusTotal;
    private MediaSessionInfo? _session;
    private string? _voiceText; // a voice conversation is running in the notch
    private int _voiceStep;
    private NotchState _state = NotchState.Idle;
    private bool? _barsRunning;

    // Shape
    private NotchSize _size;
    private NotchSize _from;
    private NotchSize _to;
    private long _morphStart;
    private double _morphMs;
    private bool _morphing;
    private Action? _afterMorph;
    private double _reach;      // how far around the shape the window stays visible (shadow / glow)
    private double _morphReach; // the larger of the old and new reach, while morphing
    private double _scale = 1;

    internal ShellWindow(
        ModuleRegistry modules,
        ISettingsService settings,
        IAppLogger logger,
        IServiceProvider services,
        PillPosition position)
    {
        _modules = modules;
        _settings = settings;
        _logger = logger;
        _services = services;
        _position = position;

        InitializeComponent();
        Hwnd = WindowNative.GetWindowHandle(this);

        var presenter = OverlappedPresenter.Create();
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(hasBorder: false, hasTitleBar: false);
        AppWindow.SetPresenter(presenter);
        // Only after the presenter is attached: set earlier, "always on top" is silently not applied
        // (and the window then also refuses a plain SetWindowPos(HWND_TOPMOST)).
        presenter.IsAlwaysOnTop = true;
        AppWindow.IsShownInSwitchers = false;
        WindowInterop.MakeToolWindow(Hwnd, noActivate: true);
        _frame = WindowInterop.RemoveFrame(Hwnd);
        _transparency = WindowInterop.MakeTransparent(Hwnd);
        SystemBackdrop = new TransparentBackdrop();

        _figure.Segments.Add(_top);
        _figure.Segments.Add(_rightShoulder);
        _figure.Segments.Add(_rightSide);
        _figure.Segments.Add(_bottomRight);
        _figure.Segments.Add(_bottom);
        _figure.Segments.Add(_bottomLeft);
        _figure.Segments.Add(_leftSide);
        _figure.Segments.Add(_leftShoulder);
        var geometry = new PathGeometry();
        geometry.Figures.Add(_figure);
        Shape.Data = geometry;
        NotchLayer.Clip = _notchClip;
        PanelLayer.Clip = _panelClip;

        // The shadow is cast by the shape itself, on the compositor.
        var compositor = ElementCompositionPreview.GetElementVisual(ShadowHost).Compositor;
        _shadow = compositor.CreateDropShadow();
        _shadowVisual = compositor.CreateSpriteVisual();
        _shadowVisual.Shadow = _shadow;
        ElementCompositionPreview.SetElementChildVisual(ShadowHost, _shadowVisual);

        // Hidden through their composition visuals, the property their fades animate.
        ElementCompositionPreview.GetElementVisual(Toast).Opacity = 0;
        ElementCompositionPreview.GetElementVisual(SettingsButton).Opacity = 0;

        BuildTabs();
        AddAccelerators();

        // The thumb can only be sized once the tabs have been measured for the first time.
        TabStrip.SizeChanged += (_, _) =>
        {
            if (!_thumbPlaced)
                MoveThumb(animate: false);
        };

        _clockTimer = DispatcherQueue.CreateTimer();
        _clockTimer.IsRepeating = false;
        _clockTimer.Tick += (_, _) => UpdateClock();

        _secondTimer = DispatcherQueue.CreateTimer();
        _secondTimer.Interval = TimeSpan.FromSeconds(1);
        _secondTimer.Tick += (_, _) => UpdateEverySecond();

        _hoverTimer = DispatcherQueue.CreateTimer();
        _hoverTimer.Interval = HoverWatchInterval;
        _hoverTimer.Tick += (_, _) =>
        {
            if (!IsPointerOverShape())
                SetHovered(false);
        };

        _copiedTimer = DispatcherQueue.CreateTimer();
        _copiedTimer.IsRepeating = false;
        _copiedTimer.Interval = TimeSpan.FromMilliseconds(Tokens.Number("Notch.CopiedMs"));
        _copiedTimer.Tick += (_, _) =>
        {
            _copied = false;
            UpdateState();
        };

        _reach = _morphReach = Tokens.Number("Notch.Reach");
        _size = SizeOf(NotchState.Idle);
        ApplyShadowStyle();
        ApplySize();
        UpdateBars();
        Root.ActualThemeChanged += (_, _) => ApplyShadowStyle();

        // Follow monitor, resolution, DPI and taskbar changes by event — no polling.
        _messages = new WindowSubclass(Hwnd, (message, _, _) =>
        {
            if (message is WindowInterop.WM_DISPLAYCHANGE or WindowInterop.WM_SETTINGCHANGE or WindowInterop.WM_DPICHANGED)
                DispatcherQueue.TryEnqueue(Place);
            return false;
        });

        Activated += OnActivated;
        // Alt+F4 must close the panel, not destroy the pre-created window.
        AppWindow.Closing += (_, e) =>
        {
            e.Cancel = true;
            HidePanel(byDeactivation: false);
        };
        Closed += (_, _) =>
        {
            StopMorph();
            _clockTimer.Stop();
            _secondTimer.Stop();
            _hoverTimer.Stop();
            _copiedTimer.Stop();
            _toastTimer?.Stop();
            _messages.Dispose();
            _transparency.Dispose();
            _frame.Dispose();
        };
    }

    /// <summary>Native handle; also hosts the global hotkey.</summary>
    public nint Hwnd { get; }

    /// <summary>Whether the panel is open (or growing open).</summary>
    public bool IsOpen { get; private set; }

    /// <summary>Whether the window is on screen at all (as a notch or as the panel).</summary>
    public bool IsShown { get; private set; }

    /// <summary>Whether the pointer is over the closed notch.</summary>
    public bool IsHovered => _hovered;

    /// <summary>Tick count of the last close caused by losing focus; see ShellController.Toggle.</summary>
    public long LastAutoCloseTick { get; private set; } = long.MinValue / 2;

    /// <summary>Raised when the closed notch is clicked or tapped.</summary>
    public event EventHandler? Clicked;

    /// <summary>Raised when something is dragged over the closed notch.</summary>
    public event EventHandler? DragEntered;

    /// <summary>Raised when the pointer enters or leaves the closed notch.</summary>
    public event EventHandler? HoverChanged;

    /// <summary>Raised by the hover card's buttons and by a click on the shutdown countdown.</summary>
    public event EventHandler<NotchCommand>? CommandRequested;

    /// <summary>Raised once the panel has fully shrunk back into the notch.</summary>
    public event EventHandler? Hidden;

    // ── Panel ───────────────────────────────────────────────────────────────

    /// <summary>Grows the notch into the panel and gives it the keyboard.</summary>
    public void ShowPanel()
    {
        if (IsOpen)
            return;

        // Which tab to show: always Ask if the user chose that, otherwise where they left off.
        // Chosen while still closed, so the page is laid out before the shape starts growing.
        var settings = _settings.Current;
        var start = settings.OpenOn == StartTab.Ask
            ? _modules.Tabs.FirstOrDefault(m => m.Id == "chat")
            : _active ?? _modules.Tabs.FirstOrDefault(m => m.Id == settings.LastTab);
        start ??= _active ?? _modules.Tabs[0];
        Select(start, animate: false);

        SetHovered(false);
        IsOpen = true;
        _transition++;
        _afterMorph = null;
        start.OnActivated();
        UpdateWindowVisibility();
        NotchLayer.Visibility = Visibility.Collapsed;
        PanelLayer.Visibility = Visibility.Visible;
        Scrim.Visibility = Visibility.Visible;
        AutomationProperties.SetName(Stage, "AuraBar");

        // Closed, the window never takes focus; open, it is a normal window with the keyboard.
        _previousForeground = WindowInterop.GetForeground();
        WindowInterop.SetNoActivate(Hwnd, false);
        Activate();
        WindowInterop.BringToForeground(Hwnd);

        var animate = Motion.Enabled;
        Retarget(animate, Tokens.Number("Panel.MorphMs"));
        FadeIn(PanelLayer, animate, TimeSpan.FromMilliseconds(Tokens.Number("Panel.ContentDelayMs")));
        UpdateTimers();
        UpdateBars();

        var index = IndexOf(_active);
        if (index < _tabButtons.Count)
            _tabButtons[index].Focus(FocusState.Programmatic);
    }

    /// <summary>Shrinks the panel back into the notch and stops the active tab.</summary>
    public void HidePanel(bool byDeactivation)
    {
        if (!IsOpen)
            return;
        IsOpen = false;
        if (byDeactivation)
            LastAutoCloseTick = Environment.TickCount64;

        _active?.OnDeactivated();
        _toastTimer?.Stop();
        ElementCompositionPreview.GetElementVisual(Toast).Opacity = 0;
        Scrim.Visibility = Visibility.Collapsed;
        AutomationProperties.SetName(Stage, "AuraBar — open panel");

        // Back to a window that cannot take focus; hand the keyboard back to where it was.
        WindowInterop.SetNoActivate(Hwnd, true);
        if (!byDeactivation && _previousForeground != 0 && WindowInterop.GetForeground() == Hwnd)
            WindowInterop.BringToForeground(_previousForeground);

        var animate = Motion.Enabled && IsShown;
        var transition = ++_transition;
        Fade(ElementCompositionPreview.GetElementVisual(PanelLayer), 0, animate);
        ResolveState();
        _afterMorph = () =>
        {
            if (transition != _transition)
                return; // reopened while shrinking
            PanelLayer.Visibility = Visibility.Collapsed;
            NotchLayer.Visibility = Visibility.Visible;
            FadeIn(NotchLayer, animate, TimeSpan.Zero);
            UpdateWindowVisibility();
            UpdateTimers();
            UpdateBars();
            Hidden?.Invoke(this, EventArgs.Empty);
        };
        Retarget(animate, Tokens.Number("Panel.MorphMs"));
    }

    /// <summary>Shows <paramref name="message"/> at the bottom of the panel, then fades it out.</summary>
    public void ShowToast(string message)
    {
        if (!IsOpen)
            return;

        if (_toastTimer is null)
        {
            // One-shot; it can only be running while the panel is open (HidePanel stops it).
            _toastTimer = DispatcherQueue.CreateTimer();
            _toastTimer.IsRepeating = false;
            _toastTimer.Interval = TimeSpan.FromMilliseconds(Tokens.Number("Motion.ToastDismissMs"));
            _toastTimer.Tick += (_, _) => Fade(ElementCompositionPreview.GetElementVisual(Toast), 0, animate: true);
        }

        ToastText.Text = message;
        Fade(ElementCompositionPreview.GetElementVisual(Toast), 1, animate: true);
        _toastTimer.Stop();
        _toastTimer.Start();
    }

    /// <summary>Applies AuraBar's own light / dark / follow-Windows choice to the whole shape.</summary>
    public void ApplyTheme(AppTheme theme) => Root.RequestedTheme = theme switch
    {
        AppTheme.Light => ElementTheme.Light,
        AppTheme.Dark => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    /// <summary>Makes the shell pick up a newly chosen accent.</summary>
    public void RefreshAccent()
    {
        AccentService.Refresh(Root);
        ApplyShadowStyle();
    }

    /// <summary>Switches to the tab with <paramref name="id"/> ("chat", "folders"…), if there is one.</summary>
    public void ShowTab(string id)
    {
        if (_modules.Tabs.FirstOrDefault(m => m.Id == id) is { } module)
            Select(module, animate: IsOpen);
    }

    /// <summary>Opens the Settings page (also reachable with Ctrl+,).</summary>
    public void ShowSettings() => Select(_modules.Settings, animate: IsOpen);

    /// <summary>
    /// Keeps the panel open while it does not have focus — for system dialogs it opens itself.
    /// Dispose the result to resume; the panel then takes focus back.
    /// </summary>
    public IDisposable SuspendAutoHide()
    {
        _autoHideSuspensions++;
        return new AutoHideSuspension(this);
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated && _autoHideSuspensions == 0)
            HidePanel(byDeactivation: true);
    }

    private sealed class AutoHideSuspension(ShellWindow shell) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            // Take focus back first, so the panel is the active window again before
            // deactivation starts closing it.
            if (shell.IsOpen)
            {
                shell.Activate();
                WindowInterop.BringToForeground(shell.Hwnd);
            }

            shell._autoHideSuspensions--;
        }
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e) => ShowSettings();

    private void OnScrimTapped(object sender, TappedRoutedEventArgs e) => HidePanel(byDeactivation: false);

    // ── Notch (the closed state) ────────────────────────────────────────────

    /// <summary>Whether the notch should be on screen while the panel is closed.</summary>
    public void SetNotchVisible(bool visible)
    {
        _notchWanted = visible;
        UpdateWindowVisibility();
    }

    /// <summary>Moves the shell along the top edge.</summary>
    public void SetPosition(PillPosition position)
    {
        if (_position == position)
            return;
        _position = position;
        if (IsShown)
            Place();
    }

    /// <summary>Whether the idle notch shows the time.</summary>
    public void SetShowClock(bool show)
    {
        _showClock = show;
        UpdateState();
    }

    /// <summary>The global hotkey as text ("Ctrl+Alt+Space"), shown as a hint beside "Answer ready".</summary>
    public void SetHotkeyText(string text) => HotkeyHint.Text = text.Replace('+', ' ');

    /// <summary>What is playing, or <c>null</c> when nothing is.</summary>
    public void SetMedia(MediaSessionInfo? session, ImageSource? art)
    {
        _session = session;
        ArtBrush.ImageSource = art;
        HoverArtBrush.ImageSource = art;

        if (session is not null)
        {
            var title = session.Title.Length > 0 ? session.Title : session.App.Name;
            TitleRun.Text = title;
            ArtistRun.Text = session.Artist.Length > 0 ? $"· {session.Artist}" : ""; // the line break between the runs is the space
            HoverTitle.Text = title;
            HoverSubtitle.Text = session.Artist.Length > 0 ? $"{session.Artist} · {session.App.Name}" : session.App.Name;

            PreviousButton.IsEnabled = session.CanSkipPrevious;
            NextButton.IsEnabled = session.CanSkipNext;
            PlayPauseButton.IsEnabled = session.CanPlayPause;
            // "pause" is two strokes; "play" is a filled triangle.
            Icon.SetKind(PlayPauseIcon, session.IsPlaying ? "pause" : "play");
            PlayPauseIcon.Fill = session.IsPlaying ? null : PlayPauseIcon.Stroke;
            AutomationProperties.SetName(PlayPauseButton, session.IsPlaying ? "Pause" : "Play");
            UpdateProgress();
        }

        UpdateState();
        UpdateBars();
    }

    /// <summary>Shows or clears "Answer ready".</summary>
    public void SetAnswerReady(bool ready)
    {
        if (_answerReady == ready)
            return;
        _answerReady = ready;
        UpdateState();
    }

    /// <summary>The moment of a scheduled shutdown to count down to, or <c>null</c> for none.</summary>
    public void SetShutdownAt(DateTimeOffset? at)
    {
        _shutdownAt = at;
        UpdateCountdown();
        UpdateState();
    }

    /// <summary>A running focus timer: when it ends and how long it is in total; <c>null</c> for none.</summary>
    public void SetFocus(DateTimeOffset? endsAt, TimeSpan total)
    {
        _focusEndsAt = endsAt;
        _focusTotal = total;
        UpdateFocus();
        UpdateState();
    }

    /// <summary>
    /// A voice conversation under way: what to say about it ("Listening", "Speaking"), or
    /// <c>null</c> when there is none. It takes the notch over while the panel is closed.
    /// </summary>
    public void SetVoice(string? text)
    {
        if (text is not null)
            VoiceText.Text = text;
        if ((text is null) == (_voiceText is null))
        {
            _voiceText = text;
            return;
        }

        _voiceText = text;
        if (text is null)
            SetVoiceLevel(0);
        UpdateState();
    }

    /// <summary>
    /// How loud the voice is right now, 0 to 1: the bars in the notch follow it. Called a few
    /// times a second — the bars step, they do not glide, so nothing is redrawn in between.
    /// </summary>
    public void SetVoiceLevel(double level)
    {
        if (_state != NotchState.Voice || IsOpen)
            return;

        // Each bar takes a different share of the level, and the shares travel along the row,
        // so the bars keep moving while someone talks at an even loudness.
        ReadOnlySpan<double> shares = [0.55, 0.85, 1.0, 0.7, 0.95, 0.6, 0.8];
        var full = Tokens.Number("Notch.VoiceBarsHeight");
        var rest = Tokens.Number("Notch.VoiceBarRest");
        _voiceStep++;
        for (var i = 0; i < VoiceBars.Children.Count; i++)
        {
            var share = shares[(i + _voiceStep) % shares.Length];
            ((FrameworkElement)VoiceBars.Children[i]).Height = Math.Max(rest, full * Math.Clamp(level * 1.4 * share, 0, 1));
        }
    }

    /// <summary>Briefly confirms a copy ("Copied · text"). Ignored while the panel is open.</summary>
    public void ShowCopied(string kind)
    {
        if (IsOpen || !IsShown)
            return;
        CopiedKind.Text = $"· {kind}";
        _copied = true;
        _copiedTimer.Stop();
        _copiedTimer.Start(); // one-shot
        UpdateState();
    }

    private void UpdateWindowVisibility()
    {
        var show = _notchWanted || IsOpen;
        if (show == IsShown)
            return;
        IsShown = show;

        if (show)
        {
            Place();
            AppWindow.Show(activateWindow: false);
        }
        else
        {
            AppWindow.Hide();
            if (_morphing)
            {
                StopMorph();
                _size = _to;
                _morphReach = _reach;
                ApplySize();
            }

            SetHovered(false);
        }

        UpdateTimers();
        UpdateBars();
    }

    // What matters most wins (DESIGN-V3 §5).
    private NotchState Resolve(bool hover) =>
        _voiceText is not null ? NotchState.Voice
        : _shutdownAt is not null ? NotchState.Timer
        : _answerReady ? NotchState.Answer
        : _copied ? NotchState.Copied
        : _focusEndsAt is not null ? NotchState.Focus
        : _session is not null ? (hover ? NotchState.Hover : NotchState.Media)
        : _showClock ? NotchState.Clock
        : NotchState.Idle;

    private static NotchSize SizeOf(NotchState state)
    {
        var name = state.ToString();
        return new NotchSize(
            Tokens.Number($"Notch.{name}Width"),
            Tokens.Number($"Notch.{name}Height"),
            Tokens.Number($"Notch.{name}Shoulder"));
    }

    private static NotchSize SizeOf(IFeatureModule module) => new(
        Tokens.Number($"Panel.{module.Id}.Width"),
        Tokens.Number($"Panel.{module.Id}.Height"),
        Tokens.Number("Panel.Shoulder"),
        Tokens.Number("Panel.BottomRadius"));

    private FrameworkElement PanelOf(NotchState state) => state switch
    {
        NotchState.Clock => ClockPanel,
        NotchState.Media => MediaPanel,
        NotchState.Hover => HoverPanel,
        NotchState.Focus => FocusPanel,
        NotchState.Answer => AnswerPanel,
        NotchState.Copied => CopiedPanel,
        NotchState.Timer => TimerPanel,
        NotchState.Voice => VoicePanel,
        _ => IdlePanel,
    };

    /// <summary>Switches the notch's content to the state that applies now. Returns whether it changed.</summary>
    private bool ResolveState()
    {
        var state = Resolve(_hovered && !IsOpen);
        if (state == _state)
            return false;

        PanelOf(_state).Visibility = Visibility.Collapsed;
        var incoming = PanelOf(state);
        incoming.Visibility = Visibility.Visible;
        FadeIn(incoming, IsShown && !IsOpen && Motion.Enabled, TimeSpan.Zero);
        _state = state;
        return true;
    }

    /// <summary>Re-evaluates the notch after something changed; while closed, the shape follows.</summary>
    private void UpdateState()
    {
        if (!ResolveState() || IsOpen)
            return;

        var animate = IsShown && Motion.Enabled;
        Retarget(animate, Tokens.Number("Notch.MorphMs"));
        if (_state == NotchState.Answer && animate)
            Pulse();
        if (_state == NotchState.Hover)
            UpdateProgress();

        UpdateTimers();
        UpdateBars();
    }

    // ── Shape ───────────────────────────────────────────────────────────────

    /// <summary>Sends the shape to the size that applies now: the active tab's panel, or the notch state.</summary>
    private void Retarget(bool animate, double milliseconds)
    {
        var target = IsOpen && _active is not null ? SizeOf(_active) : SizeOf(_state);
        var reach = Tokens.Number(IsOpen ? "Panel.Reach" : _state == NotchState.Answer ? "Notch.GlowReach" : "Notch.Reach");
        _morphReach = Math.Max(Math.Max(_morphReach, _reach), reach);
        _reach = reach;
        ApplyShadowStyle();

        if (!animate)
        {
            // Reduced motion: no morph — the shape jumps and the content cross-fades.
            StopMorph();
            _size = target;
            _morphReach = _reach;
            ApplySize();
            CompleteMorph();
            return;
        }

        _from = _size;
        _to = target;
        _morphMs = milliseconds;
        _morphStart = Stopwatch.GetTimestamp();
        if (!_morphing)
        {
            // Per-frame work exists only for the ~300 ms of a morph.
            _morphing = true;
            Microsoft.UI.Xaml.Media.CompositionTarget.Rendering += OnRendering;
        }
    }

    private void StopMorph()
    {
        if (!_morphing)
            return;
        _morphing = false;
        Microsoft.UI.Xaml.Media.CompositionTarget.Rendering -= OnRendering;
    }

    private void CompleteMorph()
    {
        var after = _afterMorph;
        _afterMorph = null;
        after?.Invoke();
    }

    private void OnRendering(object? sender, object e)
    {
        var t = Stopwatch.GetElapsedTime(_morphStart).TotalMilliseconds / _morphMs;
        if (t >= 1)
        {
            StopMorph();
            _size = _to;
            _morphReach = _reach;
            ApplySize();
            CompleteMorph();
            return;
        }

        _size = NotchSize.Lerp(_from, _to, NotchShape.Spring(t));
        ApplySize();
    }

    /// <summary>Draws the shape at <see cref="_size"/> and limits the window to it.</summary>
    private void ApplySize()
    {
        var (w, h, s) = (_size.Width, _size.Height, _size.Shoulder);
        var total = _size.TotalWidth;
        var r = _size.BottomRadius;

        _figure.StartPoint = new Point(0, 0);
        _top.Point = new Point(total, 0);
        _rightShoulder.Point1 = new Point(total - s, 0);
        _rightShoulder.Point2 = new Point(total - s, s);
        _rightSide.Point = new Point(total - s, h - r);
        _bottomRight.Size = new Size(r, r);
        _bottomRight.Point = new Point(total - s - r, h);
        _bottom.Point = new Point(s + r, h);
        _bottomLeft.Size = new Size(r, r);
        _bottomLeft.Point = new Point(s, h - r);
        _leftSide.Point = new Point(s, s);
        _leftShoulder.Point1 = new Point(s, 0);
        _leftShoulder.Point2 = new Point(0, 0);

        Drop.Width = total;
        Drop.Height = h;

        // The content layers keep their own size; the shape's body is the window they show through.
        NotchLayer.Width = Math.Max(0, w);
        NotchLayer.Height = Math.Max(0, h);
        _notchClip.Rect = new Rect(0, 0, Math.Max(0, w), Math.Max(0, h));
        var panelWidth = double.IsNaN(PanelLayer.Width) ? w : PanelLayer.Width;
        _panelClip.Rect = new Rect((panelWidth - w) / 2, 0, Math.Max(0, w), Math.Max(0, h));

        _shadowVisual.Size = new Vector2((float)total, (float)h);
        _shadow.Mask = Shape.GetAlphaMask();

        ApplyRegion();
    }

    /// <summary>
    /// Clips the window to the shape plus the reach of its shadow, so everything beside it —
    /// drawing and clicks — belongs to whatever is behind.
    /// </summary>
    private void ApplyRegion()
    {
        var reach = _morphing ? _morphReach : _reach;
        var grown = new NotchSize(_size.Width + 2 * reach, _size.Height + reach, _size.Shoulder, _size.Radius + reach);
        var outline = NotchShape.Outline(grown);
        var left = (Tokens.Number("Shell.CanvasWidth") - grown.TotalWidth) / 2;

        Span<(int X, int Y)> polygon = stackalloc (int X, int Y)[outline.Count];
        for (var i = 0; i < outline.Count; i++)
            polygon[i] = ((int)Math.Round((left + outline[i].X) * _scale), (int)Math.Round(outline[i].Y * _scale));
        WindowInterop.SetShape(Hwnd, polygon);
    }

    private void ApplyShadowStyle()
    {
        var kind = IsOpen ? "Panel.Shadow" : _state == NotchState.Answer ? "Notch.Glow" : "Notch.Shadow";
        _shadow.StopAnimation("Opacity");
        _shadow.Color = kind == "Notch.Glow"
            ? Tokens.ThemeColor("Accent.Color", Root.ActualTheme)
            : Microsoft.UI.Colors.Black;
        _shadow.Opacity = (float)Tokens.Number($"{kind}Opacity");
        _shadow.BlurRadius = (float)Tokens.Number($"{kind}Blur");
        _shadow.Offset = new Vector3(0, (float)Tokens.Number($"{kind}Offset"), 0);
    }

    /// <summary>One pulse of the glow and the avatar when an answer arrives.</summary>
    private void Pulse()
    {
        var compositor = _shadow.Compositor;
        var duration = TimeSpan.FromMilliseconds(Tokens.Number("Notch.PulseMs"));
        var easing = Motion.Easing(compositor);
        var rest = (float)Tokens.Number("Notch.GlowOpacity");

        var glow = compositor.CreateScalarKeyFrameAnimation();
        glow.InsertKeyFrame(0f, rest);
        glow.InsertKeyFrame(0.4f, 1f, easing);
        glow.InsertKeyFrame(1f, rest, easing);
        glow.Duration = duration;
        _shadow.StartAnimation("Opacity", glow);

        var avatar = ElementCompositionPreview.GetElementVisual(AnswerAvatar);
        var half = (float)Tokens.Number("Notch.AvatarSize") / 2;
        avatar.CenterPoint = new Vector3(half, half, 0);
        var peak = (float)Tokens.Number("Notch.PulseScale");
        var beat = compositor.CreateVector3KeyFrameAnimation();
        beat.InsertKeyFrame(0f, Vector3.One);
        beat.InsertKeyFrame(0.4f, new Vector3(peak, peak, 1), easing);
        beat.InsertKeyFrame(1f, Vector3.One, easing);
        beat.Duration = duration;
        avatar.StartAnimation("Scale", beat);
    }

    private void Place()
    {
        var work = DisplayArea.Primary.WorkArea;
        _scale = WindowInterop.GetScaleForPoint(work.X + work.Width / 2, work.Y + work.Height / 2);

        var canvasWidth = Tokens.Number("Shell.CanvasWidth");
        var width = (int)Math.Round(canvasWidth * _scale);
        var height = (int)Math.Round(Tokens.Number("Shell.CanvasHeight") * _scale);
        // Top right leaves room for the widest panel, so the shape never grows off the screen.
        var widest = _modules.Tabs.Max(m => SizeOf(m).TotalWidth);
        var centerX = _position == PillPosition.TopRight
            ? work.X + work.Width - (Tokens.Number("Notch.EdgeMargin") + widest / 2) * _scale
            : work.X + work.Width / 2.0;

        // Glued to the top of the work area: no gap between the screen edge and the shape.
        AppWindow.MoveAndResize(new RectInt32((int)Math.Round(centerX - width / 2.0), work.Y, width, height));
        ApplyRegion();
    }

    // ── Notch content that changes over time ────────────────────────────────

    /// <summary>Runs each timer only while the notch is on screen and showing what it drives.</summary>
    private void UpdateTimers()
    {
        var closed = IsShown && !IsOpen;

        if (closed && _state is NotchState.Clock or NotchState.Media)
        {
            if (!_clockTimer.IsRunning)
                _logger.Debug("Timer started: notch clock.");
            UpdateClock();
        }
        else if (_clockTimer.IsRunning)
        {
            _clockTimer.Stop();
            _logger.Debug("Timer stopped: notch clock.");
        }

        if (closed && _state is NotchState.Timer or NotchState.Hover or NotchState.Focus)
        {
            if (!_secondTimer.IsRunning)
            {
                UpdateEverySecond();
                _secondTimer.Start();
                _logger.Debug("Timer started: notch seconds.");
            }
        }
        else if (_secondTimer.IsRunning)
        {
            _secondTimer.Stop();
            _logger.Debug("Timer stopped: notch seconds.");
        }
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        var text = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        ClockText.Text = text;
        MediaClock.Text = text;

        // One-shot timer aimed just past the next minute boundary: one wake-up per minute.
        _clockTimer.Interval = TimeSpan.FromSeconds(60 - now.Second) + TimeSpan.FromMilliseconds(50);
        _clockTimer.Start();
    }

    private void UpdateEverySecond()
    {
        switch (_state)
        {
            case NotchState.Timer:
                UpdateCountdown();
                break;
            case NotchState.Focus:
                UpdateFocus();
                break;
            default:
                UpdateProgress();
                break;
        }
    }

    private void UpdateCountdown()
    {
        if (_shutdownAt is not { } at)
            return;
        var left = at - DateTimeOffset.Now;
        Countdown.Text = MediaTimeline.Format(left > TimeSpan.Zero ? left : TimeSpan.Zero);
    }

    private void UpdateFocus()
    {
        if (_focusEndsAt is not { } endsAt)
            return;

        var left = endsAt - DateTimeOffset.Now;
        if (left <= TimeSpan.Zero)
        {
            // Time is up: the notch lets go of it (the Today tab owns what happens next).
            _focusEndsAt = null;
            DispatcherQueue.TryEnqueue(UpdateState);
            return;
        }

        FocusCountdown.Text = MediaTimeline.Format(left);

        // The ring is one long dash; dash lengths are measured in stroke widths.
        var stroke = Tokens.Number("Notch.RingStroke");
        var circumference = Math.PI * (Tokens.Number("Notch.RingSize") - stroke) / stroke;
        var share = _focusTotal > TimeSpan.Zero ? Math.Clamp(left / _focusTotal, 0, 1) : 1;
        FocusRing.StrokeDashArray = [circumference * share, circumference * 2];
    }

    private void UpdateProgress()
    {
        if (_session is not { Duration.Ticks: > 0 } session)
        {
            Progress.Visibility = Visibility.Collapsed;
            return;
        }

        var done = Math.Clamp(MediaTimeline.Extrapolate(session, DateTimeOffset.Now) / session.Duration, 0, 1);
        ProgressDone.Width = new GridLength(done, GridUnitType.Star);
        ProgressLeft.Width = new GridLength(1 - done, GridUnitType.Star);
        Progress.Visibility = Visibility.Visible;
    }

    /// <summary>Runs the bar animation only while media is playing and its layout is on screen.</summary>
    private void UpdateBars()
    {
        var run = IsShown && !IsOpen && _state == NotchState.Media && _session is { IsPlaying: true } && Motion.Enabled;
        if (run == _barsRunning)
            return;
        _barsRunning = run;

        // Heights of the four bars as a share of the full height. Column 0 is the resting pose;
        // while playing, the bars step through the columns a few times a second. Stepping
        // (instead of gliding) matters: a smooth animation redraws the notch on every display
        // frame, which costs several percent of a CPU core for a tiny effect.
        ReadOnlySpan<float> poses =
        [
            0.54f, 0.90f, 0.40f, 0.75f, 1.00f, 0.50f,
            1.00f, 0.45f, 0.80f, 0.35f, 0.65f, 0.90f,
            0.38f, 0.70f, 1.00f, 0.55f, 0.30f, 0.80f,
            0.77f, 0.35f, 0.60f, 1.00f, 0.50f, 0.70f,
        ];
        const int Steps = 6;
        var stepTime = TimeSpan.FromMilliseconds(Tokens.Number("Notch.BarStepMs"));
        var height = (float)Tokens.Number("Notch.BarsHeight");

        for (var i = 0; i < Bars.Children.Count; i++)
        {
            var bar = poses.Slice(i * Steps, Steps);
            var visual = ElementCompositionPreview.GetElementVisual(Bars.Children[i]);
            visual.CenterPoint = new Vector3(0, height, 0); // grow up from the baseline
            visual.StopAnimation("Scale.Y");
            visual.Scale = new Vector3(1, bar[0], 1);
            if (!run)
                continue;

            var compositor = visual.Compositor;
            var hold = compositor.CreateStepEasingFunction();
            var dance = compositor.CreateScalarKeyFrameAnimation();
            dance.InsertKeyFrame(0f, bar[0]);
            for (var step = 1; step < Steps; step++)
                dance.InsertKeyFrame(step / (float)Steps, bar[step], hold);
            dance.InsertKeyFrame(1f, bar[0], hold);
            dance.Duration = stepTime * Steps;
            dance.IterationBehavior = AnimationIterationBehavior.Forever;
            visual.StartAnimation("Scale.Y", dance);
        }
    }

    // ── Notch input ─────────────────────────────────────────────────────────

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (!IsOpen)
            SetHovered(true);
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e) => SetHovered(false);

    /// <summary>Whether the mouse really is over the shape (its bounding box, at its current or coming size).</summary>
    private bool IsPointerOverShape()
    {
        var (x, y) = WindowInterop.GetCursorPosition();
        var window = AppWindow.Position;
        var width = Math.Max(_size.TotalWidth, _morphing ? _to.TotalWidth : 0);
        var height = Math.Max(_size.Height, _morphing ? _to.Height : 0);
        var left = window.X + (Tokens.Number("Shell.CanvasWidth") - width) / 2 * _scale;
        return x >= left && x <= left + width * _scale && y >= window.Y && y <= window.Y + height * _scale;
    }

    private void SetHovered(bool hovered)
    {
        if (_hovered == hovered)
            return;
        _hovered = hovered;

        // A window that never takes focus is not always told that the pointer has left, and the
        // hover card must not stay open on its own. So while the pointer is over the notch — and
        // only then — its position is checked a few times a second.
        if (hovered)
            _hoverTimer.Start();
        else
            _hoverTimer.Stop();
        _logger.Debug(hovered ? "Timer started: notch hover watch." : "Timer stopped: notch hover watch.");

        UpdateState();
        HoverChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnTapped(object sender, TappedRoutedEventArgs e)
    {
        if (IsOpen)
            return; // taps inside the open panel belong to its pages

        // The countdown is the one state where a click does something else: it calls the shutdown off.
        if (_state == NotchState.Timer)
            CommandRequested?.Invoke(this, NotchCommand.CancelTimer);
        else
            Clicked?.Invoke(this, EventArgs.Empty);
    }

    private void OnControlsTapped(object sender, TappedRoutedEventArgs e) => e.Handled = true;

    private void OnPreviousClick(object sender, RoutedEventArgs e) => CommandRequested?.Invoke(this, NotchCommand.Previous);

    private void OnPlayPauseClick(object sender, RoutedEventArgs e) => CommandRequested?.Invoke(this, NotchCommand.PlayPause);

    private void OnNextClick(object sender, RoutedEventArgs e) => CommandRequested?.Invoke(this, NotchCommand.Next);

    // Dragging files from Explorer onto the notch opens the panel, so they can be dropped on a folder.
    private void OnDragEnter(object sender, DragEventArgs e)
    {
        if (IsOpen)
            return; // the pages handle their own drops
        e.AcceptedOperation = global::Windows.ApplicationModel.DataTransfer.DataPackageOperation.None;
        DragEntered?.Invoke(this, EventArgs.Empty);
    }

    // ── Tabs ────────────────────────────────────────────────────────────────

    private void BuildTabs()
    {
        for (var i = 0; i < _modules.Tabs.Count; i++)
        {
            var module = _modules.Tabs[i];
            var button = new RadioButton
            {
                Style = Tokens.Style("TabItemStyle"),
                Content = module.Title,
                GroupName = "AuraBarTabs",
            };
            AutomationProperties.SetName(button, module.Title);
            ToolTipService.SetToolTip(button, $"{module.Title} (Ctrl+{i + 1})");
            button.Checked += (_, _) =>
            {
                if (!_syncingTabs)
                    Select(module, animate: true);
            };
            _tabButtons.Add(button);
            TabStrip.Children.Add(button);
        }
    }

    private void AddAccelerators()
    {
        // Esc closes the panel — unless a page handled it first (the chat uses it to stop an answer).
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, e) =>
        {
            HidePanel(byDeactivation: false);
            e.Handled = true;
        };
        Root.KeyboardAccelerators.Add(escape);

        // Ctrl+1…9, Ctrl+Tab and Ctrl+, must work from anywhere, including while typing in a text
        // box (which swallows the key event before an accelerator would see it) — so they are
        // read from the key event itself, handled or not.
        Root.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(OnShortcutKey), handledEventsToo: true);
    }

    private void OnShortcutKey(object sender, KeyRoutedEventArgs e)
    {
        static bool IsDown(VirtualKey key) => Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(key)
            .HasFlag(global::Windows.UI.Core.CoreVirtualKeyStates.Down);

        if (!IsOpen || !IsDown(VirtualKey.Control) || IsDown(VirtualKey.Menu))
            return;

        var tabs = _modules.Tabs;
        var shift = IsDown(VirtualKey.Shift);
        var tab = e.Key - VirtualKey.Number1;
        if (e.Key == VirtualKey.Tab)
        {
            // Next tab (Shift: previous), wrapping around. From Settings it lands on the first / last.
            var current = IndexOf(_active);
            var next = current >= tabs.Count
                ? (shift ? tabs.Count - 1 : 0)
                : (current + (shift ? tabs.Count - 1 : 1)) % tabs.Count;
            Select(tabs[next], animate: true);
        }
        else if (shift)
        {
            return;
        }
        else if (e.Key == CommaKey)
        {
            ShowSettings();
        }
        else if (tab >= 0 && tab < tabs.Count)
        {
            Select(tabs[tab], animate: true);
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    // The Settings page has no tab; for slide direction it counts as "right of the last tab".
    private int IndexOf(IFeatureModule? module)
    {
        for (var i = 0; i < _modules.Tabs.Count; i++)
        {
            if (ReferenceEquals(_modules.Tabs[i], module))
                return i;
        }

        return _modules.Tabs.Count;
    }

    private void Select(IFeatureModule module, bool animate)
    {
        if (ReferenceEquals(module, _active))
            return;

        var previousIndex = IndexOf(_active);
        var index = IndexOf(module);

        if (IsOpen)
            _active?.OnDeactivated();
        _active = module;

        // Each tab has its own size: lay the page out at it once, then let the shape grow to it.
        var size = SizeOf(module);
        PanelLayer.Width = size.Width;
        PanelLayer.Height = size.Height;
        PageHost.Content = GetOrCreatePage(module);

        _syncingTabs = true;
        for (var i = 0; i < _tabButtons.Count; i++)
            _tabButtons[i].IsChecked = i == index;
        _syncingTabs = false;

        // Keep keyboard focus (and its focus ring) on the tab that is now selected.
        if (IsOpen && index < _tabButtons.Count)
            _tabButtons[index].Focus(FocusState.Programmatic);
        else if (IsOpen)
            SettingsButton.Focus(FocusState.Programmatic);

        MoveThumb(animate);
        UpdateGear();
        if (IsOpen)
        {
            Retarget(animate && Motion.Enabled, Tokens.Number("Panel.MorphMs"));
            if (animate)
                PlayTabTransition(movingRight: index > previousIndex);
            module.OnActivated();
        }

        if (index < _modules.Tabs.Count)
            _settings.Update(s => s with { LastTab = module.Id });
    }

    private Page GetOrCreatePage(IFeatureModule module)
    {
        if (_pages.TryGetValue(module.Id, out var cached))
            return cached;

        var page = (Page)ActivatorUtilities.CreateInstance(_services, module.PageType);
        if (page is PlaceholderPage placeholder && module is PlaceholderModule placeholderModule)
            placeholder.Bind(placeholderModule);
        _pages[module.Id] = page;
        _logger.Debug($"Page created for '{module.Id}'.");
        return page;
    }

    // The gear stays out of the way: it shows while the tab row is hovered, while it has
    // keyboard focus, and while the Settings page is the one on screen.
    private void OnTabRowPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _tabRowHovered = true;
        UpdateGear();
    }

    private void OnTabRowPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _tabRowHovered = false;
        UpdateGear();
    }

    private void OnSettingsGotFocus(object sender, RoutedEventArgs e) => UpdateGear();

    private void OnSettingsLostFocus(object sender, RoutedEventArgs e) => UpdateGear();

    private void UpdateGear()
    {
        var show = _tabRowHovered
            || SettingsButton.FocusState != FocusState.Unfocused
            || ReferenceEquals(_active, _modules.Settings);
        Fade(ElementCompositionPreview.GetElementVisual(SettingsButton), show ? 1 : 0, animate: IsOpen);
    }

    // ── Motion (composition animations — they run on the compositor thread) ──

    /// <summary>Puts the pill behind the checked tab, or fades it out when no tab is active (Settings).</summary>
    private void MoveThumb(bool animate)
    {
        var visual = ElementCompositionPreview.GetElementVisual(Thumb);
        ElementCompositionPreview.SetIsTranslationEnabled(Thumb, true);

        var index = IndexOf(_active);
        if (index >= _tabButtons.Count)
        {
            Fade(visual, 0, animate);
            return;
        }

        TabStrip.UpdateLayout();
        var button = _tabButtons[index];
        if (button.ActualWidth <= 0)
            return; // not measured yet; TabStrip.SizeChanged calls back
        _thumbPlaced = true;

        var x = button.TransformToVisual(TabStrip).TransformPoint(new Point(0, 0)).X;
        var target = new Vector3((float)x, 0, 0);
        Thumb.Width = button.ActualWidth;

        if (!animate || !Motion.Enabled)
        {
            visual.StopAnimation("Translation");
            visual.Properties.InsertVector3("Translation", target);
            visual.Opacity = 1;
            return;
        }

        var compositor = visual.Compositor;
        var slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(1, target, Motion.Easing(compositor));
        slide.Duration = Motion.Normal;
        visual.StartAnimation("Translation", slide);
        Fade(visual, 1, animate: true);
    }

    private static void Fade(Visual visual, float opacity, bool animate)
    {
        if (!animate || !Motion.Enabled)
        {
            visual.StopAnimation("Opacity");
            visual.Opacity = opacity;
            return;
        }

        var compositor = visual.Compositor;
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1, opacity, Motion.Easing(compositor));
        fade.Duration = Motion.Fast;
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>Makes <paramref name="element"/> appear: at once, or fading in after <paramref name="delay"/>.</summary>
    private static void FadeIn(UIElement element, bool animate, TimeSpan delay)
    {
        var visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Opacity");
        visual.Opacity = 1;
        if (!animate)
            return;

        var fade = visual.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, Motion.Easing(visual.Compositor));
        fade.Duration = Motion.Normal;
        if (delay > TimeSpan.Zero)
        {
            fade.DelayTime = delay;
            fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        }

        visual.StartAnimation("Opacity", fade);
    }

    private void PlayTabTransition(bool movingRight)
    {
        if (!Motion.Enabled)
            return;

        var visual = ElementCompositionPreview.GetElementVisual(PageHost);
        ElementCompositionPreview.SetIsTranslationEnabled(PageHost, true);
        var compositor = visual.Compositor;
        var easing = Motion.Easing(compositor);
        var offset = (float)Tokens.Number("Motion.TabSlideOffset") * (movingRight ? 1 : -1);

        var slide = compositor.CreateVector3KeyFrameAnimation();
        slide.InsertKeyFrame(0, new Vector3(offset, 0, 0));
        slide.InsertKeyFrame(1, Vector3.Zero, easing);
        slide.Duration = Motion.Normal;
        var fade = compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(0, 0);
        fade.InsertKeyFrame(1, 1, easing);
        fade.Duration = Motion.Normal;
        visual.StartAnimation("Translation", slide);
        visual.StartAnimation("Opacity", fade);
    }
}
