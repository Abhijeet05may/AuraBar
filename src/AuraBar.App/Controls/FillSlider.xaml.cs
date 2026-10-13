using AuraBar.App.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AuraBar.App.Controls;

/// <summary>
/// A slider whose accent fill is its value. It reports through <see cref="Changed"/> while it is
/// dragged (and once more, final, on release); the owner applies the value and feeds it back.
/// </summary>
public sealed partial class FillSlider : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(FillSlider), new PropertyMetadata(0d, (d, _) => ((FillSlider)d).OnValueChanged()));

    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(string), typeof(FillSlider), new PropertyMetadata(null, (d, e) => global::AuraBar.App.Controls.Icon.SetKind(((FillSlider)d).Glyph, e.NewValue as string)));

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(FillSlider), new PropertyMetadata("", (d, e) => ((FillSlider)d).LabelText.Text = (string)e.NewValue));

    public static readonly DependencyProperty ValueTextProperty = DependencyProperty.Register(
        nameof(ValueText), typeof(string), typeof(FillSlider), new PropertyMetadata("", (d, e) => ((FillSlider)d).ValueLabel.Text = (string)e.NewValue));

    public static readonly DependencyProperty IconActionProperty = DependencyProperty.Register(
        nameof(IconAction), typeof(string), typeof(FillSlider), new PropertyMetadata(null, (d, _) => ((FillSlider)d).UpdateIconButton()));

    private bool _dragging;
    private bool _labelOnFill = true;
    private bool _valueOnFill;
    private double _shown;

    public FillSlider()
    {
        InitializeComponent();
    }

    /// <summary>Raised while the slider is dragged and, with <see cref="LevelChange.IsFinal"/>, when it is let go.</summary>
    public event EventHandler<LevelChange>? Changed;

    /// <summary>Raised when the icon is clicked (only with an <see cref="IconAction"/>).</summary>
    public event RoutedEventHandler? IconClick;

    /// <summary>The level, 0 to 1.</summary>
    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    /// <summary>Icon name, as in the icon set.</summary>
    public string? Icon
    {
        get => (string?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>The value as text on the right ("64%").</summary>
    public string ValueText
    {
        get => (string)GetValue(ValueTextProperty);
        set => SetValue(ValueTextProperty, value);
    }

    /// <summary>What a click on the icon does ("Mute"); leave empty for an icon that is only decoration.</summary>
    public string? IconAction
    {
        get => (string?)GetValue(IconActionProperty);
        set => SetValue(IconActionProperty, value);
    }

    private void UpdateIconButton()
    {
        IconButton.Visibility = string.IsNullOrEmpty(IconAction) ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(IconButton, IconAction ?? "");
        ToolTipService.SetToolTip(IconButton, IconAction);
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
        var width = Track.ActualWidth * _shown;
        FillPart.Width = width;

        // The label is dark because it sits on the accent fill; where the fill is too short to
        // reach under it, it takes the normal text colour instead.
        var valueOnFill = Track.ActualWidth > 0 && width >= Track.ActualWidth - Tokens.Number("Slider.ValueFlipInset");
        if (valueOnFill != _valueOnFill)
        {
            _valueOnFill = valueOnFill;
            VisualStateManager.GoToState(this, valueOnFill ? "ValueOnFill" : "ValueOffFill", useTransitions: false);
        }

        var onFill = width >= Tokens.Number("Slider.LabelFlipWidth");
        if (onFill == _labelOnFill)
            return;
        _labelOnFill = onFill;
        VisualStateManager.GoToState(this, onFill ? "OnFill" : "OffFill", useTransitions: false);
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
        var step = Tokens.Number("Slider.KeyStep");
        var change = e.Key switch
        {
            VirtualKey.Left or VirtualKey.Down => -step,
            VirtualKey.Right or VirtualKey.Up => step,
            _ => 0,
        };
        if (change == 0 || !IsEnabled)
            return;

        e.Handled = true;
        Show(_shown + change);
        Changed?.Invoke(this, new LevelChange(_shown, IsFinal: true));
    }

    private void OnIconClick(object sender, RoutedEventArgs e) => IconClick?.Invoke(this, e);
}
