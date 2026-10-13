using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading.Channels;
using AuraBar.Core.Models;

namespace AuraBar.Core.Services;

/// <summary>
/// One spoken conversation with Gemini over the Live API: microphone audio goes up, speech and
/// transcripts come back. A session lasts until <see cref="DisposeAsync"/>, an error, or the
/// server's own limit (about ten minutes per connection).
/// </summary>
public sealed class GeminiLiveSession : IAsyncDisposable
{
    private const string KeyHeader = "x-goog-api-key";
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    private readonly ClientWebSocket _socket = new();
    private readonly CancellationTokenSource _lifetime = new();

    // Audio is queued and sent by one loop: a socket takes one send at a time. Old audio is
    // dropped rather than piling up when the network is slow.
    private readonly Channel<byte[]> _outgoing = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

    private Task _work = Task.CompletedTask;
    private int _closed;

    /// <summary>Something arrived. Raised on a background thread.</summary>
    public event Action<GeminiLiveEvent>? Received;

    /// <summary>
    /// The session is over. <c>null</c> when it ended normally; otherwise why, in words that can
    /// be shown. Raised once, on a background thread.
    /// </summary>
    public event Action<GeminiException?>? Closed;

    /// <summary>Opens the connection and sends the setup message.</summary>
    /// <exception cref="GeminiException">The key, the model or the network refused.</exception>
    public async Task ConnectAsync(string apiKey, string model, string systemPrompt, string voice, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new GeminiException(GeminiErrorKind.InvalidKey, Loc.T("Add your Gemini API key in Settings."));

        _socket.Options.SetRequestHeader(KeyHeader, apiKey.Trim());
        _socket.Options.CollectHttpResponseDetails = true;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        timeout.CancelAfter(ConnectTimeout);
        try
        {
            await _socket.ConnectAsync(new Uri(GeminiLiveProtocol.Endpoint), timeout.Token).ConfigureAwait(false);
            await _socket.SendAsync(
                GeminiLiveProtocol.BuildSetup(model, systemPrompt, voice), WebSocketMessageType.Text, true, timeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested && !_lifetime.IsCancellationRequested)
        {
            throw new GeminiException(GeminiErrorKind.Timeout, Loc.T("Gemini took too long to connect. Try again."), ex)
            {
                Detail = $"{model.Trim()} did not connect (waited {ConnectTimeout.TotalSeconds:0} s).",
            };
        }
        catch (WebSocketException ex)
        {
            throw Refused(_socket.HttpStatusCode, ex);
        }
        catch (HttpRequestException ex)
        {
            throw new GeminiException(GeminiErrorKind.Network, Loc.T("Could not reach Gemini. Check your internet connection."), ex) { Detail = ex.Message };
        }

        _work = Task.WhenAll(ReceiveAsync(), SendQueuedAsync());
    }

    /// <summary>Queues microphone audio (16-bit mono PCM at 16 kHz). Safe from any thread.</summary>
    public void SendAudio(ReadOnlySpan<byte> pcm)
    {
        if (pcm.Length > 0 && _closed == 0)
            _outgoing.Writer.TryWrite(GeminiLiveProtocol.BuildAudio(pcm));
    }

    /// <summary>Says the microphone is quiet for now (it was muted, or the answer is playing).</summary>
    public void SendAudioStreamEnd()
    {
        if (_closed == 0)
            _outgoing.Writer.TryWrite(GeminiLiveProtocol.BuildAudioStreamEnd());
    }

    /// <summary>Ends the session and closes the connection.</summary>
    public async ValueTask DisposeAsync()
    {
        Interlocked.Exchange(ref _closed, 1); // a deliberate end raises no Closed event
        _outgoing.Writer.TryComplete();
        await _lifetime.CancelAsync().ConfigureAwait(false);
        try
        {
            await _work.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException or ObjectDisposedException)
        {
            // Ending mid-flight is what cancelling does.
        }

        _socket.Dispose();
        _lifetime.Dispose();
    }

    private async Task SendQueuedAsync()
    {
        try
        {
            await foreach (var message in _outgoing.Reader.ReadAllAsync(_lifetime.Token).ConfigureAwait(false))
                await _socket.SendAsync(message, WebSocketMessageType.Text, true, _lifetime.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The receive loop sees the same failure and reports it.
        }
    }

    private async Task ReceiveAsync()
    {
        var buffer = new byte[32 * 1024];
        using var message = new MemoryStream();
        GeminiException? error = null;
        try
        {
            while (true)
            {
                var result = await _socket.ReceiveAsync(buffer.AsMemory(), _lifetime.Token).ConfigureAwait(false);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    error = FromClose(_socket.CloseStatus, _socket.CloseStatusDescription);
                    break;
                }

                message.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage)
                    continue;

                // The server answers in JSON whether the frame is marked text or binary.
                IReadOnlyList<GeminiLiveEvent> events;
                try
                {
                    events = GeminiLiveProtocol.Parse(message.GetBuffer().AsSpan(0, (int)message.Length));
                }
                catch (JsonException)
                {
                    events = [];
                }

                message.SetLength(0);
                foreach (var item in events)
                    Received?.Invoke(item);
            }
        }
        catch (OperationCanceledException)
        {
            return; // ended on purpose
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or ObjectDisposedException)
        {
            error = new GeminiException(GeminiErrorKind.Network, Loc.T("The connection to Gemini was lost."), ex) { Detail = ex.Message };
        }

        if (Interlocked.Exchange(ref _closed, 1) == 0)
        {
            _outgoing.Writer.TryComplete();
            Closed?.Invoke(error);
        }
    }

    /// <summary>The handshake was refused: say why in terms the user can act on.</summary>
    internal static GeminiException Refused(HttpStatusCode status, Exception inner)
    {
        var code = (int)status;
        var (kind, message) = code switch
        {
            401 or 403 => (GeminiErrorKind.InvalidKey, Loc.T("The Gemini API key was not accepted for voice. Check it in Settings.")),
            404 => (GeminiErrorKind.ModelNotFound, Loc.T("That voice model is not available.")),
            429 => (GeminiErrorKind.RateLimited, Loc.T("Your key's quota for voice is used up for now. Try again later.")),
            >= 500 => (GeminiErrorKind.Server, Loc.T("Gemini is having trouble at the moment. Try again shortly.")),
            0 => (GeminiErrorKind.Network, Loc.T("Could not reach Gemini. Check your internet connection.")),
            _ => (GeminiErrorKind.BadRequest, $"Gemini refused the voice connection ({code})."),
        };
        return new GeminiException(kind, message, inner) { Detail = code == 0 ? inner.Message : $"HTTP {code}" };
    }

    /// <summary>
    /// The server closed the connection. A normal close is the session reaching its time limit;
    /// anything else carries Google's reason, which is passed on.
    /// </summary>
    internal static GeminiException? FromClose(WebSocketCloseStatus? status, string? description)
    {
        if (status is null or WebSocketCloseStatus.NormalClosure)
            return null;

        var detail = string.IsNullOrWhiteSpace(description) ? status.ToString()! : description.Trim();
        var kind =
            detail.Contains("quota", StringComparison.OrdinalIgnoreCase) || detail.Contains("exhausted", StringComparison.OrdinalIgnoreCase)
                ? GeminiErrorKind.RateLimited
            : detail.Contains("API key", StringComparison.OrdinalIgnoreCase) || detail.Contains("permission", StringComparison.OrdinalIgnoreCase)
                ? GeminiErrorKind.InvalidKey
            : detail.Contains("not found", StringComparison.OrdinalIgnoreCase) || detail.Contains("not supported", StringComparison.OrdinalIgnoreCase)
                ? GeminiErrorKind.ModelNotFound
            : (int)status.Value >= 1011
                ? GeminiErrorKind.Server
                : GeminiErrorKind.BadRequest;
        var message = kind switch
        {
            GeminiErrorKind.RateLimited => Loc.T("Your key's quota for voice is used up for now. Try again later."),
            GeminiErrorKind.InvalidKey => Loc.T("The Gemini API key was not accepted for voice. Check it in Settings."),
            GeminiErrorKind.ModelNotFound => Loc.T("That voice model is not available."),
            GeminiErrorKind.Server => Loc.T("Gemini ended the voice session. Try again shortly."),
            _ => Loc.T("Gemini ended the voice session."),
        };
        return new GeminiException(kind, message) { Detail = detail.Length > 300 ? detail[..300] : detail };
    }
}
