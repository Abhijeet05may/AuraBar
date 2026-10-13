using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using AuraBar.Core.Models;
using Windows.Networking.Connectivity;

namespace AuraBar.Core.Services;

/// <summary>
/// A place to measure against. Implement this to plug in another server (for example a
/// LibreSpeed instance); <see cref="CloudflareSpeedProvider"/> is the built-in one.
/// </summary>
public interface ISpeedTestProvider
{
    /// <summary>Shown in the UI, e.g. "Cloudflare".</summary>
    string Name { get; }

    /// <summary>A request whose response has (almost) no body, for timing latency.</summary>
    HttpRequestMessage CreateLatencyRequest();

    /// <summary>A request that downloads <paramref name="bytes"/> bytes.</summary>
    HttpRequestMessage CreateDownloadRequest(long bytes);

    /// <summary>A request that uploads <paramref name="content"/>.</summary>
    HttpRequestMessage CreateUploadRequest(HttpContent content);

    /// <summary>Time the server itself spent on a latency request, to subtract from the round trip.</summary>
    TimeSpan ServerTime(HttpResponseMessage response);

    /// <summary>Where the answering server is ("Delhi"), if the response says.</summary>
    string? Location(HttpResponseMessage response);
}

/// <summary>Cloudflare's public speed-test endpoints (no key, HTTPS).</summary>
public sealed class CloudflareSpeedProvider : ISpeedTestProvider
{
    private const string Base = "https://speed.cloudflare.com/";

    // Cloudflare names its data centres by airport code (the suffix of the CF-RAY header).
    private static readonly Dictionary<string, string> Cities = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DEL"] = "Delhi", ["BOM"] = "Mumbai", ["MAA"] = "Chennai", ["BLR"] = "Bengaluru", ["HYD"] = "Hyderabad",
        ["CCU"] = "Kolkata", ["AMD"] = "Ahmedabad", ["NAG"] = "Nagpur", ["COK"] = "Kochi", ["PAT"] = "Patna",
        ["SIN"] = "Singapore", ["DXB"] = "Dubai", ["HKG"] = "Hong Kong", ["NRT"] = "Tokyo", ["SYD"] = "Sydney",
        ["LHR"] = "London", ["FRA"] = "Frankfurt", ["AMS"] = "Amsterdam", ["CDG"] = "Paris", ["MAD"] = "Madrid",
        ["IAD"] = "Washington", ["EWR"] = "New York", ["ORD"] = "Chicago", ["DFW"] = "Dallas", ["LAX"] = "Los Angeles",
        ["SJC"] = "San Jose", ["SEA"] = "Seattle", ["YYZ"] = "Toronto", ["GRU"] = "São Paulo", ["JNB"] = "Johannesburg",
    };

    /// <inheritdoc />
    public string Name => "Cloudflare";

    /// <inheritdoc />
    public HttpRequestMessage CreateLatencyRequest() => new(HttpMethod.Get, Base + "__down?bytes=0");

    /// <inheritdoc />
    public HttpRequestMessage CreateDownloadRequest(long bytes) =>
        new(HttpMethod.Get, Base + "__down?bytes=" + bytes.ToString(CultureInfo.InvariantCulture));

    /// <inheritdoc />
    public HttpRequestMessage CreateUploadRequest(HttpContent content) => new(HttpMethod.Post, Base + "__up") { Content = content };

    /// <inheritdoc />
    public TimeSpan ServerTime(HttpResponseMessage response)
    {
        // Server-Timing: cfSpeedEdge;dur=3, cfSpeedWorker;dur=136, cfL4;desc="…"
        if (!response.Headers.TryGetValues("Server-Timing", out var values))
            return TimeSpan.Zero;

        double total = 0;
        foreach (var entry in string.Join(',', values).Split(','))
        {
            var text = entry.Trim();
            if (!text.StartsWith("cfSpeed", StringComparison.OrdinalIgnoreCase))
                continue;
            var at = text.IndexOf("dur=", StringComparison.OrdinalIgnoreCase);
            if (at < 0)
                continue;
            var number = text[(at + 4)..].Split(';', ',', ' ')[0];
            if (double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) && ms > 0)
                total += ms;
        }

        return TimeSpan.FromMilliseconds(total);
    }

    /// <inheritdoc />
    public string? Location(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues("CF-RAY", out var values))
            return null;
        var ray = values.FirstOrDefault() ?? "";
        var dash = ray.LastIndexOf('-');
        if (dash < 0 || dash == ray.Length - 1)
            return null;
        var code = ray[(dash + 1)..];
        return Cities.TryGetValue(code, out var city) ? city : code.ToUpperInvariant();
    }
}

/// <summary>How long each part of a test runs. The defaults keep a whole test under 20 seconds.</summary>
public sealed record SpeedTestOptions
{
    /// <summary>Latency samples to take.</summary>
    public int PingCount { get; init; } = 10;

    /// <summary>Length of the download phase.</summary>
    public TimeSpan DownloadDuration { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>Length of the upload phase.</summary>
    public TimeSpan UploadDuration { get; init; } = TimeSpan.FromSeconds(8);

    /// <summary>How often the speed is sampled (and reported).</summary>
    public TimeSpan SampleInterval { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Samples from this long at the start of a phase are not counted (TCP slow start).</summary>
    public TimeSpan WarmUp { get; init; } = TimeSpan.FromSeconds(1.5);

    /// <summary>Parallel connections per phase.</summary>
    public int Connections { get; init; } = 4;
}

/// <summary>
/// Runs an internet speed test: latency and jitter, then download, then upload. Data is read
/// into (and written from) one pooled 64 KB buffer per connection and thrown away — nothing
/// downloaded is ever kept in memory.
/// </summary>
public sealed class SpeedTestService(ISpeedTestProvider provider, SpeedTestOptions? options = null, Func<HttpClient>? createClient = null)
{
    private const int BufferSize = 64 * 1024;

    // Each connection asks for more as it goes, so slow links are not stuck on one huge request
    // and fast ones are not limited by tiny ones.
    private static readonly long[] DownloadSizes = [1_000_000, 10_000_000, 25_000_000, 100_000_000];
    private static readonly long[] UploadSizes = [500_000, 2_000_000, 10_000_000, 25_000_000];

    private readonly SpeedTestOptions _options = options ?? new SpeedTestOptions();
    private readonly Func<HttpClient> _createClient = createClient ?? CreateDefaultClient;

    /// <summary>The provider's display name.</summary>
    public string ProviderName => provider.Name;

    /// <summary>The internet connection Windows is using right now.</summary>
    public static NetworkConnection GetConnection()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            if (profile is null)
                return new NetworkConnection(false, "");
            return new NetworkConnection(profile.IsWlanConnectionProfile, profile.ProfileName ?? "Network");
        }
        catch (Exception)
        {
            return new NetworkConnection(false, "");
        }
    }

    /// <summary>
    /// Runs the whole test, reporting progress about five times a second. Cancel with
    /// <paramref name="cancellationToken"/>; every connection is closed at once.
    /// </summary>
    /// <exception cref="SpeedTestException">There is no connection, or the server did not answer.</exception>
    public async Task<SpeedResult> RunAsync(IProgress<SpeedProgress>? progress, CancellationToken cancellationToken = default)
    {
        // A client of its own, disposed with the test: no sockets are left open afterwards.
        using var http = _createClient();
        try
        {
            progress?.Report(new SpeedProgress(SpeedPhase.Ping));
            var (ping, jitter, server) = await MeasureLatencyAsync(http, cancellationToken).ConfigureAwait(false);
            var state = new SpeedProgress(SpeedPhase.Download, PingMs: ping, JitterMs: jitter, Server: server);
            progress?.Report(state);

            var download = await MeasureThroughputAsync(
                (token, counter) => DownloadLoopAsync(http, counter, token),
                _options.DownloadDuration,
                live => progress?.Report(state with { LiveMbps = live }),
                cancellationToken).ConfigureAwait(false);
            state = state with { Phase = SpeedPhase.Upload, DownloadMbps = download, LiveMbps = 0 };
            progress?.Report(state);

            var upload = await MeasureThroughputAsync(
                (token, counter) => UploadLoopAsync(http, counter, token),
                _options.UploadDuration,
                live => progress?.Report(state with { LiveMbps = live }),
                cancellationToken).ConfigureAwait(false);

            progress?.Report(state with { Phase = SpeedPhase.Done, UploadMbps = upload, LiveMbps = 0 });
            return new SpeedResult(DateTimeOffset.Now, download, upload, ping, jitter);
        }
        catch (HttpRequestException ex)
        {
            throw new SpeedTestException("Could not reach the test server. Check your internet connection.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SpeedTestException("The test server took too long to answer.", ex);
        }
    }

    private static HttpClient CreateDefaultClient() => new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.None, // compression would falsify the numbers
        MaxConnectionsPerServer = 16,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        Timeout = TimeSpan.FromSeconds(30),
    };

    // ── Latency ─────────────────────────────────────────────────────────────

    private async Task<(double Ping, double Jitter, string? Server)> MeasureLatencyAsync(HttpClient http, CancellationToken cancellationToken)
    {
        // One request first to open the connection (DNS, TCP, TLS); it is not counted.
        string? server;
        using (var warm = await SendForHeadersAsync(http, provider.CreateLatencyRequest(), cancellationToken).ConfigureAwait(false))
        {
            warm.EnsureSuccessStatusCode();
            server = provider.Location(warm);
        }

        var samples = new List<double>(_options.PingCount);
        for (var i = 0; i < _options.PingCount; i++)
        {
            var start = Stopwatch.GetTimestamp();
            using var response = await SendForHeadersAsync(http, provider.CreateLatencyRequest(), cancellationToken).ConfigureAwait(false);
            var roundTrip = Stopwatch.GetElapsedTime(start) - provider.ServerTime(response);
            samples.Add(Math.Max(0.1, roundTrip.TotalMilliseconds));
        }

        return (SpeedMath.Median(samples), SpeedMath.Jitter(samples), server);
    }

    private static Task<HttpResponseMessage> SendForHeadersAsync(HttpClient http, HttpRequestMessage request, CancellationToken cancellationToken) =>
        http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

    // ── Throughput ──────────────────────────────────────────────────────────

    /// <summary>
    /// Runs several transfer loops for <paramref name="duration"/>, sampling the shared byte
    /// counter at a fixed interval, and returns the steady speed in Mbps.
    /// </summary>
    private async Task<double> MeasureThroughputAsync(
        Func<CancellationToken, ByteCounter, Task> runConnection,
        TimeSpan duration,
        Action<double> reportLive,
        CancellationToken cancellationToken)
    {
        using var phase = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var counter = new ByteCounter();
        var connections = Enumerable.Range(0, _options.Connections)
            .Select(_ => Task.Run(() => runConnection(phase.Token, counter), CancellationToken.None))
            .ToArray();

        var samples = new List<double>();
        var interval = _options.SampleInterval;
        var start = Stopwatch.GetTimestamp();
        var lastTime = start;
        long lastBytes = 0;
        try
        {
            while (Stopwatch.GetElapsedTime(start) < duration)
            {
                await Task.Delay(interval, cancellationToken).ConfigureAwait(false);

                var now = Stopwatch.GetTimestamp();
                var bytes = counter.Total;
                var mbps = SpeedMath.Mbps(bytes - lastBytes, Stopwatch.GetElapsedTime(lastTime, now).TotalSeconds);
                (lastTime, lastBytes) = (now, bytes);
                samples.Add(mbps);

                // The gauge follows a short moving average, so it is lively without jumping.
                reportLive(samples.TakeLast(4).Average());

                // Every connection failed (offline, blocked): stop instead of reporting zero.
                if (connections.All(c => c.IsFaulted))
                    break;
            }
        }
        finally
        {
            await phase.CancelAsync().ConfigureAwait(false);
        }

        // Wait for the loops to unwind so their buffers are back in the pool and sockets closed.
        Exception? failure = null;
        foreach (var connection in connections)
        {
            try
            {
                await connection.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // The normal way a connection ends: the phase is over.
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                failure ??= ex;
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (counter.Total == 0 && failure is not null)
            throw new HttpRequestException("No data could be transferred.", failure);

        var warmUp = (int)Math.Round(_options.WarmUp / interval);
        return SpeedMath.Steady(samples, warmUp);
    }

    private async Task DownloadLoopAsync(HttpClient http, ByteCounter counter, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            for (var round = 0; ; round++)
            {
                var size = DownloadSizes[Math.Min(round, DownloadSizes.Length - 1)];
                using var response = await SendForHeadersAsync(http, provider.CreateDownloadRequest(size), cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                await using (stream.ConfigureAwait(false))
                {
                    int read;
                    while ((read = await stream.ReadAsync(buffer.AsMemory(0, BufferSize), cancellationToken).ConfigureAwait(false)) > 0)
                        counter.Add(read); // counted, then overwritten by the next read
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task UploadLoopAsync(HttpClient http, ByteCounter counter, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        try
        {
            Random.Shared.NextBytes(buffer.AsSpan(0, BufferSize)); // incompressible, so nothing on the way can shrink it
            for (var round = 0; ; round++)
            {
                var size = UploadSizes[Math.Min(round, UploadSizes.Length - 1)];
                using var content = new CountingContent(buffer, BufferSize, size, counter);
                using var response = await http.SendAsync(provider.CreateUploadRequest(content), cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>Bytes moved by all connections of a phase.</summary>
    private sealed class ByteCounter
    {
        private long _total;

        public long Total => Interlocked.Read(ref _total);

        public void Add(int bytes) => Interlocked.Add(ref _total, bytes);
    }

    /// <summary>A request body of a given size, streamed from one reused buffer and counted as it is sent.</summary>
    private sealed class CountingContent(byte[] buffer, int bufferSize, long length, ByteCounter counter) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            var remaining = length;
            while (remaining > 0)
            {
                var chunk = (int)Math.Min(bufferSize, remaining);
                await stream.WriteAsync(buffer.AsMemory(0, chunk), cancellationToken).ConfigureAwait(false);
                counter.Add(chunk);
                remaining -= chunk;
            }
        }

        protected override bool TryComputeLength(out long computedLength)
        {
            computedLength = length;
            return true;
        }
    }
}
