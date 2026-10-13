using System.Net;
using System.Web;
using AuraBar.Core.Models;
using AuraBar.Core.Services;

namespace AuraBar.Core.Tests;

public sealed class SpeedMathTests
{
    [Theory]
    [InlineData(1_250_000, 1, 10)]       // 1.25 MB in a second is 10 Mbps
    [InlineData(25_000_000, 26.453, 7.56)]
    [InlineData(0, 1, 0)]
    [InlineData(1000, 0, 0)]              // no time passed
    public void Megabits_per_second(long bytes, double seconds, double expected)
    {
        Assert.Equal(expected, SpeedMath.Mbps(bytes, seconds), 2);
    }

    [Fact]
    public void Median_and_jitter()
    {
        Assert.Equal(8, SpeedMath.Median([12, 8, 7, 30, 8]));
        Assert.Equal(9, SpeedMath.Median([8, 10]));
        Assert.Equal(0, SpeedMath.Median([]));

        // |10-8| + |8-9| + |9-15| = 9, over 3 gaps
        Assert.Equal(3, SpeedMath.Jitter([8, 10, 9, 15]), 6);
        Assert.Equal(0, SpeedMath.Jitter([8]));
        Assert.Equal(0, SpeedMath.Jitter([]));
    }

    [Fact]
    public void Steady_speed_ignores_the_warm_up_and_the_fastest_tenth()
    {
        // 3 warm-up samples, then ten steady ones of which one is a burst.
        double[] samples = [1, 5, 20, 50, 50, 50, 50, 50, 50, 50, 50, 50, 500];

        Assert.Equal(50, SpeedMath.Steady(samples, warmUpSamples: 3));
    }

    [Fact]
    public void Steady_speed_falls_back_when_the_phase_was_short()
    {
        Assert.Equal(6, SpeedMath.Steady([4, 8], warmUpSamples: 7));
        Assert.Equal(0, SpeedMath.Steady([], warmUpSamples: 7));
    }

    [Theory]
    [InlineData(7.56, "7.6")]
    [InlineData(86.44, "86.4")]
    [InlineData(99.94, "99.9")]
    [InlineData(99.96, "100")]
    [InlineData(286.4, "286")]
    [InlineData(0, "0.0")]
    [InlineData(-1, "0.0")]
    public void Speeds_are_formatted_with_one_decimal_below_100(double mbps, string expected)
    {
        Assert.Equal(expected, SpeedMath.FormatMbps(mbps));
    }

    [Theory]
    [InlineData(1.42, "1.4")]
    [InlineData(8.0, "8.0")]
    [InlineData(27.6, "28")]
    public void Milliseconds_are_formatted(double ms, string expected)
    {
        Assert.Equal(expected, SpeedMath.FormatMs(ms));
    }

    [Fact]
    public void Gauge_scale_is_monotonic_and_bounded()
    {
        Assert.Equal(0, SpeedMath.GaugeShare(0));
        Assert.Equal(0, SpeedMath.GaugeShare(-5));
        Assert.Equal(0.25, SpeedMath.GaugeShare(10), 6);
        Assert.Equal(0.65, SpeedMath.GaugeShare(100), 6);
        Assert.Equal(1, SpeedMath.GaugeShare(1000));
        Assert.Equal(1, SpeedMath.GaugeShare(5000));

        double previous = 0;
        for (var mbps = 1; mbps <= 1200; mbps += 7)
        {
            var share = SpeedMath.GaugeShare(mbps);
            Assert.True(share >= previous);
            previous = share;
        }
    }
}

public sealed class CloudflareSpeedProviderTests
{
    private readonly CloudflareSpeedProvider _provider = new();

    [Fact]
    public void Requests_use_the_documented_endpoints()
    {
        Assert.Equal("https://speed.cloudflare.com/__down?bytes=0", _provider.CreateLatencyRequest().RequestUri!.ToString());
        Assert.Equal("https://speed.cloudflare.com/__down?bytes=25000000", _provider.CreateDownloadRequest(25_000_000).RequestUri!.ToString());

        using var upload = _provider.CreateUploadRequest(new ByteArrayContent(new byte[10]));
        Assert.Equal(HttpMethod.Post, upload.Method);
        Assert.Equal("https://speed.cloudflare.com/__up", upload.RequestUri!.ToString());
    }

    [Fact]
    public void Server_processing_time_is_read_from_server_timing()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Headers.TryAddWithoutValidation(
            "Server-Timing", "cfSpeedEdge;dur=3, cfSpeedWorker;dur=136,cfL4;desc=\"?proto=TCP&rtt=3867&min_rtt=2653\"");

        Assert.Equal(TimeSpan.FromMilliseconds(139), _provider.ServerTime(response));
        Assert.Equal(TimeSpan.Zero, _provider.ServerTime(new HttpResponseMessage(HttpStatusCode.OK)));
    }

    [Theory]
    [InlineData("a498a3545fad7d6b-DEL", "Delhi")]
    [InlineData("a498a3545fad7d6b-BOM", "Mumbai")]
    [InlineData("a498a3545fad7d6b-zzz", "ZZZ")]   // unknown code: shown as is
    public void Server_location_comes_from_the_ray_id(string ray, string expected)
    {
        using var response = new HttpResponseMessage(HttpStatusCode.OK);
        response.Headers.TryAddWithoutValidation("CF-RAY", ray);

        Assert.Equal(expected, _provider.Location(response));
        Assert.Null(_provider.Location(new HttpResponseMessage(HttpStatusCode.OK)));
    }
}

public sealed class SpeedTestServiceTests
{
    private static readonly SpeedTestOptions Fast = new()
    {
        PingCount = 3,
        DownloadDuration = TimeSpan.FromMilliseconds(400),
        UploadDuration = TimeSpan.FromMilliseconds(400),
        SampleInterval = TimeSpan.FromMilliseconds(50),
        WarmUp = TimeSpan.FromMilliseconds(100),
        Connections = 2,
    };

    [Fact]
    public async Task Runs_all_phases_in_order_and_reports_every_number()
    {
        var server = new FakeServer();
        var service = new SpeedTestService(new CloudflareSpeedProvider(), Fast, () => new HttpClient(server));
        var seen = new List<SpeedProgress>();

        var result = await service.RunAsync(new Collector(seen));

        Assert.True(result.DownloadMbps > 0, $"download {result.DownloadMbps}");
        Assert.True(result.UploadMbps > 0, $"upload {result.UploadMbps}");
        Assert.True(result.PingMs > 0);
        Assert.True(result.JitterMs >= 0);
        Assert.True(server.Downloaded > 0);
        Assert.True(server.Uploaded > 0);

        List<SpeedPhase> phases = [];
        foreach (var update in seen)
        {
            if (phases.Count == 0 || phases[^1] != update.Phase)
                phases.Add(update.Phase);
        }

        Assert.Equal([SpeedPhase.Ping, SpeedPhase.Download, SpeedPhase.Upload, SpeedPhase.Done], phases);

        var done = seen[^1];
        Assert.Equal(result.DownloadMbps, done.DownloadMbps);
        Assert.Equal(result.UploadMbps, done.UploadMbps);
        Assert.Equal("Delhi", done.Server);
        Assert.Contains(seen, u => u is { Phase: SpeedPhase.Download, LiveMbps: > 0 });
        Assert.Contains(seen, u => u is { Phase: SpeedPhase.Upload, LiveMbps: > 0, DownloadMbps: > 0 });
    }

    [Fact]
    public async Task Cancel_stops_the_test_promptly()
    {
        var service = new SpeedTestService(
            new CloudflareSpeedProvider(),
            Fast with { DownloadDuration = TimeSpan.FromSeconds(30) },
            () => new HttpClient(new FakeServer()));
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var started = DateTime.UtcNow;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.RunAsync(null, cancel.Token));

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Being_offline_is_reported_clearly()
    {
        var service = new SpeedTestService(new CloudflareSpeedProvider(), Fast, () => new HttpClient(new FakeServer { Offline = true }));

        var ex = await Assert.ThrowsAsync<SpeedTestException>(() => service.RunAsync(null));

        Assert.Contains("internet connection", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Losing_the_connection_mid_test_is_reported()
    {
        // Latency works, then every download request fails.
        var service = new SpeedTestService(new CloudflareSpeedProvider(), Fast, () => new HttpClient(new FakeServer { FailDownloads = true }));

        await Assert.ThrowsAsync<SpeedTestException>(() => service.RunAsync(null));
    }

    [Fact]
    public void The_current_connection_can_be_described()
    {
        var connection = SpeedTestService.GetConnection();

        Assert.False(string.IsNullOrEmpty(connection.Title));
    }

    /// <summary>Progress that records synchronously (Progress&lt;T&gt; would post to the thread pool, out of order).</summary>
    private sealed class Collector(List<SpeedProgress> into) : IProgress<SpeedProgress>
    {
        public void Report(SpeedProgress value)
        {
            lock (into)
                into.Add(value);
        }
    }

    /// <summary>Answers like the Cloudflare endpoints, entirely in memory.</summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        private long _downloaded;
        private long _uploaded;

        public bool Offline { get; init; }

        public bool FailDownloads { get; init; }

        public long Downloaded => Interlocked.Read(ref _downloaded);

        public long Uploaded => Interlocked.Read(ref _uploaded);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Offline)
                throw new HttpRequestException("No such host is known.");

            await Task.Delay(2, cancellationToken); // a little latency, so pings are not zero
            var response = new HttpResponseMessage(HttpStatusCode.OK);
            response.Headers.TryAddWithoutValidation("CF-RAY", "0123456789abcdef-DEL");

            if (request.Method == HttpMethod.Post)
            {
                var body = await request.Content!.ReadAsByteArrayAsync(cancellationToken);
                Interlocked.Add(ref _uploaded, body.Length);
                return response;
            }

            var bytes = long.Parse(HttpUtility.ParseQueryString(request.RequestUri!.Query)["bytes"]!);
            if (bytes > 0 && FailDownloads)
                throw new HttpRequestException("The connection was reset.");

            // Keep the fake small: the service only counts what it reads.
            var size = (int)Math.Min(bytes, 256 * 1024);
            Interlocked.Add(ref _downloaded, size);
            response.Content = new ByteArrayContent(new byte[size]);
            return response;
        }
    }
}
