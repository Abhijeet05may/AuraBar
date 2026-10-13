using System.Text.Json.Nodes;
using AuraBar.Core.Models;
using AuraBar.Core.Services;

namespace AuraBar.Core.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly TempDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    private SettingsService Create(TimeSpan? debounce = null) => new(_dir.Path, saveDebounce: debounce);

    private string FilePath => Path.Combine(_dir.Path, "settings.json");

    [Fact]
    public void Defaults_match_the_architecture_spec()
    {
        var settings = new AppSettings();

        Assert.Equal(AppSettings.CurrentSchemaVersion, settings.SchemaVersion);
        Assert.Equal("Ctrl+Alt+Space", settings.Hotkey);
        Assert.True(settings.StartWithWindows);
        Assert.True(settings.Pill.Enabled);
        Assert.Equal(PillPosition.TopCenter, settings.Pill.Position);
        Assert.True(settings.Pill.HideInFullscreen);
        Assert.Equal(AppTheme.System, settings.Theme.AppTheme);
        Assert.Equal("Amber", settings.Theme.Accent);
        Assert.Equal("", settings.Gemini.ApiKeyProtected);
        Assert.Equal("gemini-3.6-flash", settings.Gemini.Model);
        Assert.True(settings.Gemini.GroundingEnabled);
        Assert.Empty(settings.Folders);
        Assert.Equal([@"%USERPROFILE%\Pictures"], settings.Wallpaper.GalleryFolders);
        Assert.Equal(0, settings.Wallpaper.SlideshowMinutes);
        Assert.Equal("chat", settings.LastTab);
    }

    [Fact]
    public async Task Load_without_a_file_returns_defaults_and_creates_it()
    {
        using var service = Create();

        var settings = await service.LoadAsync();

        Assert.Equal("Ctrl+Alt+Space", settings.Hotkey);
        Assert.True(File.Exists(FilePath));
        Assert.Contains("\"Ctrl+Alt+Space\"", await File.ReadAllTextAsync(FilePath), StringComparison.Ordinal);
        var root = JsonNode.Parse(await File.ReadAllTextAsync(FilePath))!.AsObject();
        Assert.Equal(AppSettings.CurrentSchemaVersion, root["schemaVersion"]!.GetValue<int>());
        Assert.Equal("TopCenter", root["pill"]!["position"]!.GetValue<string>());
    }

    [Fact]
    public async Task Save_then_load_round_trips_every_section()
    {
        using (var writer = Create())
        {
            await writer.LoadAsync();
            writer.Update(s => s with
            {
                Hotkey = "Ctrl+Shift+A",
                StartWithWindows = false,
                Pill = new PillSettings { Enabled = false, Position = PillPosition.TopRight, HideInFullscreen = false },
                Theme = new ThemeSettings { AppTheme = AppTheme.Dark, Accent = "Ocean" },
                Gemini = s.Gemini with { ApiKeyProtected = "AQID", Model = "some-model", GroundingEnabled = false, SystemPrompt = "Be brief." },
                Folders = [new PinnedFolder { Path = @"D:\Проекты\My Stuff", Alias = "Projects", Color = "#10B981" }],
                Wallpaper = new WallpaperSettings { GalleryFolders = [@"D:\Walls", @"\\nas\pics"], SlideshowMinutes = 30 },
                LastTab = "media",
            });
            await writer.SaveAsync();
        }

        using var reader = Create();
        var loaded = await reader.LoadAsync();

        Assert.Equal("Ctrl+Shift+A", loaded.Hotkey);
        Assert.False(loaded.StartWithWindows);
        Assert.Equal(new PillSettings { Enabled = false, Position = PillPosition.TopRight, HideInFullscreen = false }, loaded.Pill);
        Assert.Equal(new ThemeSettings { AppTheme = AppTheme.Dark, Accent = "Ocean" }, loaded.Theme);
        Assert.Equal("AQID", loaded.Gemini.ApiKeyProtected);
        Assert.Equal("some-model", loaded.Gemini.Model);
        Assert.False(loaded.Gemini.GroundingEnabled);
        Assert.Equal("Be brief.", loaded.Gemini.SystemPrompt);
        var folder = Assert.Single(loaded.Folders);
        Assert.Equal(@"D:\Проекты\My Stuff", folder.Path);
        Assert.Equal("Projects", folder.Alias);
        Assert.Equal("#10B981", folder.Color);
        Assert.Equal([@"D:\Walls", @"\\nas\pics"], loaded.Wallpaper.GalleryFolders);
        Assert.Equal(30, loaded.Wallpaper.SlideshowMinutes);
        Assert.Equal("media", loaded.LastTab);
    }

    [Fact]
    public async Task Update_saves_after_the_debounce_and_raises_Changed()
    {
        using var service = Create(TimeSpan.FromMilliseconds(30));
        await service.LoadAsync();
        var raised = 0;
        service.Changed += (_, _) => raised++;

        service.Update(s => s with { LastTab = "power" });
        service.Update(s => s with { LastTab = "power" }); // no-op: nothing changed

        Assert.Equal(1, raised);
        Assert.Equal("power", service.Current.LastTab);
        await WaitUntilAsync(() => File.ReadAllText(FilePath).Contains("\"power\"", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Dispose_flushes_a_pending_update()
    {
        var service = Create(TimeSpan.FromMinutes(5));
        await service.LoadAsync();
        service.Update(s => s with { LastTab = "speed" });

        service.Dispose();

        Assert.Contains("\"speed\"", await File.ReadAllTextAsync(FilePath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unversioned_file_is_migrated_and_keeps_its_values()
    {
        await File.WriteAllTextAsync(FilePath, """
            {
              // written before schemaVersion existed
              "hotkey": "Alt+Q",
              "theme": { "appTheme": "Light", "accent": "Mint" },
              "folders": [ { "path": "C:\\Work", "alias": "Work", "color": "#3B82F6" } ],
            }
            """);
        using var service = Create();

        var loaded = await service.LoadAsync();

        Assert.Equal(AppSettings.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal("Alt+Q", loaded.Hotkey);
        Assert.Equal(AppTheme.Light, loaded.Theme.AppTheme);
        Assert.Equal("Mint", loaded.Theme.Accent);
        Assert.Equal(@"C:\Work", Assert.Single(loaded.Folders).Path);
        Assert.True(loaded.Pill.Enabled); // section missing from the file → defaults
        var root = JsonNode.Parse(await File.ReadAllTextAsync(FilePath))!.AsObject();
        Assert.Equal(AppSettings.CurrentSchemaVersion, root["schemaVersion"]!.GetValue<int>());
    }

    [Fact]
    public void Migrator_stamps_old_documents_and_leaves_current_ones_alone()
    {
        var old = new JsonObject { ["schemaVersion"] = 0, ["hotkey"] = "Alt+Q" };
        var current = new JsonObject { ["schemaVersion"] = AppSettings.CurrentSchemaVersion };
        var bogus = new JsonObject { ["schemaVersion"] = "one" };

        Assert.True(SettingsMigrator.Migrate(old));
        Assert.Equal(AppSettings.CurrentSchemaVersion, SettingsMigrator.ReadVersion(old));
        Assert.Equal("Alt+Q", old["hotkey"]!.GetValue<string>());
        Assert.False(SettingsMigrator.Migrate(current));
        Assert.Equal(0, SettingsMigrator.ReadVersion(bogus));
    }

    [Fact]
    public async Task Newer_schema_is_read_best_effort_and_the_original_is_kept()
    {
        var original = """{ "schemaVersion": 99, "hotkey": "Alt+Z", "futureOption": true }""";
        await File.WriteAllTextAsync(FilePath, original);
        using var service = Create();

        var loaded = await service.LoadAsync();

        Assert.Equal("Alt+Z", loaded.Hotkey);
        Assert.Equal(AppSettings.CurrentSchemaVersion, loaded.SchemaVersion);
        Assert.Equal(original, await File.ReadAllTextAsync(Path.Combine(_dir.Path, "settings.v99.bak.json")));
    }

    [Theory]
    [InlineData("{ this is not json")]
    [InlineData("[1, 2, 3]")]
    [InlineData("")]
    [InlineData("""{ "schemaVersion": 1, "pill": { "position": "Bottom" } }""")]
    public async Task Corrupt_file_is_backed_up_and_replaced_by_defaults(string content)
    {
        await File.WriteAllTextAsync(FilePath, content);
        using var service = Create();

        var loaded = await service.LoadAsync();

        Assert.Equal(new AppSettings().Hotkey, loaded.Hotkey);
        var backup = Assert.Single(Directory.GetFiles(_dir.Path, "settings.corrupt-*.json"));
        Assert.Equal(content, await File.ReadAllTextAsync(backup));
        Assert.NotNull(JsonNode.Parse(await File.ReadAllTextAsync(FilePath)));
    }

    [Fact]
    public async Task Null_sections_fall_back_to_defaults()
    {
        await File.WriteAllTextAsync(FilePath, """
            { "schemaVersion": 1, "hotkey": " ", "pill": null, "theme": null, "gemini": null,
              "folders": null, "wallpaper": { "galleryFolders": null }, "lastTab": null }
            """);
        using var service = Create();

        var loaded = await service.LoadAsync();

        Assert.Equal("Ctrl+Alt+Space", loaded.Hotkey);
        Assert.NotNull(loaded.Pill);
        Assert.NotNull(loaded.Theme);
        Assert.NotNull(loaded.Gemini);
        Assert.Empty(loaded.Folders);
        Assert.NotEmpty(loaded.Wallpaper.GalleryFolders);
        Assert.Equal("chat", loaded.LastTab);
    }

    [Fact]
    public void Gemini_settings_never_print_the_key()
    {
        var settings = new AppSettings { Gemini = new GeminiSettings { ApiKeyProtected = "c2VjcmV0LWtleQ==" } };

        Assert.DoesNotContain("c2VjcmV0LWtleQ==", settings.ToString(), StringComparison.Ordinal);
        Assert.Contains("HasApiKey = True", settings.ToString(), StringComparison.Ordinal);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                if (condition())
                    return;
            }
            catch (IOException)
            {
                // The file is mid-rename; try again.
            }

            await Task.Delay(20);
        }

        Assert.Fail("Condition was not met within 5 s.");
    }
}
