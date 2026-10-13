using AuraBar.Core.Services;

namespace AuraBar.Core.Models;

/// <summary>Which radio a Controls tile switches.</summary>
public enum RadioType
{
    /// <summary>Wi-Fi.</summary>
    Wifi,

    /// <summary>Bluetooth.</summary>
    Bluetooth,
}

/// <summary>State of one radio for its tile.</summary>
/// <param name="IsAvailable">False when the PC has no such radio (a desktop on Ethernet, say).</param>
/// <param name="IsOn">Whether the radio is switched on.</param>
/// <param name="Detail">The tile's second line: the network or device in use, "On", "Off"…</param>
public sealed record RadioStatus(bool IsAvailable, bool IsOn, string Detail)
{
    /// <summary>The PC has no such radio.</summary>
    public static RadioStatus Unavailable { get; } = new(false, false, Loc.T("Not available"));
}

/// <summary>One Wi-Fi network in range.</summary>
/// <param name="Ssid">Network name.</param>
/// <param name="Bars">Signal strength, 0 to 4.</param>
/// <param name="IsSecured">Whether it needs a password.</param>
/// <param name="IsConnected">Whether the PC is on it right now.</param>
public sealed record WifiNetwork(string Ssid, int Bars, bool IsSecured, bool IsConnected)
{
    /// <summary>
    /// Turns raw scan results into the list to show: one row per name (access points of the same
    /// network merge, keeping the strongest signal), hidden networks dropped, the connected one
    /// first and the rest by signal, at most <paramref name="limit"/> rows.
    /// </summary>
    public static IReadOnlyList<WifiNetwork> Merge(
        IEnumerable<(string Ssid, int Bars, bool IsSecured)> scan, string? connectedSsid, int limit = 8) =>
        [.. scan
            .Where(n => !string.IsNullOrWhiteSpace(n.Ssid))
            .GroupBy(n => n.Ssid, StringComparer.Ordinal)
            .Select(g => new WifiNetwork(
                g.Key,
                Math.Clamp(g.Max(n => n.Bars), 0, 4),
                g.Any(n => n.IsSecured),
                string.Equals(g.Key, connectedSsid, StringComparison.Ordinal)))
            .OrderByDescending(n => n.IsConnected)
            .ThenByDescending(n => n.Bars)
            .ThenBy(n => n.Ssid, StringComparer.OrdinalIgnoreCase)
            .Take(limit)];
}

/// <summary>A Bluetooth device paired with this PC.</summary>
/// <param name="Name">Its name.</param>
/// <param name="IsConnected">Whether it is connected right now.</param>
public sealed record PairedDevice(string Name, bool IsConnected);

/// <summary>A sound output device (speakers, headphones, a monitor's audio…).</summary>
/// <param name="Id">The endpoint id Windows knows it by.</param>
/// <param name="Name">Full name, e.g. "Speakers (Realtek(R) Audio)".</param>
/// <param name="IsDefault">Whether sound plays through it now.</param>
public sealed record AudioOutput(string Id, string Name, bool IsDefault)
{
    /// <summary>The short name for a tile: "Speakers (Realtek(R) Audio)" → "Speakers".</summary>
    public string ShortName => Shorten(Name);

    /// <summary>The adapter part: "Speakers (Realtek(R) Audio)" → "Realtek(R) Audio"; empty when there is none.</summary>
    public string Adapter
    {
        get
        {
            var open = Name.IndexOf(" (", StringComparison.Ordinal);
            return open > 0 && Name.EndsWith(')') ? Name[(open + 2)..^1] : "";
        }
    }

    /// <summary>Cuts a device name down to the part before its "(adapter)" suffix.</summary>
    public static string Shorten(string name)
    {
        var open = name.IndexOf(" (", StringComparison.Ordinal);
        return open > 0 ? name[..open] : name;
    }
}

/// <summary>State of the mobile hotspot for its tile.</summary>
/// <param name="IsAvailable">False when this PC cannot share its connection (the tile then opens Settings).</param>
/// <param name="IsOn">Whether the hotspot is running.</param>
public sealed record HotspotStatus(bool IsAvailable, bool IsOn)
{
    /// <summary>This PC cannot share its connection from here.</summary>
    public static HotspotStatus Unavailable { get; } = new(false, false);
}
