using System.Text;
using System.Text.Json;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using Xunit;

namespace AuraBar.Core.Tests;

public class GeminiLiveTests
{
    private static IReadOnlyList<GeminiLiveEvent> Parse(string json) => GeminiLiveProtocol.Parse(Encoding.UTF8.GetBytes(json));

    [Fact]
    public void Setup_names_the_model_asks_for_speech_and_for_both_transcripts()
    {
        using var json = JsonDocument.Parse(GeminiLiveProtocol.BuildSetup(" gemini-live-x ", "Be brief.", "Kore"));
        var setup = json.RootElement.GetProperty("setup");

        Assert.Equal("models/gemini-live-x", setup.GetProperty("model").GetString());
        Assert.Equal("AUDIO", setup.GetProperty("generationConfig").GetProperty("responseModalities")[0].GetString());
        Assert.Equal("Kore", setup.GetProperty("generationConfig").GetProperty("speechConfig").GetProperty("voiceConfig")
            .GetProperty("prebuiltVoiceConfig").GetProperty("voiceName").GetString());
        Assert.Equal("Be brief.", setup.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString());
        Assert.Equal(JsonValueKind.Object, setup.GetProperty("inputAudioTranscription").ValueKind);
        Assert.Equal(JsonValueKind.Object, setup.GetProperty("outputAudioTranscription").ValueKind);
    }

    [Fact]
    public void Setup_leaves_out_the_voice_and_the_prompt_when_none_is_chosen()
    {
        using var json = JsonDocument.Parse(GeminiLiveProtocol.BuildSetup("m", " ", ""));
        var setup = json.RootElement.GetProperty("setup");

        Assert.False(setup.GetProperty("generationConfig").TryGetProperty("speechConfig", out _));
        Assert.False(setup.TryGetProperty("systemInstruction", out _));
    }

    [Fact]
    public void Microphone_audio_is_sent_as_base64_pcm_at_16_kHz()
    {
        byte[] pcm = [1, 2, 3, 4];
        using var json = JsonDocument.Parse(GeminiLiveProtocol.BuildAudio(pcm));
        var audio = json.RootElement.GetProperty("realtimeInput").GetProperty("audio");

        Assert.Equal("audio/pcm;rate=16000", audio.GetProperty("mimeType").GetString());
        Assert.Equal(pcm, audio.GetProperty("data").GetBytesFromBase64());
    }

    [Fact]
    public void Going_quiet_is_said_with_audioStreamEnd()
    {
        using var end = JsonDocument.Parse(GeminiLiveProtocol.BuildAudioStreamEnd());
        Assert.True(end.RootElement.GetProperty("realtimeInput").GetProperty("audioStreamEnd").GetBoolean());
    }

    [Fact]
    public void Server_messages_become_events_in_the_order_they_matter()
    {
        Assert.IsType<GeminiLiveEvent.Ready>(Assert.Single(Parse("""{"setupComplete":{}}""")));
        Assert.IsType<GeminiLiveEvent.GoingAway>(Assert.Single(Parse("""{"goAway":{"timeLeft":"10s"}}""")));

        var events = Parse("""
            {"serverContent":{
              "inputTranscription":{"text":"what time"},
              "outputTranscription":{"text":"It is"},
              "modelTurn":{"parts":[{"inlineData":{"mimeType":"audio/pcm;rate=24000","data":"AQIDBA=="}},{"text":"ignored"}]},
              "turnComplete":true},
             "usageMetadata":{"totalTokenCount":12}}
            """);

        Assert.Collection(
            events,
            e => Assert.Equal("what time", Assert.IsType<GeminiLiveEvent.Heard>(e).Text),
            e => Assert.Equal("It is", Assert.IsType<GeminiLiveEvent.Said>(e).Text),
            e => Assert.Equal([1, 2, 3, 4], Assert.IsType<GeminiLiveEvent.Audio>(e).Pcm),
            e => Assert.IsType<GeminiLiveEvent.TurnComplete>(e));
    }

    [Fact]
    public void An_interruption_comes_before_anything_else_in_its_message() =>
        Assert.IsType<GeminiLiveEvent.Interrupted>(Parse("""{"serverContent":{"interrupted":true,"outputTranscription":{"text":"x"}}}""")[0]);

    [Theory]
    [InlineData("""{"somethingNew":{"a":1}}""")]
    [InlineData("""{"serverContent":{"modelTurn":{"parts":[{"inlineData":{"data":"not base64!"}}]}}}""")]
    [InlineData("""{"serverContent":"odd"}""")]
    [InlineData("[]")]
    public void Unknown_or_odd_messages_are_ignored(string json) => Assert.Empty(Parse(json));

    [Fact]
    public void Stereo_float_at_48_kHz_becomes_mono_16_bit_at_16_kHz_without_gaps_between_buffers()
    {
        // 48 frames of stereo float: left 0.5, right -0.25 → mono 0.125.
        var source = new byte[48 * 8];
        for (var frame = 0; frame < 48; frame++)
        {
            BitConverter.TryWriteBytes(source.AsSpan(frame * 8, 4), 0.5f);
            BitConverter.TryWriteBytes(source.AsSpan(frame * 8 + 4, 4), -0.25f);
        }

        var position = 0.0;
        var first = VoicePcm.ToMono16(source, 48000, 2, 32, true, 16000, ref position);

        Assert.Equal(16 * 2, first.Length);          // a third of the frames
        Assert.Equal(4096, BitConverter.ToInt16(first, 0));
        Assert.Equal(0, position, 9);                // 48 is a whole number of steps

        var second = VoicePcm.ToMono16(source.AsSpan(0, 50 * 4), 48000, 2, 32, true, 16000, ref position);

        Assert.Equal(9 * 2, second.Length);          // 25 frames: 0, 3 … 24
        Assert.Equal(2.0, position, 9);              // the next sample is two frames into the next buffer
    }

    [Fact]
    public void Sixteen_bit_mono_at_the_same_rate_passes_through_and_bad_formats_give_nothing()
    {
        byte[] pcm = [0x10, 0x00, 0xF0, 0xFF];
        var position = 0.0;

        Assert.Equal(pcm, VoicePcm.ToMono16(pcm, 16000, 1, 16, false, 16000, ref position));
        Assert.Empty(VoicePcm.ToMono16(pcm, 16000, 1, 24, false, 16000, ref position));
        Assert.Empty(VoicePcm.ToMono16([], 48000, 2, 16, false, 16000, ref position));
    }

    [Fact]
    public void Level_is_zero_for_silence_and_full_for_loud_speech()
    {
        var loud = new byte[200];
        for (var i = 0; i < 100; i++)
            BitConverter.TryWriteBytes(loud.AsSpan(i * 2, 2), (short)(i % 2 == 0 ? 20000 : -20000));

        Assert.Equal(0, VoicePcm.Level(new byte[200]));
        Assert.Equal(0, VoicePcm.Level([]));
        Assert.Equal(1, VoicePcm.Level(loud));
    }

    [Theory]
    [InlineData(401, GeminiErrorKind.InvalidKey)]
    [InlineData(403, GeminiErrorKind.InvalidKey)]
    [InlineData(404, GeminiErrorKind.ModelNotFound)]
    [InlineData(429, GeminiErrorKind.RateLimited)]
    [InlineData(503, GeminiErrorKind.Server)]
    [InlineData(0, GeminiErrorKind.Network)]
    public void A_refused_connection_says_what_to_do(int status, GeminiErrorKind expected) =>
        Assert.Equal(expected, GeminiLiveSession.Refused((System.Net.HttpStatusCode)status, new InvalidOperationException("x")).Kind);

    [Theory]
    [InlineData(1000, "", null)]
    [InlineData(1011, "You exceeded your current quota", GeminiErrorKind.RateLimited)]
    [InlineData(1007, "API key not valid. Please pass a valid API key.", GeminiErrorKind.InvalidKey)]
    [InlineData(1008, "models/x is not found for API version v1beta, or is not supported for bidiGenerateContent", GeminiErrorKind.ModelNotFound)]
    [InlineData(1011, "Internal error occurred.", GeminiErrorKind.Server)]
    [InlineData(1007, "Invalid JSON payload", GeminiErrorKind.BadRequest)]
    public void A_close_from_the_server_is_classified_by_its_reason(int status, string reason, GeminiErrorKind? expected)
    {
        var error = GeminiLiveSession.FromClose((System.Net.WebSockets.WebSocketCloseStatus)status, reason);

        Assert.Equal(expected, error?.Kind);
        if (error is not null && reason.Length > 0)
            Assert.Equal(reason, error.Detail);
    }
}
