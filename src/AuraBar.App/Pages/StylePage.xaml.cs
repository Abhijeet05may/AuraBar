using System.ComponentModel;
using AuraBar.App.Shell;
using AuraBar.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using AuraBar.Core.Services;

namespace AuraBar.App.Pages;

public sealed partial class StylePage : Page
{
    private bool _building;

    public StylePage(StyleViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        BuildChoices(FitSegments, "SegmentStyle", "WallpaperFit", [Loc.T("Fill"), Loc.T("Fit"), Loc.T("Span"), Loc.T("Center")], ViewModel.FitIndex, i => ViewModel.FitIndex = i);
        BuildChoices(ThemeSegments, "SegmentStyle", "AuraBarTheme", [Loc.T("System"), Loc.T("Light"), Loc.T("Dark")], ViewModel.AppThemeIndex, i => ViewModel.AppThemeIndex = i);
        BuildMonitorChips();

        viewModel.MonitorsChanged += (_, _) => BuildMonitorChips();
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
    }

    public StyleViewModel ViewModel { get; }

    /// <summary>The two colours of an accent as a swatch fill (for <c>x:Bind</c>).</summary>
    public static LinearGradientBrush Gradient(Color from, Color to) => new()
    {
        StartPoint = new Point(0, 0),
        EndPoint = new Point(1, 1),
        GradientStops = { new GradientStop { Color = from, Offset = 0 }, new GradientStop { Color = to, Offset = 1 } },
    };

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The view model re-reads these from Windows each time the tab opens.
        if (e.PropertyName == nameof(StyleViewModel.FitIndex))
            Check(FitSegments, ViewModel.FitIndex);
        else if (e.PropertyName == nameof(StyleViewModel.AppThemeIndex))
            Check(ThemeSegments, ViewModel.AppThemeIndex);
    }

    private void BuildMonitorChips() => BuildChoices(
        MonitorChips,
        "ChipChoiceStyle",
        "WallpaperMonitor",
        [.. ViewModel.Monitors.Select(m => m.Label)],
        ViewModel.MonitorIndex,
        i => ViewModel.MonitorIndex = i);

    /// <summary>Fills <paramref name="panel"/> with one radio button per label.</summary>
    private void BuildChoices(Panel panel, string style, string group, string[] labels, int selected, Action<int> choose)
    {
        _building = true;
        panel.Children.Clear();
        for (var i = 0; i < labels.Length; i++)
        {
            var index = i;
            var button = new RadioButton
            {
                Content = labels[i],
                GroupName = group,
                Style = Tokens.Style(style),
                IsChecked = i == selected,
            };
            button.Checked += (_, _) =>
            {
                if (!_building)
                    choose(index);
            };
            panel.Children.Add(button);
        }

        _building = false;
    }

    private void Check(Panel panel, int index)
    {
        _building = true;
        for (var i = 0; i < panel.Children.Count; i++)
            ((RadioButton)panel.Children[i]).IsChecked = i == index;
        _building = false;
    }

    // Thumbnails exist only for tiles that are on screen.
    private void OnThumbPrepared(ItemsRepeater sender, ItemsRepeaterElementPreparedEventArgs args)
    {
        if (args.Index >= 0 && args.Index < ViewModel.Wallpapers.Count)
            _ = ViewModel.Wallpapers[args.Index].LoadThumbnailAsync((uint)Tokens.Number("Wallpaper.ThumbPixels"));
    }

    private void OnThumbClearing(ItemsRepeater sender, ItemsRepeaterElementClearingEventArgs args)
    {
        if (args.Element is FrameworkElement { Tag: WallpaperItem item })
            item.ReleaseThumbnail();
    }

    private void OnWallpaperClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: WallpaperItem item })
            ViewModel.SetWallpaper(item);
    }

    private void OnSourceLocalClick(object sender, RoutedEventArgs e) => ViewModel.SetSource(online: false);

    private void OnSourceOnlineClick(object sender, RoutedEventArgs e) => ViewModel.SetSource(online: true);

    private async void OnOnlineWallpaperClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: OnlineWallpaperItem item })
            await ViewModel.SetOnlineWallpaperAsync(item);
    }

    private void OnAccentClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: AccentChoice accent })
            ViewModel.SetAccent(accent);
    }
}
