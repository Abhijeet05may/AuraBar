using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;

namespace AuraBar.Core.Services;

/// <summary>
/// Master volume of the default output device (CoreAudio via NAudio). The Media tab opens it when
/// it becomes visible and closes it when hidden, so no audio objects live in the background.
/// </summary>
public sealed class VolumeService : IDisposable
{
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _device;
    private AudioEndpointVolume? _volume;

    /// <summary>Raised (on an audio thread) when the level or mute state changes — from here or anywhere else.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether an output device is open.</summary>
    public bool IsOpen => _volume is not null;

    /// <summary>The output device's name, e.g. "Speakers (Realtek(R) Audio)".</summary>
    public string DeviceName { get; private set; } = "";

    /// <summary>Master level from 0 to 1.</summary>
    public float Level
    {
        get => Guarded(() => _volume?.MasterVolumeLevelScalar ?? 0f);
        set => Guarded(() =>
        {
            if (_volume is not null)
                _volume.MasterVolumeLevelScalar = Math.Clamp(value, 0f, 1f);
            return 0f;
        });
    }

    /// <summary>Whether the device is muted.</summary>
    public bool IsMuted
    {
        get => Guarded(() => _volume?.Mute ?? false);
        set => Guarded(() =>
        {
            if (_volume is not null)
                _volume.Mute = value;
            return false;
        });
    }

    /// <summary>Opens the current default output device. Returns <c>false</c> when there is none.</summary>
    public bool Open()
    {
        Close();
        try
        {
            _enumerator = new MMDeviceEnumerator();
            if (!_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                Close();
                return false;
            }

            _device = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            DeviceName = _device.FriendlyName;
            _volume = _device.AudioEndpointVolume;
            _volume.OnVolumeNotification += OnVolumeNotification;
            return true;
        }
        catch (COMException)
        {
            Close();
            return false;
        }
    }

    /// <summary>Releases the device and stops notifications.</summary>
    public void Close()
    {
        if (_volume is not null)
            _volume.OnVolumeNotification -= OnVolumeNotification;
        _volume = null; // owned by the device
        _device?.Dispose();
        _device = null;
        _enumerator?.Dispose();
        _enumerator = null;
        DeviceName = "";
    }

    /// <inheritdoc />
    public void Dispose() => Close();

    private void OnVolumeNotification(AudioVolumeNotificationData data) => Changed?.Invoke(this, EventArgs.Empty);

    // The device can disappear at any moment (unplugged headphones); a failed call is not an error.
    private static T Guarded<T>(Func<T> call)
    {
        try
        {
            return call();
        }
        catch (COMException)
        {
            return default!;
        }
    }
}
