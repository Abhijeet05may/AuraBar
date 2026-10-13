using System.Collections.ObjectModel;
using System.Globalization;
using AuraBar.App.Controls;
using AuraBar.App.Shell;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Interop;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Windows.System;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;

namespace AuraBar.App.ViewModels;

/// <summary>One row of the list a chevron opens (a network, a device, an output, a media session).</summary>
/// <param name="Id">What to act on when the row is picked.</param>
/// <param name="Title">Main text.</param>
/// <param name="Detail">Secondary text ("Connected", "Secured"…).</param>
/// <param name="Icon">Icon name.</param>
/// <param name="IsCurrent">Shown with a check mark: the one in use.</param>
public sealed record ControlListItem(string Id, string Title, string Detail, string Icon, bool IsCurrent);

/// <summary>
/// Controls tab: quick-setting tiles, volume and brightness, and the media card. Everything it
/// listens to is attached when the tab becomes visible and released when it is hidden; nothing is
/// polled, and the display is only talked to while the brightness slider is being moved.
/// </summary>
public sealed partial class ControlsViewModel : ObservableObject
{
    private const string WifiSettings = "ms-settings:network-wifi";
    private const string BluetoothSettings = "ms-settings:bluetooth";
    private const string SoundSettings = "ms-settings:sound";
    private const string NightLightSettings = "ms-settings:nightlight";
    private const string HotspotSettings = "ms-settings:network-mobilehotspot";

    // Dragging the brightness slider sends at most one command per this interval to the display.
    private static readonly TimeSpan BrightnessDebounce = TimeSpan.FromMilliseconds(50);

    private enum ListKind
    {
        None,
        Wifi,
        Bluetooth,
        Outputs,
        Sessions,
    }

    private readonly RadioService _radios;
    private readonly AudioOutputService _outputs;
    private readonly WindowsThemeService _theme;
    private readonly PanelHost _host;
    private readonly IAppLogger _logger;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _brightnessTimer;
    private BrightnessInterop? _brightness;
    private double _pendingBrightness;
    private bool _brightnessBusy;
    private ListKind _list;
    private string _listSettings = "";
    private int _listVersion; // bumped whenever the list changes, so a slow scan cannot overwrite a newer one
    private int _session;     // bumped on every activation, so work started for an earlier one is dropped
    private bool _active;

    internal ControlsViewModel(
        RadioService radios,
        AudioOutputService outputs,
        WindowsThemeService theme,
        MediaViewModel media,
        PanelHost host,
        IAppLogger logger)
    {
        _radios = radios;
        _outputs = outputs;
        _theme = theme;
        _host = host;
        _logger = logger;
        Media = media;
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        _brightnessTimer = _dispatcher.CreateTimer();
        _brightnessTimer.Interval = BrightnessDebounce;
        _brightnessTimer.IsRepeating = false;
        _brightnessTimer.Tick += (_, _) => SendBrightness();

        media.OtherSessions.CollectionChanged += (_, _) => UpdateMore();
    }

    /// <summary>The media card (and the master volume) — shared with the notch's media service.</summary>
    public MediaViewModel Media { get; }

    /// <summary>Rows of the open list.</summary>
    public ObservableCollection<ControlListItem> ListItems { get; } = [];

    [ObservableProperty]
    public partial bool WifiOn { get; set; }

    [ObservableProperty]
    public partial string WifiDetail { get; set; } = "";

    /// <summary>False on a PC without Wi-Fi; the tile then opens Windows' settings.</summary>
    [ObservableProperty]
    public partial bool WifiAvailable { get; set; }

    [ObservableProperty]
    public partial bool BluetoothOn { get; set; }

    [ObservableProperty]
    public partial string BluetoothDetail { get; set; } = "";

    [ObservableProperty]
    public partial bool BluetoothAvailable { get; set; }

    /// <summary>Short name of the default output device ("Speakers").</summary>
    [ObservableProperty]
    public partial string OutputDetail { get; set; } = "";

    [ObservableProperty]
    public partial bool HasOutput { get; set; }

    [ObservableProperty]
    public partial bool DarkOn { get; set; }

    [ObservableProperty]
    public partial string DarkDetail { get; set; } = "";

    [ObservableProperty]
    public partial bool HotspotOn { get; set; }

    [ObservableProperty]
    public partial string HotspotDetail { get; set; } = "";

    /// <summary>False when no display here can be dimmed from software; the slider is hidden then.</summary>
    [ObservableProperty]
    public partial bool HasBrightness { get; set; }

    /// <summary>Screen brightness, 0 to 1.</summary>
    [ObservableProperty]
    public partial double Brightness { get; set; }

    [ObservableProperty]
    public partial string BrightnessText { get; set; } = "";

    /// <summary>"2 more playing"; empty when the card shows the only session.</summary>
    [ObservableProperty]
    public partial string MoreText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsListOpen { get; set; }

    [ObservableProperty]
    public partial string ListTitle { get; set; } = "";

    /// <summary>A line under the title while the list is loading or empty ("Scanning…").</summary>
    [ObservableProperty]
    public partial string ListStatus { get; set; } = "";

    /// <summary>Label of the link to Windows' own settings page ("Wi-Fi settings"); empty for none.</summary>
    [ObservableProperty]
    public partial string ListLink { get; set; } = "";

    // ── Lifetime ────────────────────────────────────────────────────────────

    /// <summary>The tab became visible.</summary>
    internal async void Activate()
    {
        if (_active)
            return;
        _active = true;
        var session = ++_session;

        Media.Activate();
        UpdateMore();

        _outputs.Start();
        _outputs.Changed += OnOutputsChanged;
        UpdateOutput();

        UpdateDark();

        _radios.Changed += OnRadiosChanged;
        UpdateRadios();
        await _radios.StartAsync();
        if (session != _session)
            return; // hidden again in the meantime
        UpdateRadios();

        // Asking the display takes a moment (DDC/CI is a slow bus): off the UI thread, once.
        var (control, level) = await Task.Run(() =>
        {
            var opened = BrightnessInterop.Open();
            return (opened, opened?.Get());
        });
        if (session != _session || !_active)
        {
            control?.Dispose();
            return;
        }

        _brightness = control;
        _logger.Debug(control is null ? "Brightness: this display cannot be dimmed from software." : "Brightness: control available.");
        HasBrightness = control is not null && level is not null;
        if (level is { } value)
            ShowBrightness(value);
    }

    /// <summary>The tab or the panel was hidden: stop listening to everything.</summary>
    internal void Deactivate()
    {
        if (!_active)
            return;
        _active = false;
        _session++;

        CloseList();
        _radios.Changed -= OnRadiosChanged;
        _radios.Stop();
        _outputs.Changed -= OnOutputsChanged;
        _outputs.Stop();
        Media.Deactivate();

        _brightnessTimer.Stop();
        _brightness?.Dispose();
        _brightness = null;
    }

    // ── Tiles ───────────────────────────────────────────────────────────────

    [RelayCommand]
    private Task ToggleWifiAsync() => ToggleRadioAsync(RadioType.Wifi, WifiAvailable, WifiOn, WifiSettings);

    [RelayCommand]
    private Task ToggleBluetoothAsync() => ToggleRadioAsync(RadioType.Bluetooth, BluetoothAvailable, BluetoothOn, BluetoothSettings);

    private async Task ToggleRadioAsync(RadioType type, bool available, bool isOn, string settings)
    {
        if (!available)
        {
            await OpenSettingsAsync(settings);
            return;
        }

        if (!await _radios.SetAsync(type, !isOn))
            _host.Toast(Loc.T("Windows did not switch {0}", type == RadioType.Wifi ? "Wi-Fi" : "Bluetooth"));
        // The radio's own change event updates the tile.
    }

    /// <summary>There is no public way to switch Night light, so the tile opens its page in Windows' settings.</summary>
    [RelayCommand]
    private Task OpenNightLightAsync() => OpenSettingsAsync(NightLightSettings);

    [RelayCommand]
    private void ToggleDark()
    {
        try
        {
            _theme.SetLight(DarkOn); // dark now → light, and the other way round
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _logger.Error("Could not change the Windows mode.", ex);
            _host.Toast(Loc.T("Windows did not change the mode"));
        }

        UpdateDark();
    }

    [RelayCommand]
    private async Task ToggleHotspotAsync()
    {
        if (!_radios.Hotspot.IsAvailable)
        {
            await OpenSettingsAsync(HotspotSettings);
            return;
        }

        if (!await _radios.SetHotspotAsync(!HotspotOn))
        {
            _host.Toast(Loc.T("Windows did not switch the hotspot"));
            await OpenSettingsAsync(HotspotSettings);
        }
    }

    private void OnRadiosChanged(object? sender, EventArgs e) => _dispatcher.TryEnqueue(() =>
    {
        if (_active)
            UpdateRadios();
    });

    private void UpdateRadios()
    {
        (WifiAvailable, WifiOn, WifiDetail) = (_radios.Wifi.IsAvailable, _radios.Wifi.IsOn, _radios.Wifi.Detail);
        (BluetoothAvailable, BluetoothOn, BluetoothDetail) =
            (_radios.Bluetooth.IsAvailable, _radios.Bluetooth.IsOn, _radios.Bluetooth.Detail);
        HotspotOn = _radios.Hotspot.IsOn;
        HotspotDetail = !_radios.Hotspot.IsAvailable ? Loc.T("Open settings") : HotspotOn ? Loc.T("On") : Loc.T("Off");
    }

    private void UpdateDark()
    {
        DarkOn = !_theme.IsLight;
        DarkDetail = DarkOn ? Loc.T("On") : Loc.T("Off");
    }

    // ── Sound output ────────────────────────────────────────────────────────

    private void OnOutputsChanged(object? sender, EventArgs e) => _dispatcher.TryEnqueue(() =>
    {
        if (!_active)
            return;
        UpdateOutput();
        Media.RefreshOutputDevice();
        if (_list == ListKind.Outputs)
            FillOutputs();
    });

    private void UpdateOutput()
    {
        var current = _outputs.List().FirstOrDefault(o => o.IsDefault);
        HasOutput = current is not null;
        OutputDetail = current?.ShortName ?? Loc.T("No device");
    }

    // ── Brightness ──────────────────────────────────────────────────────────

    /// <summary>The brightness slider was moved.</summary>
    public void SetBrightness(LevelChange change)
    {
        ShowBrightness(change.Value);
        _pendingBrightness = change.Value;
        if (!_brightnessTimer.IsRunning && !_brightnessBusy)
            _brightnessTimer.Start(); // one-shot; runs only while the slider is in use
    }

    private async void SendBrightness()
    {
        if (_brightness is not { } control || _brightnessBusy)
            return;

        _brightnessBusy = true;
        var sent = _pendingBrightness;
        var accepted = await Task.Run(() => control.Set(sent));
        _brightnessBusy = false;
        if (!accepted)
            _logger.Warn("The display did not accept the brightness.");

        // The slider moved on while the display was busy: send the latest position too.
        if (_active && Math.Abs(_pendingBrightness - sent) > 0.004)
            _brightnessTimer.Start();
    }

    private void ShowBrightness(double level)
    {
        Brightness = level;
        BrightnessText = Percent(level);
    }

    // ── Lists (opened by a chevron) ─────────────────────────────────────────

    [RelayCommand]
    private async Task ShowWifiListAsync()
    {
        if (!WifiAvailable)
        {
            await OpenSettingsAsync(WifiSettings);
            return;
        }

        var version = OpenList(ListKind.Wifi, Loc.T("Wi-Fi networks"), Loc.T("Wi-Fi settings"), WifiSettings);
        ListStatus = WifiOn ? Loc.T("Scanning…") : Loc.T("Wi-Fi is off");
        if (!WifiOn)
            return;

        var networks = await _radios.ScanWifiAsync();
        if (version != _listVersion)
            return;
        foreach (var n in networks)
        {
            var detail = n.IsConnected ? Loc.T("Connected") : n.IsSecured ? Loc.T("Secured") : Loc.T("Open");
            ListItems.Add(new ControlListItem(n.Ssid, n.Ssid, $"{detail} · {n.Bars}/4", n.IsSecured ? "lock" : "wifi", n.IsConnected));
        }

        ListStatus = networks.Count == 0 ? "No networks found" : "";
    }

    [RelayCommand]
    private async Task ShowBluetoothListAsync()
    {
        if (!BluetoothAvailable)
        {
            await OpenSettingsAsync(BluetoothSettings);
            return;
        }

        var version = OpenList(ListKind.Bluetooth, Loc.T("Bluetooth devices"), Loc.T("Bluetooth settings"), BluetoothSettings);
        ListStatus = Loc.T("Looking for paired devices…");
        var devices = await _radios.GetPairedDevicesAsync();
        if (version != _listVersion)
            return;
        foreach (var d in devices)
            ListItems.Add(new ControlListItem(d.Name, d.Name, d.IsConnected ? Loc.T("Connected") : Loc.T("Paired"), "bt", d.IsConnected));
        ListStatus = devices.Count == 0 ? "No paired devices" : "";
    }

    [RelayCommand]
    private void ShowOutputList()
    {
        OpenList(ListKind.Outputs, Loc.T("Sound output"), Loc.T("Sound settings"), SoundSettings);
        FillOutputs();
    }

    [RelayCommand]
    private void ShowSessionList()
    {
        OpenList(ListKind.Sessions, "Also playing", "", "");
        foreach (var s in Media.OtherSessions)
            ListItems.Add(new ControlListItem(s.Id, s.Title, s.Subtitle, s.Icon, IsCurrent: false));
    }

    [RelayCommand]
    private void CloseList()
    {
        _list = ListKind.None;
        _listVersion++;
        IsListOpen = false;
        ListItems.Clear();
    }

    [RelayCommand]
    private Task OpenListSettingsAsync() => OpenSettingsAsync(_listSettings);

    /// <summary>A row of the open list was clicked.</summary>
    public async Task PickAsync(ControlListItem item)
    {
        switch (_list)
        {
            case ListKind.Wifi when !item.IsCurrent:
                ListStatus = Loc.T("Connecting to {0}…", item.Title);
                var version = _listVersion;
                var connected = await _radios.ConnectWifiAsync(item.Id);
                if (version != _listVersion)
                    return;
                if (connected)
                    CloseList();
                else
                    await OpenSettingsAsync(WifiSettings); // it needs a password: Windows asks for it
                break;

            case ListKind.Bluetooth:
                // Connecting an audio device from outside Windows' own UI is unreliable; hand over.
                await OpenSettingsAsync(BluetoothSettings);
                break;

            case ListKind.Outputs when !item.IsCurrent:
                if (_outputs.SetDefault(item.Id))
                {
                    _logger.Info("Default sound output changed.");
                    UpdateOutput();
                    Media.RefreshOutputDevice();
                    FillOutputs();
                }
                else
                {
                    _logger.Warn("Windows did not accept the new default sound output; opening Sound settings.");
                    _host.Toast(Loc.T("Could not switch here — opening Sound settings"));
                    await OpenSettingsAsync(SoundSettings);
                }

                break;

            case ListKind.Sessions:
                Media.Select(item.Id);
                CloseList();
                break;
        }
    }

    private int OpenList(ListKind kind, string title, string link, string settings)
    {
        _list = kind;
        _listSettings = settings;
        ListItems.Clear();
        ListTitle = title;
        ListLink = link;
        ListStatus = "";
        IsListOpen = true;
        return ++_listVersion;
    }

    private void FillOutputs()
    {
        ListItems.Clear();
        foreach (var o in _outputs.List())
            ListItems.Add(new ControlListItem(o.Id, o.ShortName, o.Adapter, "vol", o.IsDefault));
        ListStatus = ListItems.Count == 0 ? "No output devices" : "";
    }

    private void UpdateMore()
    {
        var count = Media.OtherSessions.Count;
        MoreText = count == 0 ? "" : Loc.T("{0} more playing", count);
        if (_list == ListKind.Sessions && count == 0)
            CloseList();
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    /// <summary>Opens a page of Windows' Settings app. It takes the focus, so the panel closes.</summary>
    private async Task OpenSettingsAsync(string uri)
    {
        try
        {
            await Launcher.LaunchUriAsync(new Uri(uri));
        }
        catch (Exception ex)
        {
            _logger.Warn($"Could not open {uri}.", ex);
            _host.Toast(Loc.T("Could not open Windows Settings"));
        }
    }

    private static string Percent(double level) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Round(level * 100):0}%");
}
