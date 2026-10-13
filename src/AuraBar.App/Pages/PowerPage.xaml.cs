using AuraBar.App.Controls;
using AuraBar.App.ViewModels;
using AuraBar.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AuraBar.App.Pages;

public sealed partial class PowerPage : Page
{
    public PowerPage(PowerViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        if (!viewModel.IsHibernateAvailable)
        {
            // No hibernation on this PC: drop the tile and let Sleep take its place too.
            HibernateTile.Visibility = Visibility.Collapsed;
            Grid.SetColumnSpan(SleepTile, 2);
        }

        // Leaving the tab or closing the panel abandons a hold in progress.
        viewModel.Deactivated += (_, _) =>
        {
            foreach (var tile in new[] { LockTile, SleepTile, HibernateTile, SignOutTile, RestartTile, ShutDownTile })
                tile.CancelHold();
        };
    }

    public PowerViewModel ViewModel { get; }

    // Each handler runs only after its tile raised Confirmed — i.e. after a completed 1 s hold
    // (or a click, for Lock).
    private async void OnLock(object? sender, EventArgs e) => await ViewModel.ExecuteAsync(PowerAction.Lock);

    private async void OnSleep(object? sender, EventArgs e) => await ViewModel.ExecuteAsync(PowerAction.Sleep);

    private async void OnHibernate(object? sender, EventArgs e) => await ViewModel.ExecuteAsync(PowerAction.Hibernate);

    private async void OnSignOut(object? sender, EventArgs e) => await ViewModel.ExecuteAsync(PowerAction.SignOut);

    private async void OnRestart(object? sender, EventArgs e) => await ViewModel.ExecuteAsync(PowerAction.Restart);

    private async void OnShutDown(object? sender, EventArgs e) => await ViewModel.ExecuteAsync(PowerAction.ShutDown);
}
