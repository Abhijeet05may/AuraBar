namespace AuraBar.Core.Models;

/// <summary>Root of <c>settings.json</c>. Immutable; change it through <c>ISettingsService.Update</c>.</summary>
public sealed record AppSettings
{
    /// <summary>Schema version this build reads and writes.</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>Version of the persisted shape; drives migration.</summary>
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>Global toggle hotkey, e.g. "Ctrl+Alt+Space".</summary>
    public string Hotkey { get; init; } = "Ctrl+Alt+Space";

    /// <summary>Language of the app ("hi", "de"…); empty follows Windows. See <c>Loc.Languages</c>.</summary>
    public string Language { get; init; } = "";

    /// <summary>Whether AuraBar registers itself to start with Windows.</summary>
    public bool StartWithWindows { get; init; } = true;

    /// <summary>Pill (Dynamic-Island capsule) options.</summary>
    public PillSettings Pill { get; init; } = new();

    /// <summary>App theme and accent.</summary>
    public ThemeSettings Theme { get; init; } = new();

    /// <summary>Gemini chat options.</summary>
    public GeminiSettings Gemini { get; init; } = new();

    /// <summary>Pinned folders, in display order.</summary>
    public IReadOnlyList<PinnedFolder> Folders { get; init; } = [];

    /// <summary>
    /// Whether the starter pins (Desktop, Downloads…) were already offered. Set once, so a user
    /// who unpins everything does not get them back.
    /// </summary>
    public bool FoldersSeeded { get; init; }

    /// <summary>Wallpaper gallery options.</summary>
    public WallpaperSettings Wallpaper { get; init; } = new();

    /// <summary>Id of the tab that was open last.</summary>
    public string LastTab { get; init; } = "chat";

    /// <summary>Which tab the panel shows when it opens.</summary>
    public StartTab OpenOn { get; init; } = StartTab.LastTab;

    /// <summary>The latest speed tests, oldest first (at most <see cref="MaxSpeedHistory"/>).</summary>
    public IReadOnlyList<SpeedResult> SpeedHistory { get; init; } = [];

    /// <summary>Clipboard history options.</summary>
    public ClipboardSettings Clipboard { get; init; } = new();

    /// <summary>Apps launcher: snippets, starred apps and launch counts.</summary>
    public LauncherSettings Launcher { get; init; } = new();

    /// <summary>How many speed tests are remembered.</summary>
    public const int MaxSpeedHistory = 10;

    /// <summary>
    /// Replaces sections that a hand-edited file set to <c>null</c> with their defaults and stamps
    /// the current schema version, so the rest of the app never has to null-check settings.
    /// </summary>
    public AppSettings Normalize()
    {
        var defaults = new AppSettings();
        var wallpaper = Wallpaper ?? defaults.Wallpaper;
        return this with
        {
            SchemaVersion = CurrentSchemaVersion,
            Hotkey = string.IsNullOrWhiteSpace(Hotkey) ? defaults.Hotkey : Hotkey,
            Pill = Pill ?? defaults.Pill,
            Theme = Theme ?? defaults.Theme,
            Gemini = Gemini ?? defaults.Gemini,
            Folders = Folders ?? defaults.Folders,
            SpeedHistory = SpeedHistory ?? defaults.SpeedHistory,
            Wallpaper = wallpaper.GalleryFolders is null
                ? wallpaper with { GalleryFolders = defaults.Wallpaper.GalleryFolders }
                : wallpaper,
            Clipboard = (Clipboard ?? defaults.Clipboard).Normalize(),
            Launcher = (Launcher ?? defaults.Launcher).Normalize(),
            LastTab = string.IsNullOrWhiteSpace(LastTab) ? defaults.LastTab : LastTab,
        };
    }
}

/// <summary>Where the pill sits on the monitor.</summary>
public enum PillPosition
{
    /// <summary>Centered at the top edge.</summary>
    TopCenter,

    /// <summary>Top-right corner.</summary>
    TopRight,
}

/// <summary>Which tab the panel opens on.</summary>
public enum StartTab
{
    /// <summary>The tab that was open last time.</summary>
    LastTab,

    /// <summary>Always the Ask (chat) tab.</summary>
    Ask,
}

/// <summary>Size of the panel.</summary>
public enum PanelSize
{
    /// <summary>860 × 560.</summary>
    Default,

    /// <summary>720 × 480.</summary>
    Compact,

    /// <summary>1000 × 640.</summary>
    Large,
}

/// <summary>AuraBar's own theme, independent of the Windows theme.</summary>
public enum AppTheme
{
    /// <summary>Follow Windows.</summary>
    System,

    /// <summary>Always light.</summary>
    Light,

    /// <summary>Always dark.</summary>
    Dark,
}

/// <summary>Pill options.</summary>
public sealed record PillSettings
{
    /// <summary>Whether the pill window is shown at all.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Pill placement.</summary>
    public PillPosition Position { get; init; } = PillPosition.TopCenter;

    /// <summary>Hide the pill while a fullscreen app, game or presentation is active.</summary>
    public bool HideInFullscreen { get; init; } = true;

    /// <summary>Show the time inside the idle notch (off: just the small drop with a dot).</summary>
    public bool ShowClock { get; init; }
}

/// <summary>Theme options.</summary>
public sealed record ThemeSettings
{
    /// <summary>Light / dark / follow system.</summary>
    public AppTheme AppTheme { get; init; } = AppTheme.System;

    /// <summary>Accent theme name; matches a dictionary in <c>Themes/Accents</c>.</summary>
    public string Accent { get; init; } = "Amber";

    /// <summary>Turn animations off even when Windows has them on.</summary>
    public bool ReduceMotion { get; init; }

    /// <summary>Size of the panel.</summary>
    public PanelSize PanelSize { get; init; } = PanelSize.Default;
}

/// <summary>Gemini options. The API key is only ever stored DPAPI-protected.</summary>
public sealed record GeminiSettings
{
    /// <summary>Base64 of the DPAPI-protected API key; empty when no key is saved.</summary>
    public string ApiKeyProtected { get; init; } = "";

    /// <summary>Model id sent to the API. A user setting — never hardcode it in logic.</summary>
    public string Model { get; init; } = "gemini-3.6-flash";

    /// <summary>
    /// Model id for voice conversations (the Live API). A user setting like <see cref="Model"/>;
    /// when it is not available the app asks the API which live models the key may use.
    /// </summary>
    public string LiveModel { get; init; } = "gemini-3.8-live";

    /// <summary>Name of the voice Gemini speaks with ("Kore", "Puck"…); empty uses the model's default.</summary>
    public string LiveVoice { get; init; } = "";

    /// <summary>
    /// Start a voice conversation on hearing "Aura". Off unless the user asks for it: it keeps
    /// the microphone open (recognised on this PC by Windows) for as long as the app runs.
    /// </summary>
    public bool WakeWord { get; init; }

    /// <summary>Default state of the "Search web" (Google Search grounding) toggle.</summary>
    public bool GroundingEnabled { get; init; } = true;

    /// <summary>Optional custom system prompt; empty uses the built-in one.</summary>
    public string SystemPrompt { get; init; } = "";

    /// <summary>Hides the protected key so a logged or debugged record never carries it.</summary>
    public override string ToString() =>
        $"GeminiSettings {{ Model = {Model}, GroundingEnabled = {GroundingEnabled}, HasApiKey = {ApiKeyProtected.Length > 0} }}";
}

/// <summary>A folder pinned to the Folders tab.</summary>
public sealed record PinnedFolder
{
    /// <summary>Absolute path (local or UNC).</summary>
    public string Path { get; init; } = "";

    /// <summary>Display name.</summary>
    public string Alias { get; init; } = "";

    /// <summary>Tile tint as <c>#RRGGBB</c>.</summary>
    public string Color { get; init; } = "#7C5CFF";
}

/// <summary>Wallpaper gallery options.</summary>
public sealed record WallpaperSettings
{
    /// <summary>Folders scanned for the gallery. May contain environment variables.</summary>
    public IReadOnlyList<string> GalleryFolders { get; init; } = [@"%USERPROFILE%\Pictures"];

    /// <summary>Slideshow interval in minutes; 0 disables it.</summary>
    public int SlideshowMinutes { get; init; }
}

/// <summary>Clipboard history options. Capture is off until the user turns it on.</summary>
public sealed record ClipboardSettings
{
    /// <summary>Whether what is copied is remembered at all.</summary>
    public bool Enabled { get; init; }

    /// <summary>Briefly show "Copied" in the notch after a copy.</summary>
    public bool NotchCopied { get; init; }

    /// <summary>Unpinned items older than this many days are deleted; 0 keeps them until the list is full.</summary>
    public int KeepDays { get; init; } = 7;

    /// <summary>How many unpinned items are kept.</summary>
    public int MaxItems { get; init; } = 200;

    /// <summary>Process names (without .exe) whose copies are never recorded, e.g. a password manager.</summary>
    public IReadOnlyList<string> ExcludedApps { get; init; } = [];

    /// <summary>Brings hand-edited values back into a sane range.</summary>
    public ClipboardSettings Normalize() => this with
    {
        KeepDays = Math.Clamp(KeepDays, 0, 365),
        MaxItems = Math.Clamp(MaxItems, 10, 1000),
        ExcludedApps = ExcludedApps ?? [],
    };
}

/// <summary>What the Apps launcher remembers.</summary>
public sealed record LauncherSettings
{
    /// <summary>Text expansions, in the order they were added.</summary>
    public IReadOnlyList<Snippet> Snippets { get; init; } = [];

    /// <summary>Ids of starred apps; they rank higher and show first when nothing is typed.</summary>
    public IReadOnlyList<string> Starred { get; init; } = [];

    /// <summary>How often each app was opened from the launcher, by app id.</summary>
    public IReadOnlyDictionary<string, int> Launches { get; init; } = new Dictionary<string, int>();

    /// <summary>Replaces sections a hand-edited file set to <c>null</c>.</summary>
    public LauncherSettings Normalize() => this with
    {
        Snippets = Snippets ?? [],
        Starred = Starred ?? [],
        Launches = Launches ?? new Dictionary<string, int>(),
    };
}
