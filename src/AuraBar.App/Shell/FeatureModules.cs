using AuraBar.App.Pages;
using AuraBar.App.ViewModels;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Services;

namespace AuraBar.App.Shell;

/// <summary>
/// The nine tabs of the tab bar, in order (docs/design-v3/DESIGN-V3.md §2), plus the Settings page
/// behind the gear. Tabs whose feature is not built yet are placeholders.
/// </summary>
internal sealed class ModuleRegistry
{
    public ModuleRegistry(
        IAppLogger logger,
        ControlsModule controls,
        TodayModule today,
        StatsModule stats,
        ClipboardModule clipboard,
        AppsModule apps,
        ChatModule chat,
        FoldersModule folders,
        StyleModule wallpaper,
        PowerModule power,
        SettingsModule settings)
    {
        Tabs =
        [
            controls,
            today,
            chat,
            folders,
            stats,
            clipboard,
            apps,
            wallpaper,
            power,
        ];
        Settings = settings;
    }

    public IReadOnlyList<IFeatureModule> Tabs { get; }

    public IFeatureModule Settings { get; }
}

/// <summary>
/// The Controls tab: radios, sound output, sliders and the media card. Everything it follows is
/// attached while the tab is visible and released when it is hidden.
/// </summary>
internal sealed class ControlsModule(ControlsViewModel viewModel) : IFeatureModule
{
    public string Id => "controls";

    public string Title => Loc.T("Controls");

    public string Glyph => "wifi";

    public Type PageType => typeof(ControlsPage);

    public void OnActivated() => viewModel.Activate();

    public void OnDeactivated() => viewModel.Deactivate();
}

/// <summary>
/// The Today tab: clock, weather, week, focus timer and to-dos. Its minute and second timers run
/// only while it is visible; the focus timer itself lives in <see cref="FocusTimerService"/>.
/// </summary>
internal sealed class TodayModule(TodayViewModel viewModel) : IFeatureModule
{
    public string Id => "today";

    public string Title => Loc.T("Today");

    public string Glyph => "clock";

    public Type PageType => typeof(TodayPage);

    public void OnActivated() => viewModel.Activate();

    public void OnDeactivated() => viewModel.Deactivate();
}

/// <summary>The Stats tab: system monitor and speed test. It samples only while it is visible.</summary>
internal sealed class StatsModule(StatsViewModel viewModel) : IFeatureModule
{
    public string Id => "stats";

    public string Title => Loc.T("Stats");

    public string Glyph => "chip";

    public Type PageType => typeof(StatsPage);

    public void OnActivated() => viewModel.Activate();

    public void OnDeactivated() => viewModel.Deactivate();
}

/// <summary>The Clipboard tab. Recording itself is the watcher's job; the tab only shows the history while visible.</summary>
internal sealed class ClipboardModule(ClipboardViewModel viewModel) : IFeatureModule
{
    public string Id => "clipboard";

    public string Title => Loc.T("Clipboard");

    public string Glyph => "copy";

    public Type PageType => typeof(ClipboardPage);

    public void OnActivated() => viewModel.Activate();

    public void OnDeactivated() => viewModel.Deactivate();
}

/// <summary>The Apps tab: a launcher. It searches only while it is visible.</summary>
internal sealed class AppsModule(AppsViewModel viewModel) : IFeatureModule
{
    public string Id => "apps";

    public string Title => Loc.T("Apps");

    public string Glyph => "search";

    public Type PageType => typeof(AppsPage);

    public void OnActivated() => viewModel.Activate();

    public void OnDeactivated() => viewModel.Deactivate();
}

/// <summary>The Folders tab.</summary>
internal sealed class FoldersModule(FoldersViewModel viewModel) : IFeatureModule
{
    public string Id => "folders";

    public string Title => Loc.T("Folders");

    public string Glyph => "folder";

    public Type PageType => typeof(FoldersPage);

    public void OnActivated() => viewModel.Activate();

    public void OnDeactivated() => viewModel.Deactivate();
}

/// <summary>The Ask tab. An answer that is streaming keeps arriving when the tab is hidden; nothing else runs.</summary>
internal sealed class ChatModule(ChatViewModel viewModel) : IFeatureModule
{
    public string Id => "chat";

    public string Title => Loc.T("Ask");

    public string Glyph => "chat";

    public Type PageType => typeof(ChatPage);

    public void OnActivated() => viewModel.Activate();

    public void OnDeactivated() => viewModel.Deactivate();
}

/// <summary>The Settings page behind the gear button.</summary>
internal sealed class SettingsModule(SettingsViewModel viewModel) : IFeatureModule
{
    public string Id => "settings";

    public string Title => Loc.T("Settings");

    public string Glyph => "gear";

    public Type PageType => typeof(SettingsPage);

    public void OnActivated() => viewModel.Activate();

    public void OnDeactivated() => viewModel.Deactivate();
}

/// <summary>The Media tab: follows sessions, position and volume only while it is visible.</summary>
internal sealed class MediaModule(MediaViewModel viewModel) : IFeatureModule
{
    public string Id => "media";

    public string Title => "Media";

    public string Glyph => "music";

    public Type PageType => typeof(MediaPage);

    public void OnActivated() => viewModel.Activate();

    public void OnDeactivated() => viewModel.Deactivate();
}

/// <summary>The Speed tab: runs only when asked, and a running test is cancelled when the tab is hidden.</summary>
internal sealed class SpeedModule(SpeedViewModel viewModel) : IFeatureModule
{
    public string Id => "speed";

    public string Title => "Speed";

    public string Glyph => "speed";

    public Type PageType => typeof(SpeedPage);

    public void OnActivated() => viewModel.Activate();

    public void OnDeactivated() => viewModel.Deactivate();
}

/// <summary>The System tab: samples every two seconds, only while it is visible.</summary>
internal sealed class SystemModule(SystemViewModel viewModel) : IFeatureModule
{
    public string Id => "system";

    public string Title => "System";

    public string Glyph => "chip";

    public Type PageType => typeof(SystemPage);

    public void OnActivated() => viewModel.Activate();

    public void OnDeactivated() => viewModel.Deactivate();
}

/// <summary>The Wallpaper tab (id "style"): the wallpaper gallery and its thumbnails exist only while it is visible.</summary>
internal sealed class StyleModule(StyleViewModel viewModel) : IFeatureModule
{
    public string Id => "style";

    public string Title => Loc.T("Wallpaper");

    public string Glyph => "brush";

    public Type PageType => typeof(StylePage);

    public void OnActivated() => viewModel.Activate();

    public void OnDeactivated() => viewModel.Deactivate();
}

/// <summary>The Power tab. It has nothing running; hiding it only abandons a hold in progress.</summary>
internal sealed class PowerModule(PowerViewModel viewModel) : IFeatureModule
{
    public string Id => "power";

    public string Title => Loc.T("Power");

    public string Glyph => "power";

    public Type PageType => typeof(PowerPage);

    public void OnActivated()
    {
    }

    public void OnDeactivated() => viewModel.Deactivate();
}

/// <summary>Stand-in for a tab whose feature has not been built yet.</summary>
internal sealed class PlaceholderModule(string id, string title, string glyph, string note, IAppLogger logger)
    : IFeatureModule
{
    public string Id => id;

    public string Title => title;

    public string Glyph => glyph;

    /// <summary>What will be here, and when (docs/05-BUILD-PHASES.md).</summary>
    public string Note => note;

    public Type PageType => typeof(PlaceholderPage);

    public void OnActivated() => logger.Debug($"Module '{id}' activated.");

    public void OnDeactivated() => logger.Debug($"Module '{id}' deactivated.");
}
