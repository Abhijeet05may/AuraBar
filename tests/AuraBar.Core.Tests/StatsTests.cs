using AuraBar.Core.Models;

namespace AuraBar.Core.Tests;

public sealed class StatsTests
{
    [Theory]
    [InlineData(0, "0 KB/s")]
    [InlineData(307_200, "300 KB/s")]
    [InlineData(1_258_291, "1.2 MB/s")]
    [InlineData(47_185_920, "45 MB/s")]
    [InlineData(-5, "0 KB/s")]
    [InlineData(double.NaN, "0 KB/s")]
    public void Transfer_rates_read_like_the_design(double bytesPerSecond, string expected) =>
        Assert.Equal(expected, SystemMath.FormatRate(bytesPerSecond));

    [Fact]
    public void Uptime_shows_its_two_largest_units()
    {
        Assert.Equal("12 m", SystemMath.FormatUptime(TimeSpan.FromMinutes(12.9)));
        Assert.Equal("5 h 12 m", SystemMath.FormatUptime(new TimeSpan(5, 12, 40)));
        Assert.Equal("3 d 4 h", SystemMath.FormatUptime(new TimeSpan(3, 4, 59, 0)));
        Assert.Equal("0 m", SystemMath.FormatUptime(TimeSpan.FromSeconds(-10)));
    }

    [Fact]
    public void Disk_usage_is_in_whole_gigabytes()
    {
        const long Gb = 1024L * 1024 * 1024;

        Assert.Equal("412 / 931 GB", SystemMath.FormatDisk(412 * Gb, 931 * Gb));
        Assert.Equal("0 / 0 GB", SystemMath.FormatDisk(-1, 0));
    }

    [Theory]
    [InlineData("Intel(R) Ethernet Connection (5) I219-LM", false)]
    [InlineData("Intel(R) Ethernet Connection (5) I219-LM-QoS Packet Scheduler-0000", true)]
    [InlineData("Intel(R) Ethernet Connection (5) I219-LM-WFP Native MAC Layer LightWeight Filter-0000", true)]
    [InlineData("WAN Miniport (IP)-QoS Packet Scheduler-0000", true)]
    [InlineData("TP-Link Wireless USB Adapter #2", false)]
    [InlineData("Realtek PCIe GbE Family Controller-8168", false)]
    [InlineData("", false)]
    public void Filter_layers_of_a_network_card_are_not_counted_twice(string description, bool expected) =>
        Assert.Equal(expected, SystemMath.IsFilterLayer(description));
}
