using System.Net;
using System.Text;
using AuraBar.Core.Models;
using AuraBar.Core.Services;

namespace AuraBar.Core.Tests;

public sealed class SecretProtectorTests
{
    [Fact]
    public void Protect_then_unprotect_round_trips_and_hides_the_secret()
    {
        const string key = "AIzaSy-test-key-0123456789_abcdefg";

        var cipher = SecretProtector.Protect(key);

        Assert.NotEqual(key, cipher);
        Assert.DoesNotContain(key, cipher, StringComparison.Ordinal);
        Assert.DoesNotContain("AIzaSy", Encoding.UTF8.GetString(Convert.FromBase64String(cipher)), StringComparison.Ordinal);
        Assert.Equal(key, SecretProtector.Unprotect(cipher));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not base64 !!")]
    [InlineData("QUJDREVGRw==")] // valid base64, but not something DPAPI produced
    public void Unreadable_values_unprotect_to_null(string? stored)
    {
        Assert.Null(SecretProtector.Unprotect(stored));
    }

    [Fact]
    public void Empty_secret_is_stored_as_empty()
    {
        Assert.Equal("", SecretProtector.Protect(""));
    }

    [Theory]
    [InlineData("AIzaSy-test-key-0123456789_abcd", "••••••••abcd")]
    [InlineData("short", "••••••••")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Mask_shows_only_the_last_four_characters(string? key, string expected)
    {
        Assert.Equal(expected, SecretProtector.Mask(key));
    }
}

public sealed class GeminiStreamTests
{
    // Shaped like real streamGenerateContent?alt=sse output.
    private const string TwoChunks =
        "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Hello\"}],\"role\":\"model\"},\"index\":0}]}\r\n\r\n"
        + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\", wor\"},{\"text\":\"ld!\"}],\"role\":\"model\"},\"finishReason\":\"STOP\",\"index\":0}],"
        + "\"usageMetadata\":{\"promptTokenCount\":4,\"candidatesTokenCount\":5,\"totalTokenCount\":9}}\r\n\r\n";

    [Fact]
    public async Task Text_arrives_chunk_by_chunk_and_ends_with_the_finish_reason()
    {
        var events = await ReadAsync(TwoChunks);

        Assert.Equal(["Hello", ", world!"], events.OfType<GeminiStreamEvent.TextDelta>().Select(e => e.Text));
        Assert.Equal("STOP", Assert.IsType<GeminiStreamEvent.Completed>(events[^1]).FinishReason);
        Assert.Empty(events.OfType<GeminiStreamEvent.Sources>());
    }

    [Fact]
    public async Task Lines_split_across_network_reads_are_reassembled()
    {
        // The worst case: the body arrives one byte at a time, splitting UTF-8 characters too.
        var body = TwoChunks.Replace("Hello", "नमस्ते ₹4000", StringComparison.Ordinal);

        var events = await ReadAsync(new TrickleStream(Encoding.UTF8.GetBytes(body)));

        Assert.Equal("नमस्ते ₹4000, world!", string.Concat(events.OfType<GeminiStreamEvent.TextDelta>().Select(e => e.Text)));
    }

    [Fact]
    public async Task Grounding_sources_are_collected_once_each()
    {
        const string body =
            "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"Answer\"}]}}]}\n\n"
            + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\".\"}]},\"finishReason\":\"STOP\",\"groundingMetadata\":{"
            + "\"webSearchQueries\":[\"q\"],\"groundingChunks\":["
            + "{\"web\":{\"uri\":\"https://www.amazon.in/x\",\"title\":\"amazon.in\"}},"
            + "{\"web\":{\"uri\":\"https://www.rtings.com/y\",\"title\":\"\"}},"
            + "{\"web\":{\"uri\":\"https://www.amazon.in/x\",\"title\":\"amazon.in\"}}]}}]}\n\n";

        var events = await ReadAsync(body);

        var sources = Assert.Single(events.OfType<GeminiStreamEvent.Sources>()).Items;
        Assert.Equal(2, sources.Count);
        Assert.Equal(new GeminiSource("amazon.in", "https://www.amazon.in/x"), sources[0]);
        Assert.Equal(new GeminiSource("www.rtings.com", "https://www.rtings.com/y"), sources[1]); // title falls back to the host
        Assert.IsType<GeminiStreamEvent.Completed>(events[^1]);
    }

    [Fact]
    public async Task Thought_parts_comments_and_unknown_lines_are_ignored()
    {
        const string body =
            ": keep-alive\n"
            + "event: message\n"
            + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"thinking…\",\"thought\":true},{\"text\":\"Visible\"}]}}]}\n\n"
            + "data: not json at all\n\n"
            + "data: {\"candidates\":[]}\n\n";

        var events = await ReadAsync(body);

        Assert.Equal("Visible", Assert.Single(events.OfType<GeminiStreamEvent.TextDelta>()).Text);
    }

    [Fact]
    public async Task A_final_event_without_a_trailing_blank_line_still_counts()
    {
        var events = await ReadAsync("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"tail\"}]},\"finishReason\":\"MAX_TOKENS\"}]}");

        Assert.Equal("tail", Assert.Single(events.OfType<GeminiStreamEvent.TextDelta>()).Text);
        Assert.Equal("MAX_TOKENS", Assert.IsType<GeminiStreamEvent.Completed>(events[^1]).FinishReason);
    }

    [Fact]
    public async Task An_error_inside_the_stream_is_raised()
    {
        const string body =
            "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"partial\"}]}}]}\n\n"
            + "data: {\"error\":{\"code\":429,\"message\":\"Resource has been exhausted\",\"status\":\"RESOURCE_EXHAUSTED\"}}\n\n";

        var ex = await Assert.ThrowsAsync<GeminiException>(() => ReadAsync(body));

        Assert.Equal(GeminiErrorKind.RateLimited, ex.Kind);
    }

    [Fact]
    public async Task A_blocked_prompt_is_raised()
    {
        var ex = await Assert.ThrowsAsync<GeminiException>(
            () => ReadAsync("data: {\"promptFeedback\":{\"blockReason\":\"SAFETY\"}}\n\n"));

        Assert.Equal(GeminiErrorKind.Blocked, ex.Kind);
    }

    internal static Task<List<GeminiStreamEvent>> ReadAsync(string body) =>
        ReadAsync(new MemoryStream(Encoding.UTF8.GetBytes(body)));

    private static async Task<List<GeminiStreamEvent>> ReadAsync(Stream stream)
    {
        var events = new List<GeminiStreamEvent>();
        await foreach (var item in GeminiClient.ReadEventsAsync(stream))
            events.Add(item);
        return events;
    }

    /// <summary>Hands out one byte per read, like the slowest possible network.</summary>
    private sealed class TrickleStream(byte[] data) : MemoryStream(data)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 1));

        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, 1)]);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 1)], cancellationToken);
    }
}

public sealed class GeminiClientTests
{
    private const string Key = "AIzaSy-secret-test-key";

    [Fact]
    public async Task Sends_the_key_in_a_header_and_never_in_the_url()
    {
        var handler = new FakeHandler(_ => Sse("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"ok\"}]},\"finishReason\":\"STOP\"}]}\n\n"));
        var client = new GeminiClient(new HttpClient(handler));

        var events = await CollectAsync(client, Prompt(search: false));

        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-3.6-flash:streamGenerateContent?alt=sse",
            request.Url);
        Assert.DoesNotContain(Key, request.Url, StringComparison.Ordinal);
        Assert.Equal(Key, request.ApiKeyHeader);
        Assert.Equal("ok", Assert.Single(events.OfType<GeminiStreamEvent.TextDelta>()).Text);
    }

    [Fact]
    public async Task Request_body_has_the_documented_shape()
    {
        var handler = new FakeHandler(_ => Sse(""));
        var client = new GeminiClient(new HttpClient(handler));

        await CollectAsync(client, Prompt(search: false));
        await CollectAsync(client, Prompt(search: true) with { SystemPrompt = "Answer in Hindi." });

        var plain = handler.Requests[0].Body;
        Assert.Contains("\"systemInstruction\":{\"parts\":[{\"text\":\"You are AuraBar Assistant. Be concise. Use Markdown.\"}]}", plain, StringComparison.Ordinal);
        Assert.Contains("\"contents\":[{\"role\":\"user\",\"parts\":[{\"text\":\"Hi\"}]},{\"role\":\"model\",\"parts\":[{\"text\":\"Hello!\"}]},{\"role\":\"user\",\"parts\":[{\"text\":\"Best keyboard?\"}]}]", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("tools", plain, StringComparison.Ordinal);
        Assert.DoesNotContain(Key, plain, StringComparison.Ordinal);

        var grounded = handler.Requests[1].Body;
        Assert.Contains("\"tools\":[{\"googleSearch\":{}}]", grounded, StringComparison.Ordinal);
        Assert.Contains("Answer in Hindi.", grounded, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(400, "{\"error\":{\"code\":400,\"message\":\"API key not valid. Please pass a valid API key.\",\"status\":\"INVALID_ARGUMENT\"}}", GeminiErrorKind.InvalidKey)]
    [InlineData(401, "", GeminiErrorKind.InvalidKey)]
    [InlineData(403, "{\"error\":{\"code\":403,\"message\":\"Permission denied\",\"status\":\"PERMISSION_DENIED\"}}", GeminiErrorKind.InvalidKey)]
    [InlineData(404, "{\"error\":{\"code\":404,\"message\":\"models/nope is not found\",\"status\":\"NOT_FOUND\"}}", GeminiErrorKind.ModelNotFound)]
    [InlineData(429, "{\"error\":{\"code\":429,\"message\":\"quota\",\"status\":\"RESOURCE_EXHAUSTED\"}}", GeminiErrorKind.RateLimited)]
    [InlineData(400, "{\"error\":{\"code\":400,\"message\":\"Invalid JSON payload\",\"status\":\"INVALID_ARGUMENT\"}}", GeminiErrorKind.BadRequest)]
    [InlineData(400, "<html>proxy error</html>", GeminiErrorKind.BadRequest)]
    public async Task Http_errors_become_actionable_errors(int status, string body, GeminiErrorKind expected)
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) });
        var client = new GeminiClient(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<GeminiException>(() => CollectAsync(client, Prompt(search: false)));

        Assert.Equal(expected, ex.Kind);
        Assert.DoesNotContain(Key, ex.Message, StringComparison.Ordinal);
        Assert.Single(handler.Requests); // client errors are not retried
    }

    [Theory]
    // Shaped like Google's real 429 bodies.
    [InlineData("You exceeded your current quota, please check your plan and billing details. * Quota exceeded for metric: generativelanguage.googleapis.com/generate_content_free_tier_requests, limit: 0, model: gemini-3.6-flash", true, "no free quota")]
    [InlineData("You exceeded your current quota. Quota exceeded for metric: generate_content_paid_tier_input_token_count, limit: 250000. Please retry in 31s.", false, "used up for now")]
    [InlineData("Resource has been exhausted (e.g. check quota).", false, "used up for now")]
    [InlineData("The service is currently overloaded.", false, "Too many requests")]
    public async Task A_429_explains_whether_waiting_will_help(string googleMessage, bool quotaZero, string expectedAdvice)
    {
        var body = "{\"error\":{\"code\":429,\"message\":\"" + googleMessage + " For more information on this error, head to: https://ai.google.dev/gemini-api/docs/rate-limits.\",\"status\":\"RESOURCE_EXHAUSTED\"}}";
        var handler = new FakeHandler(_ => new HttpResponseMessage((HttpStatusCode)429) { Content = new StringContent(body) });
        var client = new GeminiClient(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<GeminiException>(() => CollectAsync(client, Prompt(search: false)));

        Assert.Equal(GeminiErrorKind.RateLimited, ex.Kind);
        Assert.Equal(quotaZero, ex.IsQuotaZero);
        Assert.Contains(expectedAdvice, ex.Message, StringComparison.Ordinal);
        Assert.Equal(googleMessage, ex.Detail); // Google's explanation, without the trailing link
        Assert.DoesNotContain(Key, ex.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_error_is_retried_once()
    {
        var calls = 0;
        var handler = new FakeHandler(_ => ++calls == 1
            ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{}") }
            : Sse("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"second try\"}]}}]}\n\n"));
        var client = new GeminiClient(new HttpClient(handler));

        var events = await CollectAsync(client, Prompt(search: false));

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal("second try", Assert.Single(events.OfType<GeminiStreamEvent.TextDelta>()).Text);
    }

    [Fact]
    public async Task Two_server_errors_in_a_row_are_reported()
    {
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("") });
        var client = new GeminiClient(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<GeminiException>(() => CollectAsync(client, Prompt(search: false)));

        Assert.Equal(GeminiErrorKind.Server, ex.Kind);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Being_offline_is_reported_as_a_network_error()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("No such host is known."));
        var client = new GeminiClient(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<GeminiException>(() => CollectAsync(client, Prompt(search: false)));

        Assert.Equal(GeminiErrorKind.Network, ex.Kind);
    }

    [Fact]
    public async Task A_missing_key_fails_before_any_request()
    {
        var handler = new FakeHandler(_ => Sse(""));
        var client = new GeminiClient(new HttpClient(handler));

        var ex = await Assert.ThrowsAsync<GeminiException>(() => CollectAsync(client, Prompt(search: false) with { ApiKey = " " }));

        Assert.Equal(GeminiErrorKind.InvalidKey, ex.Kind);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Stop_cancels_the_stream()
    {
        using var cancel = new CancellationTokenSource();
        var handler = new FakeHandler(_ => Sse(
            "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"one\"}]}}]}\n\n"
            + "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"two\"}]}}]}\n\n"));
        var client = new GeminiClient(new HttpClient(handler));
        var seen = new List<string>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var item in client.StreamAsync(Prompt(search: false), cancel.Token))
            {
                if (item is GeminiStreamEvent.TextDelta delta)
                    seen.Add(delta.Text);
                await cancel.CancelAsync();
            }
        });

        Assert.Equal(["one"], seen);
    }

    [Fact]
    public async Task Lists_only_chat_capable_flash_models()
    {
        const string body = """
            { "models": [
              { "name": "models/gemini-3.8-flash", "supportedGenerationMethods": ["generateContent", "countTokens"] },
              { "name": "models/gemini-3.6-flash", "supportedGenerationMethods": ["generateContent"] },
              { "name": "models/gemini-3.8-flash-tts", "supportedGenerationMethods": ["generateContent"] },
              { "name": "models/gemini-3.1-flash-image", "supportedGenerationMethods": ["generateContent"] },
              { "name": "models/gemini-3.1-flash-live-preview", "supportedGenerationMethods": ["bidiGenerateContent"] },
              { "name": "models/gemini-3.8-pro", "supportedGenerationMethods": ["generateContent"] },
              { "name": "models/gemini-embedding-flash", "supportedGenerationMethods": ["embedContent"] },
              { "name": "models/gemini-3.5-flash-lite" }
            ] }
            """;
        var handler = new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        var client = new GeminiClient(new HttpClient(handler));

        var models = await client.ListFlashModelsAsync(Key);

        Assert.Equal(["gemini-3.8-flash", "gemini-3.6-flash", "gemini-3.5-flash-lite"], models);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal(Key, request.ApiKeyHeader);
        Assert.DoesNotContain(Key, request.Url, StringComparison.Ordinal);
    }

    [Fact]
    public void History_keeps_the_latest_turns_and_starts_with_the_user()
    {
        var turns = Enumerable.Range(0, 30)
            .Select(i => new ChatTurn(i % 2 == 0 ? ChatTurn.User : ChatTurn.Model, $"m{i}"))
            .ToList();

        var kept = GeminiClient.TrimHistory(turns);

        Assert.Equal(GeminiClient.MaxTurns, kept.Count);
        Assert.Equal(ChatTurn.User, kept[0].Role);
        Assert.Equal("m10", kept[0].Text);
        Assert.Equal("m29", kept[^1].Text);

        // An odd cut would start on a model turn; that one is dropped.
        var odd = GeminiClient.TrimHistory([.. turns, new ChatTurn(ChatTurn.User, "m30")]);
        Assert.Equal("m12", odd[0].Text);
        Assert.Equal(ChatTurn.User, odd[0].Role);

        // Empty messages (an answer that failed) are not sent.
        Assert.Equal(["a"], GeminiClient.TrimHistory([new(ChatTurn.User, "a"), new(ChatTurn.Model, " ")]).Select(t => t.Text));
    }

    private static GeminiPrompt Prompt(bool search) => new(
        Key,
        "gemini-3.6-flash",
        [new(ChatTurn.User, "Hi"), new(ChatTurn.Model, "Hello!"), new(ChatTurn.User, "Best keyboard?")],
        "",
        search);

    private static HttpResponseMessage Sse(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "text/event-stream"),
    };

    private static async Task<List<GeminiStreamEvent>> CollectAsync(GeminiClient client, GeminiPrompt prompt)
    {
        var events = new List<GeminiStreamEvent>();
        await foreach (var item in client.StreamAsync(prompt))
            events.Add(item);
        return events;
    }

    private sealed record Recorded(HttpMethod Method, string Url, string? ApiKeyHeader, string Body);

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Recorded> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new Recorded(
                request.Method,
                request.RequestUri!.ToString(),
                request.Headers.TryGetValues("x-goog-api-key", out var values) ? values.Single() : null,
                body));
            return respond(request);
        }
    }
}
