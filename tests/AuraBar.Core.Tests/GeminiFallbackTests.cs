using AuraBar.Core.Models;
using AuraBar.Core.Services;
using Xunit;

namespace AuraBar.Core.Tests;

public class GeminiFallbackTests
{
    private static readonly string[] Available = ["flash-new-preview", "flash-b", "flash-a", "flash-lite"];
    private static readonly DateTimeOffset Now = new(2026, 10, 13, 14, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(GeminiErrorKind.Server, true)]
    [InlineData(GeminiErrorKind.Timeout, true)]
    [InlineData(GeminiErrorKind.RateLimited, true)]
    [InlineData(GeminiErrorKind.ModelNotFound, true)]
    [InlineData(GeminiErrorKind.InvalidKey, false)]
    [InlineData(GeminiErrorKind.Network, false)]
    public void Only_errors_another_model_could_avoid_cause_a_switch(GeminiErrorKind kind, bool expected) =>
        Assert.Equal(expected, GeminiModelFallback.ShouldSwitch(new GeminiException(kind, "x")));

    [Fact]
    public void Stable_models_stand_in_before_previews_and_the_failed_one_is_skipped()
    {
        Assert.Equal("flash-b", GeminiModelFallback.Next("flash-a", Available, ["flash-a"]));
        Assert.Equal("flash-lite", GeminiModelFallback.Next("flash-a", Available, ["flash-a", "flash-b"]));
        Assert.Equal("flash-new-preview", GeminiModelFallback.Next("flash-a", Available, ["flash-a", "flash-b", "flash-lite"]));
    }

    [Fact]
    public void The_chosen_model_gets_its_turn_when_the_stand_in_fails() =>
        Assert.Equal("flash-a", GeminiModelFallback.Next("flash-a", Available, ["flash-b"]));

    [Fact]
    public void It_gives_up_when_nothing_is_left_or_enough_was_tried()
    {
        Assert.Null(GeminiModelFallback.Next("flash-a", [], ["flash-a"]));
        Assert.Null(GeminiModelFallback.Next("flash-a", ["FLASH-A"], ["flash-a"]));
        Assert.Null(GeminiModelFallback.Next("flash-a", Available, ["flash-a", "flash-b", "flash-lite", "flash-new-preview"]));
        Assert.Equal(4, GeminiModelFallback.MaxAttempts);
    }

    [Fact]
    public void A_stand_in_is_used_for_a_while_and_then_the_chosen_model_is_tried_again()
    {
        var fallback = new GeminiModelFallback();
        Assert.Equal("flash-a", fallback.Start("flash-a", Now));

        fallback.Remember("flash-a", "flash-b", Now);
        Assert.Equal("flash-b", fallback.Start("flash-a", Now.AddMinutes(5)));

        // Using the stand-in again does not push the deadline out.
        fallback.Remember("flash-a", "flash-b", Now.AddMinutes(5));
        Assert.Equal("flash-a", fallback.Start("flash-a", Now + GeminiModelFallback.StickFor));
    }

    [Fact]
    public void The_chosen_model_answering_or_a_new_choice_ends_the_stand_in()
    {
        var fallback = new GeminiModelFallback();
        fallback.Remember("flash-a", "flash-b", Now);
        Assert.Equal("flash-lite", fallback.Start("flash-lite", Now.AddMinutes(1))); // changed in Settings

        fallback.Remember("flash-a", "flash-a", Now.AddMinutes(2));
        Assert.Equal("flash-a", fallback.Start("flash-a", Now.AddMinutes(3)));
    }

    [Theory]
    [InlineData(GeminiErrorKind.Server, "is busy")]
    [InlineData(GeminiErrorKind.RateLimited, "is over its quota")]
    [InlineData(GeminiErrorKind.ModelNotFound, "is not available")]
    [InlineData(GeminiErrorKind.Timeout, "is not responding")]
    public void The_note_says_why_the_chosen_model_was_left(GeminiErrorKind kind, string expected) =>
        Assert.Equal(expected, GeminiModelFallback.Reason(kind));

    // ── A model that does not answer ────────────────────────────────────────

    private static GeminiPrompt Prompt() =>
        new("test-key", "flash-a", [new ChatTurn(ChatTurn.User, "hi")], "", false);

    [Fact]
    public async Task A_model_that_never_starts_responding_times_out_instead_of_hanging()
    {
        var client = new GeminiClient(new HttpClient(new HangingHandler())) { FirstResponseTimeout = TimeSpan.FromMilliseconds(150) };

        var ex = await Assert.ThrowsAsync<GeminiException>(async () =>
        {
            await foreach (var _ in client.StreamAsync(Prompt()))
            {
            }
        });

        Assert.Equal(GeminiErrorKind.Timeout, ex.Kind);
        Assert.True(GeminiModelFallback.ShouldSwitch(ex));
        Assert.Contains("flash-a did not start responding", ex.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("test-key", ex.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_answer_that_goes_silent_times_out_and_keeps_what_arrived()
    {
        var client = new GeminiClient(new HttpClient(new StallingHandler())) { IdleTimeout = TimeSpan.FromMilliseconds(150) };
        var seen = new List<string>();

        var ex = await Assert.ThrowsAsync<GeminiException>(async () =>
        {
            await foreach (var item in client.StreamAsync(Prompt()))
            {
                if (item is GeminiStreamEvent.TextDelta delta)
                    seen.Add(delta.Text);
            }
        });

        Assert.Equal(GeminiErrorKind.Timeout, ex.Kind);
        Assert.Equal(["one"], seen);
    }

    [Fact]
    public async Task Stop_during_the_wait_is_a_cancellation_not_a_timeout()
    {
        using var cancel = new CancellationTokenSource(100);
        var client = new GeminiClient(new HttpClient(new HangingHandler()));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in client.StreamAsync(Prompt(), cancel.Token))
            {
            }
        });
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException();
        }
    }

    private sealed class StallingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StreamContent(new StallingStream()) });
    }

    /// <summary>Delivers one event, then nothing more — and never ends.</summary>
    private sealed class StallingStream : Stream
    {
        private byte[]? _first = System.Text.Encoding.UTF8.GetBytes("data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"one\"}]}}]}\n\n");

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_first is { } first)
            {
                _first = null;
                first.CopyTo(buffer);
                return first.Length;
            }

            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
