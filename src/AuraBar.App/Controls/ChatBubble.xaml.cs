using AuraBar.App.ViewModels;
using AuraBar.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AuraBar.App.Controls;

public sealed partial class ChatBubble : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(ChatMessageViewModel), typeof(ChatBubble),
        new PropertyMetadata(null, static (d, _) => ((ChatBubble)d).Bindings.Update()));

    public ChatBubble()
    {
        InitializeComponent();
    }

    public ChatMessageViewModel? ViewModel
    {
        get => (ChatMessageViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    private async void OnSourceClick(object sender, RoutedEventArgs e)
    {
        // Sources come from Google's grounding metadata; only web links are opened.
        // The source rides on CommandParameter (Tag names the chip's icon): an x:Bind template in
        // an ItemsRepeater gets no DataContext.
        if (sender is Button { CommandParameter: GeminiSource source }
            && Uri.TryCreate(source.Uri, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            await Windows.System.Launcher.LaunchUriAsync(uri);
        }
    }
}
