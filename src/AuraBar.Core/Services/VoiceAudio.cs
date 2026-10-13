using System.Runtime.InteropServices;
using NAudio.Wave;

namespace AuraBar.Core.Services;

/// <summary>
/// The microphone, for a voice conversation: the default recording device, delivered as 16-bit
/// mono PCM at 16 kHz. It is open only between <see cref="Start"/> and <see cref="Dispose"/>.
/// Opened in Windows' communications mode, so echo cancellation and noise suppression apply
/// where the device offers them.
/// </summary>
public sealed class VoiceMicrophone : IDisposable
{
    // 50 ms of 16-bit mono at 16 kHz.
    private const int PieceBytes = GeminiLiveProtocol.InputSampleRate * 2 / 20;

    // Windows hands over 10 ms at a time; they are passed on in larger pieces, so there are
    // twenty messages a second to send instead of a hundred. Touched only by the capture thread.
    private readonly MemoryStream _pending = new(PieceBytes * 2);
    private WasapiRecorder? _recorder;
    private double _position;

    /// <summary>Audio arrived (16-bit mono, 16 kHz). Raised on the capture thread.</summary>
    public event Action<byte[]>? Captured;

    /// <summary>Recording stopped by itself: the device was unplugged or failed.</summary>
    public event Action? Lost;

    /// <summary>Opens the default microphone and starts recording.</summary>
    /// <exception cref="InvalidOperationException">There is no microphone, or Windows will not let the app use it.</exception>
    public void Start()
    {
        if (_recorder is not null)
            return;

        try
        {
            var recorder = new WasapiRecorderBuilder()
                .WithFormat(new WaveFormat(GeminiLiveProtocol.InputSampleRate, 16, 1))
                .WithCommunicationsMode()
                .WithEventSync()
                .Build();
            recorder.DataAvailable += (buffer, _, _, _) => OnData(recorder, buffer);
            recorder.RecordingStopped += (_, _) =>
            {
                if (ReferenceEquals(_recorder, recorder))
                    Lost?.Invoke();
            };
            _recorder = recorder;
            recorder.StartRecording();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            _recorder = null;
            throw new InvalidOperationException(
                Loc.T("No microphone is available. Plug one in, and allow desktop apps to use it in Windows Settings › Privacy › Microphone."), ex);
        }
    }

    /// <summary>Closes the microphone.</summary>
    public void Dispose()
    {
        var recorder = _recorder;
        _recorder = null; // first, so stopping is not taken for losing the device
        if (recorder is null)
            return;

        try
        {
            recorder.StopRecording();
            recorder.Dispose();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
        {
            // The device is already gone.
        }
    }

    private void OnData(WasapiRecorder recorder, ReadOnlySpan<byte> buffer)
    {
        // Windows normally converts to the format asked for; when a device will not, do it here.
        var format = recorder.WaveFormat;
        if (format is { SampleRate: GeminiLiveProtocol.InputSampleRate, Channels: 1, BitsPerSample: 16 })
        {
            _pending.Write(buffer);
        }
        else
        {
            _pending.Write(VoicePcm.ToMono16(
                buffer, format.SampleRate, format.Channels, format.BitsPerSample,
                isFloat: format.BitsPerSample == 32, GeminiLiveProtocol.InputSampleRate, ref _position));
        }

        if (_pending.Length < PieceBytes)
            return;
        var piece = _pending.ToArray();
        _pending.SetLength(0);
        Captured?.Invoke(piece);
    }
}
/// <summary>
/// The loudspeaker, for a voice conversation: plays 16-bit mono PCM at 24 kHz as it arrives, on
/// the default output device.
/// </summary>
public sealed class VoiceSpeaker : IDisposable
{
    private readonly BufferedWaveProvider _buffer = new(new WaveFormat(GeminiLiveProtocol.OutputSampleRate, 16, 1), TimeSpan.FromSeconds(60))
    {
        DiscardOnBufferOverflow = true,
    };

    private WasapiPlayer? _player;

    /// <summary>True while something is still waiting to be heard.</summary>
    public bool IsPlaying => _buffer.BufferedBytes > 0;

    /// <summary>Queues a piece of speech; playback starts with the first one.</summary>
    /// <exception cref="InvalidOperationException">There is no sound output device.</exception>
    public void Play(byte[] pcm)
    {
        if (_player is null)
        {
            try
            {
                var player = new WasapiPlayerBuilder().WithSharedMode().WithLatency(80).Build();
                player.Init(_buffer);
                player.Play();
                _player = player;
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or NotSupportedException)
            {
                throw new InvalidOperationException(Loc.T("No sound output device is available."), ex);
            }
        }

        _buffer.AddSamples(pcm, 0, pcm.Length);
    }

    /// <summary>Drops what has not been heard yet (the user interrupted).</summary>
    public void Clear() => _buffer.ClearBuffer();

    /// <summary>Stops playback and lets the device go.</summary>
    public void Dispose()
    {
        var player = _player;
        _player = null;
        _buffer.ClearBuffer();
        if (player is null)
            return;

        try
        {
            player.Stop();
            player.Dispose();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
        {
            // The device is already gone.
        }
    }
}
