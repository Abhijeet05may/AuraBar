using System.ComponentModel;
using AuraBar.App.Shell;
using AuraBar.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;

namespace AuraBar.App.Pages;

public sealed partial class StatsPage : Page
{
    // Far longer than any ring: the gap after the one dash that is drawn.
    private const double DashGap = 1000;

    // The speed gauge is half a circle of this radius, in the units of its own drawing.
    private const double GaugeRadius = 27;

    private readonly double _ringLength; // a full ring, in stroke widths (the unit of a dash array)
    private readonly double _gaugeLength;

    public StatsPage(StatsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();

        var stroke = Tokens.Number("Stats.RingStroke");
        _ringLength = Math.PI * (Tokens.Number("Stats.RingSize") - stroke) / stroke;
        _gaugeLength = Math.PI * GaugeRadius / Tokens.Number("Stats.GaugeStroke");

        viewModel.System.PropertyChanged += OnSystemChanged;
        viewModel.Speed.PropertyChanged += OnSpeedChanged;
        viewModel.PropertyChanged += OnViewModelChanged;
        Loaded += (_, _) =>
        {
            ShowRings();
            ShowGauge();
            ShowMetric();
        };
    }

    public StatsViewModel ViewModel { get; }

    private void OnSystemChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(SystemViewModel.CpuShare):
                Fill(CpuRing, ViewModel.System.CpuShare, _ringLength);
                break;
            case nameof(SystemViewModel.GpuShare):
                Fill(GpuRing, ViewModel.System.GpuShare, _ringLength);
                break;
            case nameof(SystemViewModel.MemoryShare):
                Fill(MemoryRing, ViewModel.System.MemoryShare, _ringLength);
                break;
            case nameof(SystemViewModel.MetricLabel):
                ShowMetric();
                break;
        }
    }

    private void OnSpeedChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SpeedViewModel.GaugeValue))
            ShowGauge();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The question replaces the list; the safe answer gets the keyboard.
        if (e.PropertyName == nameof(StatsViewModel.IsConfirmingEnd) && ViewModel.IsConfirmingEnd)
            DispatcherQueue.TryEnqueue(() => CancelEndButton.Focus(FocusState.Programmatic));
    }

    private void ShowRings()
    {
        Fill(CpuRing, ViewModel.System.CpuShare, _ringLength);
        Fill(GpuRing, ViewModel.System.GpuShare, _ringLength);
        Fill(MemoryRing, ViewModel.System.MemoryShare, _ringLength);
    }

    private void ShowGauge() => Fill(SpeedArc, ViewModel.Speed.GaugeValue, _gaugeLength);

    /// <summary>Draws the first <paramref name="share"/> of a ring or arc as one dash.</summary>
    private static void Fill(Shape shape, double share, double length)
    {
        share = double.IsFinite(share) ? Math.Clamp(share, 0, 1) : 0;
        // A dash of no length would still show its round caps as a dot.
        shape.Visibility = share > 0.005 ? Visibility.Visible : Visibility.Collapsed;
        shape.StrokeDashArray = new DoubleCollection { share * length, DashGap };
    }

    /// <summary>"54" becomes "54%"; the dash for "unknown" stays as it is.</summary>
    public string Percent(string text) => text.Length > 0 && char.IsAsciiDigit(text[^1]) ? text + "%" : text;

    /// <summary>"Ethernet · Ethernet" says the same thing twice; once is enough.</summary>
    public string Connection(string title)
    {
        var parts = title.Split(" · ");
        return parts.Length == 2 && parts[0] == parts[1] ? parts[0] : title;
    }

    private void ShowMetric()
    {
        foreach (var child in MetricChips.Children)
        {
            if (child is RadioButton chip)
                chip.IsChecked = (string)chip.Content == ViewModel.System.MetricLabel;
        }
    }

    private void OnEndTaskClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: AppRowViewModel row })
            ViewModel.RequestEnd(row);
    }
}
