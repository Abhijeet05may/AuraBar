using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using AuraBar.App.Shell;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.UI;

namespace AuraBar.App.ViewModels;

/// <summary>One picture in the wallpaper gallery.</summary>
public sealed partial class WallpaperItem(string path) : ObservableObject
{
    private int _load; // bumped on every load/release so a slow thumbnail does not land late

    public string Path { get; } = path;

    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>The Explorer thumbnail; present only while the tile is on screen.</summary>
    [ObservableProperty]
    public partial ImageSource? Thumbnail { get; set; }

    /// <summary>This picture is the wallpaper of the selected monitor.</summary>
    [ObservableProperty]
    public partial bool IsCurrent { get; set; }

    /// <summary>
    /// Asks Windows for the picture's thumbnail (from Explorer's cache, at gallery size) — the
    /// full image is never decoded.
    /// </summary>
    public async Task LoadThumbnailAsync(uint pixels)
    {
        if (Thumbnail is not null)
            return;
        var load = ++_load;
        try
        {
            // Off the UI thread, and never from inside the gallery's layout pass: these calls go to
            // another process, and waiting for it there let XAML re-enter itself and fail fast
            // (seen when the panel opened on this tab right after start).
            var path = Path;
            using var thumbnail = await Task.Run(async () =>
            {
                var file = await StorageFile.GetFileFromPathAsync(path);
                return await file.GetThumbnailAsync(ThumbnailMode.SingleItem, pixels, ThumbnailOptions.ResizeThumbnail);
            });
            if (thumbnail is null || load != _load)
                return;

            var image = new BitmapImage();
            await image.SetSourceAsync(thumbnail);
            if (load == _load)
                Thumbnail = image;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or ArgumentException)
        {
            // Deleted meanwhile, or not readable: the tile stays blank.
        }
    }

    /// <summary>Lets the bitmap go when the tile scrolls away or the tab is hidden.</summary>
    public void ReleaseThumbnail()
    {
        _load++;
        Thumbnail = null;
    }
}

/// <summary>A choice in the monitor selector; <see cref="Id"/> is <c>null</c> for "All".</summary>
public sealed record MonitorChoice(string? Id, string Label);

/// <summary>A swatch in the accent picker.</summary>
public sealed partial class AccentChoice(string name, string description, Color from, Color to) : ObservableObject
{
    public string Name { get; } = name;

    public string Description { get; } = description;

    public Color From { get; } = from;

    public Color To { get; } = to;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>A photo in the online gallery. Its thumbnail is fetched by XAML when the tile shows.</summary>
public sealed partial class OnlineWallpaperItem(OnlineWallpaper photo, int thumbWidth, int thumbHeight) : ObservableObject
{
    public OnlineWallpaper Photo { get; } = photo;

    /// <summary>"Photo by Jane Doe".</summary>
    public string Credit { get; } = photo.Author.Length > 0 ? Loc.T("Photo by {0}", photo.Author) : Loc.T("Online wallpaper");

    public ImageSource Thumbnail { get; } = new BitmapImage(new Uri(photo.Url(thumbWidth, thumbHeight)));

    /// <summary>Being downloaded right now.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }
}

/// <summary>
/// Style tab: wallpaper gallery, Windows light/dark mode and AuraBar's accent. The gallery's
/// thumbnails exist only while the tab is visible.
/// </summary>
public sealed partial class StyleViewModel : ObservableObject
{
    // The online gallery is shown a page at a time; a page fills the visible grid a few times over.
    private const int OnlinePageSize = 24;
    private const int OnlinePages = 30;

    private readonly WallpaperService _wallpapers;
    private readonly OnlineWallpaperService _online;
    private CancellationTokenSource? _onlineLoad;
    private int _onlinePage;
    private readonly WindowsThemeService _windowsTheme;
    private readonly ISettingsService _settings;
    private readonly PanelHost _host;
    private readonly IAppLogger _logger;
    private CancellationTokenSource? _scan;
    private bool _loading;

    internal StyleViewModel(
        WallpaperService wallpapers, OnlineWallpaperService online, WindowsThemeService windowsTheme, ISettingsService settings, PanelHost host, IAppLogger logger)
    {
        _wallpapers = wallpapers;
        _online = online;
        _windowsTheme = windowsTheme;
        _settings = settings;
        _host = host;
        _logger = logger;

        foreach (var theme in AccentService.Themes)
            Accents.Add(new AccentChoice(theme.Name, theme.Description, Parse(theme.From), Parse(theme.To)));
    }

    public ObservableCollection<WallpaperItem> Wallpapers { get; } = [];

    /// <summary>The page of the online gallery on screen; empty until "Online" is opened.</summary>
    public ObservableCollection<OnlineWallpaperItem> Online { get; } = [];

    /// <summary>True while the online gallery is shown instead of the pictures on this PC.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowLocal))]
    public partial bool ShowOnline { get; set; }

    public bool ShowLocal => !ShowOnline;

    /// <summary>"Loading…", or why the online gallery is empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasOnlineStatus))]
    public partial string OnlineStatus { get; set; } = "";

    public bool HasOnlineStatus => OnlineStatus.Length > 0;

    public ObservableCollection<MonitorChoice> Monitors { get; } = [];

    public ObservableCollection<AccentChoice> Accents { get; } = [];

    /// <summary>Raised when <see cref="Monitors"/> or the selection changed and the chips need rebuilding.</summary>
    public event EventHandler? MonitorsChanged;

    /// <summary>Index into <see cref="Monitors"/>.</summary>
    [ObservableProperty]
    public partial int MonitorIndex { get; set; }

    /// <summary>0 Fill, 1 Fit, 2 Span, 3 Center.</summary>
    [ObservableProperty]
    public partial int FitIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWindowsDark))]
    public partial bool IsWindowsLight { get; set; }

    public bool IsWindowsDark => !IsWindowsLight;

    /// <summary>0 = follow Windows, 1 = light, 2 = dark (AuraBar's own theme).</summary>
    [ObservableProperty]
    public partial int AppThemeIndex { get; set; }

    /// <summary>"Amber · warm gold".</summary>
    [ObservableProperty]
    public partial string AccentCaption { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWallpapers))]
    public partial bool IsEmpty { get; set; }

    public bool HasWallpapers => !IsEmpty;

    // ── Lifetime ────────────────────────────────────────────────────────────

    /// <summary>The tab became visible: read the desktop's state and list the pictures.</summary>
    internal void Activate()
    {
        _loading = true;
        var monitors = _wallpapers.GetMonitors();
        Monitors.Clear();
        foreach (var monitor in monitors)
            Monitors.Add(new MonitorChoice(monitor.Id, Loc.T("Monitor {0}", monitor.Number)));
        if (monitors.Count != 1)
            Monitors.Add(new MonitorChoice(null, Loc.T("All")));
        MonitorIndex = Math.Clamp(MonitorIndex, 0, Math.Max(0, Monitors.Count - 1));

        FitIndex = _wallpapers.GetFit() switch
        {
            WallpaperFit.Fit => 1,
            WallpaperFit.Span => 2,
            WallpaperFit.Center => 3,
            _ => 0,
        };
        IsWindowsLight = SafeIsLight();
        AppThemeIndex = (int)_settings.Current.Theme.AppTheme;
        ShowAccent(_settings.Current.Theme.Accent);
        _loading = false;

        MonitorsChanged?.Invoke(this, EventArgs.Empty);
        _ = ScanAsync();
        if (ShowOnline)
            _ = LoadOnlineAsync(_onlinePage);
    }

    /// <summary>The tab or the panel was hidden: drop the gallery and every thumbnail with it.</summary>
    internal void Deactivate()
    {
        _scan?.Cancel();
        _scan = null;
        foreach (var item in Wallpapers)
            item.ReleaseThumbnail();
        Wallpapers.Clear();
        _onlineLoad?.Cancel();
        _onlineLoad = null;
        Online.Clear();
    }

    // ── Online gallery ──────────────────────────────────────────────────────

    /// <summary>Switches between the pictures on this PC (false) and the online gallery (true).</summary>
    public void SetSource(bool online)
    {
        if (ShowOnline == online)
            return;
        ShowOnline = online;
        if (online && Online.Count == 0)
            _ = LoadOnlineAsync(Random.Shared.Next(1, OnlinePages + 1)); // somewhere new each time
    }

    /// <summary>Shows the next page of the online gallery.</summary>
    [RelayCommand]
    private Task MoreOnlineAsync() => LoadOnlineAsync(_onlinePage % OnlinePages + 1);

    private async Task LoadOnlineAsync(int page)
    {
        _onlineLoad?.Cancel();
        var load = _onlineLoad = new CancellationTokenSource();
        _onlinePage = Math.Max(1, page);
        OnlineStatus = Loc.T("Loading…");
        Online.Clear();
        try
        {
            var photos = await _online.ListAsync(_onlinePage, OnlinePageSize, load.Token);
            if (load.IsCancellationRequested)
                return;

            var width = (int)Tokens.Number("Wallpaper.ThumbPixels");
            foreach (var photo in photos)
                Online.Add(new OnlineWallpaperItem(photo, width, width * 9 / 16));
            OnlineStatus = Online.Count == 0 ? Loc.T("No online wallpapers right now") : "";
        }
        catch (OperationCanceledException)
        {
            // The tab was left, or another page was asked for.
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            _logger.Warn($"The online wallpaper gallery could not be loaded: {ex.Message}");
            OnlineStatus = Loc.T("Could not load online wallpapers. Check your internet connection.");
        }
    }

    /// <summary>Downloads <paramref name="item"/> at the screen's size and makes it the wallpaper.</summary>
    public async Task SetOnlineWallpaperAsync(OnlineWallpaperItem item)
    {
        if (item.IsBusy)
            return;

        var monitor = SelectedMonitor;
        item.IsBusy = true;
        try
        {
            // The largest screen's size: enough for every monitor, without downloading the full original.
            var screen = Microsoft.UI.Windowing.DisplayArea.Primary.OuterBounds;
            var width = Math.Clamp(Math.Min(screen.Width, item.Photo.Width), 1280, 3840);
            var height = Math.Clamp(Math.Min(screen.Height, item.Photo.Height), 720, 2160);
            var path = await _online.DownloadAsync(item.Photo, width, height);
            _wallpapers.Set(path, monitor?.Id);
            MarkCurrent();
            _host.Toast(monitor?.Id is null ? Loc.T("Wallpaper set") : Loc.T("Wallpaper set on {0}", monitor.Label));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException)
        {
            _logger.Warn($"An online wallpaper could not be downloaded: {ex.Message}");
            _host.Toast(Loc.T("Could not download that picture"));
        }
        catch (Exception ex) when (ex is FileNotFoundException or COMException or Win32Exception)
        {
            _logger.Error("The wallpaper could not be set.", ex);
            _host.Toast(Loc.T("Could not set that wallpaper"));
        }
        finally
        {
            item.IsBusy = false;
        }
    }

    // ── Wallpaper ───────────────────────────────────────────────────────────

    /// <summary>Makes <paramref name="item"/> the wallpaper of the selected monitor (or of all).</summary>
    public void SetWallpaper(WallpaperItem item)
    {
        var monitor = SelectedMonitor;
        try
        {
            _wallpapers.Set(item.Path, monitor?.Id);
            MarkCurrent();
            _host.Toast(monitor?.Id is null ? Loc.T("Wallpaper set") : Loc.T("Wallpaper set on {0}", monitor.Label));
        }
        catch (Exception ex) when (ex is FileNotFoundException or COMException or Win32Exception or IOException)
        {
            _logger.Error("The wallpaper could not be set.", ex);
            _host.Toast(Loc.T("Could not set that wallpaper"));
        }
    }

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        string? folder;
        try
        {
            folder = await _host.PickFolderAsync();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            _logger.Error("The folder picker could not be opened.", ex);
            return;
        }

        if (folder is null)
            return;
        var known = _settings.Current.Wallpaper.GalleryFolders;
        if (!known.Any(f => string.Equals(Environment.ExpandEnvironmentVariables(f), folder, StringComparison.OrdinalIgnoreCase)))
            _settings.Update(s => s with { Wallpaper = s.Wallpaper with { GalleryFolders = [.. s.Wallpaper.GalleryFolders, folder] } });
        await ScanAsync();
    }

    partial void OnMonitorIndexChanged(int value)
    {
        if (!_loading)
            MarkCurrent();
    }

    partial void OnFitIndexChanged(int value)
    {
        if (_loading)
            return;
        try
        {
            _wallpapers.SetFit(value switch
            {
                1 => WallpaperFit.Fit,
                2 => WallpaperFit.Span,
                3 => WallpaperFit.Center,
                _ => WallpaperFit.Fill,
            });
        }
        catch (COMException ex)
        {
            _logger.Error("The wallpaper fit could not be changed.", ex);
            _host.Toast(Loc.T("Could not change the fit"));
        }
    }

    private MonitorChoice? SelectedMonitor => MonitorIndex >= 0 && MonitorIndex < Monitors.Count ? Monitors[MonitorIndex] : null;

    private async Task ScanAsync()
    {
        _scan?.Cancel();
        var scan = _scan = new CancellationTokenSource();

        // The user's folders first, then the pictures that ship with Windows.
        var folders = _settings.Current.Wallpaper.GalleryFolders.Append(WallpaperService.WindowsWallpaperFolder).ToList();
        var paths = await Task.Run(() => WallpaperService.FindImages(folders));
        if (scan.IsCancellationRequested)
            return;

        // The wallpaper in use goes first, so it is visible without scrolling.
        var current = _wallpapers.GetCurrent(SelectedMonitor?.Id);
        var ordered = paths
            .OrderByDescending(p => current.Length > 0 && string.Equals(p, current, StringComparison.OrdinalIgnoreCase))
            .ToList();

        Wallpapers.Clear();
        foreach (var path in ordered)
            Wallpapers.Add(new WallpaperItem(path));
        IsEmpty = Wallpapers.Count == 0;
        MarkCurrent();
    }

    private void MarkCurrent()
    {
        var current = _wallpapers.GetCurrent(SelectedMonitor?.Id);
        foreach (var item in Wallpapers)
            item.IsCurrent = current.Length > 0 && string.Equals(item.Path, current, StringComparison.OrdinalIgnoreCase);
    }

    // ── Windows mode, app theme, accent ─────────────────────────────────────

    /// <summary>Switches Windows itself (apps, taskbar, Start) to light or dark.</summary>
    [RelayCommand]
    private void SetWindowsMode(string mode)
    {
        var light = mode == "light";
        if (light == IsWindowsLight)
            return;
        try
        {
            _windowsTheme.SetLight(light);
            IsWindowsLight = light;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _logger.Error("Windows mode could not be changed.", ex);
            _host.Toast(Loc.T("Could not change Windows mode"));
        }
    }

    partial void OnAppThemeIndexChanged(int value)
    {
        if (!_loading)
            _settings.Update(s => s with { Theme = s.Theme with { AppTheme = (AppTheme)Math.Clamp(value, 0, 2) } });
    }

    /// <summary>Chooses AuraBar's accent; the shell applies it live when the setting changes.</summary>
    public void SetAccent(AccentChoice accent)
    {
        _settings.Update(s => s with { Theme = s.Theme with { Accent = accent.Name } });
        ShowAccent(accent.Name);
    }

    private void ShowAccent(string name)
    {
        // A name from an older version is not in the list; the accent actually in effect is.
        if (!Accents.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            name = AccentService.Current;
        foreach (var accent in Accents)
        {
            accent.IsSelected = accent.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
            if (accent.IsSelected)
                AccentCaption = $"{accent.Name} · {accent.Description}";
        }
    }

    private bool SafeIsLight()
    {
        try
        {
            return _windowsTheme.IsLight;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return true;
        }
    }

    private static Color Parse(string hex)
    {
        var rgb = uint.Parse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }
}
