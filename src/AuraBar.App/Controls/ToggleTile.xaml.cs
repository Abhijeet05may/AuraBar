using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace AuraBar.App.Controls;

/// <summary>
/// A quick-setting tile. <see cref="Click"/> is the tile's own action (switch on / off);
/// <see cref="ChevronClick"/> — only with <see cref="HasChevron"/> — asks for the list behind it.
/// </summary>
public sealed partial class ToggleTile : UserControl
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
        nameof(Icon), typeof(string), typeof(ToggleTile), new PropertyMetadata(null, (d, e) => global::AuraBar.App.Controls.Icon.SetKind(((ToggleTile)d).Glyph, e.NewValue as string)));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(ToggleTile), new PropertyMetadata("", (d, _) => ((ToggleTile)d).UpdateText()));

    public static readonly DependencyProperty DetailProperty = DependencyProperty.Register(
        nameof(Detail), typeof(string), typeof(ToggleTile), new PropertyMetadata("", (d, _) => ((ToggleTile)d).UpdateText()));

    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(
        nameof(IsOn), typeof(bool), typeof(ToggleTile), new PropertyMetadata(false, (d, _) => ((ToggleTile)d).UpdateState()));

    public static readonly DependencyProperty HasChevronProperty = DependencyProperty.Register(
        nameof(HasChevron), typeof(bool), typeof(ToggleTile), new PropertyMetadata(false, (d, _) => ((ToggleTile)d).UpdateChevron()));

    public ToggleTile()
    {
        InitializeComponent();
        UpdateChevron();
        Loaded += (_, _) => UpdateState();
    }

    /// <summary>The tile itself was clicked.</summary>
    public event RoutedEventHandler? Click;

    /// <summary>The chevron section was clicked.</summary>
    public event RoutedEventHandler? ChevronClick;

    /// <summary>Icon name, as in the icon set.</summary>
    public string? Icon
    {
        get => (string?)GetValue(IconProperty);
        set => SetValue(IconProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>The second line: the network, device or state.</summary>
    public string Detail
    {
        get => (string)GetValue(DetailProperty);
        set => SetValue(DetailProperty, value);
    }

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    /// <summary>Whether the tile is split, with a chevron that opens a list.</summary>
    public bool HasChevron
    {
        get => (bool)GetValue(HasChevronProperty);
        set => SetValue(HasChevronProperty, value);
    }

    private void UpdateText()
    {
        TitleText.Text = Title;
        DetailText.Text = Detail;
        // Screen readers hear the whole tile as one thing: "Wi-Fi, Airtel_5G".
        AutomationProperties.SetName(MainPart, string.IsNullOrEmpty(Detail) ? Title : $"{Title}, {Detail}");
        AutomationProperties.SetName(ChevronPart, $"{Title} options");
    }

    private void UpdateState() => VisualStateManager.GoToState(this, IsOn ? "On" : "Off", useTransitions: false);

    private void UpdateChevron()
    {
        ChevronSection.Visibility = HasChevron ? Visibility.Visible : Visibility.Collapsed;
        // Without the chevron, an empty column the width of the icon keeps the text centred.
        Balance.Width = HasChevron ? new GridLength(0) : new GridLength((double)Application.Current.Resources["Controls.IconCircle"]);
    }

    private void OnMainClick(object sender, RoutedEventArgs e) => Click?.Invoke(this, e);

    private void OnChevronClick(object sender, RoutedEventArgs e) => ChevronClick?.Invoke(this, e);
}
