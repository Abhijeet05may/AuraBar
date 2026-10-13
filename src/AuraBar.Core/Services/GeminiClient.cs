using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using AuraBar.Core.Json;
using AuraBar.Core.Models;

namespace AuraBar.Core.Services;

/// <summary>
/// Talks to the Gemini REST API with a plain <see cref="HttpClient"/> — no SDK. The API key travels
/// in the <c>x-goog-api-key</c> header only (never in the URL, where it could end up in logs),
/// and neither the key nor message bodies are ever logged.
/// </summary>
public sealed class GeminiClient(HttpClient http)
{
    /// <summary>Used when the user has not written their own system prompt.</summary>
    public const string DefaultSystemPrompt = "You are AuraBar Assistant. Be concise. Use Markdown.";

    /// <summary>How many of the latest messages are sent as context.</summary>
    public const int MaxTurns = 20;

    private const string BaseUrl = "https://generativelanguage.googleapis.com/v1beta/";
    private const string KeyHeader = "x-goog-api-key";
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(700);

    /// <summary>How long a model may take to start responding before the call fails as a timeout.</summary>
    public TimeSpan FirstResponseTimeout { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>How long an answer under way may stay silent before the call fails as a timeout.</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(90);

    /// <summary>
    /// A shared <see cref="HttpClient"/> for the app: pooled connections are recycled every five
    /// minutes so DNS changes are picked up, and nothing is kept alive beyond that.
    /// </summary>
    public static HttpClient CreateHttpClient() => new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AutomaticDecompression = System.Net.DecompressionMethods.All,
    })
    {
        Timeout = TimeSpan.FromSeconds(60),
    };

    /// <summary>
    /// Sends the conversation and yields the answer as it streams in. Stop by cancelling
    /// <paramref name="cancellationToken"/> — the HTTP stream is closed at once.
    /// </summary>
    /// <exception cref="GeminiException">The call failed; the message can be shown to the user.</exception>
    public async IAsyncEnumerable<GeminiStreamEvent> StreamAsync(
        GeminiPrompt prompt, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var url = $"{BaseUrl}models/{Uri.EscapeDataString(prompt.Model.Trim())}:streamGenerateContent?alt=sse";
        var body = JsonSerializer.SerializeToUtf8Bytes(BuildRequest(prompt), GeminiJsonContext.Default.GeminiRequest);

        using var response = await SendAsync(
            () =>
            {
                var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(body) };
                request.Content.Headers.ContentType = new("application/json");
                return request;
            },
            prompt.ApiKey,
            cancellationToken,
            prompt.Model).ConfigureAwait(false);

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            // The silence allowance starts over with every piece of the answer.
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var events = ReadEventsAsync(stream, idle.Token).GetAsyncEnumerator(idle.Token);
            await using (events.ConfigureAwait(false))
            {
                while (true)
                {
                    idle.CancelAfter(IdleTimeout);
                    try
                    {
                        if (!await events.MoveNextAsync().ConfigureAwait(false))
                            break;
                    }
                    catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        throw TimedOut(prompt.Model, "stopped answering", IdleTimeout, ex);
                    }
                    catch (Exception ex) when (ex is IOException or HttpRequestException)
                    {
                        throw new GeminiException(GeminiErrorKind.Network, Loc.T("The connection to Gemini was lost. Try again."), ex) { Detail = ex.Message };
                    }

                    yield return events.Current;
                }
            }
        }
    }

    private static GeminiException TimedOut(string model, string what, TimeSpan after, Exception inner) =>
        new(GeminiErrorKind.Timeout, Loc.T("Gemini took too long to respond. Try again, or choose another model in Settings."), inner)
        {
            Detail = $"{model.Trim()} {what} (waited {after.TotalSeconds:0} s).",
        };

    /// <summary>
    /// Lists the chat-capable Flash model ids this key may use, newest first as the API returns
    /// them. Doubles as the "Test key" check.
    /// </summary>
    /// <exception cref="GeminiException">The key was rejected or the service could not be reached.</exception>
    public async Task<IReadOnlyList<string>> ListFlashModelsAsync(string apiKey, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}models?pageSize=200"), apiKey, cancellationToken)
            .ConfigureAwait(false);

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var list = await JsonSerializer.DeserializeAsync(stream, GeminiJsonContext.Default.GeminiModelList, cancellationToken)
                .ConfigureAwait(false);
            return [.. (list?.Models ?? [])
                .Where(IsChatFlashModel)
                .Select(m => m.Name!["models/".Length..])
                .Distinct(StringComparer.OrdinalIgnoreCase)];
        }
    }

    /// <summary>
    /// Lists the model ids this key may hold a voice conversation with (the Live API), in the
    /// order the API returns them.
    /// </summary>
    /// <exception cref="GeminiException">The key was rejected or the service could not be reached.</exception>
    public async Task<IReadOnlyList<string>> ListLiveModelsAsync(string apiKey, CancellationToken cancellationToken = default)
    {
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Get, $"{BaseUrl}models?pageSize=200"), apiKey, cancellationToken)
            .ConfigureAwait(false);

        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var list = await JsonSerializer.DeserializeAsync(stream, GeminiJsonContext.Default.GeminiModelList, cancellationToken)
                .ConfigureAwait(false);
            return [.. (list?.Models ?? [])
                .Where(m => m.Name?.StartsWith("models/", StringComparison.Ordinal) == true
                    && m.SupportedGenerationMethods?.Contains("bidiGenerateContent", StringComparer.OrdinalIgnoreCase) == true)
                .Select(m => m.Name!["models/".Length..])
                .Distinct(StringComparer.OrdinalIgnoreCase)];
        }
    }

    /// <summary>The request body for <paramref name="prompt"/>.</summary>
    internal static GeminiRequest BuildRequest(GeminiPrompt prompt)
    {
        var system = string.IsNullOrWhiteSpace(prompt.SystemPrompt) ? DefaultSystemPrompt : prompt.SystemPrompt.Trim();
        return new GeminiRequest
        {
            SystemInstruction = new GeminiContent { Parts = [new GeminiPart { Text = system }] },
            Contents = [.. TrimHistory(prompt.Turns).Select(t => new GeminiContent { Role = t.Role, Parts = [new GeminiPart { Text = t.Text }] })],
            Tools = prompt.UseSearch ? [new GeminiTool { GoogleSearch = new GeminiGoogleSearch() }] : null,
        };
    }

    /// <summary>
    /// Keeps the latest <see cref="MaxTurns"/> non-empty messages, starting at a user message
    /// (the API rejects a conversation that opens with the model).
    /// </summary>
    public static IReadOnlyList<ChatTurn> TrimHistory(IReadOnlyList<ChatTurn> turns)
    {
        var kept = turns.Where(t => !string.IsNullOrWhiteSpace(t.Text)).TakeLast(MaxTurns).ToList();
        var firstUser = kept.FindIndex(t => t.Role == ChatTurn.User);
        return firstUser <= 0 ? kept : kept[firstUser..];
    }

    /// <summary>
    /// Parses a <c>text/event-stream</c> body: <c>data: {json}</c> lines separated by blank lines,
    /// read line by line as they arrive. Ends with <see cref="GeminiStreamEvent.Completed"/>.
    /// </summary>
    public static async IAsyncEnumerable<GeminiStreamEvent> ReadEventsAsync(
        Stream stream, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var data = new StringBuilder();
        var sources = new List<GeminiSource>();
        string? finishReason = null;

        while (true)
        {
            // Checked on every line: data that is already buffered is read without waiting, and
            // Stop must still take effect immediately.
            cancellationToken.ThrowIfCancellationRequested();
            var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is { Length: > 0 })
            {
                // Lines starting with ':' are comments; other fields (event, id, retry) are not used.
                if (line.StartsWith("data:", StringComparison.Ordinal))
                {
                    if (data.Length > 0)
                        data.Append('\n');
                    data.Append(line.AsSpan(5).TrimStart(' '));
                }

                continue;
            }

            // A blank line (or the end of the stream) ends one event.
            if (data.Length > 0)
            {
                var text = Interpret(data.ToString(), sources, ref finishReason);
                data.Clear();
                if (text.Length > 0)
                    yield return new GeminiStreamEvent.TextDelta(text);
            }

            if (line is null)
                break;
        }

        if (sources.Count > 0)
            yield return new GeminiStreamEvent.Sources(sources);
        yield return new GeminiStreamEvent.Completed(finishReason);
    }

    /// <summary>Reads one event's JSON: returns its visible text and collects sources and the finish reason.</summary>
    private static string Interpret(string json, List<GeminiSource> sources, ref string? finishReason)
    {
        GeminiChunk? chunk;
        try
        {
            chunk = JsonSerializer.Deserialize(json, GeminiJsonContext.Default.GeminiChunk);
        }
        catch (JsonException)
        {
            return ""; // not something we understand; keep reading
        }

        if (chunk?.Error is { } error)
            throw GeminiException.FromResponse(error.Code, json);
        if (chunk?.PromptFeedback?.BlockReason is { Length: > 0 } blocked)
            throw new GeminiException(GeminiErrorKind.Blocked, $"The request was blocked ({blocked.ToLowerInvariant()}).");
        if (chunk?.Candidates is not [var candidate, ..])
            return "";

        finishReason = candidate.FinishReason ?? finishReason;
        foreach (var grounding in candidate.GroundingMetadata?.GroundingChunks ?? [])
        {
            if (grounding.Web is { Uri: { Length: > 0 } uri } web && sources.All(s => s.Uri != uri))
                sources.Add(new GeminiSource(string.IsNullOrWhiteSpace(web.Title) ? HostOf(uri) : web.Title!, uri));
        }

        var text = new StringBuilder();
        foreach (var part in candidate.Content?.Parts ?? [])
        {
            if (part.Thought != true && part.Text is { Length: > 0 } piece)
                text.Append(piece);
        }

        return text.ToString();
    }

    private async Task<HttpResponseMessage> SendAsync(
        Func<HttpRequestMessage> createRequest, string apiKey, CancellationToken cancellationToken, string modelOrTarget = "Gemini")
    {
        if (string.IsNullOrWhiteSpace(apiKey))
            throw new GeminiException(GeminiErrorKind.InvalidKey, Loc.T("Add your Gemini API key in Settings."));

        for (var attempt = 0; ; attempt++)
        {
            HttpResponseMessage response;
            using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            wait.CancelAfter(FirstResponseTimeout);
            try
            {
                using var request = createRequest();
                request.Headers.TryAddWithoutValidation(KeyHeader, apiKey.Trim());
                // Return as soon as the headers are in, so the body can be read as it streams.
                response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, wait.Token)
                    .ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new GeminiException(GeminiErrorKind.Network, Loc.T("Could not reach Gemini. Check your internet connection."), ex) { Detail = ex.Message };
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                throw TimedOut(modelOrTarget, "did not start responding", FirstResponseTimeout, ex);
            }

            if (response.IsSuccessStatusCode)
                return response;

            var status = (int)response.StatusCode;
            var body = await ReadErrorBodyAsync(response, cancellationToken).ConfigureAwait(false);
            response.Dispose();

            // A server-side hiccup is retried once; everything else is the caller's to show.
            if (status >= 500 && attempt == 0)
            {
                await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
                continue;
            }

            throw GeminiException.FromResponse(status, body);
        }
    }

    private static async Task<string> ReadErrorBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            return body.Length > 16_384 ? body[..16_384] : body;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException)
        {
            return "";
        }
    }

    private static bool IsChatFlashModel(GeminiModelInfo model)
    {
        if (model.Name is not { } name || !name.StartsWith("models/", StringComparison.Ordinal))
            return false;
        if (!name.Contains("flash", StringComparison.OrdinalIgnoreCase))
            return false;
        // Speech, image, live and embedding variants cannot hold a text chat.
        foreach (var other in (string[])["tts", "image", "live", "audio", "embedding"])
        {
            if (name.Contains(other, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return model.SupportedGenerationMethods is null
            || model.SupportedGenerationMethods.Contains("generateContent", StringComparer.OrdinalIgnoreCase);
    }

    private static string HostOf(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var parsed) ? parsed.Host : uri;
}
