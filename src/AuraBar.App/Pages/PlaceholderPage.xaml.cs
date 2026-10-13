using AuraBar.App.Controls;
using AuraBar.App.Shell;
using Microsoft.UI.Xaml.Controls;

namespace AuraBar.App.Pages;

public sealed partial class PlaceholderPage : Page
{
    public PlaceholderPage()
    {
        InitializeComponent();
    }

    internal void Bind(PlaceholderModule module)
    {
        Icon.SetKind(Glyph, module.Glyph);
        Heading.Text = module.Title;
        Message.Text = module.Note;
    }
}
