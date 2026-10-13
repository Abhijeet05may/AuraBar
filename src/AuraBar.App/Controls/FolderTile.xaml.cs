using AuraBar.App.Shell;
using AuraBar.App.ViewModels;
using AuraBar.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace AuraBar.App.Controls;

public sealed partial class FolderTile : UserControl
{
    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel),
        typeof(FolderTileViewModel),
        typeof(FolderTile),
        new PropertyMetadata(null, static (d, _) => ((FolderTile)d).OnViewModelChanged()));

    // Marks a drag that started on one of our own tiles (reordering), as opposed to files from Explorer.
    private const string ReorderKey = "AuraBar.PinnedFolder";

    public FolderTile()
    {
        InitializeComponent();
        BuildColorMenu();
    }

    /// <summary>The tile to show. Tiles are recycled by the list, so this can change.</summary>
    public FolderTileViewModel? ViewModel
    {
        get => (FolderTileViewModel?)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    /// <summary>A missing folder's content is dimmed.</summary>
    public static double ContentOpacity(bool isMissing) => isMissing ? Tokens.Number("Folder.MissingOpacity") : 1;

    private void OnViewModelChanged()
    {
        Bindings.Update();
        ShowActions(false);

        if (ViewModel is not { IsFolder: true } tile)
            return;

        // The folder's own colour: solid for the outline, faint inside the icon and behind it.
        FolderGlyph.Stroke = new SolidColorBrush(tile.Color);
        FolderGlyph.Fill = new SolidColorBrush(tile.Color) { Opacity = Tokens.Number("Folder.IconFillOpacity") };
        IconBox.Background = new SolidColorBrush(tile.Color) { Opacity = Tokens.Number("Folder.IconBoxOpacity") };
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e) =>
        ShowActions(ViewModel is { IsFolder: true, IsMissing: false });

    private void OnPointerExited(object sender, PointerRoutedEventArgs e) => ShowActions(false);

    private void ShowActions(bool show)
    {
        Actions.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Count.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
    }

    // ── Context menu ────────────────────────────────────────────────────────

    private void BuildColorMenu()
    {
        for (var i = 0; i < FolderService.Palette.Count; i++)
        {
            var hex = FolderService.Palette[i];
            var item = new MenuFlyoutItem { Text = FolderService.PaletteNames[i] };
            item.Click += (_, _) => ViewModel?.Recolor(hex);
            ColorMenu.Items.Add(item);
        }
    }

    private void OnMenuOpening(object? sender, object e)
    {
        var missing = ViewModel?.IsMissing == true;
        OpenItem.Text = missing ? Loc.T("Locate…") : Loc.T("Open");
        TerminalItem.Visibility = missing ? Visibility.Collapsed : Visibility.Visible;
        VsCodeItem.Visibility = !missing && FolderService.IsVsCodeAvailable ? Visibility.Visible : Visibility.Collapsed;
        MoveLeftItem.IsEnabled = ViewModel?.CanMoveLeft == true;
        MoveRightItem.IsEnabled = ViewModel?.CanMoveRight == true;
    }

    private void OnRenameClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { } tile)
            return;

        var box = new TextBox
        {
            Text = tile.Alias,
            Width = Tokens.Number("Flyout.FieldWidth"),
            PlaceholderText = Loc.T("Folder name"),
        };
        var flyout = new Flyout { Content = box };
        box.KeyDown += (_, args) =>
        {
            if (args.Key == VirtualKey.Enter)
            {
                args.Handled = true;
                tile.Rename(box.Text);
                flyout.Hide();
            }
        };
        flyout.Opened += (_, _) => box.SelectAll();
        flyout.ShowAt(this);
    }

    // ── Drag and drop ───────────────────────────────────────────────────────

    private void OnDragStarting(UIElement sender, DragStartingEventArgs args)
    {
        if (ViewModel is not { IsFolder: true } tile)
        {
            args.Cancel = true;
            return;
        }

        args.Data.Properties[ReorderKey] = tile.Path;
        args.Data.SetText(tile.Path);
        args.Data.RequestedOperation = DataPackageOperation.Move;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.None;
        if (ViewModel is not { } tile)
            return;

        if (e.DataView.Properties.ContainsKey(ReorderKey))
        {
            e.AcceptedOperation = DataPackageOperation.Move;
            e.DragUIOverride.Caption = Loc.T("Move here");
        }
        else if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            if (tile.IsPinTile)
            {
                e.AcceptedOperation = DataPackageOperation.Link;
                e.DragUIOverride.Caption = Loc.T("Pin folder");
            }
            else if (!tile.IsMissing)
            {
                var move = e.Modifiers.HasFlag(Windows.ApplicationModel.DataTransfer.DragDrop.DragDropModifiers.Control);
                e.AcceptedOperation = move ? DataPackageOperation.Move : DataPackageOperation.Copy;
                e.DragUIOverride.Caption = Loc.T(move ? "Move to {0}" : "Copy to {0}", tile.Alias);
            }
        }
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (ViewModel is not { } tile)
            return;

        if (e.DataView.Properties.TryGetValue(ReorderKey, out var dragged) && dragged is string draggedPath)
        {
            tile.AcceptReorder(draggedPath);
            return;
        }

        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
            return;

        var move = e.Modifiers.HasFlag(Windows.ApplicationModel.DataTransfer.DragDrop.DragDropModifiers.Control);
        var deferral = e.GetDeferral();
        List<string> paths;
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            paths = [.. items.Select(item => item.Path).Where(path => !string.IsNullOrEmpty(path))];
        }
        finally
        {
            deferral.Complete();
        }

        if (tile.IsPinTile)
            tile.AcceptFolders(paths);
        else
            await tile.AcceptFilesAsync(paths, move);
    }
}
