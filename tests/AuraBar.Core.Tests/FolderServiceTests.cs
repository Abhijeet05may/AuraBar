using AuraBar.Core.Services;

namespace AuraBar.Core.Tests;

public sealed class FolderServiceTests : IDisposable
{
    private readonly TempDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    [Theory]
    [InlineData(@"D:\Projects", "Projects")]
    [InlineData(@"D:\Projects\", "Projects")]
    [InlineData(@"D:\Study\Sem 6", "Sem 6")]
    [InlineData(@"D:\Проекты\Мои файлы", "Мои файлы")]
    [InlineData(@"\\nas\share\Photos", "Photos")]
    [InlineData(@"D:\", @"D:\")]
    [InlineData(@"\\nas\share", @"\\nas\share")]
    public void Alias_is_the_last_segment_or_the_root(string path, string expected)
    {
        Assert.Equal(expected, FolderService.AliasFor(path));
    }

    [Fact]
    public void New_pins_cycle_through_the_palette()
    {
        var palette = FolderService.Palette;

        var first = FolderService.CreatePin(@"D:\A", 0);
        var wrapped = FolderService.CreatePin(@"D:\B", palette.Count);

        Assert.Equal("A", first.Alias);
        Assert.Equal(@"D:\A", first.Path);
        Assert.Equal(palette[0], first.Color);
        Assert.Equal(palette[0], wrapped.Color);
        Assert.Equal(palette[1], FolderService.CreatePin(@"D:\C", 1).Color);
    }

    [Theory]
    [InlineData(0, 2, "bca")]
    [InlineData(2, 0, "cab")]
    [InlineData(1, 0, "bac")]
    [InlineData(0, 99, "bca")]   // clamped to the end
    [InlineData(2, -5, "cab")]   // clamped to the start
    [InlineData(1, 1, "abc")]
    [InlineData(7, 0, "abc")]    // nothing to move
    public void Move_reorders_and_clamps(int from, int to, string expected)
    {
        var moved = FolderService.Move<char>(['a', 'b', 'c'], from, to);

        Assert.Equal(expected, new string([.. moved]));
    }

    [Fact]
    public void Palette_has_a_name_for_every_colour()
    {
        Assert.Equal(FolderService.Palette.Count, FolderService.PaletteNames.Count);
    }

    [Theory]
    [InlineData(0, "0 items")]
    [InlineData(1, "1 item")]
    [InlineData(58, "58 items")]
    [InlineData(1204, "1,204 items")]
    [InlineData(FolderService.CountCap, "10,000+ items")]
    public void Counts_are_formatted_for_the_tile(int count, string expected)
    {
        Assert.Equal(expected, FolderService.FormatCount(count));
    }

    [Fact]
    public async Task Counts_files_and_folders_directly_inside()
    {
        File.WriteAllText(Path.Combine(_dir.Path, "a.txt"), "");
        File.WriteAllText(Path.Combine(_dir.Path, "b.txt"), "");
        var sub = Directory.CreateDirectory(Path.Combine(_dir.Path, "sub"));
        File.WriteAllText(Path.Combine(sub.FullName, "nested.txt"), ""); // not counted

        var count = await new FolderService().GetItemCountAsync(_dir.Path);

        Assert.Equal(3, count);
    }

    [Fact]
    public async Task Count_is_cached_until_it_expires()
    {
        var service = new FolderService();
        Assert.Equal(0, await service.GetItemCountAsync(_dir.Path));

        File.WriteAllText(Path.Combine(_dir.Path, "new.txt"), "");

        Assert.Equal(0, await service.GetItemCountAsync(_dir.Path));
        Assert.Equal(1, await new FolderService().GetItemCountAsync(_dir.Path));
    }

    [Fact]
    public async Task Missing_folder_has_no_count()
    {
        var missing = Path.Combine(_dir.Path, "gone");

        Assert.False(FolderService.Exists(missing));
        Assert.Null(await new FolderService().GetItemCountAsync(missing));
    }

    [Fact]
    public void Starter_pins_are_existing_folders_with_distinct_paths()
    {
        var pins = FolderService.CreateStarterPins();

        Assert.All(pins, pin => Assert.True(Directory.Exists(pin.Path)));
        Assert.All(pins, pin => Assert.False(string.IsNullOrWhiteSpace(pin.Alias)));
        Assert.Equal(pins.Count, pins.Select(p => p.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.True(pins.Count <= FolderService.MaxPins);
    }
}
