using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using AuraBar.App.Controls;
using AuraBar.App.Shell;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AuraBar.App.ViewModels;

/// <summary>One line of "Top apps". Rows are reused from tick to tick; only their values change.</summary>
public sealed partial class AppRowViewModel : ObservableObject
{
    private readonly SystemViewModel _owner;

    internal AppRowViewModel(SystemViewModel owner) => _owner = owner;

    /// <summary>Image name shared by the app's processes, e.g. "chrome.exe".</summary>
    public string ImageName { get; internal set; } = "";

    /// <summary>The processes behind this row.</summary>
    public IReadOnlyList<int> Pids { get; internal set; } = [];

    /// <summary>Executable path, when Windows reveals it.</summary>
    public string? ExecutablePath { get; internal set; }

    [ObservableProperty]
    public partial string Name { get; set; } = "";

    /// <summary>"14 processes".</summary>
    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    /// <summary>First letter, shown until (or instead of) the real icon.</summary>
    [ObservableProperty]
    public partial string Letter { get; set; } = "";

    [ObservableProperty]
    public partial Color LetterColor { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasIcon))]
    public partial ImageSource? Icon { get; set; }

    public bool HasIcon => Icon is not null;

    /// <summary>Length of the bar, 0 to 1.</summary>
    [ObservableProperty]
    public partial double BarValue { get; set; }

    /// <summary>The ranked metric: "38%".</summary>
    [ObservableProperty]
    public partial string ValueText { get; set; } = "";

    /// <summary>"2.1 GB".</summary>
    [ObservableProperty]
    public partial string MemoryText { get; set; } = "";

    /// <summary>The figure for the metric the list is ranked by: "38%" for CPU and GPU, "2.1 GB" for RAM.</summary>
    [ObservableProperty]
    public partial string PrimaryText { get; set; } = "";

    /// <summary>False for Windows' critical processes and AuraBar itself.</summary>
    [ObservableProperty]
    public partial bool CanEnd { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenLocation))]
    public partial bool HasPath { get; set; }

    public bool CanOpenLocation => HasPath;

    /// <summary>Ends exactly the given processes — the ones the user was shown when confirming.</summary>
    public Task EndAsync(string imageName, string displayName, IReadOnlyList<int> pids) =>
        _owner.EndAsync(imageName, displayName, pids);

    [RelayCommand]
    private void OpenLocation() => _owner.OpenLocation(ExecutablePath);
}

/// <summary>
/// System tab. Samples every two seconds on a background thread — only while the tab is visible;
/// hiding it stops the timer and closes the performance counters.
/// </summary>
public sealed partial class SystemViewModel : ObservableObject
{
    private const int RowCount = 5;
    private static readonly TimeSpan FirstTick = TimeSpan.FromMilliseconds(700); // CPU deltas need two readings
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly SystemMonitor _monitor;
    private readonly PanelHost _host;
    private readonly IAppLogger _logger;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _timer;
    private readonly ConcurrentDictionary<string, (string Name, string? Path)> _identities = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ImageSource?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<double> _cpu = [];
    private readonly List<double> _memory = [];
    private readonly List<double> _gpu = [];
    private SystemSample? _last;
    private UsageMetric _metric = UsageMetric.Cpu;
    private bool _active;
    private bool _sampling;
    private (long Received, long Sent, long Timestamp)? _network; // the previous reading, for the speed

    internal SystemViewModel(SystemMonitor monitor, PanelHost host, IAppLogger logger)
    {
        _monitor = monitor;
        _host = host;
        _logger = logger;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _timer = _dispatcher.CreateTimer();
        _timer.Tick += (_, _) => _ = TickAsync();

        var info = SystemMonitor.Info;
        CpuName = info.CpuName.Length > 0 ? info.CpuName : Loc.T("Processor");
        CpuThreadsText = info.LogicalCores == 1 ? Loc.T("1 thread") : Loc.T("{0} threads", info.LogicalCores);
        GpuName = info.GpuName.Length > 0 ? Clean(info.GpuName) : Loc.T("No GPU counters");
        GpuMemoryText = info.GpuMemoryBytes > 0 ? $"{SystemMath.FormatBytes(info.GpuMemoryBytes)} VRAM" : "";
        CpuDetail = info.CpuName.Length > 0 ? $"{info.CpuName} · {info.LogicalCores} threads" : $"{info.LogicalCores} threads";
        GpuDetail = (info.GpuName.Length > 0, info.GpuMemoryBytes > 0) switch
        {
            (true, true) => $"{Clean(info.GpuName)} · {SystemMath.FormatBytes(info.GpuMemoryBytes)} VRAM",
            (true, false) => Clean(info.GpuName),
            _ => "",
        };
    }

    /// <summary>The heaviest apps by the chosen metric.</summary>
    public ObservableCollection<AppRowViewModel> Rows { get; } = [];

    [ObservableProperty]
    public partial string CpuText { get; set; } = "–";

    [ObservableProperty]
    public partial string MemoryText { get; set; } = "–";

    [ObservableProperty]
    public partial string GpuText { get; set; } = "–";

    public string CpuDetail { get; }

    /// <summary>"9.9 of 16 GB".</summary>
    [ObservableProperty]
    public partial string MemoryDetail { get; set; } = "";

    public string GpuDetail { get; }

    [ObservableProperty]
    public partial IReadOnlyList<double>? CpuHistory { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<double>? MemoryHistory { get; set; }

    [ObservableProperty]
    public partial IReadOnlyList<double>? GpuHistory { get; set; }

    /// <summary>The rings: load from 0 to 1.</summary>
    [ObservableProperty]
    public partial double CpuShare { get; set; }

    /// <inheritdoc cref="CpuShare"/>
    [ObservableProperty]
    public partial double MemoryShare { get; set; }

    /// <inheritdoc cref="CpuShare"/>
    [ObservableProperty]
    public partial double GpuShare { get; set; }

    /// <summary>Processor name ("Intel Core i5-6400").</summary>
    public string CpuName { get; }

    /// <summary>"4 threads".</summary>
    public string CpuThreadsText { get; }

    /// <summary>Graphics card name; "No GPU counters" when Windows reports none.</summary>
    public string GpuName { get; }

    /// <summary>"2 GB VRAM"; empty when unknown.</summary>
    public string GpuMemoryText { get; }

    public bool HasGpuMemory => GpuMemoryText.Length > 0;

    /// <summary>"229 proc".</summary>
    [ObservableProperty]
    public partial string ProcessText { get; set; } = "";

    /// <summary>"3.1 / 7.9 GB".</summary>
    [ObservableProperty]
    public partial string MemoryUsedText { get; set; } = "";

    /// <summary>"4.8 GB free".</summary>
    [ObservableProperty]
    public partial string MemoryFreeText { get; set; } = "";

    /// <summary>"RAM" — the metric the list is ranked by, for its heading.</summary>
    [ObservableProperty]
    public partial string MetricLabel { get; set; } = "CPU";

    /// <summary>"Disk C:".</summary>
    [ObservableProperty]
    public partial string DiskTitle { get; set; } = Loc.T("Disk");

    /// <summary>"412 / 931 GB".</summary>
    [ObservableProperty]
    public partial string DiskText { get; set; } = "–";

    /// <summary>"44%".</summary>
    [ObservableProperty]
    public partial string DiskPercentText { get; set; } = "";

    /// <summary>"↓ 1.2 MB/s  ↑ 300 KB/s".</summary>
    [ObservableProperty]
    public partial string NetworkText { get; set; } = "–";

    /// <summary>"5 h 12 m".</summary>
    [ObservableProperty]
    public partial string UptimeText { get; set; } = "";

    /// <summary>"since 15:35".</summary>
    [ObservableProperty]
    public partial string UptimeSince { get; set; } = "";

    // ── Lifetime ────────────────────────────────────────────────────────────

    /// <summary>The tab became visible: open the counters and start the two-second timer.</summary>
    internal void Activate()
    {
        if (_active)
            return;
        _active = true;

        _monitor.Start();
        _network = null;
        ShowUptime();
        _ = ShowDiskAsync();
        _timer.Interval = FirstTick;
        _timer.Start();
        _logger.Debug("Timer started: system monitor.");
        _ = TickAsync(); // primes the deltas; real numbers follow on the first timer tick
    }

    /// <summary>The tab or the panel was hidden: stop sampling and close the counters.</summary>
    internal void Deactivate()
    {
        if (!_active)
            return;
        _active = false;

        _timer.Stop();
        _logger.Debug("Timer stopped: system monitor.");
        _monitor.Stop();
        _cpu.Clear();
        _memory.Clear();
        _gpu.Clear();
        _last = null;
    }

    [RelayCommand]
    private void SetMetric(string metric)
    {
        _metric = Enum.Parse<UsageMetric>(metric);
        MetricLabel = _metric == UsageMetric.Memory ? "RAM" : _metric.ToString().ToUpperInvariant();
        if (_last is { } sample)
            ShowApps(sample, SystemMath.TopApps(sample.Processes, _metric, RowCount));
    }

    // ── Sampling ────────────────────────────────────────────────────────────

    private async Task TickAsync()
    {
        if (!_active || _sampling)
            return; // hidden, or the previous sample is still being taken
        _sampling = true;
        try
        {
            var metric = _metric;
            var (sample, apps, network) = await Task.Run(() =>
            {
                var s = _monitor.Sample();
                var top = SystemMath.TopApps(s.Processes, metric, RowCount);
                foreach (var app in top)
                    Identify(app); // file lookups stay off the UI thread
                return (s, top, SystemMonitor.NetworkTotals());
            });

            if (!_active)
                return;
            ShowNetwork(network);
            ShowUptime();
            _timer.Interval = Interval;
            if (_last is null)
            {
                _last = sample; // the priming sample has no CPU deltas yet; do not draw it
                ShowTotals(sample, record: false);
                ShowApps(sample, apps);
                return;
            }

            _last = sample;
            ShowTotals(sample, record: true);
            if (metric == _metric)
                ShowApps(sample, apps);
        }
        catch (Exception ex)
        {
            _logger.Error("System sampling failed.", ex);
        }
        finally
        {
            _sampling = false;
        }
    }

    private void ShowTotals(SystemSample sample, bool record)
    {
        MemoryText = Whole(sample.MemoryPercent);
        MemoryDetail = $"{Gigabytes(sample.MemoryUsedBytes)} of {SystemMath.FormatBytes(sample.MemoryTotalBytes)}";
        MemoryShare = sample.MemoryPercent / 100;
        MemoryUsedText = $"{Gigabytes(sample.MemoryUsedBytes)} / {SystemMath.FormatBytes(sample.MemoryTotalBytes)}";
        MemoryFreeText = Loc.T("{0} free", SystemMath.FormatBytes(sample.MemoryTotalBytes - sample.MemoryUsedBytes));
        ProcessText = string.Create(CultureInfo.InvariantCulture, $"{sample.Processes.Count} proc");
        if (!record)
            return;

        CpuText = Whole(sample.CpuPercent);
        GpuText = sample.GpuPercent is { } gpu ? Whole(gpu) : "–";
        CpuShare = sample.CpuPercent / 100;
        GpuShare = (sample.GpuPercent ?? 0) / 100;
        CpuHistory = Append(_cpu, sample.CpuPercent);
        MemoryHistory = Append(_memory, sample.MemoryPercent);
        if (sample.GpuPercent is { } value)
            GpuHistory = Append(_gpu, value);
    }

    private void ShowApps(SystemSample sample, IReadOnlyList<AppUsage> apps)
    {
        while (Rows.Count > apps.Count)
            Rows.RemoveAt(Rows.Count - 1);
        while (Rows.Count < apps.Count)
            Rows.Add(new AppRowViewModel(this));

        // The longest bar stops short of the full width, as in the design.
        var scale = apps.Count > 0 ? Math.Max(apps[0].Value(_metric), double.Epsilon) * 1.3 : 1;
        for (var i = 0; i < apps.Count; i++)
        {
            var app = apps[i];
            var row = Rows[i];
            var (name, path) = _identities.TryGetValue(app.Name, out var known) ? known : (Fallback(app.Name), null);

            row.ImageName = app.Name;
            row.Pids = app.Pids;
            row.ExecutablePath = path;
            row.HasPath = path is not null;
            row.Name = name;
            row.Detail = app.Pids.Count == 1 ? "1 process" : $"{app.Pids.Count} processes";
            row.Letter = name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "?";
            row.LetterColor = ColorFor(app.Name);
            row.BarValue = Math.Clamp(app.Value(_metric) / scale, 0, 1);
            row.ValueText = SystemMath.FormatPercent(_metric switch
            {
                UsageMetric.Cpu => app.CpuPercent,
                UsageMetric.Gpu => app.GpuPercent,
                _ => sample.MemoryTotalBytes > 0 ? 100.0 * app.MemoryBytes / sample.MemoryTotalBytes : 0,
            });
            row.MemoryText = SystemMath.FormatBytes(app.MemoryBytes);
            row.PrimaryText = _metric == UsageMetric.Memory ? row.MemoryText : row.ValueText;
            row.CanEnd = ProcessTerminator.CanEnd(app.Name, app.Pids);
            SetIcon(row, path);
        }
    }

    // ── Disk, network, uptime ───────────────────────────────────────────────

    private async Task ShowDiskAsync()
    {
        var (name, used, total) = await Task.Run(SystemMonitor.SystemDrive);
        if (!_active || total <= 0)
            return;
        DiskTitle = Loc.T("Disk {0}", name);
        DiskText = SystemMath.FormatDisk(used, total);
        DiskPercentText = Whole(100.0 * used / total);
    }

    /// <summary>Turns two readings of the adapters' byte counters into a speed.</summary>
    private void ShowNetwork((long Received, long Sent) totals)
    {
        var now = Stopwatch.GetTimestamp();
        if (_network is { } last)
        {
            var seconds = Stopwatch.GetElapsedTime(last.Timestamp, now).TotalSeconds;
            if (seconds > 0.2 && totals.Received >= last.Received && totals.Sent >= last.Sent)
            {
                NetworkText = $"↓ {SystemMath.FormatRate((totals.Received - last.Received) / seconds)}  ↑ {SystemMath.FormatRate((totals.Sent - last.Sent) / seconds)}";
            }
        }

        _network = (totals.Received, totals.Sent, now);
    }

    private void ShowUptime()
    {
        var uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var started = DateTime.Now - uptime;
        var time = started.ToString(RegionalSettings.Uses24HourClock ? "HH:mm" : "h:mm tt", CultureInfo.InvariantCulture);
        UptimeText = SystemMath.FormatUptime(uptime);
        UptimeSince = Loc.T("since {0}", started.Date == DateTime.Today ? time : Loc.Date(started, "d MMM"));
    }

    // ── Names and icons ─────────────────────────────────────────────────────

    /// <summary>Finds the app's executable and friendly name once per image name. Background thread.</summary>
    private void Identify(AppUsage app)
    {
        if (_identities.ContainsKey(app.Name))
            return;

        string? path = null;
        foreach (var pid in app.Pids)
        {
            path = SystemMonitor.GetExecutablePath(pid);
            if (path is not null)
                break;
        }

        var name = path is not null ? SystemMonitor.GetDescription(path) : null;
        _identities[app.Name] = (name ?? Fallback(app.Name), path);
    }

    private void SetIcon(AppRowViewModel row, string? path)
    {
        if (path is null)
        {
            row.Icon = null;
            return;
        }

        if (_icons.TryGetValue(path, out var cached))
        {
            row.Icon = cached;
            return;
        }

        row.Icon = null;
        _icons[path] = null; // being loaded; do not start it twice
        _ = LoadIconAsync(path);
    }

    private async Task LoadIconAsync(string path)
    {
        var icon = await AppIcons.LoadAsync(path);
        if (icon is null)
            return;
        if (_icons.Count > 64)
            _icons.Clear(); // a crude cap; icons are a few kilobytes each
        _icons[path] = icon;
        foreach (var row in Rows)
        {
            if (string.Equals(row.ExecutablePath, path, StringComparison.OrdinalIgnoreCase))
                row.Icon = icon;
        }
    }

    // ── Actions ─────────────────────────────────────────────────────────────

    internal async Task EndAsync(string imageName, string displayName, IReadOnlyList<int> pids)
    {
        _logger.Info($"End task confirmed: {imageName} ({pids.Count} processes).");
        var ended = await Task.Run(() => ProcessTerminator.End(imageName, pids));
        _host.Toast(Loc.T(ended > 0 ? "Ended {0}" : "Could not end {0}", displayName));
        _ = TickAsync();
    }

    internal void OpenLocation(string? path)
    {
        if (path is null)
            return;
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _logger.Error("Could not open the file location.", ex);
            _host.Toast(Loc.T("Could not open the file location"));
        }
    }

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static double[] Append(List<double> history, double value)
    {
        history.Add(value);
        if (history.Count > Sparkline.Capacity)
            history.RemoveAt(0);
        return [.. history];
    }

    private static string Whole(double percent) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Round(Math.Clamp(percent, 0, 100)):0}");

    private static string Gigabytes(long bytes) =>
        string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024 * 1024):0.0}");

    private static string Clean(string name) =>
        string.Join(' ', name.Replace("(R)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", "", StringComparison.OrdinalIgnoreCase)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    // "chrome.exe" → "Chrome" when the executable carries no description.
    private static string Fallback(string imageName)
    {
        var name = imageName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? imageName[..^4] : imageName;
        return name.Length == 0 ? imageName : char.ToUpperInvariant(name[0]) + name[1..];
    }

    private static Color ColorFor(string name)
    {
        var hash = 0;
        foreach (var c in name)
            hash = (hash * 31 + char.ToLowerInvariant(c)) & 0x7FFFFFFF;
        var hex = FolderService.Palette[hash % FolderService.Palette.Count];
        var rgb = uint.Parse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }
}
