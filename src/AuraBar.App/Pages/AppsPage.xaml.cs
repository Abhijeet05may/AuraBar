using AuraBar.App.ViewModels;
using AuraBar.Core.Models;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace AuraBar.App.Pages;

public sealed partial class AppsPage : Page
{
    public AppsPage(AppsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        viewModel.SelectionMoved += (_, row) => List.ScrollIntoView(row);
        // Queued, so it runs after the shell has finished opening (which focuses the tab bar).
        viewModel.Shown += (_, _) => DispatcherQueue.TryEnqueue(() => SearchBox.Focus(FocusState.Programmatic));
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(AppsViewModel.IsAddingSnippet))
                return;
            // The form opened: type the name. It closed: back to searching.
            var target = viewModel.IsAddingSnippet ? SnippetKeyBox : SearchBox;
            DispatcherQueue.TryEnqueue(() =>
            {
                target.Focus(FocusState.Programmatic);
                target.SelectionStart = target.Text.Length;
            });
        };
        Loaded += (_, _) => SearchBox.Focus(FocusState.Programmatic);
    }

    public AppsViewModel ViewModel { get; }

    /// <summary>
    /// The list is driven from the search box: ↑↓ move, Enter opens (Ctrl: as administrator,
    /// Shift: show in folder), Ctrl+S stars, Tab hands the text to the Ask tab.
    /// </summary>
    private async void OnSearchKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var control = IsDown(VirtualKey.Control);
        var shift = IsDown(VirtualKey.Shift);
        switch (e.Key)
        {
            case VirtualKey.Down:
                e.Handled = true;
                ViewModel.MoveSelection(1);
                break;
            case VirtualKey.Up:
                e.Handled = true;
                ViewModel.MoveSelection(-1);
                break;
            case VirtualKey.Enter:
                e.Handled = true;
                await ViewModel.OpenSelectedAsync(asAdministrator: control, showLocation: shift);
                break;
            case VirtualKey.S when control:
                e.Handled = true;
                ViewModel.ToggleStar();
                break;
            // Plain Tab with something typed; otherwise Tab keeps its usual meaning.
            case VirtualKey.Tab when !control && !shift && SearchBox.Text.Trim().Length > 0:
                e.Handled = true;
                ViewModel.AskAi();
                break;
        }
    }

    private async void OnItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is not LauncherRow row || row.IsHeader)
            return;
        ViewModel.Select(row);
        await ViewModel.OpenSelectedAsync();
    }

    private async void OnSnippetClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Snippet snippet })
            await ViewModel.PasteSnippetAsync(snippet);
    }

    private void OnSnippetRemove(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Snippet snippet })
            ViewModel.RemoveSnippet(snippet);
    }

    private void OnSnippetKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
            return;
        e.Handled = true;
        ViewModel.SaveSnippetCommand.Execute(null);
    }

    // With the snippet form open, Esc closes the form instead of the panel.
    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape || !ViewModel.IsAddingSnippet)
            return;
        e.Handled = true;
        ViewModel.CancelSnippetCommand.Execute(null);
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
