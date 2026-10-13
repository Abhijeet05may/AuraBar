using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace AuraBar.App.ViewModels;

/// <summary>
/// Voice mode of the Ask tab: a spoken conversation with Gemini over the Live API. The microphone
/// and the connection exist only while the mode is on and the tab is visible; turning it off, or
/// hiding the panel, closes both. What is said is shown, added to the chat, and never logged.
/// </summary>
public sealed partial class VoiceViewModel : ObservableObject
{
    private const string DefaultPrompt =
        "You are AuraBar Assistant, talking with the user by voice. Keep answers short and natural, and reply in the language the user speaks.";

    // How many live models are tried when the chosen one will not connect.
    private const int MaxModels = 3;

    // How often the picture follows the sound.
    private static readonly TimeSpan MeterInterval = TimeSpan.FromMilliseconds(100);

    // In the notch (panel closed) a conversation ends by itself after this long without a word
    // from either side, so the microphone is not left streaming.
    private const long IdleEndMs = 15_000;

    // How long a failure stays in the notch before it clears.
    private static readonly TimeSpan FailureShown = TimeSpan.FromSeconds(4);

    private readonly GeminiClient _gemini;
    private readonly ISettingsService _settings;
    private readonly IAppLogger _logger;
    private readonly Action<string, string> _addTurn;
    private readonly System.Text.StringBuilder _heard = new();
    private readonly System.Text.StringBuilder _said = new();

    private DispatcherQueue? _ui;
    private DispatcherQueueTimer? _meter;
    private GeminiLiveSession? _session;
    private VoiceMicrophone? _microphone;
    private VoiceSpeaker? _speaker;
    private CancellationTokenSource? _connect;
    private int _run;                 // bumped on every start/stop, so late events of an old session are ignored
    private volatile bool _ready;     // the session accepts audio
    private volatile bool _dropAnswer; // the user cut the answer short: skip the rest of it
    private volatile bool _wasPlaying;
    private double _pendingLevel;
    private long _lastActivity; // tick of the last word heard or said

    internal VoiceViewModel(GeminiClient gemini, ISettingsService settings, IAppLogger logger, Action<string, string> addTurn)
    {
        _gemini = gemini;
        _settings = settings;
        _logger = logger;
        _addTurn = addTurn;
    }

    /// <summary>Voice mode is showing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleLabel))]
    public partial bool IsOn { get; set; }

    /// <summary>The session is up: the particles gather and loop.</summary>
    [ObservableProperty]
    public partial bool IsLive { get; set; }

    /// <summary>"Connecting…", "Listening…", "Speaking…", or what went wrong.</summary>
    [ObservableProperty]
    public partial string Status { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotError))]
    public partial bool IsError { get; set; }

    public bool IsNotError => !IsError;

    /// <summary>The session ended or failed; "Start again" is offered.</summary>
    [ObservableProperty]
    public partial bool CanRestart { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MuteLabel))]
    public partial bool IsMuted { get; set; }

    /// <summary>Gemini's voice is playing.</summary>
    [ObservableProperty]
    public partial bool IsSpeaking { get; set; }

    /// <summary>How loud the side that is talking is right now, 0 to 1.</summary>
    [ObservableProperty]
    public partial double Level { get; set; }

    /// <summary>What the user is saying, as heard.</summary>
    [ObservableProperty]
    public partial string HeardText { get; set; } = "";

    /// <summary>What Gemini is saying.</summary>
    [ObservableProperty]
    public partial string SaidText { get; set; } = "";

    /// <summary>The live model in use.</summary>
    [ObservableProperty]
    public partial string ModelName { get; set; } = "";

    /// <summary>
    /// The conversation runs with the panel closed and shows in the notch. It then ends by itself
    /// after a while without speech.
    /// </summary>
    [ObservableProperty]
    public partial bool IsBackground { get; set; }

    public string ToggleLabel => IsOn ? Loc.T("End voice") : Loc.T("Voice");

    public string MuteLabel => IsMuted ? Loc.T("Unmute") : Loc.T("Mute");

    /// <summary>Turns voice mode on or off.</summary>
    [RelayCommand]
    private void Toggle()
    {
        if (IsOn)
            Stop();
        else
            _ = StartAsync();
    }

    /// <summary>After an error or the session's time limit: connect again.</summary>
    [RelayCommand]
    private Task RestartAsync() => StartAsync();

    [RelayCommand]
    private void ToggleMute()
    {
        IsMuted = !IsMuted;
        if (IsMuted)
            _session?.SendAudioStreamEnd();
        ShowState();
    }

    /// <summary>The orb was tapped while Gemini talks: stop the answer and listen again.</summary>
    [RelayCommand]
    private void Interrupt()
    {
        if (_speaker is not { IsPlaying: true })
            return;
        _dropAnswer = true;
        _speaker.Clear();
        ShowState();
    }

    /// <summary>The wake word was heard: start a conversation, in the notch when the panel is closed.</summary>
    internal void StartFromWake(bool background)
    {
        if (IsOn)
            return;
        IsBackground = background;
        _ = StartAsync();
    }

    /// <summary>The panel closed (true) or the voice view came back on screen (false).</summary>
    internal void SetBackground(bool background)
    {
        if (!IsOn)
            return;
        IsBackground = background;
        _lastActivity = Environment.TickCount64;
        if (background && CanRestart)
            Stop(); // nothing is running: an old error does not need to follow into the notch
    }

    /// <summary>Closes the microphone and the connection and leaves voice mode.</summary>
    internal void Stop()
    {
        if (!IsOn)
            return;
        End();
        IsOn = false;
        IsBackground = false;
        Status = "";
        IsError = false;
        CanRestart = false;
        HeardText = "";
        SaidText = "";
    }

    private async Task StartAsync()
    {
        End();
        var run = _run;
        _ui ??= DispatcherQueue.GetForCurrentThread();
        IsOn = true;
        IsError = false;
        CanRestart = false;
        IsMuted = false;
        HeardText = "";
        SaidText = "";
        Status = Loc.T("Connecting…");
        _lastActivity = Environment.TickCount64;

        var gemini = _settings.Current.Gemini;
        var connect = _connect = new CancellationTokenSource();
        try
        {
            var key = SecretProtector.Unprotect(gemini.ApiKeyProtected)
                ?? throw new GeminiException(GeminiErrorKind.InvalidKey, Loc.T("Add your Gemini API key in Settings."));
            var prompt = string.IsNullOrWhiteSpace(gemini.SystemPrompt) ? DefaultPrompt : gemini.SystemPrompt;

            // The model from Settings first; when it will not connect, the live models the key may use.
            var tried = new List<string>();
            // A settings file from before voice mode has no live model in it yet.
            var model = string.IsNullOrWhiteSpace(gemini.LiveModel) ? new GeminiSettings().LiveModel : gemini.LiveModel.Trim();
            IReadOnlyList<string>? available = null;
            while (true)
            {
                ModelName = model;
                var session = new GeminiLiveSession();
                session.Received += item => OnReceived(run, item);
                session.Closed += error => _ui.TryEnqueue(() => OnClosed(run, error));
                // Set before connecting: the server's "ready" can arrive before ConnectAsync returns here.
                _session = session;
                try
                {
                    await session.ConnectAsync(key, model, prompt, gemini.LiveVoice ?? "", connect.Token);
                    if (run != _run)
                        await session.DisposeAsync();
                    break;
                }
                catch (GeminiException ex) when (run == _run && GeminiModelFallback.ShouldSwitch(ex) && tried.Count + 1 < MaxModels)
                {
                    _session = null;
                    await session.DisposeAsync();
                    tried.Add(model);
                    available ??= await ListLiveModelsAsync(key, connect.Token);
                    var next = available.FirstOrDefault(m => !tried.Contains(m, StringComparer.OrdinalIgnoreCase));
                    if (next is null)
                        throw;
                    _logger.Warn($"Gemini live model {model} would not connect ({ex.Kind}); trying {next}. {ex.Detail}");
                    model = next;
                }
                catch
                {
                    if (run == _run)
                        _session = null;
                    await session.DisposeAsync();
                    throw;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Voice mode was closed while connecting.
        }
        catch (GeminiException ex)
        {
            if (run != _run)
                return;
            _logger.Warn($"Gemini voice session failed to start: {ex.Kind}. {ex.Detail}");
            Fail(ex.Message);
        }
    }

    private async Task<IReadOnlyList<string>> ListLiveModelsAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            return await _gemini.ListLiveModelsAsync(key, cancellationToken);
        }
        catch (GeminiException ex)
        {
            _logger.Warn($"Gemini live model list could not be read: {ex.Kind}.");
            return [];
        }
    }

    // ── From the session (background threads) ───────────────────────────────

    private void OnReceived(int run, GeminiLiveEvent item)
    {
        if (run != _run)
            return;

        switch (item)
        {
            case GeminiLiveEvent.Audio audio:
                if (_dropAnswer)
                    return;
                try
                {
                    _speaker?.Play(audio.Pcm);
                    Volatile.Write(ref _lastActivity, Environment.TickCount64);
                    _pendingLevel = Math.Max(_pendingLevel, VoicePcm.Level(audio.Pcm));
                }
                catch (InvalidOperationException ex)
                {
                    _ui!.TryEnqueue(() =>
                    {
                        if (run == _run)
                            Fail(ex.Message);
                    });
                }

                break;
            case GeminiLiveEvent.Interrupted:
                _speaker?.Clear();
                break;
            default:
                _ui!.TryEnqueue(() => OnEvent(run, item));
                break;
        }
    }

    private void OnMicrophone(int run, byte[] pcm)
    {
        if (run != _run || !_ready || IsMuted)
            return;

        // While the answer plays the microphone would hear it and Gemini would interrupt itself,
        // so nothing is sent until it is quiet again (tap the orb to cut an answer short).
        var playing = _speaker is { IsPlaying: true };
        if (playing)
        {
            if (!_wasPlaying)
                _session?.SendAudioStreamEnd();
            _wasPlaying = true;
            return;
        }

        _wasPlaying = false;
        _session?.SendAudio(pcm);
        _pendingLevel = Math.Max(_pendingLevel, VoicePcm.Level(pcm));
    }

    // ── On the UI thread ────────────────────────────────────────────────────

    private void OnEvent(int run, GeminiLiveEvent item)
    {
        if (run != _run)
            return;

        switch (item)
        {
            case GeminiLiveEvent.Ready:
                StartAudio(run);
                break;
            case GeminiLiveEvent.Heard heard:
                _lastActivity = Environment.TickCount64;
                if (_said.Length > 0)
                    FinishTurn(); // the user is speaking again: the last exchange is complete
                _heard.Append(heard.Text);
                HeardText = _heard.ToString().Trim();
                break;
            case GeminiLiveEvent.Said said:
                if (_dropAnswer)
                    break;
                _said.Append(said.Text);
                SaidText = _said.ToString().Trim();
                break;
            case GeminiLiveEvent.TurnComplete:
                _dropAnswer = false;
                FinishTurn();
                break;
        }
    }

    private void StartAudio(int run)
    {
        try
        {
            _speaker = new VoiceSpeaker();
            var microphone = new VoiceMicrophone();
            microphone.Captured += pcm => OnMicrophone(run, pcm);
            microphone.Lost += () => _ui!.TryEnqueue(() =>
            {
                if (run == _run)
                    Fail(Loc.T("The microphone stopped. Check that it is still plugged in."));
            });
            microphone.Start();
            _microphone = microphone;
        }
        catch (InvalidOperationException ex)
        {
            _logger.Warn("Voice mode could not open the microphone.");
            Fail(ex.Message);
            return;
        }

        _ready = true;
        IsLive = true;
        _meter = _ui!.CreateTimer();
        _meter.Interval = MeterInterval;
        _meter.Tick += (_, _) => ShowState();
        _meter.Start();
        _logger.Debug("Timer started: voice meter.");
        ShowState();
    }

    /// <summary>The picture follows the sound: who is talking, and how loud.</summary>
    private void ShowState()
    {
        if (!IsLive)
            return;

        IsSpeaking = _speaker is { IsPlaying: true };
        Status = IsSpeaking ? Loc.T("Speaking…  tap to interrupt") : IsMuted ? Loc.T("Muted") : Loc.T("Listening…");
        var level = Interlocked.Exchange(ref _pendingLevel, 0);
        if (IsSpeaking)
        {
            // The answer arrives faster than it plays, so its loudness is known only in bursts;
            // in between, the picture keeps moving for as long as the voice is heard.
            var wave = Math.Abs(Math.Sin(Environment.TickCount64 / 130.0)) * Math.Abs(Math.Sin(Environment.TickCount64 / 470.0));
            level = Math.Max(level, 0.3 + 0.5 * wave);
        }

        // Rises at once, falls gently — and comes to rest, so silence costs nothing.
        var next = level > Level ? level : Level * 0.7;
        Level = next < 0.02 ? 0 : next;

        if (IsBackground && !IsSpeaking && Environment.TickCount64 - Volatile.Read(ref _lastActivity) > IdleEndMs)
            Stop();
    }

    /// <summary>One exchange is over: it joins the chat as text.</summary>
    private void FinishTurn()
    {
        var heard = _heard.ToString().Trim();
        var said = _said.ToString().Trim();
        _heard.Clear();
        _said.Clear();
        if (heard.Length > 0 || said.Length > 0)
            _addTurn(heard, said);
    }

    private void OnClosed(int run, GeminiException? error)
    {
        if (run != _run)
            return;

        if (error is not null)
            _logger.Warn($"Gemini voice session ended: {error.Kind}. {error.Detail}");
        FinishTurn();
        Fail(error?.Message ?? Loc.T("The voice session reached its time limit."), isError: error is not null);
    }

    private void Fail(string message, bool isError = true)
    {
        End();
        Status = message;
        IsError = isError;
        CanRestart = true;
        if (!IsBackground)
            return;

        // In the notch there is no "Start again": show what happened briefly, then let go.
        var run = _run;
        var dismiss = _ui!.CreateTimer();
        dismiss.Interval = FailureShown;
        dismiss.IsRepeating = false;
        dismiss.Tick += (_, _) =>
        {
            if (run == _run && IsBackground)
                Stop();
        };
        dismiss.Start();
    }

    /// <summary>Lets go of the timer, the microphone, the speaker and the connection.</summary>
    private void End()
    {
        _run++;
        _ready = false;
        _dropAnswer = false;
        _wasPlaying = false;
        IsLive = false;
        IsSpeaking = false;
        Level = 0;

        if (_meter is not null)
        {
            _meter.Stop();
            _meter = null;
            _logger.Debug("Timer stopped: voice meter.");
        }

        _connect?.Cancel();
        _connect?.Dispose();
        _connect = null;
        _microphone?.Dispose();
        _microphone = null;
        _speaker?.Dispose();
        _speaker = null;

        var session = _session;
        _session = null;
        if (session is not null)
            _ = session.DisposeAsync().AsTask();
        _heard.Clear();
        _said.Clear();
    }
}
