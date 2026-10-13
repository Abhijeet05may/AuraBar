using AuraBar.App.ViewModels;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.Input;
using H.NotifyIcon;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AuraBar.App.Shell;

/// <summary>
/// Owns the shell window (the notch that grows into the panel) and the tray icon, and wires every
/// way of toggling the panel (hotkey, notch click, tray click, second launch). Lives on the UI thread.
/// </summary>
internal sealed class ShellController(
    ISettingsService settings,
    IAppLogger logger,
    ModuleRegistry modules,
    HotkeyService hotkey,
    FullscreenWatcher fullscreen,
    StartupService startup,
    PanelHost dialogs,
    MediaService media,
    ChatViewModel chat,
    PowerViewModel power,
    FocusTimerService focus,
    ClipboardWatcher clipboard,
    IServiceProvider services) : IDisposable
{
    // A click on the tray icon (or anywhere outside) first deactivates the panel, which closes it;
    // the same click must not immediately reopen it.
    private const long ReopenGuardMs = 300;

    private static readonly TimeSpan TrimDelay = TimeSpan.FromSeconds(10);

    // The notch's largest cover (hover card) is 38 epx; decoded at twice that so it stays sharp at 200% scaling.
    private const int NotchArtPixels = 76;

    private ShellWindow? _shell;
    private TaskbarIcon? _tray;
    private MenuFlyoutItem? _pauseNotchItem;
    private MenuFlyoutItem? _startupItem;
    private DispatcherQueueTimer? _trimTimer;
    private bool _shellPaused;
    private string _nowPlayingKey = "";
    private string? _shownSessionId;
    private Microsoft.UI.Xaml.Media.ImageSource? _shellArt;
    private IDisposable? _hoverTimeline; // position updates, followed only while the hover card is open
    private WakeWordListener? _wake;     // exists only while "Wake on Aura" is switched on
#if DEBUG
    private DispatcherQueueTimer? _demoTimer;
#endif

    /// <summary>Creates the shell window and the tray icon. The panel stays closed when <paramref name="background"/>.</summary>
    public void Start(bool background)
    {
        _shell = new ShellWindow(modules, settings, logger, services, settings.Current.Pill.Position);
        _shell.Hidden += (_, _) => ScheduleTrim();
        dialogs.Attach(_shell);

        hotkey.Attach(_shell.Hwnd);
        hotkey.Pressed += (_, _) => TogglePanel();
        RegisterHotkey();

        _shell.Clicked += (_, _) => TogglePanel();

        // A voice conversation carries on in the notch while the panel is closed, and "Aura"
        // can start one (only if the user switched that on — see UpdateWakeWord).
        var voice = chat.Voice;
        var voiceUi = DispatcherQueue.GetForCurrentThread();
        voice.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(VoiceViewModel.Level):
                    _shell.SetVoiceLevel(voice.Level);
                    break;
                case nameof(VoiceViewModel.IsOn):
                    ShowVoice();
                    UpdateWakeWord();
                    break;
                case nameof(VoiceViewModel.IsLive) or nameof(VoiceViewModel.IsSpeaking) or nameof(VoiceViewModel.IsMuted)
                    or nameof(VoiceViewModel.CanRestart):
                    ShowVoice();
                    break;
            }
        };
        _wakeHeard = () => voiceUi.TryEnqueue(OnWakeWord);
        _shell.DragEntered += (_, _) => ShowPanel();
#if DEBUG
        // AURABAR_NOTCH_DEMO=answer|timer|focus|copied shows that notch state, for checking its look.
        switch (Environment.GetEnvironmentVariable("AURABAR_NOTCH_DEMO"))
        {
            case "answer":
                _shell.SetAnswerReady(true);
                break;
            case "timer":
                _shell.SetShutdownAt(DateTimeOffset.Now.AddSeconds(24 * 60 + 35));
                break;
            case "focus":
                _shell.SetFocus(DateTimeOffset.Now.AddSeconds(15 * 60 + 45), TimeSpan.FromMinutes(25));
                break;
            case "focusdone": // a five-second focus run, to see what happens when one ends
                focus.SetTotal(TimeSpan.FromSeconds(5));
                focus.Toggle();
                break;
            case "wake": // as if "Aura" had been heard three seconds after start (needs Wake on Aura switched on)
                var wakeDemo = _demoTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
                wakeDemo.Interval = TimeSpan.FromSeconds(3);
                wakeDemo.IsRepeating = false;
                wakeDemo.Tick += (_, _) => OnWakeWord();
                wakeDemo.Start();
                break;
            case "copied":
                // Repeats, so the brief confirmation can be caught in a screenshot.
                var demo = _demoTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
                demo.Interval = TimeSpan.FromSeconds(3);
                demo.IsRepeating = true;
                demo.Tick += (_, _) => _shell.ShowCopied("text");
                demo.Start();
                break;
        }
#endif
        _shell.HoverChanged += (_, _) => OnNotchHoverChanged();
        _shell.CommandRequested += (_, command) => OnNotchCommand(command);

        // "Answer ready" when a chat answer lands while the panel is closed; a shutdown
        // countdown while the Power tab's timer runs. Both are plain events — nothing polls.
        chat.AnswerCompleted += (_, _) =>
        {
            if (_shell is { IsOpen: false })
                _shell.SetAnswerReady(true);
        };
        power.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PowerViewModel.ShutdownAt))
                _shell.SetShutdownAt(power.ShutdownAt);
        };
        // Clipboard history (only if the user switched it on): the watcher hangs on this window's
        // message loop, and a copy can flash "Copied" in the notch.
        clipboard.Attach(_shell.Hwnd);
        clipboard.Captured += (_, item) =>
        {
            if (settings.Current.Clipboard.NotchCopied)
                _shell.ShowCopied(item.Kind.ToString().ToLowerInvariant());
        };

        // The focus timer keeps running while the panel is closed; the notch counts it down.
        focus.Changed += (_, _) => _shell.SetFocus(focus.EndsAt, focus.Total);
        focus.Finished += (_, length) => NotifyFocusFinished(length);
        fullscreen.Changed += (_, _) => UpdateNotchVisibility();
        fullscreen.Start();

        CreateTray();

        // Settings the shell itself reacts to (theme, notch, motion) — now and whenever they change.
        var ui = DispatcherQueue.GetForCurrentThread();
        ApplySettings();
        settings.Changed += (_, _) => ui.TryEnqueue(ApplySettings);

        // The notch shows what is playing. The service is purely event-driven, so this costs
        // nothing while no app reports a change.
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        media.Changed += (_, snapshot) => dispatcher.TryEnqueue(() => ShowNowPlaying(snapshot));
        _ = media.StartAsync();

        if (!background)
            ShowPanel();
    }

    /// <summary>Opens the panel if it is closed and closes it if it is open.</summary>
    public void TogglePanel()
    {
        if (_shell is null)
            return;

        if (_shell.IsOpen)
            _shell.HidePanel(byDeactivation: false);
        else if (Environment.TickCount64 - _shell.LastAutoCloseTick > ReopenGuardMs)
            ShowPanel();
    }

    /// <summary>Opens the panel (also used when a second copy of the app is launched).</summary>
    public void ShowPanel()
    {
        if (_trimTimer?.IsRunning == true)
        {
            _trimTimer.Stop();
            logger.Debug("Timer stopped: trim-on-hide.");
        }

        if (_shell is null)
            return;

        _shell.SetAnswerReady(false); // opening the panel is how the answer gets read
        _shell.ShowPanel();
        if (chat.Voice.IsOn)
            _shell.ShowTab("chat"); // a conversation in the notch continues on its own tab
        UpdateHoverTimeline();
    }

    /// <summary>Removes the tray icon and the hotkey, and flushes settings.</summary>
    public void Dispose()
    {
        _trimTimer?.Stop();
        fullscreen.Dispose();
        _wake?.Dispose();
        _hoverTimeline?.Dispose();
        clipboard.Dispose();
        media.Dispose();
        hotkey.Dispose();
        _tray?.Dispose();
        _tray = null;
    }

    /// <summary>The focus timer ran out while the user was (probably) looking elsewhere: say so from the tray.</summary>
    private void NotifyFocusFinished(TimeSpan length)
    {
        var minutes = (int)Math.Round(length.TotalMinutes);
        var done = minutes switch
        {
            < 1 => Loc.T("Done."),
            1 => Loc.T("1 minute done."),
            _ => Loc.T("{0} minutes done.", minutes),
        };
        try
        {
            _tray?.ShowNotification(Loc.T("Focus time is up"), $"{done} {Loc.T("Take a break.")}");
        }
        catch (Exception ex)
        {
            // Notifications can be turned off; the Today tab and the notch still show the timer is over.
            logger.Warn("Could not show the focus notification.", ex);
        }
    }
    private void RegisterHotkey()
    {
        var text = settings.Current.Hotkey;
        if (!HotkeyGesture.TryParse(text, out var gesture))
            logger.Warn($"Hotkey '{text}' is not valid; no global hotkey registered.");
        else if (!hotkey.TryRegister(gesture))
            logger.Warn($"Hotkey '{gesture}' is in use by another application; no global hotkey registered.");
    }

    /// <summary>Whether the closed notch is on screen; the panel can always be opened with the hotkey or the tray.</summary>
    private void UpdateNotchVisibility()
    {
        var pill = settings.Current.Pill;
        _shell?.SetNotchVisible(
            pill.Enabled
            && !_shellPaused
            && !(pill.HideInFullscreen && fullscreen.IsFullscreenActive));
    }

    private void ApplySettings()
    {
        if (_shell is null)
            return;

        var current = settings.Current;
        Motion.Reduce = current.Theme.ReduceMotion;
        if (AccentService.Apply(current.Theme.Accent))
            _shell.RefreshAccent();

        _shell.ApplyTheme(current.Theme.AppTheme);
        _shell.SetPosition(current.Pill.Position);
        _shell.SetShowClock(current.Pill.ShowClock);
        _shell.SetHotkeyText(current.Hotkey);
        UpdateNotchVisibility();
        UpdateWakeWord();
    }

    // ── Voice in the notch, and the wake word ───────────────────────────────

    private Action? _wakeHeard;

    /// <summary>Tells the notch what the voice conversation is doing, in a word.</summary>
    private void ShowVoice()
    {
        var voice = chat.Voice;
        _shell?.SetVoice(
            !voice.IsOn ? null
            : voice.CanRestart ? Loc.T("Voice unavailable")
            : !voice.IsLive ? Loc.T("Connecting")
            : voice.IsSpeaking ? Loc.T("Speaking")
            : voice.IsMuted ? Loc.T("Muted")
            : Loc.T("Listening"));
    }

    /// <summary>
    /// Listens for "Aura" only when the user asked for it, a key is saved, and no conversation
    /// is running (the conversation has the microphone then).
    /// </summary>
    private void UpdateWakeWord()
    {
        var gemini = settings.Current.Gemini;
        var want = gemini.WakeWord && gemini.ApiKeyProtected.Length > 0 && !chat.Voice.IsOn;
        if (want)
        {
            if (_wake is null)
            {
                _wake = new WakeWordListener(logger);
                _wake.Heard += () => _wakeHeard?.Invoke();
            }

            _ = _wake.StartAsync();
        }
        else
        {
            _wake?.Stop();
        }
    }

    private void OnWakeWord()
    {
        if (_shell is null || chat.Voice.IsOn || !settings.Current.Gemini.WakeWord)
            return;

        logger.Debug("Wake word heard.");
        if (_shell.IsOpen)
            _shell.ShowTab("chat"); // the panel is already up: talk there
        chat.Voice.StartFromWake(background: !_shell.IsOpen);
    }

    // ── Notch now-playing ───────────────────────────────────────────────────

    private async void ShowNowPlaying(MediaSnapshot snapshot)
    {
        if (_shell is null)
            return;

        // Prefer the session Windows calls current; otherwise anything that is playing.
        var session = snapshot.Current is { IsPlaying: true } current
            ? current
            : snapshot.Sessions.FirstOrDefault(s => s.IsPlaying);

        // Pausing from the hover card must not make the card vanish under the pointer: while it
        // is hovered, the session it shows stays, so it can be resumed.
        if (session is null && _shell.IsHovered && _shownSessionId is not null)
            session = snapshot.Sessions.FirstOrDefault(s => s.Id == _shownSessionId);
        _shownSessionId = session?.Id;

        // The cover is decoded only when the track (or its art) really changes.
        var key = session is null ? "" : $"{session.Id}\n{session.Title}\n{session.Artist}\n{session.Thumbnail?.Length}";
        var decode = key != _nowPlayingKey && session?.Thumbnail is not null;
        if (key != _nowPlayingKey)
        {
            _nowPlayingKey = key;
            _shellArt = null;
        }

        _shell.SetMedia(session, _shellArt);
        UpdateHoverTimeline();

        if (decode)
        {
            var art = await ArtDecoder.DecodeAsync(session!.Thumbnail, NotchArtPixels);
            if (key != _nowPlayingKey || art is null)
                return; // another track by now, or art this PC cannot decode
            _shellArt = art;
            ShowNowPlaying(media.Snapshot);
        }
    }

    private void OnNotchHoverChanged()
    {
        // Leaving the card lets go of a paused session; entering it starts following the position.
        ShowNowPlaying(media.Snapshot);
        UpdateHoverTimeline();
    }

    /// <summary>Follows the playback position only while the hover card (with its progress bar) is open.</summary>
    private void UpdateHoverTimeline()
    {
        var follow = _shell is { IsShown: true, IsHovered: true, IsOpen: false } && _shownSessionId is not null;
        if (follow)
        {
            _hoverTimeline ??= media.FollowTimeline();
        }
        else
        {
            _hoverTimeline?.Dispose();
            _hoverTimeline = null;
        }
    }

    private void OnNotchCommand(NotchCommand command)
    {
        if (command == NotchCommand.CancelTimer)
        {
            // Calling a shutdown off is always safe; the Power tab shows the same button.
            if (power.CancelTimerCommand.CanExecute(null))
                power.CancelTimerCommand.Execute(null);
            return;
        }

        if (_shownSessionId is not { } id)
            return;
        _ = command switch
        {
            NotchCommand.Previous => media.SkipPreviousAsync(id),
            NotchCommand.Next => media.SkipNextAsync(id),
            _ => media.TogglePlayPauseAsync(id),
        };
    }

    // ── Trim on hide (docs/04-PERFORMANCE-BUDGET.md §2.3) ───────────────────

    private void ScheduleTrim()
    {
        if (_trimTimer is null)
        {
            _trimTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            _trimTimer.Interval = TrimDelay;
            _trimTimer.IsRepeating = false; // fires once per hide, never in a loop
            _trimTimer.Tick += (_, _) =>
            {
                logger.Debug("Timer stopped: trim-on-hide (fired).");
                MemoryTrimmer.Trim();
            };
        }

        _trimTimer.Stop();
        _trimTimer.Start();
        logger.Debug("Timer started: trim-on-hide.");
    }

    // ── Tray ────────────────────────────────────────────────────────────────

    private void CreateTray()
    {
        // In PopupMenu mode the library shows a native menu and runs each item's Command.
        var menu = new MenuFlyout();
        menu.Items.Add(new MenuFlyoutItem { Text = Loc.T("Open AuraBar"), Command = new RelayCommand(ShowPanel) });
        menu.Items.Add(new MenuFlyoutItem { Text = Loc.T("Settings"), Command = new RelayCommand(OpenSettings) });
        menu.Items.Add(new MenuFlyoutSeparator());
        _pauseNotchItem = new MenuFlyoutItem { Command = new RelayCommand(ToggleNotchPaused) };
        _startupItem = new MenuFlyoutItem { Command = new RelayCommand(ToggleStartup) };
        menu.Items.Add(_pauseNotchItem);
        menu.Items.Add(_startupItem);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(new MenuFlyoutItem { Text = Loc.T("Quit"), Command = new RelayCommand(Quit) });
        UpdateTrayMenuText();

        _tray = new TaskbarIcon
        {
            ToolTipText = "AuraBar",
            Icon = new System.Drawing.Icon(Path.Combine(AppContext.BaseDirectory, "Assets", "AuraBar.ico")),
            NoLeftClickDelay = true,
            LeftClickCommand = new RelayCommand(TogglePanel),
            ContextMenuMode = ContextMenuMode.PopupMenu,
            ContextFlyout = menu,
        };
        _tray.ForceCreate(enablesEfficiencyMode: false);
    }

    private void UpdateTrayMenuText()
    {
        _pauseNotchItem!.Text = _shellPaused ? Loc.T("Show notch") : Loc.T("Hide notch");
        _startupItem!.Text = SafeIsStartupEnabled() ? Loc.T("Start with Windows: On") : Loc.T("Start with Windows: Off");
    }

    private void OpenSettings()
    {
        ShowPanel();
        _shell?.ShowSettings();
    }

    private void ToggleNotchPaused()
    {
        _shellPaused = !_shellPaused;
        UpdateNotchVisibility();
        UpdateTrayMenuText();
    }

    private void ToggleStartup()
    {
        try
        {
            var enable = !startup.IsEnabled;
            startup.SetEnabled(enable);
            settings.Update(s => s with { StartWithWindows = enable });
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            logger.Error("Could not change the Start with Windows setting.", ex);
        }

        UpdateTrayMenuText();
    }

    private bool SafeIsStartupEnabled()
    {
        try
        {
            return startup.IsEnabled;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }

    private static void Quit() => ((App)Application.Current).Quit();
}
