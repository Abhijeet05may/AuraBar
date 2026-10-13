using System.ComponentModel;
using System.Runtime.InteropServices;
using AuraBar.Core.Interop;

namespace AuraBar.Core.Services;

/// <summary>How a picture is fitted to the screen. Values match <c>DESKTOP_WALLPAPER_POSITION</c>.</summary>
public enum WallpaperFit
{
    /// <summary>Centered at its own size.</summary>
    Center = 0,

    /// <summary>Repeated.</summary>
    Tile = 1,

    /// <summary>Stretched to the screen, ignoring proportions.</summary>
    Stretch = 2,

    /// <summary>Whole picture visible, with bars if needed.</summary>
    Fit = 3,

    /// <summary>Screen filled, cropping if needed.</summary>
    Fill = 4,

    /// <summary>One picture across all monitors.</summary>
    Span = 5,
}

/// <summary>A connected monitor, as the wallpaper API names it.</summary>
/// <param name="Id">Device path used to address the monitor.</param>
/// <param name="Number">1-based number for display ("Monitor 1").</param>
public sealed record WallpaperMonitor(string Id, int Number);

/// <summary>
/// The desktop wallpaper: which pictures are available, what is set now, and setting a new one
/// per monitor (the shell's <c>IDesktopWallpaper</c>). Call from the UI thread — each call is quick.
/// </summary>
public sealed class WallpaperService
{
    /// <summary>The gallery never lists more than this many pictures.</summary>
    public const int MaxImages = 300;

    private static readonly string[] Extensions = [".jpg", ".jpeg", ".png", ".bmp", ".webp"];

    /// <summary>The wallpapers that ship with Windows; always part of the gallery.</summary>
    public static string WindowsWallpaperFolder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Web", "Wallpaper");

    /// <summary>
    /// Lists pictures in <paramref name="folders"/> (environment variables allowed) and their
    /// subfolders one level down, newest first within each folder, up to <see cref="MaxImages"/>.
    /// Missing or unreadable folders are skipped.
    /// </summary>
    public static IReadOnlyList<string> FindImages(IEnumerable<string> folders)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var images = new List<string>();

        foreach (var raw in folders)
        {
            var folder = Environment.ExpandEnvironmentVariables(raw ?? "").Trim();
            if (folder.Length == 0)
                continue;

            foreach (var directory in WithSubfolders(folder))
            {
                foreach (var file in ImagesIn(directory))
                {
                    if (images.Count >= MaxImages)
                        return images;
                    if (seen.Add(file))
                        images.Add(file);
                }
            }
        }

        return images;
    }

    /// <summary>The monitors that currently show a desktop.</summary>
    public IReadOnlyList<WallpaperMonitor> GetMonitors() => Guarded([], () => DesktopWallpaperInterop.With(desktop =>
    {
        var monitors = new List<WallpaperMonitor>();
        var count = desktop.GetMonitorDevicePathCount();
        for (uint i = 0; i < count; i++)
        {
            var id = desktop.GetMonitorDevicePathAt(i);
            if (string.IsNullOrEmpty(id))
                continue;
            try
            {
                desktop.GetMonitorRect(id, out _); // throws for a monitor that is known but detached
                monitors.Add(new WallpaperMonitor(id, monitors.Count + 1));
            }
            catch (COMException)
            {
                // Not connected right now.
            }
        }

        return (IReadOnlyList<WallpaperMonitor>)monitors;
    }));

    /// <summary>
    /// Path of the current wallpaper on <paramref name="monitorId"/>; with <c>null</c>, the one
    /// shared by all monitors (empty when they differ or a solid colour is set).
    /// </summary>
    public string GetCurrent(string? monitorId) =>
        Guarded("", () => DesktopWallpaperInterop.With(desktop => desktop.GetWallpaper(monitorId) ?? ""));

    /// <summary>The current fit mode.</summary>
    public WallpaperFit GetFit() =>
        Guarded(WallpaperFit.Fill, () => DesktopWallpaperInterop.With(desktop => (WallpaperFit)desktop.GetPosition()));

    /// <summary>Changes how pictures are fitted (applies to all monitors).</summary>
    public void SetFit(WallpaperFit fit) => DesktopWallpaperInterop.With(desktop =>
    {
        desktop.SetPosition((int)fit);
        return true;
    });

    /// <summary>
    /// Sets <paramref name="imagePath"/> as the wallpaper of <paramref name="monitorId"/>, or of
    /// every monitor when it is <c>null</c>. Takes effect immediately.
    /// </summary>
    /// <exception cref="FileNotFoundException">The picture no longer exists.</exception>
    /// <exception cref="Win32Exception">Windows refused the change.</exception>
    public void Set(string imagePath, string? monitorId)
    {
        if (!File.Exists(imagePath))
            throw new FileNotFoundException("The picture no longer exists.", imagePath);

        try
        {
            DesktopWallpaperInterop.With(desktop =>
            {
                desktop.SetWallpaper(monitorId, imagePath);
                return true;
            });
        }
        catch (COMException) when (monitorId is null)
        {
            // The modern API is unavailable (rare); the classic call can still set it everywhere.
            if (!NativeMethods.SystemParametersInfo(
                    NativeMethods.SPI_SETDESKWALLPAPER, 0, imagePath,
                    NativeMethods.SPIF_UPDATEINIFILE | NativeMethods.SPIF_SENDCHANGE))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }
    }

    private static IEnumerable<string> WithSubfolders(string folder)
    {
        if (!Directory.Exists(folder))
            yield break;
        yield return folder;

        string[] children;
        try
        {
            children = Directory.GetDirectories(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        Array.Sort(children, StringComparer.OrdinalIgnoreCase);
        foreach (var child in children)
            yield return child;
    }

    private static IEnumerable<string> ImagesIn(string directory)
    {
        try
        {
            return new DirectoryInfo(directory)
                .EnumerateFiles()
                .Where(f => Extensions.Contains(f.Extension, StringComparer.OrdinalIgnoreCase))
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .Select(f => f.FullName)
                .Take(MaxImages)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // Reading never fails the tab: without the shell API there is simply nothing to show.
    private static T Guarded<T>(T fallback, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException)
        {
            return fallback;
        }
    }
}
