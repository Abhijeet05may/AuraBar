using System.ComponentModel;
using AuraBar.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace AuraBar.App.Controls;

public sealed partial class AppRow : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(AppRowViewModel), typeof(AppRow),
        new PropertyMetadata(null, static (d, e) => ((AppRow)d).OnViewModelChanged(e.OldValue as AppRowViewModel)));

    // What the confirmation is about. Captured when it opens: the row itself keeps updating
    // every two seconds and may show a different app by the time the user confirms.
    private (string ImageName, string DisplayName, IReadOnlyList<int> Pids)? _pendingEnd;

    public AppRow()
    {
        InitializeComponent();
    }

    public AppRowViewModel? ViewModel
    {
        get => (AppRowViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    private void OnViewModelChanged(AppRowViewModel? old)
    {
        if (old is not null)
            old.PropertyChanged -= OnRowPropertyChanged;
        if (ViewModel is { } row)
            row.PropertyChanged += OnRowPropertyChanged;
        Bindings.Update();
        ShowLetterColor();
    }

    private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppRowViewModel.LetterColor))
            ShowLetterColor();
    }

    private void ShowLetterColor()
    {
        if (ViewModel is { } row)
            LetterTile.Background = new SolidColorBrush(row.LetterColor);
    }

    private void OnHoverStarted(object sender, RoutedEventArgs e) => VisualStateManager.GoToState(this, "Hovered", false);

    private void OnHoverEnded(object sender, RoutedEventArgs e)
    {
        // Stay highlighted while the confirmation for this row is open.
        if (!EndFlyout.IsOpen)
            VisualStateManager.GoToState(this, "Resting", false);
    }

    private void OnEndFromMenu(object sender, RoutedEventArgs e) => EndFlyout.ShowAt(EndButton);

    private void OnEndFlyoutOpening(object? sender, object e)
    {
        if (ViewModel is not { CanEnd: true } row)
        {
            _pendingEnd = null;
            EndQuestion.Text = "This app cannot be ended.";
            return;
        }

        _pendingEnd = (row.ImageName, row.Name, row.Pids);
        EndQuestion.Text = row.Pids.Count == 1
            ? $"End {row.Name}?"
            : $"End {row.Name} ({row.Pids.Count} processes)?";
    }

    private async void OnConfirmEnd(object sender, RoutedEventArgs e)
    {
        EndFlyout.Hide();
        VisualStateManager.GoToState(this, "Resting", false);
        if (_pendingEnd is { } pending && ViewModel is { } row)
            await row.EndAsync(pending.ImageName, pending.DisplayName, pending.Pids);
        _pendingEnd = null;
    }
}
