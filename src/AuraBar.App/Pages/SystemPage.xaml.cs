using AuraBar.App.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace AuraBar.App.Pages;

public sealed partial class SystemPage : Page
{
    public SystemPage(SystemViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public SystemViewModel ViewModel { get; }
}
