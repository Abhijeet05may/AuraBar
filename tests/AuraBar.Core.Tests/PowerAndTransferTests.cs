using AuraBar.Core.Services;

namespace AuraBar.Core.Tests;

public sealed class PowerServiceTests
{
    // Only the pure parts are tested: executing a power action here would lock or shut down the machine.

    [Theory]
    [InlineData(15, "/s /t 900")]
    [InlineData(30, "/s /t 1800")]
    [InlineData(60, "/s /t 3600")]
    [InlineData(0, "/s /t 0")]
    [InlineData(-5, "/s /t 0")]
    public void Timed_shutdown_arguments(int minutes, string expected)
    {
        Assert.Equal(expected, PowerService.ScheduleArguments(TimeSpan.FromMinutes(minutes)));
    }

    [Fact]
    public void Timed_shutdown_is_capped_at_what_shutdown_exe_accepts()
    {
        Assert.Equal("/s /t 315360000", PowerService.ScheduleArguments(TimeSpan.FromDays(100_000)));
    }

    [Fact]
    public void Hibernate_availability_can_be_queried()
    {
        _ = PowerService.IsHibernateAvailable; // must not throw on any machine
    }
}

public sealed class FileTransferTests : IDisposable
{
    private readonly TempDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public async Task Copies_files_and_folders_and_keeps_the_originals()
    {
        var (file, folder, destination) = Arrange();

        var completed = await new FolderService().TransferAsync([file, folder], destination, move: false, silent: true);

        Assert.True(completed);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(destination, "note.txt")));
        Assert.True(File.Exists(Path.Combine(destination, "album", "track.txt")));
        Assert.True(File.Exists(file));
        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public async Task Moves_files_and_folders()
    {
        var (file, folder, destination) = Arrange();

        var completed = await new FolderService().TransferAsync([file, folder], destination, move: true, silent: true);

        Assert.True(completed);
        Assert.True(File.Exists(Path.Combine(destination, "note.txt")));
        Assert.True(File.Exists(Path.Combine(destination, "album", "track.txt")));
        Assert.False(File.Exists(file));
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task Works_with_unicode_and_spaces_in_paths()
    {
        var source = Directory.CreateDirectory(Path.Combine(_dir.Path, "исходная папка")).FullName;
        var file = Path.Combine(source, "мой файл.txt");
        File.WriteAllText(file, "x");
        var destination = Directory.CreateDirectory(Path.Combine(_dir.Path, "цель 1")).FullName;

        Assert.True(await new FolderService().TransferAsync([file], destination, move: false, silent: true));
        Assert.True(File.Exists(Path.Combine(destination, "мой файл.txt")));
    }

    [Fact]
    public async Task Missing_source_is_reported_as_an_error()
    {
        var destination = Directory.CreateDirectory(Path.Combine(_dir.Path, "dest")).FullName;

        await Assert.ThrowsAnyAsync<Exception>(() => new FolderService().TransferAsync(
            [Path.Combine(_dir.Path, "does-not-exist.txt")], destination, move: false, silent: true));
    }

    private (string File, string Folder, string Destination) Arrange()
    {
        var source = Directory.CreateDirectory(Path.Combine(_dir.Path, "source")).FullName;
        var file = Path.Combine(source, "note.txt");
        File.WriteAllText(file, "hello");
        var folder = Directory.CreateDirectory(Path.Combine(source, "album")).FullName;
        File.WriteAllText(Path.Combine(folder, "track.txt"), "la");
        var destination = Directory.CreateDirectory(Path.Combine(_dir.Path, "destination")).FullName;
        return (file, folder, destination);
    }
}
