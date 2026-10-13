using AuraBar.App.Shell;
using AuraBar.App.ViewModels;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace AuraBar.App;

/// <summary>Composition root: builds the service container and starts the shell.</summary>
public partial class App : Application
{
    private readonly IAppLogger _logger;
    private readonly ServiceProvider _services;
    private ShellController? _shell;

    public App()
    {
        InitializeComponent();

        _logger = new FileLogger(AppPaths.LogDirectory);
        _services = ConfigureServices(_logger);

        // Log and keep running: a failing tab must never take the whole bar down.
        UnhandledException += (_, e) =>
        {
            _logger.Error("Unhandled UI exception.", e.Exception);
            e.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            _logger.Error("Unobserved task exception.", e.Exception);
            e.SetObserved();
        };
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            await _services.GetRequiredService<ISettingsService>().LoadAsync();
        }
        catch (Exception ex)
        {
            _logger.Error("Settings could not be loaded; continuing with defaults.", ex);
        }

        LoadLanguage(_services.GetRequiredService<ISettingsService>().Current.Language);

        var background = Environment.GetCommandLineArgs().Contains(
            StartupService.BackgroundArgument, StringComparer.OrdinalIgnoreCase);
        _shell = _services.GetRequiredService<ShellController>();
        _shell.Start(background);

        // A second launch signals this instance (see Program.Main); the callback is on a worker thread.
        var dispatcher = DispatcherQueue.GetForCurrentThread();
        Program.Instance?.Listen(() => dispatcher.TryEnqueue(() => _shell.ShowPanel()));

        _logger.Info(background ? "AuraBar started in the background." : "AuraBar started.");

        // If "Start with Windows" still names a copy of AuraBar that has since been moved or
        // deleted, point it at this one — otherwise auto-start would silently stop working.
        try
        {
            if (_services.GetRequiredService<StartupService>().RepairIfStale())
                _logger.Info("Start with Windows pointed at a copy that no longer exists; it now starts this one.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _logger.Warn("The Start with Windows entry could not be checked.", ex);
        }
    }

    /// <summary>
    /// Reads the language files next to the exe (<c>Assets/Lang</c>) before any text is shown.
    /// Without them, or with a file that does not fit, the app is simply in English.
    /// </summary>
    private void LoadLanguage(string? setting)
    {
        try
        {
            var code = Loc.Resolve(setting, Windows.System.UserProfile.GlobalizationPreferences.Languages);
            var folder = Path.Combine(AppContext.BaseDirectory, "Assets", "Lang");
            var english = File.ReadAllLines(Path.Combine(folder, "en.txt"));
            var file = Path.Combine(folder, code + ".txt");
            var translated = code != "en" && File.Exists(file) ? File.ReadAllLines(file) : null;
            if (!Loc.Load(code, english, translated))
                _logger.Warn($"The language file for '{code}' does not match en.txt; using English.");
            else
                _logger.Info($"Language: {Loc.Current}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            _logger.Warn("The language files could not be read; using English.", ex);
        }
    }

    /// <summary>Starts a fresh copy and closes this one — a new language applies from the start.</summary>
    internal void Restart()
    {
        try
        {
            Program.Instance?.Dispose(); // or the new copy would only wake this one and exit
            if (Environment.ProcessPath is { } exe)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _logger.Error("AuraBar could not restart itself.", ex);
            return;
        }

        Quit();
    }

    /// <summary>Shuts the app down cleanly: tray icon removed, hotkey released, settings flushed.</summary>
    internal void Quit()
    {
        _logger.Info("AuraBar quitting.");
        _shell?.Dispose();
        _services.Dispose(); // flushes a pending settings save
        Exit();
    }

    private static ServiceProvider ConfigureServices(IAppLogger logger) =>
        new ServiceCollection()
            .AddSingleton(logger)
            .AddSingleton<ISettingsService>(sp =>
                new SettingsService(AppPaths.DataDirectory, sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<HotkeyService>()
            .AddSingleton<FullscreenWatcher>()
            .AddSingleton(_ => new StartupService())
            .AddSingleton<FolderService>()
            .AddSingleton<PanelHost>()
            .AddSingleton(sp => new FoldersViewModel(
                sp.GetRequiredService<ISettingsService>(),
                sp.GetRequiredService<FolderService>(),
                sp.GetRequiredService<PanelHost>(),
                sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<FoldersModule>()
            .AddSingleton(sp => new MediaService(sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<VolumeService>()
            .AddSingleton(sp => new MediaViewModel(
                sp.GetRequiredService<MediaService>(),
                sp.GetRequiredService<VolumeService>(),
                sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<MediaModule>()
            .AddSingleton(sp => new RadioService(sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<AudioOutputService>()
            .AddSingleton(sp => new ControlsViewModel(
                sp.GetRequiredService<RadioService>(),
                sp.GetRequiredService<AudioOutputService>(),
                sp.GetRequiredService<WindowsThemeService>(),
                sp.GetRequiredService<MediaViewModel>(),
                sp.GetRequiredService<PanelHost>(),
                sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<ControlsModule>()
            .AddSingleton(sp => new TodayStore(sp.GetRequiredService<IAppLogger>()))
            .AddSingleton(_ => new WeatherService())
            .AddSingleton<FocusTimerService>()
            .AddSingleton(sp => new TodayViewModel(
                sp.GetRequiredService<TodayStore>(),
                sp.GetRequiredService<WeatherService>(),
                sp.GetRequiredService<FocusTimerService>(),
                sp.GetRequiredService<PanelHost>(),
                sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<TodayModule>()
            .AddSingleton(sp => new ClipboardStore(sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<ClipboardHistory>()
            .AddSingleton<ClipboardWatcher>()
            .AddSingleton(sp => new ClipboardViewModel(
                sp.GetRequiredService<ClipboardHistory>(),
                sp.GetRequiredService<ClipboardWatcher>(),
                sp.GetRequiredService<ISettingsService>(),
                sp.GetRequiredService<ChatViewModel>(),
                sp.GetRequiredService<PanelHost>()))
            .AddSingleton<ClipboardModule>()
            .AddSingleton(sp => new AppCatalog(sp.GetRequiredService<IAppLogger>()))
            .AddSingleton(sp => new FileSearchService(sp.GetRequiredService<IAppLogger>()))
            .AddSingleton(sp => new AppsViewModel(
                sp.GetRequiredService<AppCatalog>(),
                sp.GetRequiredService<FileSearchService>(),
                sp.GetRequiredService<ISettingsService>(),
                sp.GetRequiredService<ClipboardWatcher>(),
                sp.GetRequiredService<ChatViewModel>(),
                sp.GetRequiredService<PanelHost>(),
                sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<AppsModule>()
            .AddSingleton(_ => GeminiClient.CreateHttpClient())
            .AddSingleton<GeminiClient>()
            .AddSingleton(sp => new ChatViewModel(
                sp.GetRequiredService<GeminiClient>(),
                sp.GetRequiredService<ISettingsService>(),
                sp.GetRequiredService<PanelHost>(),
                sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<ChatModule>()
            .AddSingleton(sp => new SettingsViewModel(
                sp.GetRequiredService<ISettingsService>(),
                sp.GetRequiredService<HotkeyService>(),
                sp.GetRequiredService<StartupService>(),
                sp.GetRequiredService<GeminiClient>(),
                sp.GetRequiredService<PanelHost>(),
                sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<SettingsModule>()
            .AddSingleton<ISpeedTestProvider, CloudflareSpeedProvider>()
            .AddSingleton(sp => new SpeedTestService(sp.GetRequiredService<ISpeedTestProvider>()))
            .AddSingleton(sp => new SpeedViewModel(
                sp.GetRequiredService<SpeedTestService>(),
                sp.GetRequiredService<ISettingsService>(),
                sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<SpeedModule>()
            .AddSingleton<SystemMonitor>()
            .AddSingleton(sp => new SystemViewModel(
                sp.GetRequiredService<SystemMonitor>(),
                sp.GetRequiredService<PanelHost>(),
                sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<SystemModule>()
            .AddSingleton(sp => new StatsViewModel(
                sp.GetRequiredService<SystemViewModel>(),
                sp.GetRequiredService<SpeedViewModel>()))
            .AddSingleton<StatsModule>()
            .AddSingleton<WallpaperService>()
            .AddSingleton<WindowsThemeService>()
            .AddSingleton(sp => new OnlineWallpaperService(sp.GetRequiredService<HttpClient>()))
            .AddSingleton(sp => new StyleViewModel(
                sp.GetRequiredService<WallpaperService>(),
                sp.GetRequiredService<OnlineWallpaperService>(),
                sp.GetRequiredService<WindowsThemeService>(),
                sp.GetRequiredService<ISettingsService>(),
                sp.GetRequiredService<PanelHost>(),
                sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<StyleModule>()
            .AddSingleton<PowerService>()
            .AddSingleton(sp => new PowerViewModel(
                sp.GetRequiredService<PowerService>(),
                sp.GetRequiredService<PanelHost>(),
                sp.GetRequiredService<IAppLogger>()))
            .AddSingleton<PowerModule>()
            .AddSingleton<ModuleRegistry>()
            .AddSingleton<ShellController>()
            .BuildServiceProvider();
}
