using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using AuraBar.App.Shell;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AuraBar.App.ViewModels;

/// <summary>
/// Settings page. Every change is written straight to <see cref="ISettingsService"/> (which
/// saves after a short debounce); the shell applies the ones that affect it.
/// </summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly HotkeyService _hotkey;
    private readonly StartupService _startup;
    private readonly GeminiClient _gemini;
    private readonly PanelHost _host;
    private readonly IAppLogger _logger;
    private bool _loading;

    internal SettingsViewModel(
        ISettingsService settings, HotkeyService hotkey, StartupService startup, GeminiClient gemini, PanelHost host, IAppLogger logger)
    {
        _settings = settings;
        _hotkey = hotkey;
        _startup = startup;
        _gemini = gemini;
        _host = host;
        _logger = logger;
        Version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0] ?? "";
    }

    /// <summary>Flash model ids offered in the model box (filled by "Test key").</summary>
    public ObservableCollection<string> Models { get; } = [];

    /// <summary>Models the key may hold a voice conversation with; filled by "Test key".</summary>
    public ObservableCollection<string> LiveModels { get; } = [];

    /// <summary>
    /// Voices to pick from: the model's own default, and the prebuilt voices the Gemini docs name.
    /// The box is editable, so any other voice name can be typed.
    /// </summary>
    public IReadOnlyList<string> Voices { get; } = [DefaultVoice, "Kore", "Puck", "Zephyr", "Charon", "Fenrir"];

    private const string DefaultVoice = "Default";

    public string Version { get; }

    // ── General ─────────────────────────────────────────────────────────────

    [ObservableProperty]
    public partial bool StartWithWindows { get; set; }

    /// <summary>The global hotkey as text, or "Press keys…" while recording.</summary>
    [ObservableProperty]
    public partial string HotkeyText { get; set; } = "";

    [ObservableProperty]
    public partial string HotkeyStatus { get; set; } = "";

    [ObservableProperty]
    public partial bool IsRecordingHotkey { get; set; }

    /// <summary>0 = the tab that was open last, 1 = always Ask.</summary>
    [ObservableProperty]
    public partial int OpenOnIndex { get; set; }

    [ObservableProperty]
    public partial bool PillEnabled { get; set; }

    /// <summary>0 = top centre, 1 = top right.</summary>
    [ObservableProperty]
    public partial int PillPositionIndex { get; set; }

    [ObservableProperty]
    public partial bool HideInFullscreen { get; set; }

    /// <summary>Whether the idle notch shows the time.</summary>
    [ObservableProperty]
    public partial bool ShowClock { get; set; }

    // ── AI ──────────────────────────────────────────────────────────────────

    /// <summary>What is typed into the key box; cleared as soon as it is saved.</summary>
    [ObservableProperty]
    public partial string ApiKeyInput { get; set; } = "";

    /// <summary>"Saved: ••••••••abcd" or "No key saved".</summary>
    [ObservableProperty]
    public partial string KeyStatus { get; set; } = "";

    /// <summary>Result of "Test key".</summary>
    [ObservableProperty]
    public partial string KeyTestResult { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KeyTestPassed))]
    public partial bool KeyTestFailed { get; set; }

    public bool KeyTestPassed => !KeyTestFailed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTestKey))]
    public partial bool IsTestingKey { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTestKey))]
    public partial bool HasKey { get; set; }

    public bool CanTestKey => HasKey && !IsTestingKey;

    [ObservableProperty]
    public partial string Model { get; set; } = "";

    [ObservableProperty]
    public partial bool GroundingDefault { get; set; }

    /// <summary>Model id for voice conversations (the Live API).</summary>
    [ObservableProperty]
    public partial string LiveModel { get; set; } = "";

    /// <summary>The voice Gemini speaks with; "Default" leaves the choice to the model.</summary>
    [ObservableProperty]
    public partial string LiveVoice { get; set; } = DefaultVoice;

    /// <summary>Start a voice conversation on hearing "Aura".</summary>
    [ObservableProperty]
    public partial bool WakeWord { get; set; }

    [ObservableProperty]
    public partial string SystemPrompt { get; set; } = "";

    // ── Appearance ──────────────────────────────────────────────────────────

    /// <summary>"Follow Windows", then each language under its own name.</summary>
    public IReadOnlyList<string> LanguageNames { get; } = [Loc.T("Follow Windows"), .. Loc.Languages.Select(l => l.Name)];

    /// <summary>0 = follow Windows, then the languages in <see cref="Loc.Languages"/> order.</summary>
    [ObservableProperty]
    public partial int LanguageIndex { get; set; }

    /// <summary>A language was chosen that is not the one on screen: offer the restart it needs.</summary>
    [ObservableProperty]
    public partial bool LanguageNeedsRestart { get; set; }

    [RelayCommand]
    private static void Restart() => ((App)Microsoft.UI.Xaml.Application.Current).Restart();

    /// <summary>0 = follow Windows, 1 = light, 2 = dark.</summary>
    [ObservableProperty]
    public partial int ThemeIndex { get; set; }

    [ObservableProperty]
    public partial bool ReduceMotion { get; set; }

    /// <summary>0 = default, 1 = compact, 2 = large.</summary>
    [ObservableProperty]
    public partial int PanelSizeIndex { get; set; }

    // ── About ───────────────────────────────────────────────────────────────

    [ObservableProperty]
    public partial string MemoryText { get; set; } = "";

    /// <summary>The page became visible: show what is currently saved.</summary>
    internal void Activate()
    {
        _loading = true;
        var s = _settings.Current;
        StartWithWindows = SafeStartupState();
        HotkeyText = s.Hotkey;
        HotkeyStatus = _hotkey.Current is null ? Loc.T("This hotkey is not active — another app may be using it.") : "";
        OpenOnIndex = (int)s.OpenOn;
        PillEnabled = s.Pill.Enabled;
        PillPositionIndex = (int)s.Pill.Position;
        HideInFullscreen = s.Pill.HideInFullscreen;
        ShowClock = s.Pill.ShowClock;
        Model = s.Gemini.Model;
        if (!Models.Contains(Model))
            Models.Insert(0, Model);
        GroundingDefault = s.Gemini.GroundingEnabled;
        SystemPrompt = s.Gemini.SystemPrompt;
        // A settings file from before voice mode has neither of these yet.
        LiveModel = string.IsNullOrWhiteSpace(s.Gemini.LiveModel) ? new GeminiSettings().LiveModel : s.Gemini.LiveModel;
        if (!LiveModels.Contains(LiveModel))
            LiveModels.Insert(0, LiveModel);
        LiveVoice = string.IsNullOrWhiteSpace(s.Gemini.LiveVoice) ? DefaultVoice : s.Gemini.LiveVoice;
        WakeWord = s.Gemini.WakeWord;
        LanguageIndex = 1 + Loc.Languages.ToList().FindIndex(l => l.Code == s.Language); // not found → 0
        ThemeIndex = (int)s.Theme.AppTheme;
        ReduceMotion = s.Theme.ReduceMotion;
        PanelSizeIndex = (int)s.Theme.PanelSize;
        _loading = false;

        ShowKeyStatus();
        RefreshMemory();
    }

    /// <summary>The page was hidden: an unfinished hotkey recording is abandoned.</summary>
    internal void Deactivate() => CancelHotkeyRecording();

    // Each On…Changed below writes one setting. They do nothing while Activate() is filling the page.

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_loading)
            return;
        try
        {
            _startup.SetEnabled(value);
            _settings.Update(s => s with { StartWithWindows = value });
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _logger.Error("Could not change the Start with Windows setting.", ex);
            _host.Toast(Loc.T("Could not change Start with Windows"));
        }
    }

    partial void OnOpenOnIndexChanged(int value) => Save(s => s with { OpenOn = (StartTab)Math.Max(0, value) });

    partial void OnPillEnabledChanged(bool value) => Save(s => s with { Pill = s.Pill with { Enabled = value } });

    partial void OnPillPositionIndexChanged(int value) =>
        Save(s => s with { Pill = s.Pill with { Position = (PillPosition)Math.Max(0, value) } });

    partial void OnHideInFullscreenChanged(bool value) => Save(s => s with { Pill = s.Pill with { HideInFullscreen = value } });

    partial void OnShowClockChanged(bool value) => Save(s => s with { Pill = s.Pill with { ShowClock = value } });

    partial void OnModelChanged(string value)
    {
        var model = value?.Trim() ?? "";
        if (model.Length > 0)
            Save(s => s with { Gemini = s.Gemini with { Model = model } });
    }

    partial void OnGroundingDefaultChanged(bool value) => Save(s => s with { Gemini = s.Gemini with { GroundingEnabled = value } });

    partial void OnLiveModelChanged(string value)
    {
        var model = value?.Trim() ?? "";
        if (model.Length > 0)
            Save(s => s with { Gemini = s.Gemini with { LiveModel = model } });
    }

    partial void OnLiveVoiceChanged(string value)
    {
        var voice = value?.Trim() ?? "";
        if (voice.Length > 0)
            Save(s => s with { Gemini = s.Gemini with { LiveVoice = voice == DefaultVoice ? "" : voice } });
    }

    partial void OnWakeWordChanged(bool value) => Save(s => s with { Gemini = s.Gemini with { WakeWord = value } });

    partial void OnSystemPromptChanged(string value) => Save(s => s with { Gemini = s.Gemini with { SystemPrompt = value ?? "" } });

    partial void OnLanguageIndexChanged(int value)
    {
        if (_loading)
            return;
        var code = value >= 1 && value <= Loc.Languages.Count ? Loc.Languages[value - 1].Code : "";
        Save(s => s with { Language = code });
        LanguageNeedsRestart = Loc.Resolve(code, Windows.System.UserProfile.GlobalizationPreferences.Languages) != Loc.Current;
    }

    partial void OnThemeIndexChanged(int value) => Save(s => s with { Theme = s.Theme with { AppTheme = (AppTheme)Math.Max(0, value) } });

    partial void OnReduceMotionChanged(bool value) => Save(s => s with { Theme = s.Theme with { ReduceMotion = value } });

    partial void OnPanelSizeIndexChanged(int value) => Save(s => s with { Theme = s.Theme with { PanelSize = (PanelSize)Math.Max(0, value) } });

    // ── Hotkey ──────────────────────────────────────────────────────────────

    /// <summary>Starts listening for a new key combination (the page forwards the key press).</summary>
    [RelayCommand]
    private void RecordHotkey()
    {
        if (IsRecordingHotkey)
        {
            CancelHotkeyRecording();
            return;
        }

        // Released while recording, so pressing the current combination does not toggle the panel.
        _hotkey.Unregister();
        IsRecordingHotkey = true;
        HotkeyText = Loc.T("Press keys…");
        HotkeyStatus = Loc.T("Hold Ctrl, Alt, Shift or Win and press a key. Esc cancels.");
    }

    /// <summary>Tries the recorded combination; keeps the old one if Windows refuses it.</summary>
    public void ApplyRecordedHotkey(HotkeyGesture gesture)
    {
        if (!IsRecordingHotkey)
            return;
        IsRecordingHotkey = false;

        if (_hotkey.TryRegister(gesture))
        {
            _settings.Update(s => s with { Hotkey = gesture.ToString() });
            HotkeyText = gesture.ToString();
            HotkeyStatus = Loc.T("Saved.");
            return;
        }

        RestoreSavedHotkey();
        HotkeyStatus = Loc.T("{0} is in use by another app. Choose another.", gesture);
    }

    /// <summary>Stops recording and puts the saved hotkey back.</summary>
    public void CancelHotkeyRecording()
    {
        if (!IsRecordingHotkey)
            return;
        IsRecordingHotkey = false;
        RestoreSavedHotkey();
        HotkeyStatus = "";
    }

    private void RestoreSavedHotkey()
    {
        var saved = _settings.Current.Hotkey;
        HotkeyText = saved;
        if (HotkeyGesture.TryParse(saved, out var gesture))
            _hotkey.TryRegister(gesture);
    }

    // ── API key ─────────────────────────────────────────────────────────────

    /// <summary>Encrypts and saves the typed key, then checks it.</summary>
    [RelayCommand]
    private async Task SaveKeyAsync()
    {
        var key = ApiKeyInput.Trim();
        if (key.Length == 0)
            return;

        _settings.Update(s => s with { Gemini = s.Gemini with { ApiKeyProtected = SecretProtector.Protect(key) } });
        ApiKeyInput = ""; // never shown again
        ShowKeyStatus();
        await TestKeyAsync();
    }

    [RelayCommand]
    private void RemoveKey()
    {
        _settings.Update(s => s with { Gemini = s.Gemini with { ApiKeyProtected = "" } });
        KeyTestResult = "";
        KeyTestFailed = false;
        ShowKeyStatus();
    }

    /// <summary>Asks Gemini for its model list with the saved key: proves the key and fills the model box.</summary>
    [RelayCommand]
    private async Task TestKeyAsync()
    {
        var key = SecretProtector.Unprotect(_settings.Current.Gemini.ApiKeyProtected);
        if (key is null || IsTestingKey)
            return;

        IsTestingKey = true;
        KeyTestFailed = false;
        KeyTestResult = Loc.T("Checking…");
        try
        {
            var models = await _gemini.ListFlashModelsAsync(key);
            var current = Model;
            Models.Clear();
            foreach (var model in models)
                Models.Add(model);
            if (current.Length > 0 && !Models.Contains(current))
                Models.Insert(0, current);
            Model = current; // clearing the list blanks the box; put the choice back

            var live = LiveModel;
            LiveModels.Clear();
            foreach (var model in await _gemini.ListLiveModelsAsync(key))
                LiveModels.Add(model);
            if (live.Length > 0 && !LiveModels.Contains(live))
                LiveModels.Insert(0, live);
            LiveModel = live;

            KeyTestResult = models.Count > 0 ? Loc.T("✓ Key works — {0} Flash models available", models.Count) : Loc.T("✓ Key works");
        }
        catch (GeminiException ex)
        {
            KeyTestFailed = true;
            KeyTestResult = ex.Message;
        }
        finally
        {
            IsTestingKey = false;
        }
    }

    private void ShowKeyStatus()
    {
        var stored = _settings.Current.Gemini.ApiKeyProtected;
        HasKey = stored.Length > 0;
        if (!HasKey)
        {
            KeyStatus = Loc.T("No key saved");
            return;
        }

        var key = SecretProtector.Unprotect(stored);
        KeyStatus = key is null
            ? Loc.T("The saved key cannot be read on this PC — enter it again")
            : Loc.T("Saved: {0}", SecretProtector.Mask(key));
    }

    // ── About ───────────────────────────────────────────────────────────────

    [RelayCommand]
    private void OpenLogs()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogDirectory);
            Process.Start(new ProcessStartInfo(AppPaths.LogDirectory) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException)
        {
            _host.Toast(Loc.T("Could not open the logs folder"));
        }
    }

    [RelayCommand]
    private void RefreshMemory()
    {
        using var process = Process.GetCurrentProcess();
        MemoryText = SystemMath.FormatBytes(process.PrivateMemorySize64) + " private memory";
    }

    private void Save(Func<AppSettings, AppSettings> change)
    {
        if (!_loading)
            _settings.Update(change);
    }

    private bool SafeStartupState()
    {
        try
        {
            return _startup.IsEnabled;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return false;
        }
    }
}
