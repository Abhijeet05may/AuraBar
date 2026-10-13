using AuraBar.Core.Services;

namespace AuraBar.Core.Tests;

public sealed class FileLoggerTests : IDisposable
{
    private readonly TempDirectory _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Writes_level_message_and_exception()
    {
        var logger = new FileLogger(Path.Combine(_dir.Path, "logs"));

        logger.Info("started");
        logger.Warn("careful");
        logger.Error("boom", new InvalidOperationException("bad state"));

        var lines = File.ReadAllLines(logger.FilePath);
        Assert.Contains("[INF] started", lines[0], StringComparison.Ordinal);
        Assert.Contains("[WRN] careful", lines[1], StringComparison.Ordinal);
        Assert.Contains("[ERR] boom", lines[2], StringComparison.Ordinal);
        Assert.Contains("InvalidOperationException: bad state", lines[3], StringComparison.Ordinal);
    }

    [Fact]
    public void Rolls_over_at_the_size_cap_and_keeps_one_archive()
    {
        var logger = new FileLogger(_dir.Path, maxBytes: 200);

        for (var i = 0; i < 40; i++)
            logger.Info($"line {i:D2} " + new string('x', 40));

        Assert.True(File.Exists(logger.ArchivePath));
        Assert.Equal(2, Directory.GetFiles(_dir.Path).Length);
        // Checked before each append, so a file can pass the cap by at most one line.
        Assert.True(new FileInfo(logger.FilePath).Length < 400);
        Assert.Contains("line 39", File.ReadAllText(logger.FilePath), StringComparison.Ordinal);
    }

    [Fact]
    public void Never_throws_when_the_directory_is_unusable()
    {
        var blocker = Path.Combine(_dir.Path, "not-a-directory");
        File.WriteAllText(blocker, "");
        var logger = new FileLogger(blocker);

        logger.Error("cannot be written");
    }
}
