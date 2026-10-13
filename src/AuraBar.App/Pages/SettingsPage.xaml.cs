using AuraBar.App.ViewModels;
using AuraBar.Core.Models;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using Windows.UI.Core;

namespace AuraBar.App.Pages;

public sealed partial class SettingsPage : Page
{
    public SettingsPage(SettingsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        // An editable box does not show text given to it before it is on screen, so the saved
        // choices are put in again once it is, and whenever the page is filled anew.
        Loaded += (_, _) => ShowChoices();
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SettingsViewModel.Model) or nameof(SettingsViewModel.LiveModel) or nameof(SettingsViewModel.LiveVoice))
                DispatcherQueue.TryEnqueue(ShowChoices);
        };
    }

    private void ShowChoices()
    {
        Show(ModelBox, ViewModel.Model);
        Show(LiveModelBox, ViewModel.LiveModel);
        Show(VoiceBox, ViewModel.LiveVoice);
    }

    private static void Show(ComboBox box, string value)
    {
        if (!box.IsLoaded || value.Length == 0)
            return;
        if (box.Items.Contains(value))
        {
            if (!Equals(box.SelectedItem, value))
                box.SelectedItem = value;
        }
        else if (box.Text != value)
        {
            box.Text = value;
        }
    }

    public SettingsViewModel ViewModel { get; }

    /// <summary>
    /// While a hotkey is being recorded, the next key press — with its modifiers — becomes the
    /// new hotkey. Handled in the tunnelling phase so Esc cancels the recording instead of
    /// closing the panel.
    /// </summary>
    private void OnPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (!ViewModel.IsRecordingHotkey)
            return;

        e.Handled = true;
        if (e.Key == VirtualKey.Escape)
        {
            ViewModel.CancelHotkeyRecording();
            return;
        }

        // A modifier on its own is not a hotkey yet; keep listening.
        if (e.Key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
            or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu
            or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
            or VirtualKey.LeftWindows or VirtualKey.RightWindows)
        {
            return;
        }

        var modifiers = HotkeyModifiers.None;
        if (IsDown(VirtualKey.Control)) modifiers |= HotkeyModifiers.Ctrl;
        if (IsDown(VirtualKey.Menu)) modifiers |= HotkeyModifiers.Alt;
        if (IsDown(VirtualKey.Shift)) modifiers |= HotkeyModifiers.Shift;
        if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows)) modifiers |= HotkeyModifiers.Win;
        if (modifiers == HotkeyModifiers.None)
            return; // a hotkey needs at least one modifier

        ViewModel.ApplyRecordedHotkey(new HotkeyGesture(modifiers, (uint)e.Key));
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
}
