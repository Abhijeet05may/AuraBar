using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;
using Windows.Security.Credentials;

namespace AuraBar.Core.Services;

/// <summary>
/// The Wi-Fi and Bluetooth radios, the networks and devices behind them, and the mobile hotspot —
/// through Windows' own (documented) device APIs. Event-driven: between <see cref="StartAsync"/>
/// and <see cref="Stop"/> it listens for changes; it never polls, and scanning for networks
/// happens only when the list is opened.
/// </summary>
public sealed class RadioService(IAppLogger? logger = null) : IDisposable
{
    private const string IsConnectedProperty = "System.Devices.Aep.IsConnected";

    private Radio? _wifi;
    private Radio? _bluetooth;
    private bool _started;

    /// <summary>Raised (on a worker thread) when a radio, the network or the hotspot changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Wi-Fi as last seen.</summary>
    public RadioStatus Wifi { get; private set; } = RadioStatus.Unavailable;

    /// <summary>Bluetooth as last seen.</summary>
    public RadioStatus Bluetooth { get; private set; } = RadioStatus.Unavailable;

    /// <summary>The mobile hotspot as last seen.</summary>
    public HotspotStatus Hotspot { get; private set; } = HotspotStatus.Unavailable;

    /// <summary>Finds the radios and starts listening. Call from the UI thread. Never throws.</summary>
    public async Task StartAsync()
    {
        if (_started)
            return;
        _started = true;

        try
        {
            if (await Radio.RequestAccessAsync() == RadioAccessStatus.Allowed)
            {
                var radios = await Radio.GetRadiosAsync();
                _wifi = radios.FirstOrDefault(r => r.Kind == RadioKind.WiFi);
                _bluetooth = radios.FirstOrDefault(r => r.Kind == RadioKind.Bluetooth);
                if (_wifi is not null)
                    _wifi.StateChanged += OnRadioChanged;
                if (_bluetooth is not null)
                    _bluetooth.StateChanged += OnRadioChanged;
            }
        }
        catch (Exception ex)
        {
            logger?.Warn("Radios are not available.", ex);
        }

        NetworkInformation.NetworkStatusChanged += OnNetworkChanged;
        await RefreshAsync().ConfigureAwait(false);
    }

    /// <summary>Stops listening and lets go of the radios.</summary>
    public void Stop()
    {
        if (!_started)
            return;
        _started = false;

        NetworkInformation.NetworkStatusChanged -= OnNetworkChanged;
        if (_wifi is not null)
            _wifi.StateChanged -= OnRadioChanged;
        if (_bluetooth is not null)
            _bluetooth.StateChanged -= OnRadioChanged;
        _wifi = null;
        _bluetooth = null;
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    /// <summary>Switches a radio on or off. Returns <c>false</c> if Windows refused or there is none.</summary>
    public async Task<bool> SetAsync(RadioType type, bool on)
    {
        var radio = type == RadioType.Wifi ? _wifi : _bluetooth;
        if (radio is null)
            return false;

        try
        {
            return await radio.SetStateAsync(on ? RadioState.On : RadioState.Off) == RadioAccessStatus.Allowed;
        }
        catch (Exception ex)
        {
            logger?.Warn($"Could not switch {type}.", ex);
            return false;
        }
    }

    /// <summary>Scans for Wi-Fi networks (takes a few seconds). Empty when there is no adapter.</summary>
    public async Task<IReadOnlyList<WifiNetwork>> ScanWifiAsync()
    {
        try
        {
            if (await FirstAdapterAsync() is not { } adapter)
                return [];

            await adapter.ScanAsync();
            var seen = adapter.NetworkReport.AvailableNetworks.Select(n => (
                n.Ssid,
                (int)n.SignalBars,
                n.SecuritySettings.NetworkAuthenticationType is not (NetworkAuthenticationType.Open80211 or NetworkAuthenticationType.None)));
            return WifiNetwork.Merge(seen, ConnectedSsid());
        }
        catch (Exception ex)
        {
            logger?.Warn("Wi-Fi scan failed.", ex);
            return [];
        }
    }

    /// <summary>
    /// Connects to a network Windows already knows (or an open one). Returns <c>false</c> when it
    /// needs a password that has not been saved — the caller then opens Windows' Wi-Fi settings.
    /// </summary>
    public async Task<bool> ConnectWifiAsync(string ssid)
    {
        try
        {
            if (await FirstAdapterAsync() is not { } adapter)
                return false;
            var network = adapter.NetworkReport.AvailableNetworks
                .Where(n => n.Ssid == ssid)
                .OrderByDescending(n => n.SignalBars)
                .FirstOrDefault();
            if (network is null)
                return false;

            // An empty credential means "use the saved profile".
            var result = await adapter.ConnectAsync(network, WiFiReconnectionKind.Automatic, new PasswordCredential());
            return result.ConnectionStatus == WiFiConnectionStatus.Success;
        }
        catch (Exception ex)
        {
            logger?.Warn("Could not connect to the Wi-Fi network.", ex);
            return false;
        }
    }

    /// <summary>Bluetooth devices paired with this PC, connected ones first.</summary>
    public async Task<IReadOnlyList<PairedDevice>> GetPairedDevicesAsync()
    {
        try
        {
            var found = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            string[] selectors =
            [
                BluetoothDevice.GetDeviceSelectorFromPairingState(true),
                BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
            ];
            foreach (var selector in selectors)
            {
                foreach (var device in await DeviceInformation.FindAllAsync(selector, [IsConnectedProperty]))
                {
                    if (string.IsNullOrWhiteSpace(device.Name))
                        continue;
                    var connected = device.Properties.TryGetValue(IsConnectedProperty, out var value) && value is true;
                    found[device.Name] = connected || found.GetValueOrDefault(device.Name);
                }
            }

            return [.. found
                .Select(p => new PairedDevice(p.Key, p.Value))
                .OrderByDescending(d => d.IsConnected)
                .ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)];
        }
        catch (Exception ex)
        {
            logger?.Warn("Could not list Bluetooth devices.", ex);
            return [];
        }
    }

    /// <summary>Starts or stops sharing the internet connection. Returns <c>false</c> if Windows refused.</summary>
    public async Task<bool> SetHotspotAsync(bool on)
    {
        try
        {
            if (TetheringManager() is not { } manager)
                return false;
            var result = on ? await manager.StartTetheringAsync() : await manager.StopTetheringAsync();
            await RefreshAsync().ConfigureAwait(false);
            return result.Status == TetheringOperationStatus.Success;
        }
        catch (Exception ex)
        {
            logger?.Warn("Could not switch the mobile hotspot.", ex);
            return false;
        }
    }

    // ── State ───────────────────────────────────────────────────────────────

    private void OnRadioChanged(Radio sender, object args) => _ = RefreshAsync();

    private void OnNetworkChanged(object sender) => _ = RefreshAsync();

    private async Task RefreshAsync()
    {
        try
        {
            Wifi = _wifi is null
                ? RadioStatus.Unavailable
                : _wifi.State == RadioState.On
                    ? new RadioStatus(true, true, ConnectedSsid() ?? "Not connected")
                    : new RadioStatus(true, false, "Off");

            if (_bluetooth is null)
            {
                Bluetooth = RadioStatus.Unavailable;
            }
            else if (_bluetooth.State != RadioState.On)
            {
                Bluetooth = new RadioStatus(true, false, "Off");
            }
            else
            {
                var connected = (await GetPairedDevicesAsync().ConfigureAwait(false)).Where(d => d.IsConnected).ToList();
                Bluetooth = new RadioStatus(true, true, connected.Count switch
                {
                    0 => "On",
                    1 => connected[0].Name,
                    _ => $"{connected[0].Name} + {connected.Count - 1} more",
                });
            }

            Hotspot = TetheringManager() is { } manager
                ? new HotspotStatus(true, manager.TetheringOperationalState == TetheringOperationalState.On)
                : HotspotStatus.Unavailable;
        }
        catch (Exception ex)
        {
            logger?.Warn("Could not read the radio state.", ex);
        }

        if (_started)
            Changed?.Invoke(this, EventArgs.Empty);
    }

    private static string? ConnectedSsid()
    {
        foreach (var profile in NetworkInformation.GetConnectionProfiles())
        {
            if (profile.IsWlanConnectionProfile && profile.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)
                return profile.WlanConnectionProfileDetails?.GetConnectedSsid();
        }

        return null;
    }

    private static async Task<WiFiAdapter?> FirstAdapterAsync() =>
        await WiFiAdapter.RequestAccessAsync() == WiFiAccessStatus.Allowed
            ? (await WiFiAdapter.FindAllAdaptersAsync()).FirstOrDefault()
            : null;

    /// <summary>The hotspot manager for the current internet connection, or <c>null</c> when it cannot be shared.</summary>
    private static NetworkOperatorTetheringManager? TetheringManager()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            return profile is not null
                && NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(profile) == TetheringCapability.Enabled
                    ? NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile)
                    : null;
        }
        catch (Exception)
        {
            return null; // no permission, or no adapter that can host a hotspot
        }
    }
}
