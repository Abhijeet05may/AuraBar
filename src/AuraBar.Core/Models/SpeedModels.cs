using System.Globalization;

namespace AuraBar.Core.Models;

/// <summary>Which part of a speed test is running.</summary>
public enum SpeedPhase
{
    /// <summary>Not started.</summary>
    Idle,

    /// <summary>Measuring latency and jitter.</summary>
    Ping,

    /// <summary>Measuring download speed.</summary>
    Download,

    /// <summary>Measuring upload speed.</summary>
    Upload,

    /// <summary>Finished.</summary>
    Done,
}

/// <summary>A live update while a test runs. Values not measured yet are <c>null</c>.</summary>
/// <param name="Phase">The phase now running.</param>
/// <param name="LiveMbps">Current speed of the running download or upload phase.</param>
/// <param name="PingMs">Median latency, once known.</param>
/// <param name="JitterMs">Jitter, once known.</param>
/// <param name="DownloadMbps">Final download speed, once that phase is over.</param>
/// <param name="UploadMbps">Final upload speed, once that phase is over.</param>
/// <param name="Server">Where the test server is ("Delhi"), once known.</param>
public sealed record SpeedProgress(
    SpeedPhase Phase,
    double LiveMbps = 0,
    double? PingMs = null,
    double? JitterMs = null,
    double? DownloadMbps = null,
    double? UploadMbps = null,
    string? Server = null);

/// <summary>A finished speed test.</summary>
/// <param name="Time">When it finished.</param>
/// <param name="DownloadMbps">Download speed.</param>
/// <param name="UploadMbps">Upload speed.</param>
/// <param name="PingMs">Median latency.</param>
/// <param name="JitterMs">Mean difference between consecutive latency samples.</param>
public sealed record SpeedResult(DateTimeOffset Time, double DownloadMbps, double UploadMbps, double PingMs, double JitterMs);

/// <summary>The internet connection in use.</summary>
/// <param name="IsWireless">True for Wi-Fi; false for Ethernet and anything else.</param>
/// <param name="Name">Network name (the SSID for Wi-Fi); empty when offline.</param>
public sealed record NetworkConnection(bool IsWireless, string Name)
{
    /// <summary>"Wi-Fi · Airtel_5G", "Ethernet · Network", or "No internet connection".</summary>
    public string Title => Name.Length == 0 ? "No internet connection" : $"{(IsWireless ? "Wi-Fi" : "Ethernet")} · {Name}";
}

/// <summary>A speed test that could not run or finish; the message can be shown to the user.</summary>
public sealed class SpeedTestException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The arithmetic of a speed test, kept separate so it can be tested without a network.</summary>
public static class SpeedMath
{
    // Gauge scale: speed → share of the arc. Not linear, so both 8 Mbps and 800 Mbps are readable.
    private static readonly (double Mbps, double Share)[] GaugeStops =
    [
        (0, 0), (5, 0.15), (10, 0.25), (25, 0.38), (50, 0.5), (100, 0.65), (250, 0.8), (500, 0.9), (1000, 1),
    ];

    /// <summary>Megabits per second for <paramref name="bytes"/> transferred in <paramref name="seconds"/>.</summary>
    public static double Mbps(long bytes, double seconds) => seconds <= 0 ? 0 : bytes * 8 / seconds / 1_000_000;

    /// <summary>The middle value (mean of the two middle ones for an even count); 0 for none.</summary>
    public static double Median(IReadOnlyList<double> values)
    {
        if (values.Count == 0)
            return 0;
        var sorted = values.Order().ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
    }

    /// <summary>Jitter: the mean absolute difference between consecutive latency samples.</summary>
    public static double Jitter(IReadOnlyList<double> latencies)
    {
        if (latencies.Count < 2)
            return 0;
        double sum = 0;
        for (var i = 1; i < latencies.Count; i++)
            sum += Math.Abs(latencies[i] - latencies[i - 1]);
        return sum / (latencies.Count - 1);
    }

    /// <summary>
    /// The speed a phase reports: the average of its samples after dropping the warm-up period
    /// (TCP slow start) and the fastest tenth (bursts). Falls back to all samples when the phase
    /// was too short to have any left.
    /// </summary>
    /// <param name="samples">Mbps samples taken at a fixed interval, in order.</param>
    /// <param name="warmUpSamples">How many leading samples belong to the warm-up.</param>
    public static double Steady(IReadOnlyList<double> samples, int warmUpSamples)
    {
        if (samples.Count == 0)
            return 0;
        var steady = samples.Skip(Math.Max(0, warmUpSamples)).ToList();
        if (steady.Count == 0)
            steady = [.. samples];

        var drop = steady.Count / 10;
        var kept = steady.Order().Take(steady.Count - drop).ToList();
        return kept.Count == 0 ? 0 : kept.Average();
    }

    /// <summary>"7.5", "86.4", "286" — one decimal below 100, none from 100 up.</summary>
    public static string FormatMbps(double mbps)
    {
        mbps = Math.Max(0, mbps);
        return mbps < 99.95
            ? mbps.ToString("0.0", CultureInfo.InvariantCulture)
            : Math.Round(mbps).ToString("0", CultureInfo.InvariantCulture);
    }

    /// <summary>"8", "1.4" — whole milliseconds from 10 up, one decimal below.</summary>
    public static string FormatMs(double ms)
    {
        ms = Math.Max(0, ms);
        return ms < 9.95
            ? ms.ToString("0.0", CultureInfo.InvariantCulture)
            : Math.Round(ms).ToString("0", CultureInfo.InvariantCulture);
    }

    /// <summary>How much of the gauge arc (0–1) a speed fills.</summary>
    public static double GaugeShare(double mbps)
    {
        if (!(mbps > 0))
            return 0;
        for (var i = 1; i < GaugeStops.Length; i++)
        {
            var (high, highShare) = GaugeStops[i];
            if (mbps <= high)
            {
                var (low, lowShare) = GaugeStops[i - 1];
                return lowShare + (highShare - lowShare) * (mbps - low) / (high - low);
            }
        }

        return 1;
    }
}
