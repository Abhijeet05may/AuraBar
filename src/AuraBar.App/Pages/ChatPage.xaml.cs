using AuraBar.App.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Launcher = Windows.System.Launcher;
using VirtualKey = Windows.System.VirtualKey;
using VirtualKeyModifiers = Windows.System.VirtualKeyModifiers;
using Windows.UI.Core;

namespace AuraBar.App.Pages;

public sealed partial class ChatPage : Page
{
    private static readonly Uri GetKeyUri = new("https://aistudio.google.com/apikey");

    public ChatPage(ChatViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        // Follow the conversation as it grows; wait for layout so the new height is known.
        viewModel.ScrollToEndRequested += (_, _) => DispatcherQueue.TryEnqueue(
            DispatcherQueuePriority.Low,
            () => Scroller.ChangeView(null, Scroller.ScrollableHeight, null, disableAnimation: true));

        var newChat = new KeyboardAccelerator { Key = VirtualKey.L, Modifiers = VirtualKeyModifiers.Control };
        newChat.Invoked += (_, e) =>
        {
            ViewModel.NewChatCommand.Execute(null);
            e.Handled = true;
        };
        KeyboardAccelerators.Add(newChat);

        Loaded += (_, _) => InputBox.Focus(FocusState.Programmatic);
    }

    public ChatViewModel ViewModel { get; }

    private void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        switch (e.Key)
        {
            // Enter sends; Shift+Enter falls through to the text box and adds a line.
            case VirtualKey.Enter when !IsDown(VirtualKey.Shift):
                e.Handled = true;
                if (ViewModel.SendCommand.CanExecute(null) && !ViewModel.IsStreaming)
                    ViewModel.SendCommand.Execute(null);
                break;

            // While an answer streams, Esc stops it instead of closing the panel.
            case VirtualKey.Escape when ViewModel.IsStreaming:
                e.Handled = true;
                ViewModel.Stop();
                break;
        }
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    private void OnOrbTapped(object sender, TappedRoutedEventArgs e) => ViewModel.Voice.InterruptCommand.Execute(null);

    private void OnSearchWebClick(object sender, RoutedEventArgs e) =>
        ViewModel.SearchWeb = ((Microsoft.UI.Xaml.Controls.Primitives.ToggleButton)sender).IsChecked == true;

    private async void OnGetKeyClick(object sender, RoutedEventArgs e) => await Launcher.LaunchUriAsync(GetKeyUri);
}
