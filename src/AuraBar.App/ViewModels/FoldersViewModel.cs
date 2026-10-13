using System.Collections.ObjectModel;
using System.ComponentModel;
using AuraBar.App.Shell;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Windows.ApplicationModel.DataTransfer;

namespace AuraBar.App.ViewModels;

/// <summary>
/// Folders tab: the pinned folders from settings as tiles. Item counts are computed only while
/// the tab is visible and cancelled when it is hidden — nothing watches the folders.
/// </summary>
public sealed partial class FoldersViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly FolderService _folders;
    private readonly PanelHost _host;
    private readonly IAppLogger _logger;
    private CancellationTokenSource? _counting;

    internal FoldersViewModel(ISettingsService settings, FolderService folders, PanelHost host, IAppLogger logger)
    {
        _settings = settings;
        _folders = folders;
        _host = host;
        _logger = logger;
    }

    /// <summary>The folder tiles, followed by the "Pin a folder" tile while there is room.</summary>
    public ObservableCollection<FolderTileViewModel> Tiles { get; } = [];

    /// <summary>The tab became visible: sync the tiles with settings and count items.</summary>
    internal void Activate()
    {
        SeedStarterPins();
        SyncTiles(force: false);
        StartCounting();
    }

    /// <summary>The tab or the panel was hidden: stop counting.</summary>
    internal void Deactivate()
    {
        _counting?.Cancel();
        _counting?.Dispose();
        _counting = null;
    }

    // ── Opening ─────────────────────────────────────────────────────────────

    internal async Task OpenAsync(FolderTileViewModel tile)
    {
        if (tile.IsPinTile)
            await PinAsync();
        else if (tile.IsMissing)
            await LocateAsync(tile);
        else
            Run(() => FolderService.OpenInExplorer(tile.Path), "open the folder");
    }

    internal void OpenTerminal(FolderTileViewModel tile)
    {
        if (!tile.IsMissing)
            Run(() => FolderService.OpenInTerminal(tile.Path), "open a terminal");
    }

    internal void OpenVsCode(FolderTileViewModel tile)
    {
        if (!tile.IsMissing)
            Run(() => FolderService.OpenInVsCode(tile.Path), "open Visual Studio Code");
    }

    internal void CopyPath(FolderTileViewModel tile)
    {
        var data = new DataPackage();
        data.SetText(tile.Path);
        Clipboard.SetContent(data);
        _host.Toast(Loc.T("Path copied"));
    }

    [RelayCommand]
    private void OpenKnownFolder(string name)
    {
        if (Enum.TryParse<KnownFolder>(name, out var folder) && FolderService.GetKnownFolderPath(folder) is { } path)
            Run(() => FolderService.OpenInExplorer(path), "open the folder");
    }

    // ── Editing the pins ────────────────────────────────────────────────────

    internal void Unpin(FolderTileViewModel tile) =>
        ChangePins(pins => [.. pins.Where(f => !SamePath(f.Path, tile.Path))]);

    internal void Rename(FolderTileViewModel tile, string alias)
    {
        alias = alias.Trim();
        if (alias.Length > 0 && alias != tile.Alias)
            ChangePins(pins => [.. pins.Select(f => SamePath(f.Path, tile.Path) ? f with { Alias = alias } : f)]);
    }

    internal void Recolor(FolderTileViewModel tile, string color) =>
        ChangePins(pins => [.. pins.Select(f => SamePath(f.Path, tile.Path) ? f with { Color = color } : f)]);

    /// <summary>Moves a tile by <paramref name="offset"/> places (−1 = one to the left).</summary>
    internal void MoveBy(FolderTileViewModel tile, int offset)
    {
        var index = IndexOf(tile.Path);
        if (index >= 0)
            ChangePins(pins => FolderService.Move(pins, index, index + offset));
    }

    /// <summary>Moves the folder <paramref name="path"/> to where <paramref name="target"/> is (drag to reorder).</summary>
    internal void MoveTo(string path, FolderTileViewModel target)
    {
        var from = IndexOf(path);
        var to = target.IsPinTile ? _settings.Current.Folders.Count - 1 : IndexOf(target.Path);
        if (from >= 0 && to >= 0)
            ChangePins(pins => FolderService.Move(pins, from, to));
    }

    /// <summary>Pins every folder in <paramref name="paths"/> that is not pinned yet (drop from Explorer).</summary>
    internal void PinFolders(IEnumerable<string> paths)
    {
        var added = 0;
        ChangePins(pins =>
        {
            var result = new List<PinnedFolder>(pins);
            foreach (var path in paths)
            {
                if (result.Count >= FolderService.MaxPins)
                    break;
                if (FolderService.Exists(path) && !result.Any(f => SamePath(f.Path, path)))
                {
                    result.Add(FolderService.CreatePin(path, result.Count));
                    added++;
                }
            }

            return result;
        });

        if (added > 0)
            _host.Toast(added == 1 ? Loc.T("Folder pinned") : Loc.T("{0} folders pinned", added));
    }

    /// <summary>Copies (or moves) dropped files into the tile's folder, with Explorer's own dialogs.</summary>
    internal async Task DropFilesAsync(FolderTileViewModel tile, IReadOnlyList<string> paths, bool move)
    {
        if (tile.IsMissing || paths.Count == 0)
            return;

        try
        {
            var completed = await _folders.TransferAsync(paths, tile.Path, move);
            if (completed)
            {
                var what = paths.Count == 1 ? Loc.T("1 item") : Loc.T("{0} items", paths.Count);
                _host.Toast(Loc.T(move ? "Moved {0} to {1}" : "Copied {0} to {1}", what, tile.Alias));
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or UnauthorizedAccessException)
        {
            _logger.Error("Dropped files could not be transferred.", ex);
            _host.Toast(Loc.T("Could not copy the files"));
        }

        StartCounting();
    }

    private async Task PinAsync()
    {
        if (await PickFolderAsync() is { } path)
            PinFolders([path]);
    }

    private async Task LocateAsync(FolderTileViewModel tile)
    {
        if (await PickFolderAsync() is not { } path)
            return;
        if (_settings.Current.Folders.Any(f => SamePath(f.Path, path)))
        {
            _host.Toast(Loc.T("That folder is already pinned"));
            return;
        }

        ChangePins(pins => [.. pins.Select(f => SamePath(f.Path, tile.Path) ? f with { Path = path } : f)]);
    }

    private async Task<string?> PickFolderAsync()
    {
        try
        {
            return await _host.PickFolderAsync();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            _logger.Error("The folder picker could not be opened.", ex);
            return null;
        }
    }

    private void ChangePins(Func<IReadOnlyList<PinnedFolder>, IReadOnlyList<PinnedFolder>> change)
    {
        var before = _settings.Current.Folders;
        _settings.Update(s => s with { Folders = change(s.Folders) });
        if (ReferenceEquals(before, _settings.Current.Folders))
            return;
        SyncTiles(force: true);
        StartCounting();
    }

    /// <summary>A first-time user starts with their own Desktop, Downloads… instead of an empty tab.</summary>
    private void SeedStarterPins()
    {
        if (_settings.Current.FoldersSeeded)
            return;
        _settings.Update(s => s with
        {
            FoldersSeeded = true,
            Folders = s.Folders.Count == 0 ? FolderService.CreateStarterPins() : s.Folders,
        });
    }

    private void SyncTiles(bool force)
    {
        var pins = _settings.Current.Folders;
        var current = Tiles.Where(t => t.IsFolder).Select(t => t.Path);
        var showPinTile = pins.Count < FolderService.MaxPins;
        if (!force && current.SequenceEqual(pins.Select(p => p.Path)) && Tiles.Any(t => t.IsPinTile) == showPinTile)
            return; // nothing changed — keep the existing tiles (and their counts)

        Tiles.Clear();
        for (var i = 0; i < pins.Count; i++)
            Tiles.Add(new FolderTileViewModel(this, pins[i]) { CanMoveLeft = i > 0, CanMoveRight = i < pins.Count - 1 });
        if (showPinTile)
            Tiles.Add(new FolderTileViewModel(this, null));
    }

    private void StartCounting()
    {
        Deactivate();
        _counting = new CancellationTokenSource();
        _ = CountAsync(_counting.Token);
    }

    private async Task CountAsync(CancellationToken cancellationToken)
    {
        try
        {
            foreach (var tile in Tiles.Where(t => t.IsFolder).ToList())
            {
                // Resumes on the UI thread, so the tile can be updated directly.
                var count = await _folders.GetItemCountAsync(tile.Path, cancellationToken);
                var missing = count is null && !await Task.Run(() => FolderService.Exists(tile.Path), cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();

                tile.IsMissing = missing;
                tile.CountText = count is { } value ? FolderService.FormatCount(value) : missing ? "Missing" : "";
            }
        }
        catch (OperationCanceledException)
        {
            // The tab was hidden.
        }
    }

    private int IndexOf(string path)
    {
        var pins = _settings.Current.Folders;
        for (var i = 0; i < pins.Count; i++)
        {
            if (SamePath(pins[i].Path, path))
                return i;
        }

        return -1;
    }

    private void Run(Action action, string what)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            _logger.Error($"Could not {what}.", ex);
            _host.Toast($"Could not {what}");
        }
    }

    private static bool SamePath(string a, string b) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
}
