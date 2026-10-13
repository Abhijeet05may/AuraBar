using System.Globalization;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Windows.UI;

namespace AuraBar.App.ViewModels;

/// <summary>One tile on the Folders tab: a pinned folder, or the trailing "Pin a folder" tile.</summary>
public sealed partial class FolderTileViewModel : ObservableObject
{
    private readonly FoldersViewModel _owner;

    internal FolderTileViewModel(FoldersViewModel owner, PinnedFolder? pin)
    {
        _owner = owner;
        IsPinTile = pin is null;
        Path = pin?.Path ?? "";
        Alias = pin?.Alias ?? "";
        Color = ParseColor(pin?.Color);
    }

    /// <summary>True for the dashed "Pin a folder" tile.</summary>
    public bool IsPinTile { get; }

    /// <summary>True for a real folder tile.</summary>
    public bool IsFolder => !IsPinTile;

    public string Path { get; }

    public string Alias { get; }

    /// <summary>The folder's tint.</summary>
    public Color Color { get; }

    /// <summary>Whether there is a folder before this one to swap with.</summary>
    public bool CanMoveLeft { get; init; }

    /// <summary>Whether there is a folder after this one to swap with.</summary>
    public bool CanMoveRight { get; init; }

    /// <summary>"58 items" once counted; empty until then; "Missing" when the folder is gone.</summary>
    [ObservableProperty]
    public partial string CountText { get; set; } = "";

    /// <summary>The folder was deleted or its drive is not connected.</summary>
    [ObservableProperty]
    public partial bool IsMissing { get; set; }

    /// <summary>Gives the folder a new display name.</summary>
    public void Rename(string alias) => _owner.Rename(this, alias);

    /// <summary>Gives the folder another colour from the palette (<c>#RRGGBB</c>).</summary>
    public void Recolor(string color) => _owner.Recolor(this, color);

    /// <summary>Puts the pinned folder <paramref name="path"/> where this tile is.</summary>
    public void AcceptReorder(string path) => _owner.MoveTo(path, this);

    /// <summary>Pins folders dropped onto the "Pin a folder" tile.</summary>
    public void AcceptFolders(IEnumerable<string> paths) => _owner.PinFolders(paths);

    /// <summary>Copies or moves files dropped onto this folder.</summary>
    public Task AcceptFilesAsync(IReadOnlyList<string> paths, bool move) => _owner.DropFilesAsync(this, paths, move);

    /// <summary>Opens the folder; on the pin tile, picks a folder to pin; on a missing folder, locates it.</summary>
    [RelayCommand]
    private Task OpenAsync() => _owner.OpenAsync(this);

    [RelayCommand]
    private void OpenTerminal() => _owner.OpenTerminal(this);

    [RelayCommand]
    private void OpenVsCode() => _owner.OpenVsCode(this);

    [RelayCommand]
    private void CopyPath() => _owner.CopyPath(this);

    [RelayCommand]
    private void MoveLeft() => _owner.MoveBy(this, -1);

    [RelayCommand]
    private void MoveRight() => _owner.MoveBy(this, 1);

    [RelayCommand]
    private void Unpin() => _owner.Unpin(this);

    private static Color ParseColor(string? hex)
    {
        hex ??= "";
        if (hex.Length != 7 || hex[0] != '#'
            || !uint.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
        {
            return ParseColor(FolderService.Palette[0]);
        }

        return Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }
}
