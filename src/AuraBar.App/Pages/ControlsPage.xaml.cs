using AuraBar.App.Controls;
using AuraBar.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AuraBar.App.Pages;

public sealed partial class ControlsPage : Page
{
    public ControlsPage(ControlsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        // When a list opens, the keyboard goes to it; Esc (or the close button) gives it back.
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ControlsViewModel.IsListOpen) && viewModel.IsListOpen)
                ListClose.Focus(FocusState.Programmatic);
        };
    }

    public ControlsViewModel ViewModel { get; }

    /// <summary>The volume slider takes the whole row when there is no brightness slider.</summary>
    public int VolumeSpan(bool hasBrightness) => hasBrightness ? 1 : 2;

    /// <summary>"Speakers · Spotify".</summary>
    public string Source(string output, string app) =>
        output.Length == 0 ? app : app.Length == 0 ? output : $"{output} · {app}";

    public Visibility HasText(string text) => text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Hidden while the list covers this part of the page.</summary>
    public Visibility Unless(bool hidden) => hidden ? Visibility.Collapsed : Visibility.Visible;

    private void OnWifiClick(object sender, RoutedEventArgs e) => ViewModel.ToggleWifiCommand.Execute(null);

    private void OnWifiChevron(object sender, RoutedEventArgs e) => ViewModel.ShowWifiListCommand.Execute(null);

    private void OnBluetoothClick(object sender, RoutedEventArgs e) => ViewModel.ToggleBluetoothCommand.Execute(null);

    private void OnBluetoothChevron(object sender, RoutedEventArgs e) => ViewModel.ShowBluetoothListCommand.Execute(null);

    private void OnOutputClick(object sender, RoutedEventArgs e) => ViewModel.ShowOutputListCommand.Execute(null);

    private void OnNightLightClick(object sender, RoutedEventArgs e) => ViewModel.OpenNightLightCommand.Execute(null);

    private void OnDarkClick(object sender, RoutedEventArgs e) => ViewModel.ToggleDarkCommand.Execute(null);

    private void OnHotspotClick(object sender, RoutedEventArgs e) => ViewModel.ToggleHotspotCommand.Execute(null);

    private void OnVolume(object? sender, LevelChange change) => ViewModel.Media.SetVolume(change);

    private void OnMuteClick(object sender, RoutedEventArgs e) => ViewModel.Media.ToggleMute();

    private void OnBrightness(object? sender, LevelChange change) => ViewModel.SetBrightness(change);

    private void OnSeek(object? sender, LevelChange change) => ViewModel.Media.Seek(change);

    private async void OnListItemClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ControlListItem item })
            await ViewModel.PickAsync(item);
    }

    // With a list open, Esc closes the list instead of the panel.
    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape || !ViewModel.IsListOpen)
            return;
        e.Handled = true;
        ViewModel.CloseListCommand.Execute(null);
    }
}
