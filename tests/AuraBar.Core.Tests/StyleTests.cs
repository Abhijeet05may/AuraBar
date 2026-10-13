using AuraBar.Core.Services;

namespace AuraBar.Core.Tests;

public sealed class WallpaperServiceTests : IDisposable
{
    private readonly TempDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Finds_pictures_in_a_folder_and_one_level_below_newest_first()
    {
        var root = _dir.Path;
        Touch(Path.Combine(root, "old.jpg"), daysAgo: 10);
        Touch(Path.Combine(root, "new.PNG"), daysAgo: 1);
        Touch(Path.Combine(root, "notes.txt"), daysAgo: 0);
        Touch(Path.Combine(root, "movie.mp4"), daysAgo: 0);
        var sub = Directory.CreateDirectory(Path.Combine(root, "Trip")).FullName;
        Touch(Path.Combine(sub, "beach.jpeg"), daysAgo: 2);
        Touch(Path.Combine(sub, "map.bmp"), daysAgo: 3);
        var deep = Directory.CreateDirectory(Path.Combine(sub, "Raw")).FullName;
        Touch(Path.Combine(deep, "too-deep.webp"), daysAgo: 0);

        var images = WallpaperService.FindImages([root]);

        Assert.Equal(
            [Path.Combine(root, "new.PNG"), Path.Combine(root, "old.jpg"), Path.Combine(sub, "beach.jpeg"), Path.Combine(sub, "map.bmp")],
            images);
    }

    [Fact]
    public void Expands_environment_variables_and_skips_missing_or_repeated_folders()
    {
        Touch(Path.Combine(_dir.Path, "a.jpg"), daysAgo: 0);
        Environment.SetEnvironmentVariable("AURABAR_TEST_WALLS", _dir.Path);
        try
        {
            var images = WallpaperService.FindImages(
                [@"%AURABAR_TEST_WALLS%", Path.Combine(_dir.Path, "does-not-exist"), "", "  ", _dir.Path]);

            Assert.Equal([Path.Combine(_dir.Path, "a.jpg")], images);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AURABAR_TEST_WALLS", null);
        }
    }

    [Fact]
    public void Never_lists_more_than_the_cap()
    {
        for (var i = 0; i < WallpaperService.MaxImages + 25; i++)
            File.WriteAllBytes(Path.Combine(_dir.Path, $"img{i:D4}.jpg"), []);

        Assert.Equal(WallpaperService.MaxImages, WallpaperService.FindImages([_dir.Path]).Count);
    }

    [Fact]
    public void Reading_the_desktop_never_throws()
    {
        var service = new WallpaperService();

        var monitors = service.GetMonitors();

        Assert.All(monitors, m => Assert.False(string.IsNullOrEmpty(m.Id)));
        Assert.Equal(Enumerable.Range(1, monitors.Count), monitors.Select(m => m.Number));
        Assert.NotNull(service.GetCurrent(null));
        foreach (var monitor in monitors)
            Assert.NotNull(service.GetCurrent(monitor.Id));
        Assert.True(Enum.IsDefined(service.GetFit()));
    }

    [Fact]
    public void Setting_a_missing_picture_is_refused()
    {
        Assert.Throws<FileNotFoundException>(() => new WallpaperService().Set(Path.Combine(_dir.Path, "gone.jpg"), null));
    }

    /// <summary>
    /// Re-applies the wallpaper and fit that are already set, proving the write path without
    /// changing anything the user can see. Opt-in (set AURABAR_TEST_WALLPAPER=1): it still
    /// touches the real desktop.
    /// </summary>
    [Fact]
    public void Reapplying_the_current_wallpaper_works()
    {
        if (Environment.GetEnvironmentVariable("AURABAR_TEST_WALLPAPER") != "1")
            return;

        var service = new WallpaperService();
        var monitor = Assert.Single(service.GetMonitors().Take(1));
        var current = service.GetCurrent(monitor.Id);
        Assert.True(File.Exists(current), $"current wallpaper: '{current}'");
        var fit = service.GetFit();

        service.Set(current, monitor.Id);
        service.SetFit(fit);

        Assert.Equal(current, service.GetCurrent(monitor.Id));
        Assert.Equal(fit, service.GetFit());
    }

    private static void Touch(string path, int daysAgo)
    {
        File.WriteAllBytes(path, []);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddDays(-daysAgo));
    }
}

public sealed class WindowsThemeServiceTests
{
    [Fact]
    public void Windows_mode_can_be_read()
    {
        _ = new WindowsThemeService().IsLight; // must not throw, whatever the registry holds
    }
}
