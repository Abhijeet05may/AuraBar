using AuraBar.App.Controls;
using AuraBar.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AuraBar.App.Pages;

public sealed partial class MediaPage : Page
{
    public MediaPage(MediaViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public MediaViewModel ViewModel { get; }

    /// <summary>An app's brand colour as a brush (for <c>x:Bind</c>).</summary>
    public static SolidColorBrush ToBrush(Color color) => new(color);

    private void OnSeek(object? sender, LevelChange change) => ViewModel.Seek(change);

    private void OnVolume(object? sender, LevelChange change) => ViewModel.SetVolume(change);

    private void OnSessionClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
            ViewModel.Select(id);
    }

    private void OnSessionToggle(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string id })
            ViewModel.Toggle(id);
    }
}
