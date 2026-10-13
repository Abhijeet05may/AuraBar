using AuraBar.App.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace AuraBar.App.Pages;

public sealed partial class FoldersPage : Page
{
    public FoldersPage(FoldersViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
    }

    public FoldersViewModel ViewModel { get; }
}
