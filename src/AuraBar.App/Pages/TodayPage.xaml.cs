using System.Globalization;
using AuraBar.App.Shell;
using AuraBar.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AuraBar.App.Pages;

public sealed partial class TodayPage : Page
{
    public TodayPage(TodayViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        viewModel.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(TodayViewModel.FocusShare):
                    ShowRing();
                    break;
                case nameof(TodayViewModel.FocusMinutes):
                    ShowPreset();
                    break;
                // An inline form opened: put the keyboard in it.
                case nameof(TodayViewModel.IsEditingCity) when viewModel.IsEditingCity:
                    DispatcherQueue.TryEnqueue(() => CityBox.Focus(FocusState.Programmatic));
                    break;
                case nameof(TodayViewModel.IsAddingEvent) when viewModel.IsAddingEvent:
                    DispatcherQueue.TryEnqueue(() => EventTitleBox.Focus(FocusState.Programmatic));
                    break;
            }
        };
        Loaded += (_, _) =>
        {
            ShowRing();
            ShowPreset();
        };
    }

    public TodayViewModel ViewModel { get; }

    /// <summary>Draws the focus ring: one long dash whose length is the share of time left.</summary>
    private void ShowRing()
    {
        // Dash lengths are measured in stroke widths.
        var stroke = Tokens.Number("Today.RingStroke");
        var circumference = Math.PI * (Tokens.Number("Today.RingSize") - stroke) / stroke;
        var share = Math.Clamp(ViewModel.FocusShare, 0, 1);
        FocusRing.Visibility = share > 0.001 ? Visibility.Visible : Visibility.Collapsed;
        FocusRing.StrokeDashArray = [circumference * share, circumference * 2];
    }

    private void ShowPreset()
    {
        var minutes = ViewModel.FocusMinutes.ToString(CultureInfo.InvariantCulture);
        foreach (var child in Presets.Children)
        {
            if (child is RadioButton chip)
                chip.IsChecked = (string)chip.Tag == minutes;
        }
    }

    private void OnPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string minutes })
            ViewModel.SetFocusMinutes(int.Parse(minutes, CultureInfo.InvariantCulture));
    }

    private void OnDayClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: DayCell cell })
            ViewModel.SelectDay(cell);
    }

    private void OnTodoToggle(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TodoRow row })
            ViewModel.ToggleTodo(row);
    }

    private void OnTodoDelete(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: TodoRow row })
            ViewModel.DeleteTodo(row);
    }

    private void OnTodoKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        e.Handled = true;
        ViewModel.AddTodoCommand.Execute(null);
    }

    private void OnCityKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        e.Handled = true;
        ViewModel.SaveCityCommand.Execute(null);
    }

    private void OnEventKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        e.Handled = true;
        ViewModel.AddEventCommand.Execute(null);
    }

    // With an inline form open, Esc closes the form instead of the panel.
    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape)
            return;

        if (ViewModel.IsEditingCity)
            ViewModel.CancelCityCommand.Execute(null);
        else if (ViewModel.IsAddingEvent)
            ViewModel.CancelAddEventCommand.Execute(null);
        else
            return;
        e.Handled = true;
    }
}
