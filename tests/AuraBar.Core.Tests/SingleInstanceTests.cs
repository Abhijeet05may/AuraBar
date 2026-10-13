using AuraBar.Core.Services;

namespace AuraBar.Core.Tests;

public sealed class SingleInstanceTests
{
    [Fact]
    public void Second_acquire_is_refused_and_activates_the_first()
    {
        var name = "AuraBar.Tests." + Guid.NewGuid().ToString("N");
        using var first = SingleInstance.TryAcquire(name);
        Assert.NotNull(first);
        using var activated = new SemaphoreSlim(0);
        first.Listen(() => activated.Release());

        Assert.Null(SingleInstance.TryAcquire(name));
        Assert.True(activated.Wait(TimeSpan.FromSeconds(5)));

        Assert.Null(SingleInstance.TryAcquire(name));
        Assert.True(activated.Wait(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void Name_is_free_again_after_dispose()
    {
        var name = "AuraBar.Tests." + Guid.NewGuid().ToString("N");
        SingleInstance.TryAcquire(name)!.Dispose();

        using var again = SingleInstance.TryAcquire(name);

        Assert.NotNull(again);
    }
}

public sealed class StartupCommandTests
{
    [Theory]
    [InlineData(@"""C:\Program Files\AuraBar\AuraBar.exe"" --background", @"C:\Program Files\AuraBar\AuraBar.exe")]
    [InlineData(@"C:\Apps\AuraBar.exe --background", @"C:\Apps\AuraBar.exe")]
    [InlineData(@"  ""D:\a b\AuraBar.exe""  ", @"D:\a b\AuraBar.exe")]
    [InlineData("AuraBar.exe", "AuraBar.exe")]
    public void The_executable_is_read_out_of_a_run_command(string command, string expected) =>
        Assert.Equal(expected, StartupService.TargetOf(command));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"unterminated")]
    public void A_broken_run_command_names_no_executable(string command) =>
        Assert.Null(StartupService.TargetOf(command));
}
