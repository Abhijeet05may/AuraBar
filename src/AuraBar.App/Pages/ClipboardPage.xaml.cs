using System.Globalization;
using AuraBar.App.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace AuraBar.App.Pages;

public sealed partial class ClipboardPage : Page
{
    public ClipboardPage(ClipboardViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        viewModel.SelectionMoved += (_, row) => List.ScrollIntoView(row);
        // Queued, so it runs after the shell has finished opening (which focuses the tab bar).
        viewModel.Shown += (_, _) => DispatcherQueue.TryEnqueue(() => SearchBox.Focus(FocusState.Programmatic));
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ClipboardViewModel.FilterIndex))
                ShowFilter();
        };

        // Like a launcher: the keyboard is in the search box as soon as the tab shows.
        Loaded += (_, _) =>
        {
            ShowFilter();
            SearchBox.Focus(FocusState.Programmatic);
        };
    }

    public ClipboardViewModel ViewModel { get; }

    private void ShowFilter()
    {
        var index = ViewModel.FilterIndex.ToString(CultureInfo.InvariantCulture);
        foreach (var child in FilterChips.Children)
        {
            if (child is RadioButton chip)
                chip.IsChecked = (string)chip.Tag == index;
        }
    }

    private void OnFilterClick(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string index })
            ViewModel.FilterIndex = int.Parse(index, CultureInfo.InvariantCulture);
        SearchBox.Focus(FocusState.Programmatic);
    }

    private void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is ClipRow row)
            ViewModel.Select(row);
        SearchBox.Focus(FocusState.Programmatic);
    }

    /// <summary>
    /// The list is driven from the search box, so typing and choosing never need a change of focus:
    /// ↑↓ move, Enter pastes, Tab changes the filter, Ctrl+P pins, Del removes, Ctrl+C copies.
    /// </summary>
    private void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var control = IsDown(VirtualKey.Control);
        switch (e.Key)
        {
            case VirtualKey.Down:
                ViewModel.MoveSelection(1);
                break;
            case VirtualKey.Up:
                ViewModel.MoveSelection(-1);
                break;
            case VirtualKey.Enter:
                ViewModel.PasteCommand.Execute(null);
                break;
            // Plain Tab changes the filter; Shift+Tab and Ctrl+Tab keep their usual meaning.
            case VirtualKey.Tab when !control && !IsDown(VirtualKey.Shift):
                ViewModel.NextFilter();
                break;
            case VirtualKey.P when control:
                ViewModel.TogglePinCommand.Execute(null);
                break;
            // Only when they would do nothing in the box itself.
            case VirtualKey.Delete when SearchBox.Text.Length == 0:
                ViewModel.RemoveCommand.Execute(null);
                break;
            case VirtualKey.C when control && SearchBox.SelectionLength == 0:
                ViewModel.CopyCommand.Execute(null);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
