using System.Globalization;

namespace AuraBar.Core.Models;

/// <summary>One process at one sampling instant.</summary>
/// <param name="Pid">Process id.</param>
/// <param name="Name">Image name, e.g. "chrome.exe".</param>
/// <param name="CpuPercent">Share of the whole CPU (all cores = 100).</param>
/// <param name="MemoryBytes">Private working set — the figure Task Manager shows.</param>
/// <param name="GpuPercent">3D engine utilisation.</param>
public readonly record struct ProcessSample(int Pid, string Name, double CpuPercent, long MemoryBytes, double GpuPercent);

/// <summary>The whole machine at one sampling instant.</summary>
/// <param name="CpuPercent">Total CPU load, 0–100.</param>
/// <param name="MemoryUsedBytes">Physical memory in use.</param>
/// <param name="MemoryTotalBytes">Installed physical memory.</param>
/// <param name="GpuPercent">Total 3D load, or <c>null</c> when Windows exposes no GPU counters.</param>
/// <param name="Processes">Every running process.</param>
public sealed record SystemSample(
    double CpuPercent,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    double? GpuPercent,
    IReadOnlyList<ProcessSample> Processes)
{
    /// <summary>Memory in use, 0–100.</summary>
    public double MemoryPercent => MemoryTotalBytes > 0 ? 100.0 * MemoryUsedBytes / MemoryTotalBytes : 0;
}

/// <summary>Which column the app list is ranked by.</summary>
public enum UsageMetric
{
    /// <summary>CPU share.</summary>
    Cpu,

    /// <summary>Private working set.</summary>
    Memory,

    /// <summary>GPU 3D share.</summary>
    Gpu,
}

/// <summary>All processes of one application, added up.</summary>
/// <param name="Name">Image name shared by the processes, e.g. "chrome.exe".</param>
/// <param name="Pids">Their process ids (largest memory first).</param>
/// <param name="CpuPercent">Summed CPU share.</param>
/// <param name="MemoryBytes">Summed private working set.</param>
/// <param name="GpuPercent">Summed GPU share.</param>
public sealed record AppUsage(string Name, IReadOnlyList<int> Pids, double CpuPercent, long MemoryBytes, double GpuPercent)
{
    /// <summary>Value of <paramref name="metric"/> for ranking.</summary>
    public double Value(UsageMetric metric) => metric switch
    {
        UsageMetric.Cpu => CpuPercent,
        UsageMetric.Memory => MemoryBytes,
        _ => GpuPercent,
    };
}

/// <summary>Pure calculations behind the System tab.</summary>
public static class SystemMath
{
    /// <summary>
    /// CPU share of one process: processor time it used, out of the wall time that passed on all
    /// <paramref name="logicalCores"/> cores. Times are in the same unit (100 ns ticks).
    /// </summary>
    public static double ProcessCpuPercent(long processTimeDelta, long wallTimeDelta, int logicalCores)
    {
        if (processTimeDelta <= 0 || wallTimeDelta <= 0 || logicalCores <= 0)
            return 0;
        return Math.Clamp(100.0 * processTimeDelta / ((double)wallTimeDelta * logicalCores), 0, 100);
    }

    /// <summary>
    /// Total CPU load from <c>GetSystemTimes</c> deltas. Kernel time already includes idle time.
    /// </summary>
    public static double TotalCpuPercent(long idleDelta, long kernelDelta, long userDelta)
    {
        var total = kernelDelta + userDelta;
        if (total <= 0)
            return 0;
        return Math.Clamp(100.0 * (total - idleDelta) / total, 0, 100);
    }

    /// <summary>
    /// Groups processes by image name and returns the <paramref name="top"/> heaviest by
    /// <paramref name="metric"/> (ties broken by memory, then name, so the order is stable).
    /// </summary>
    public static IReadOnlyList<AppUsage> TopApps(IReadOnlyList<ProcessSample> processes, UsageMetric metric, int top)
    {
        var groups = new Dictionary<string, List<ProcessSample>>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in processes)
        {
            if (process.Pid == 0 || process.Name.Length == 0)
                continue; // the idle process
            if (!groups.TryGetValue(process.Name, out var list))
                groups[process.Name] = list = [];
            list.Add(process);
        }

        return [.. groups
            .Select(g => new AppUsage(
                g.Key,
                [.. g.Value.OrderByDescending(p => p.MemoryBytes).Select(p => p.Pid)],
                g.Value.Sum(p => p.CpuPercent),
                g.Value.Sum(p => p.MemoryBytes),
                g.Value.Sum(p => p.GpuPercent)))
            .OrderByDescending(a => a.Value(metric))
            .ThenByDescending(a => a.MemoryBytes)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .Take(top)];
    }

    /// <summary>"48 MB", "612 MB", "1.4 GB", "16 GB".</summary>
    public static string FormatBytes(long bytes)
    {
        const double Mb = 1024 * 1024;
        const double Gb = Mb * 1024;
        if (bytes < 0)
            bytes = 0;
        if (bytes >= Gb)
        {
            var gb = bytes / Gb;
            return string.Create(CultureInfo.InvariantCulture, $"{(gb >= 10 ? Math.Round(gb) : Math.Round(gb, 1))} GB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(bytes / Mb)} MB");
    }

    /// <summary>
    /// True for the filter layers Windows lists next to a real network card ("…-QoS Packet
    /// Scheduler-0000", "…-WFP Native MAC Layer LightWeight Filter-0000"). Each repeats the card's
    /// byte counters, so counting them would multiply the traffic. They all end in the layer's
    /// instance number, "-0000" (or "-0001"…); a model number such as "-8168" is not one.
    /// </summary>
    public static bool IsFilterLayer(string adapterDescription)
    {
        var dash = adapterDescription.LastIndexOf('-');
        return dash > 0
            && adapterDescription.Length - dash == 5
            && adapterDescription.AsSpan(dash + 1, 2).SequenceEqual("00")
            && char.IsAsciiDigit(adapterDescription[^2])
            && char.IsAsciiDigit(adapterDescription[^1]);
    }

    /// <summary>A transfer rate: "0 KB/s", "300 KB/s", "1.2 MB/s", "45 MB/s".</summary>
    public static string FormatRate(double bytesPerSecond)
    {
        const double Kb = 1024;
        const double Mb = Kb * 1024;
        if (!double.IsFinite(bytesPerSecond) || bytesPerSecond < 0)
            bytesPerSecond = 0;
        if (bytesPerSecond >= Mb)
        {
            var mb = bytesPerSecond / Mb;
            return string.Create(CultureInfo.InvariantCulture, $"{(mb >= 10 ? Math.Round(mb) : Math.Round(mb, 1))} MB/s");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(bytesPerSecond / Kb)} KB/s");
    }

    /// <summary>How long the PC has been on: "12 m", "5 h 12 m", "3 d 4 h".</summary>
    public static string FormatUptime(TimeSpan uptime)
    {
        if (uptime < TimeSpan.Zero)
            uptime = TimeSpan.Zero;
        if (uptime.TotalDays >= 1)
            return string.Create(CultureInfo.InvariantCulture, $"{(int)uptime.TotalDays} d {uptime.Hours} h");
        return uptime.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)uptime.TotalHours} h {uptime.Minutes} m")
            : string.Create(CultureInfo.InvariantCulture, $"{uptime.Minutes} m");
    }

    /// <summary>Space used on a drive: "412 / 931 GB".</summary>
    public static string FormatDisk(long usedBytes, long totalBytes)
    {
        const double Gb = 1024.0 * 1024 * 1024;
        return string.Create(CultureInfo.InvariantCulture, $"{Math.Round(Math.Max(0, usedBytes) / Gb)} / {Math.Round(Math.Max(0, totalBytes) / Gb)} GB");
    }

    /// <summary>"38%", "7%", "0.4%" — one decimal only below 1%.</summary>
    public static string FormatPercent(double percent)
    {
        percent = Math.Max(0, percent);
        return percent is > 0 and < 0.95
            ? string.Create(CultureInfo.InvariantCulture, $"{Math.Max(0.1, Math.Round(percent, 1)):0.0}%")
            : string.Create(CultureInfo.InvariantCulture, $"{Math.Round(percent):0}%");
    }

    /// <summary>
    /// Shortens a processor's marketing name for a caption:
    /// "AMD Ryzen 5 5600H with Radeon Graphics" → "Ryzen 5 5600H",
    /// "Intel(R) Core(TM) i5-8250U CPU @ 1.60GHz" → "Core i5-8250U".
    /// </summary>
    public static string ShortCpuName(string? name)
    {
        var text = (name ?? "").Replace("(R)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", "", StringComparison.OrdinalIgnoreCase);
        foreach (var cut in (string[])[" with ", " @ ", " CPU", " Processor", " w/ "])
        {
            var at = text.IndexOf(cut, StringComparison.OrdinalIgnoreCase);
            if (at > 0)
                text = text[..at];
        }

        foreach (var prefix in (string[])["Intel ", "AMD ", "11th Gen ", "12th Gen ", "13th Gen ", "14th Gen ", "Intel "])
        {
            if (text.TrimStart().StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                text = text.TrimStart()[prefix.Length..];
        }

        return string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>The process id inside a GPU counter instance name such as "pid_1234_luid_0x…_engtype_3D".</summary>
    public static int PidOfGpuInstance(ReadOnlySpan<char> instance)
    {
        const string Marker = "pid_";
        var at = instance.IndexOf(Marker, StringComparison.Ordinal);
        if (at < 0)
            return -1;
        var digits = instance[(at + Marker.Length)..];
        var end = digits.IndexOf('_');
        if (end >= 0)
            digits = digits[..end];
        return int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var pid) ? pid : -1;
    }
}
