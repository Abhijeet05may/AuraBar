using System.Runtime.InteropServices;
using AuraBar.Core.Interop;
using AuraBar.Core.Models;
using NAudio.CoreAudioApi;

namespace AuraBar.Core.Services;

/// <summary>
/// The PC's sound output devices: which exist, which one is the default, and switching it.
/// Between <see cref="Start"/> and <see cref="Stop"/> it is told by Windows when a device is
/// plugged in, removed or made the default — nothing is polled.
/// </summary>
public sealed class AudioOutputService : IDisposable
{
    private MMDeviceNotificationClient? _notifications;
    private MMDeviceEnumerator? _enumerator;


    /// <summary>Raised (on an audio thread) when the devices or the default device change.</summary>
    public event EventHandler? Changed;

    /// <summary>Starts listening for device changes.</summary>
    public void Start()
    {
        if (_enumerator is not null)
            return;
        try
        {
            _enumerator = new MMDeviceEnumerator();
            _notifications = _enumerator.CreateNotificationClient(false);
            _notifications.DefaultDeviceChanged += (_, _) => RaiseChanged();
            _notifications.DeviceAdded += (_, _) => RaiseChanged();
            _notifications.DeviceRemoved += (_, _) => RaiseChanged();
            _notifications.DeviceStateChanged += (_, _) => RaiseChanged();
        }
        catch (COMException)
        {
            Stop();
        }
    }

    /// <summary>Stops listening and releases the audio objects.</summary>
    public void Stop()
    {
        if (_enumerator is null)
            return;
        try
        {
            _notifications?.Dispose();
        }
        catch (COMException)
        {
            // The audio service went away; nothing left to unregister from.
        }

        _notifications = null;
        _enumerator.Dispose();
        _enumerator = null;
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    /// <summary>The active output devices, the default one first. Empty before <see cref="Start"/>.</summary>
    public IReadOnlyList<AudioOutput> List()
    {
        if (_enumerator is null)
            return [];

        try
        {
            string? defaultId = null;
            if (_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                using var current = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                defaultId = current.ID;
            }

            var outputs = new List<AudioOutput>();
            foreach (var device in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                using (device)
                    outputs.Add(new AudioOutput(device.ID, device.FriendlyName, device.ID == defaultId));
            }

            return [.. outputs.OrderByDescending(o => o.IsDefault).ThenBy(o => o.Name, StringComparer.OrdinalIgnoreCase)];
        }
        catch (COMException)
        {
            return []; // a device vanished mid-enumeration; the change notification will bring us back
        }
    }

    /// <summary>
    /// Makes <paramref name="id"/> the default output. This uses an undocumented Windows interface
    /// (see <see cref="PolicyConfig"/>); <c>false</c> means it did not work and the caller should
    /// send the user to Windows' Sound settings instead.
    /// </summary>
    public bool SetDefault(string id) => PolicyConfig.TrySetDefaultEndpoint(id);

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
