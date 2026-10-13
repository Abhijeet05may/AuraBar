using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AuraBar.App.ViewModels;

/// <summary>
/// Speed tab. Nothing runs until the user starts a test; a running test is cancelled when the
/// tab or the panel is hidden.
/// </summary>
public sealed partial class SpeedViewModel : ObservableObject
{
    /// <summary>How many past results the "Recent tests" bars show.</summary>
    public const int HistoryBars = 7;

    private readonly SpeedTestService _speed;
    private readonly ISettingsService _settings;
    private readonly IAppLogger _logger;
    private CancellationTokenSource? _test;

    internal SpeedViewModel(SpeedTestService speed, ISettingsService settings, IAppLogger logger)
    {
        _speed = speed;
        _settings = settings;
        _logger = logger;
    }

    /// <summary>Raised when <see cref="History"/> changed and the bars need redrawing.</summary>
    public event EventHandler? HistoryChanged;

    /// <summary>Download speeds of the latest tests, oldest first.</summary>
    public IReadOnlyList<double> History { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsRunning { get; set; }

    public bool IsIdle => !IsRunning;

    /// <summary>Fill of the gauge arc, 0 to 1.</summary>
    [ObservableProperty]
    public partial double GaugeValue { get; set; }

    /// <summary>The big number in the gauge.</summary>
    [ObservableProperty]
    public partial string BigNumber { get; set; } = "–";

    /// <summary>"Mbps" or "ms".</summary>
    [ObservableProperty]
    public partial string BigUnit { get; set; } = "Mbps";

    /// <summary>What the big number is: "Download", "Upload" or "Ping".</summary>
    [ObservableProperty]
    public partial string BigLabel { get; set; } = "Download";

    /// <summary>Icon next to <see cref="BigLabel"/>.</summary>
    [ObservableProperty]
    public partial string BigIcon { get; set; } = "down";

    /// <summary>"Testing upload…" while running.</summary>
    [ObservableProperty]
    public partial string PhaseText { get; set; } = "";

    [ObservableProperty]
    public partial string StartLabel { get; set; } = AuraBar.Core.Services.Loc.T("Start test");

    [ObservableProperty]
    public partial string DownloadText { get; set; } = "–";

    [ObservableProperty]
    public partial string UploadText { get; set; } = "–";

    [ObservableProperty]
    public partial string PingText { get; set; } = "–";

    [ObservableProperty]
    public partial string JitterText { get; set; } = "–";

    /// <summary>"· live" next to the unit of the phase being measured.</summary>
    [ObservableProperty]
    public partial string DownloadNote { get; set; } = "";

    [ObservableProperty]
    public partial string UploadNote { get; set; } = "";

    /// <summary>"Wi-Fi · Airtel_5G".</summary>
    [ObservableProperty]
    public partial string NetworkTitle { get; set; } = "";

    [ObservableProperty]
    public partial string NetworkIcon { get; set; } = "wifi";

    /// <summary>"Server: Cloudflare, Delhi".</summary>
    [ObservableProperty]
    public partial string ServerText { get; set; } = "";

    /// <summary>Why the last test failed; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorText { get; set; } = "";

    public bool HasError => ErrorText.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoHistory))]
    public partial bool HasHistory { get; set; }

    public bool HasNoHistory => !HasHistory;

    /// <summary>The tab became visible: show the connection and the last results.</summary>
    internal void Activate()
    {
        var connection = SpeedTestService.GetConnection();
        NetworkTitle = connection.Title;
        NetworkIcon = connection.IsWireless ? "wifi" : "monitor";
        if (ServerText.Length == 0)
            ServerText = AuraBar.Core.Services.Loc.T("Server: {0}", _speed.ProviderName);

        var history = _settings.Current.SpeedHistory;
        if (!IsRunning && history.Count > 0 && DownloadText == "–")
            ShowResult(history[^1]);
        ShowHistory();
    }

    /// <summary>The tab or the panel was hidden: a test in progress is abandoned.</summary>
    internal void Deactivate() => _test?.Cancel();

    [RelayCommand]
    private async Task StartAsync()
    {
        if (IsRunning)
            return;

        IsRunning = true;
        ErrorText = "";
        DownloadText = UploadText = PingText = JitterText = "–";
        DownloadNote = UploadNote = "";
        GaugeValue = 0;
        _test = new CancellationTokenSource();
        try
        {
            // Progress<T> is created here, on the UI thread, so its callbacks arrive on it.
            var result = await _speed.RunAsync(new Progress<SpeedProgress>(Show), _test.Token);

            _settings.Update(s => s with { SpeedHistory = [.. s.SpeedHistory.Append(result).TakeLast(AppSettings.MaxSpeedHistory)] });
            ShowResult(result);
            ShowHistory();
            StartLabel = AuraBar.Core.Services.Loc.T("Test again");
        }
        catch (OperationCanceledException)
        {
            ShowIdle(); // cancelled by the user or by leaving the tab
        }
        catch (SpeedTestException ex)
        {
            _logger.Warn("Speed test failed.", ex);
            ShowIdle();
            ErrorText = ex.Message;
        }
        finally
        {
            IsRunning = false;
            PhaseText = "";
            DownloadNote = UploadNote = "";
            _test.Dispose();
            _test = null;
        }
    }

    [RelayCommand]
    private void Cancel() => _test?.Cancel();

    /// <summary>One live update from the running test.</summary>
    private void Show(SpeedProgress progress)
    {
        if (!IsRunning)
            return; // a late update after the test ended

        if (progress.PingMs is { } ping)
            PingText = SpeedMath.FormatMs(ping);
        if (progress.JitterMs is { } jitter)
            JitterText = SpeedMath.FormatMs(jitter);
        if (progress.Server is { } server)
            ServerText = AuraBar.Core.Services.Loc.T("Server: {0}", $"{_speed.ProviderName}, {server}");

        switch (progress.Phase)
        {
            case SpeedPhase.Ping:
                PhaseText = AuraBar.Core.Services.Loc.T("Testing ping…");
                (BigLabel, BigIcon, BigUnit, BigNumber) = ("Ping", "clock", "ms", "–");
                GaugeValue = 0;
                break;

            case SpeedPhase.Download:
                PhaseText = AuraBar.Core.Services.Loc.T("Testing download…");
                (BigLabel, BigIcon, BigUnit) = ("Download", "down", "Mbps");
                BigNumber = DownloadText = SpeedMath.FormatMbps(progress.LiveMbps);
                DownloadNote = "· live";
                GaugeValue = SpeedMath.GaugeShare(progress.LiveMbps);
                break;

            case SpeedPhase.Upload:
                PhaseText = AuraBar.Core.Services.Loc.T("Testing upload…");
                DownloadText = SpeedMath.FormatMbps(progress.DownloadMbps ?? 0);
                DownloadNote = "";
                (BigLabel, BigIcon, BigUnit) = ("Upload", "up", "Mbps");
                BigNumber = UploadText = SpeedMath.FormatMbps(progress.LiveMbps);
                UploadNote = "· live";
                GaugeValue = SpeedMath.GaugeShare(progress.LiveMbps);
                break;
        }
    }

    /// <summary>A finished test: the gauge settles on the download speed.</summary>
    private void ShowResult(SpeedResult result)
    {
        DownloadText = SpeedMath.FormatMbps(result.DownloadMbps);
        UploadText = SpeedMath.FormatMbps(result.UploadMbps);
        PingText = SpeedMath.FormatMs(result.PingMs);
        JitterText = SpeedMath.FormatMs(result.JitterMs);
        (BigLabel, BigIcon, BigUnit, BigNumber) = ("Download", "down", "Mbps", DownloadText);
        GaugeValue = SpeedMath.GaugeShare(result.DownloadMbps);
    }

    private void ShowIdle()
    {
        var history = _settings.Current.SpeedHistory;
        if (history.Count > 0)
        {
            ShowResult(history[^1]);
            return;
        }

        (BigLabel, BigIcon, BigUnit, BigNumber) = ("Download", "down", "Mbps", "–");
        DownloadText = UploadText = PingText = JitterText = "–";
        GaugeValue = 0;
    }

    private void ShowHistory()
    {
        History = [.. _settings.Current.SpeedHistory.TakeLast(HistoryBars).Select(r => r.DownloadMbps)];
        HasHistory = History.Count > 0;
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }
}
