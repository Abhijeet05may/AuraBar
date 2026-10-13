using System.Buffers;
using System.Text.Json;

namespace AuraBar.Core.Services;

/// <summary>One thing the Live API said. Transcripts are never logged.</summary>
public abstract record GeminiLiveEvent
{
    /// <summary>The session is set up; audio may be sent now.</summary>
    public sealed record Ready : GeminiLiveEvent;

    /// <summary>A piece of the spoken answer: 16-bit mono PCM at <see cref="GeminiLiveProtocol.OutputSampleRate"/>.</summary>
    public sealed record Audio(byte[] Pcm) : GeminiLiveEvent;

    /// <summary>More of what the user said, as text.</summary>
    public sealed record Heard(string Text) : GeminiLiveEvent;

    /// <summary>More of what the model is saying, as text.</summary>
    public sealed record Said(string Text) : GeminiLiveEvent;

    /// <summary>The user spoke over the answer: what is still queued to play must be dropped.</summary>
    public sealed record Interrupted : GeminiLiveEvent;

    /// <summary>The model finished its turn.</summary>
    public sealed record TurnComplete : GeminiLiveEvent;

    /// <summary>The server will close the connection soon.</summary>
    public sealed record GoingAway : GeminiLiveEvent;
}

/// <summary>
/// The JSON of the Gemini Live API (a WebSocket: <c>BidiGenerateContent</c>), as documented at
/// https://ai.google.dev/api/live — written and read by hand, since only a handful of fields are used.
/// </summary>
public static class GeminiLiveProtocol
{
    /// <summary>The WebSocket endpoint. The key travels in a header, never in this URL.</summary>
    public const string Endpoint =
        "wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent";

    /// <summary>What the microphone must be converted to: 16-bit mono PCM at this rate.</summary>
    public const int InputSampleRate = 16000;

    /// <summary>What comes back: 16-bit mono PCM at this rate.</summary>
    public const int OutputSampleRate = 24000;

    private static readonly byte[] StreamEnd = """{"realtimeInput":{"audioStreamEnd":true}}"""u8.ToArray();

    /// <summary>
    /// The first message of a session: which model, that it answers in speech, and that both
    /// sides are transcribed so the conversation can be shown as text.
    /// </summary>
    public static byte[] BuildSetup(string model, string systemPrompt, string voice)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteStartObject("setup");
            json.WriteString("model", "models/" + model.Trim());

            json.WriteStartObject("generationConfig");
            json.WriteStartArray("responseModalities");
            json.WriteStringValue("AUDIO");
            json.WriteEndArray();
            if (!string.IsNullOrWhiteSpace(voice))
            {
                json.WriteStartObject("speechConfig");
                json.WriteStartObject("voiceConfig");
                json.WriteStartObject("prebuiltVoiceConfig");
                json.WriteString("voiceName", voice.Trim());
                json.WriteEndObject();
                json.WriteEndObject();
                json.WriteEndObject();
            }

            json.WriteEndObject();

            if (!string.IsNullOrWhiteSpace(systemPrompt))
            {
                json.WriteStartObject("systemInstruction");
                json.WriteStartArray("parts");
                json.WriteStartObject();
                json.WriteString("text", systemPrompt.Trim());
                json.WriteEndObject();
                json.WriteEndArray();
                json.WriteEndObject();
            }

            json.WriteStartObject("inputAudioTranscription");
            json.WriteEndObject();
            json.WriteStartObject("outputAudioTranscription");
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>A piece of microphone audio (16-bit mono PCM at <see cref="InputSampleRate"/>).</summary>
    public static byte[] BuildAudio(ReadOnlySpan<byte> pcm)
    {
        var buffer = new ArrayBufferWriter<byte>(pcm.Length * 4 / 3 + 96);
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteStartObject("realtimeInput");
            json.WriteStartObject("audio");
            json.WriteBase64String("data", pcm);
            json.WriteString("mimeType", "audio/pcm;rate=16000");
            json.WriteEndObject();
            json.WriteEndObject();
            json.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Tells the server the microphone has gone quiet for now, so it answers what it has.</summary>
    public static byte[] BuildAudioStreamEnd() => StreamEnd;

    /// <summary>
    /// Reads one server message. Unknown messages and fields are ignored, so new ones do not
    /// break the conversation.
    /// </summary>
    /// <exception cref="JsonException">The message is not JSON.</exception>
    public static IReadOnlyList<GeminiLiveEvent> Parse(ReadOnlySpan<byte> message)
    {
        var events = new List<GeminiLiveEvent>();
        var reader = new Utf8JsonReader(message);
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return events;

        if (root.TryGetProperty("setupComplete", out _))
            events.Add(new GeminiLiveEvent.Ready());
        if (root.TryGetProperty("goAway", out _))
            events.Add(new GeminiLiveEvent.GoingAway());

        if (!root.TryGetProperty("serverContent", out var content) || content.ValueKind != JsonValueKind.Object)
            return events;

        if (IsTrue(content, "interrupted"))
            events.Add(new GeminiLiveEvent.Interrupted());
        if (Text(content, "inputTranscription") is { Length: > 0 } heard)
            events.Add(new GeminiLiveEvent.Heard(heard));
        if (Text(content, "outputTranscription") is { Length: > 0 } said)
            events.Add(new GeminiLiveEvent.Said(said));

        if (content.TryGetProperty("modelTurn", out var turn)
            && turn.ValueKind == JsonValueKind.Object
            && turn.TryGetProperty("parts", out var parts)
            && parts.ValueKind == JsonValueKind.Array)
        {
            foreach (var part in parts.EnumerateArray())
            {
                if (part.ValueKind == JsonValueKind.Object
                    && part.TryGetProperty("inlineData", out var inline)
                    && inline.ValueKind == JsonValueKind.Object
                    && inline.TryGetProperty("data", out var data)
                    && data.ValueKind == JsonValueKind.String
                    && data.TryGetBytesFromBase64(out var pcm)
                    && pcm.Length > 0)
                {
                    events.Add(new GeminiLiveEvent.Audio(pcm));
                }
            }
        }

        if (IsTrue(content, "turnComplete"))
            events.Add(new GeminiLiveEvent.TurnComplete());
        return events;
    }

    private static bool IsTrue(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static string? Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Object
        && value.TryGetProperty("text", out var text)
        && text.ValueKind == JsonValueKind.String
            ? text.GetString()
            : null;
}

/// <summary>Sound as numbers: turning what a microphone delivers into what the Live API accepts.</summary>
public static class VoicePcm
{
    /// <summary>
    /// Converts captured audio (any rate, any channel count, 16-bit integer or 32-bit float) to
    /// 16-bit mono at <paramref name="targetRate"/>. <paramref name="position"/> carries the
    /// resampler's place between calls, so consecutive buffers join without a click.
    /// </summary>
    public static byte[] ToMono16(
        ReadOnlySpan<byte> source, int sampleRate, int channels, int bitsPerSample, bool isFloat, int targetRate, ref double position)
    {
        var bytesPerSample = bitsPerSample / 8;
        var frameSize = bytesPerSample * channels;
        if (frameSize <= 0 || sampleRate <= 0 || targetRate <= 0 || (bitsPerSample != 16 && !(isFloat && bitsPerSample == 32)))
            return [];

        var frames = source.Length / frameSize;
        if (frames == 0)
            return [];

        var step = (double)sampleRate / targetRate;
        var output = new byte[((int)Math.Max(0, Math.Ceiling((frames - position) / step))) * 2];
        var written = 0;
        while (position < frames && written + 2 <= output.Length)
        {
            // Nearest earlier frame, all channels averaged: plenty for speech.
            var frame = source.Slice((int)position * frameSize, frameSize);
            double sum = 0;
            for (var channel = 0; channel < channels; channel++)
            {
                var sample = frame.Slice(channel * bytesPerSample, bytesPerSample);
                sum += isFloat ? BitConverter.ToSingle(sample) : BitConverter.ToInt16(sample) / 32768.0;
            }

            var value = (short)Math.Clamp(Math.Round(sum / channels * 32768.0), short.MinValue, short.MaxValue);
            BitConverter.TryWriteBytes(output.AsSpan(written, 2), value);
            written += 2;
            position += step;
        }

        position -= frames;
        return written == output.Length ? output : output[..written];
    }

    /// <summary>How loud a piece of 16-bit PCM is, from 0 (silence) to 1 (as loud as speech gets).</summary>
    public static double Level(ReadOnlySpan<byte> pcm16)
    {
        var samples = pcm16.Length / 2;
        if (samples == 0)
            return 0;

        double squares = 0;
        for (var i = 0; i < samples; i++)
        {
            var sample = BitConverter.ToInt16(pcm16.Slice(i * 2, 2)) / 32768.0;
            squares += sample * sample;
        }

        // Speech sits around an RMS of 0.05–0.25; stretch that over the whole range.
        return Math.Clamp(Math.Sqrt(squares / samples) * 4, 0, 1);
    }
}
