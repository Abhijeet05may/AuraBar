using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace AuraBar.App.Controls;

public sealed partial class Sparkline : UserControl
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<double>), typeof(Sparkline),
        new PropertyMetadata(null, static (d, _) => ((Sparkline)d).Draw()));

    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(
        nameof(LineBrush), typeof(Brush), typeof(Sparkline),
        new PropertyMetadata(null, static (d, e) =>
        {
            if (e.NewValue is Brush brush)
            {
                var sparkline = (Sparkline)d;
                sparkline.Line.Stroke = brush;
                sparkline.Area.Fill = brush;
            }
        }));

    /// <summary>The line's colour (and, faintly, the area under it). Defaults to the accent.</summary>
    public Brush? LineBrush
    {
        get => (Brush?)GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    /// <summary>How many samples span the full width; fewer are drawn from the right edge.</summary>
    public const int Capacity = 60;

    // The line never touches the very top or bottom, so its stroke is not cut off.
    private const double Inset = 2;

    public Sparkline()
    {
        InitializeComponent();
    }

    /// <summary>Samples from 0 to 100, oldest first.</summary>
    public IReadOnlyList<double>? Values
    {
        get => (IReadOnlyList<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Draw();

    private void Draw()
    {
        var values = Values;
        var (width, height) = (ActualWidth, ActualHeight);
        if (values is null || values.Count < 2 || width <= 0 || height <= 0)
        {
            Line.Points = null;
            Area.Points = null;
            return;
        }

        var step = width / (Capacity - 1);
        var startX = width - step * (values.Count - 1);
        var line = new PointCollection();
        var area = new PointCollection { new Point(startX, height) };
        for (var i = 0; i < values.Count; i++)
        {
            var share = Math.Clamp(values[i], 0, 100) / 100;
            var point = new Point(startX + step * i, height - Inset - share * (height - 2 * Inset));
            line.Add(point);
            area.Add(point);
        }

        area.Add(new Point(width, height));
        Line.Points = line;
        Area.Points = area;
    }
}
