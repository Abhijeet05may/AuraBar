using AuraBar.App.Shell;
using AuraBar.App.ViewModels;
using AuraBar.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace AuraBar.App.Pages;

public sealed partial class SpeedPage : Page
{
    public SpeedPage(SpeedViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        viewModel.HistoryChanged += (_, _) => DrawHistory();
        Loaded += (_, _) => DrawHistory();
    }

    public SpeedViewModel ViewModel { get; }

    /// <summary>Rebuilds the "Recent tests" bars: equal widths, heights relative to the fastest test.</summary>
    private void DrawHistory()
    {
        Bars.Children.Clear();
        Bars.ColumnDefinitions.Clear();

        var history = ViewModel.History;
        if (history.Count == 0)
            return;

        var height = Tokens.Number("Speed.HistoryHeight");
        var minimum = Tokens.Number("Speed.HistoryMinBar");
        var radius = Tokens.Number("Speed.HistoryBarRadius");
        var top = Math.Max(history.Max(), double.Epsilon);

        // Always the same number of slots, filled from the right: one result is one slim bar,
        // not a block as wide as the tile.
        var slots = Math.Max(SpeedViewModel.HistoryBars, history.Count);
        for (var slot = 0; slot < slots; slot++)
            Bars.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (var i = 0; i < history.Count; i++)
        {
            var latest = i == history.Count - 1;
            var bar = new Rectangle
            {
                Height = Math.Max(minimum, height * history[i] / top),
                VerticalAlignment = VerticalAlignment.Bottom,
                RadiusX = radius,
                RadiusY = radius,
                Style = Tokens.Style(latest ? "HistoryBarLatestStyle" : "HistoryBarStyle"),
            };
            ToolTipService.SetToolTip(bar, SpeedMath.FormatMbps(history[i]) + " Mbps");
            Grid.SetColumn(bar, slots - history.Count + i);
            Bars.Children.Add(bar);
        }
    }
}
