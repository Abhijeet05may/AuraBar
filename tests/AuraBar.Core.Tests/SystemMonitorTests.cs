using System.Diagnostics;
using AuraBar.Core.Models;
using AuraBar.Core.Services;

namespace AuraBar.Core.Tests;

public sealed class SystemMathTests
{
    [Theory]
    [InlineData(10_000_000, 10_000_000, 1, 100)]   // one core flat out for 1 s on a 1-core PC
    [InlineData(10_000_000, 10_000_000, 8, 12.5)]  // …is 12.5% of an 8-thread PC
    [InlineData(40_000_000, 20_000_000, 4, 50)]    // two of four cores for 2 s
    [InlineData(0, 20_000_000, 4, 0)]
    [InlineData(-5, 20_000_000, 4, 0)]             // counter went backwards
    [InlineData(10, 0, 4, 0)]                      // first sample: no time has passed
    [InlineData(999_000_000, 10_000_000, 4, 100)]  // clamped
    public void Process_cpu_share(long processDelta, long wallDelta, int cores, double expected)
    {
        Assert.Equal(expected, SystemMath.ProcessCpuPercent(processDelta, wallDelta, cores), 3);
    }

    [Theory]
    [InlineData(75, 80, 20, 25)]   // kernel time includes idle: 100 total, 75 idle
    [InlineData(0, 50, 50, 100)]
    [InlineData(100, 80, 20, 0)]
    [InlineData(0, 0, 0, 0)]
    public void Total_cpu_load(long idle, long kernel, long user, double expected)
    {
        Assert.Equal(expected, SystemMath.TotalCpuPercent(idle, kernel, user), 3);
    }

    [Fact]
    public void Apps_are_grouped_summed_and_ranked()
    {
        ProcessSample[] processes =
        [
            new(0, "", 90, 0, 0),                       // idle: ignored
            new(10, "chrome.exe", 10, 500, 3),
            new(11, "Chrome.exe", 5, 900, 2),
            new(12, "chrome.exe", 1, 100, 0),
            new(20, "code.exe", 12, 700, 0),
            new(30, "spotify.exe", 2, 3000, 40),
        ];

        var byCpu = SystemMath.TopApps(processes, UsageMetric.Cpu, 8);
        Assert.Equal(["chrome.exe", "code.exe", "spotify.exe"], byCpu.Select(a => a.Name));
        Assert.Equal(16, byCpu[0].CpuPercent);
        Assert.Equal(1500, byCpu[0].MemoryBytes);
        Assert.Equal(5, byCpu[0].GpuPercent);
        Assert.Equal([11, 10, 12], byCpu[0].Pids); // largest first

        Assert.Equal("spotify.exe", SystemMath.TopApps(processes, UsageMetric.Memory, 8)[0].Name);
        Assert.Equal("spotify.exe", SystemMath.TopApps(processes, UsageMetric.Gpu, 8)[0].Name);
        Assert.Equal(2, SystemMath.TopApps(processes, UsageMetric.Cpu, 2).Count);
    }

    [Fact]
    public void Ranking_is_stable_when_values_tie()
    {
        ProcessSample[] processes = [new(1, "b.exe", 0, 10, 0), new(2, "a.exe", 0, 10, 0), new(3, "c.exe", 0, 99, 0)];

        Assert.Equal(["c.exe", "a.exe", "b.exe"], SystemMath.TopApps(processes, UsageMetric.Cpu, 8).Select(a => a.Name));
    }

    [Theory]
    [InlineData(0, "0 MB")]
    [InlineData(50_331_648, "48 MB")]
    [InlineData(641_728_512, "612 MB")]
    [InlineData(1_503_238_553, "1.4 GB")]
    [InlineData(17_179_869_184, "16 GB")]
    [InlineData(-1, "0 MB")]
    public void Bytes_are_formatted_for_a_row(long bytes, string expected)
    {
        Assert.Equal(expected, SystemMath.FormatBytes(bytes));
    }

    [Theory]
    [InlineData(38.2, "38%")]
    [InlineData(7, "7%")]
    [InlineData(0.4, "0.4%")]
    [InlineData(0.01, "0.1%")]
    [InlineData(0.97, "1%")]
    [InlineData(0, "0%")]
    [InlineData(-3, "0%")]
    public void Percentages_are_formatted_for_a_row(double percent, string expected)
    {
        Assert.Equal(expected, SystemMath.FormatPercent(percent));
    }

    [Theory]
    [InlineData("AMD Ryzen 5 5600H with Radeon Graphics", "Ryzen 5 5600H")]
    [InlineData("Intel(R) Core(TM) i5-8250U CPU @ 1.60GHz", "Core i5-8250U")]
    [InlineData("11th Gen Intel(R) Core(TM) i7-1165G7 @ 2.80GHz", "Core i7-1165G7")]
    [InlineData("AMD Ryzen 7 5800X 8-Core Processor", "Ryzen 7 5800X 8-Core")]
    [InlineData("  ", "")]
    [InlineData(null, "")]
    public void Cpu_names_are_shortened(string? name, string expected)
    {
        Assert.Equal(expected, SystemMath.ShortCpuName(name));
    }

    [Theory]
    [InlineData("pid_1234_luid_0x00000000_0x0000D1A4_phys_0_eng_0_engtype_3D", 1234)]
    [InlineData("pid_8_luid_0x0_phys_0_eng_3_engtype_3D", 8)]
    [InlineData("luid_0x0_phys_0", -1)]
    [InlineData("pid_abc_luid", -1)]
    [InlineData("", -1)]
    public void Gpu_counter_instances_name_their_process(string instance, int expected)
    {
        Assert.Equal(expected, SystemMath.PidOfGpuInstance(instance));
    }
}

public sealed class SystemMonitorTests
{
    [Fact]
    public void Samples_the_real_machine_sensibly()
    {
        using var monitor = new SystemMonitor();
        monitor.Start();
        monitor.Sample();
        BurnCpu(TimeSpan.FromMilliseconds(400));
        var sample = monitor.Sample();

        Assert.InRange(sample.CpuPercent, 0, 100);
        Assert.True(sample.MemoryTotalBytes > 512L * 1024 * 1024);
        Assert.InRange(sample.MemoryUsedBytes, 1, sample.MemoryTotalBytes);
        Assert.True(sample.Processes.Count > 10);
        if (sample.GpuPercent is { } gpu)
            Assert.InRange(gpu, 0, 100);

        // This test process just burned CPU, so it must show up with a name, memory and CPU time.
        var self = Assert.Single(sample.Processes, p => p.Pid == Environment.ProcessId);
        Assert.EndsWith(".exe", self.Name, StringComparison.OrdinalIgnoreCase);
        Assert.True(self.MemoryBytes > 1024 * 1024);
        Assert.True(self.CpuPercent > 0, $"cpu {self.CpuPercent}");
        Assert.All(sample.Processes, p => Assert.InRange(p.CpuPercent, 0, 100));
    }

    [Fact]
    public void Can_be_stopped_and_started_again()
    {
        using var monitor = new SystemMonitor();
        monitor.Start();
        monitor.Sample();
        monitor.Stop();
        monitor.Stop();

        var sample = monitor.Sample(); // starts itself again

        Assert.True(sample.Processes.Count > 10);
        Assert.All(sample.Processes, p => Assert.Equal(0, p.CpuPercent)); // deltas were reset
    }

    [Fact]
    public void Resolves_this_process_to_its_executable()
    {
        var path = SystemMonitor.GetExecutablePath(Environment.ProcessId);

        Assert.NotNull(path);
        Assert.True(File.Exists(path));
        Assert.Null(SystemMonitor.GetExecutablePath(0));
    }

    [Fact]
    public void Machine_info_is_available()
    {
        var info = SystemMonitor.Info;

        Assert.Equal(Environment.ProcessorCount, info.LogicalCores);
        Assert.NotNull(info.CpuName);
        Assert.NotNull(info.GpuName);
    }

    private static void BurnCpu(TimeSpan duration)
    {
        var watch = Stopwatch.StartNew();
        double x = 1;
        while (watch.Elapsed < duration)
            x = Math.Sqrt(x + 1.0001);
        GC.KeepAlive(x);
    }
}

public sealed class ProcessTerminatorTests
{
    [Theory]
    [InlineData("System")]
    [InlineData("csrss.exe")]
    [InlineData("CSRSS.EXE")]
    [InlineData("wininit.exe")]
    [InlineData("winlogon.exe")]
    [InlineData("services.exe")]
    [InlineData("lsass.exe")]
    [InlineData("smss.exe")]
    [InlineData("dwm.exe")]
    [InlineData("")]
    public void Critical_windows_processes_cannot_be_ended(string name)
    {
        Assert.False(ProcessTerminator.CanEnd(name, [1234]));
        Assert.Equal(0, ProcessTerminator.End(name, [1234]));
    }

    [Fact]
    public void AuraBar_cannot_end_itself_or_the_kernel()
    {
        Assert.False(ProcessTerminator.CanEnd("anything.exe", [Environment.ProcessId]));
        Assert.False(ProcessTerminator.CanEnd("anything.exe", [4]));
        Assert.True(ProcessTerminator.CanEnd("chrome.exe", [1234, 5678]));
    }

    [Fact]
    public void Ends_only_processes_that_still_carry_the_expected_name()
    {
        // A harmless process of our own: ping waiting on localhost.
        using var victim = Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;
        try
        {
            // Wrong name for that pid (as if the id had been reused): nothing happens.
            Assert.Equal(0, ProcessTerminator.End("notepad.exe", [victim.Id]));
            Assert.False(victim.HasExited);

            Assert.Equal(1, ProcessTerminator.End("PING.EXE", [victim.Id]));
            Assert.True(victim.WaitForExit(5000));

            // Already gone: skipped quietly.
            Assert.Equal(0, ProcessTerminator.End("ping.exe", [victim.Id]));
        }
        finally
        {
            if (!victim.HasExited)
                victim.Kill();
        }
    }
}
