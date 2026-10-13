using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using VirtualKey = Windows.System.VirtualKey;

namespace AuraBar.App.Controls;

/// <summary>Raised by <see cref="LevelBar"/> when the user changes its value.</summary>
/// <param name="Value">New value, 0 to 1.</param>
/// <param name="IsFinal">False while dragging; true on release, click or key press.</param>
public readonly record struct LevelChange(double Value, bool IsFinal);

public sealed partial class LevelBar : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(LevelBar),
        new PropertyMetadata(0d, static (d, _) => ((LevelBar)d).OnValueChanged()));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
        nameof(Fill), typeof(Brush), typeof(LevelBar),
        new PropertyMetadata(null, static (d, e) => ((LevelBar)d).FillPart.Background = (Brush)e.NewValue));

    public static readonly DependencyProperty BarHeightProperty = DependencyProperty.Register(
        nameof(BarHeight), typeof(double), typeof(LevelBar),
        new PropertyMetadata(double.NaN, static (d, e) =>
        {
            var bar = (LevelBar)d;
            bar.Track.Height = bar.FillPart.Height = (double)e.NewValue;
        }));

    // Arrow keys move by this much of the whole bar.
    private const double KeyStep = 0.05;

    private bool _dragging;
    private double _shown;

    public LevelBar()
    {
        InitializeComponent();
    }

    /// <summary>The user moved the bar.</summary>
    public event EventHandler<LevelChange>? Changed;

    /// <summary>Position from 0 to 1. Ignored while the user is dragging.</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>Brush of the filled part.</summary>
    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    /// <summary>Thickness of the visible bar (the control itself is taller, to be easy to hit).</summary>
    public double BarHeight
    {
        get => (double)GetValue(BarHeightProperty);
        set => SetValue(BarHeightProperty, value);
    }

    private void OnValueChanged()
    {
        if (!_dragging)
            Show(Value);
    }

    private void OnTrackSizeChanged(object sender, SizeChangedEventArgs e) => Show(_shown);

    private void Show(double value)
    {
        _shown = double.IsFinite(value) ? Math.Clamp(value, 0, 1) : 0;
        FillPart.Width = Track.ActualWidth * _shown;
    }

    private double ValueAt(PointerRoutedEventArgs e)
    {
        var width = Track.ActualWidth;
        return width <= 0 ? 0 : Math.Clamp(e.GetCurrentPoint(Track).Position.X / width, 0, 1);
    }

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!IsEnabled || !CapturePointer(e.Pointer))
            return;
        _dragging = true;
        Show(ValueAt(e));
        Changed?.Invoke(this, new LevelChange(_shown, IsFinal: false));
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
            return;
        Show(ValueAt(e));
        Changed?.Invoke(this, new LevelChange(_shown, IsFinal: false));
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
            return;
        _dragging = false;
        ReleasePointerCapture(e.Pointer);
        Changed?.Invoke(this, new LevelChange(_shown, IsFinal: true));
    }

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        var step = e.Key switch
        {
            VirtualKey.Left or VirtualKey.Down => -KeyStep,
            VirtualKey.Right or VirtualKey.Up => KeyStep,
            _ => 0,
        };
        if (step == 0 || !IsEnabled)
            return;

        e.Handled = true;
        Show(_shown + step);
        Changed?.Invoke(this, new LevelChange(_shown, IsFinal: true));
    }
}
