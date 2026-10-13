using System.ComponentModel;
using System.Globalization;
using AuraBar.App.Shell;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AuraBar.App.ViewModels;

/// <summary>
/// Power tab. It only ever acts on a confirmed request from the page (a completed hold, or a
/// click on Lock / the timer buttons); nothing here runs on its own.
/// </summary>
public sealed partial class PowerViewModel : ObservableObject
{
    // The panel is closed first so it is not on screen (or in a screenshot of the session)
    // when Windows starts closing things.
    private static readonly TimeSpan DelayAfterHide = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// Set the environment variable <c>AURABAR_POWER_DRYRUN=1</c> before starting AuraBar to try
    /// the Power tab without consequences: confirmed actions are only logged and announced.
    /// </summary>
    public const string DryRunVariable = "AURABAR_POWER_DRYRUN";

    private static readonly bool IsDryRun = Environment.GetEnvironmentVariable(DryRunVariable) == "1";

    private readonly PowerService _power;
    private readonly PanelHost _host;
    private readonly IAppLogger _logger;

    internal PowerViewModel(PowerService power, PanelHost host, IAppLogger logger)
    {
        _power = power;
        _host = host;
        _logger = logger;
        IsHibernateAvailable = PowerService.IsHibernateAvailable;
    }

    /// <summary>Raised when the tab or the panel is hidden, so tiles drop any hold in progress.</summary>
    public event EventHandler? Deactivated;

    /// <summary>False on PCs where hibernation is turned off; the tile is hidden then.</summary>
    public bool IsHibernateAvailable { get; }

    /// <summary>Delay chosen for "Shut down later".</summary>
    [ObservableProperty]
    public partial int TimerMinutes { get; set; } = 30;

    /// <summary>True between "Start timer" and "Cancel" (for this run of AuraBar).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTimerIdle))]
    public partial bool IsTimerRunning { get; set; }

    /// <summary>"Shuts down at 22:15".</summary>
    [ObservableProperty]
    public partial string TimerText { get; set; } = "";

    /// <summary>When the scheduled shutdown happens; <c>null</c> while no timer runs. The notch counts down to it.</summary>
    [ObservableProperty]
    public partial DateTimeOffset? ShutdownAt { get; set; }

    public bool IsTimerIdle => !IsTimerRunning;

    internal void Deactivate() => Deactivated?.Invoke(this, EventArgs.Empty);

    /// <summary>Runs a power action the user has just confirmed.</summary>
    public async Task ExecuteAsync(PowerAction action)
    {
        if (IsDryRun)
        {
            _logger.Info($"Power action (dry run, not executed): {action}.");
            _host.Toast($"Dry run — would {Describe(action)} now");
            return;
        }

        try
        {
            if (action != PowerAction.Lock)
            {
                _host.Hide();
                await Task.Delay(DelayAfterHide);
            }

            _logger.Info($"Power action: {action}.");
            _power.Execute(action);
        }
        catch (Win32Exception ex)
        {
            _logger.Error($"Power action {action} failed.", ex);
            _host.Toast($"Windows refused to {Describe(action)}");
        }
    }

    [RelayCommand]
    private void SetTimerMinutes(string minutes) =>
        TimerMinutes = int.Parse(minutes, CultureInfo.InvariantCulture);

    [RelayCommand]
    private async Task StartTimerAsync()
    {
        var delay = TimeSpan.FromMinutes(TimerMinutes);
        try
        {
            if (!IsDryRun)
                await _power.ScheduleShutdownAsync(delay);
            _logger.Info($"Shutdown scheduled in {TimerMinutes} min.");
            TimerText = "Shuts down at " + DateTime.Now.Add(delay).ToString("HH:mm", CultureInfo.InvariantCulture);
            IsTimerRunning = true;
            ShutdownAt = DateTimeOffset.Now.Add(delay);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _logger.Error("Could not schedule the shutdown.", ex);
            _host.Toast(Loc.T("Could not start the shutdown timer"));
        }
    }

    [RelayCommand]
    private async Task CancelTimerAsync()
    {
        try
        {
            if (!IsDryRun)
                await _power.CancelScheduledShutdownAsync();
            _logger.Info("Scheduled shutdown cancelled.");
            IsTimerRunning = false;
            ShutdownAt = null;
            _host.Toast(Loc.T("Shutdown timer cancelled"));
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            _logger.Error("Could not cancel the scheduled shutdown.", ex);
            _host.Toast(Loc.T("Could not cancel the shutdown timer"));
        }
    }

    private static string Describe(PowerAction action) => action switch
    {
        PowerAction.Lock => "lock",
        PowerAction.Sleep => "sleep",
        PowerAction.Hibernate => "hibernate",
        PowerAction.SignOut => "sign out",
        PowerAction.Restart => "restart",
        _ => "shut down",
    };
}
