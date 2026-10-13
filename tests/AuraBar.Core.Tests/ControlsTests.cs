using AuraBar.Core.Interop;
using AuraBar.Core.Models;

namespace AuraBar.Core.Tests;

public sealed class ControlsTests
{
    [Fact]
    public void Wifi_scan_merges_access_points_and_puts_the_connected_network_first()
    {
        (string, int, bool)[] scan =
        [
            ("Cafe", 4, false),
            ("Home_5G", 2, true),
            ("Home_5G", 3, true),   // a second access point of the same network
            ("", 4, true),           // hidden network
            ("Neighbour", 1, true),
        ];

        var list = WifiNetwork.Merge(scan, connectedSsid: "Home_5G");

        Assert.Equal(["Home_5G", "Cafe", "Neighbour"], list.Select(n => n.Ssid));
        Assert.Equal(new WifiNetwork("Home_5G", 3, true, true), list[0]);
        Assert.False(list[1].IsSecured);
        Assert.DoesNotContain(list, n => n.Ssid.Length == 0);
    }

    [Fact]
    public void Wifi_list_is_limited_and_sorted_by_signal()
    {
        var scan = Enumerable.Range(0, 20).Select(i => ($"Net{i:00}", i % 5, true));

        var list = WifiNetwork.Merge(scan, connectedSsid: null, limit: 6);

        Assert.Equal(6, list.Count);
        Assert.All(list, n => Assert.False(n.IsConnected));
        Assert.Equal(list.OrderByDescending(n => n.Bars).Select(n => n.Bars), list.Select(n => n.Bars));
        Assert.Equal(4, list[0].Bars);
    }

    [Theory]
    [InlineData("Speakers (Realtek(R) Audio)", "Speakers", "Realtek(R) Audio")]
    [InlineData("Headphones (WH-1000XM4 Stereo)", "Headphones", "WH-1000XM4 Stereo")]
    [InlineData("Digital Output", "Digital Output", "")]
    public void Output_names_split_into_a_short_name_and_the_adapter(string name, string shortName, string adapter)
    {
        var output = new AudioOutput("id", name, IsDefault: false);

        Assert.Equal(shortName, output.ShortName);
        Assert.Equal(adapter, output.Adapter);
    }

    [Fact]
    public void Switching_to_a_device_that_does_not_exist_fails_quietly()
    {
        // The interface behind this is undocumented: a refusal must come back as false, never as an exception.
        Assert.False(PolicyConfig.TrySetDefaultEndpoint(""));
        Assert.False(PolicyConfig.TrySetDefaultEndpoint("{0.0.0.00000000}.{00000000-0000-0000-0000-000000000000}"));
    }
}
