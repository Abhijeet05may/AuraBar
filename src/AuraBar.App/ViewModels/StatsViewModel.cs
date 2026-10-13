using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AuraBar.App.ViewModels;

/// <summary>
/// Stats tab: the system monitor and the internet speed test on one page. The two view models do
/// the work — sampling every two seconds only while the tab is visible, a speed test only when
/// asked — and this one adds what the page needs on top: asking before a task is ended.
/// </summary>
public sealed partial class StatsViewModel : ObservableObject
{
    private AppRowViewModel? _pendingEnd;

    internal StatsViewModel(SystemViewModel system, SpeedViewModel speed)
    {
        System = system;
        Speed = speed;
    }

    /// <summary>CPU, GPU, memory, top apps, disk, network, uptime.</summary>
    public SystemViewModel System { get; }

    /// <summary>The internet speed test.</summary>
    public SpeedViewModel Speed { get; }

    /// <summary>True while "End … ?" is being asked.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotConfirmingEnd))]
    public partial bool IsConfirmingEnd { get; set; }

    public bool IsNotConfirmingEnd => !IsConfirmingEnd;

    /// <summary>"End Google Chrome? Unsaved work in it will be lost."</summary>
    [ObservableProperty]
    public partial string EndQuestion { get; set; } = "";

    internal void Activate()
    {
        IsConfirmingEnd = false;
        System.Activate();
        Speed.Activate();
    }

    internal void Deactivate()
    {
        IsConfirmingEnd = false;
        _pendingEnd = null;
        System.Deactivate();
        Speed.Deactivate();
    }

    /// <summary>"End task" was chosen for a row: ask first — nothing is ended without a second click.</summary>
    public void RequestEnd(AppRowViewModel row)
    {
        if (!row.CanEnd)
            return;
        _pendingEnd = row;
        EndQuestion = AuraBar.Core.Services.Loc.T("End {0}? Unsaved work in it will be lost.", row.Name);
        IsConfirmingEnd = true;
    }

    [RelayCommand]
    private async Task ConfirmEndAsync()
    {
        var row = _pendingEnd;
        _pendingEnd = null;
        IsConfirmingEnd = false;
        if (row is not null)
            await row.EndAsync(row.ImageName, row.Name, row.Pids);
    }

    [RelayCommand]
    private void CancelEnd()
    {
        _pendingEnd = null;
        IsConfirmingEnd = false;
    }
}
