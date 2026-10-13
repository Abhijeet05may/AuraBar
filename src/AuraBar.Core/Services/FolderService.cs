using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using AuraBar.Core.Interop;
using AuraBar.Core.Models;

namespace AuraBar.Core.Services;

/// <summary>Well-known user folders offered as shortcuts on the Folders tab.</summary>
public enum KnownFolder
{
    /// <summary>Desktop.</summary>
    Desktop,

    /// <summary>Downloads.</summary>
    Downloads,

    /// <summary>Documents.</summary>
    Documents,

    /// <summary>Pictures.</summary>
    Pictures,

    /// <summary>Music.</summary>
    Music,

    /// <summary>Videos.</summary>
    Videos,
}

/// <summary>
/// Everything the Folders tab does with the file system: resolving and opening folders and
/// counting their items. It never watches folders — counts are computed on demand and cached
/// briefly (docs/features/F1-FOLDERS.md).
/// </summary>
public sealed class FolderService
{
    /// <summary>Most folders that can be pinned.</summary>
    public const int MaxPins = 24;

    /// <summary>Counting stops here so a huge folder cannot stall the tab.</summary>
    public const int CountCap = 10_000;

    private static readonly TimeSpan CountLifetime = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, (int Count, long Tick)> _counts =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Tile colours handed out to newly pinned folders, in order.</summary>
    public static IReadOnlyList<string> Palette { get; } =
        ["#8B7CFF", "#5EE1F0", "#FBBF24", "#F472B6", "#4ADE80", "#FB923C", "#60A5FA"];

    /// <summary>Human names of the <see cref="Palette"/> colours, in the same order.</summary>
    public static IReadOnlyList<string> PaletteNames { get; } =
        ["Violet", "Cyan", "Amber", "Pink", "Green", "Orange", "Blue"];

    /// <summary>
    /// Moves the item at <paramref name="from"/> to <paramref name="to"/> (clamped), shifting the
    /// ones in between. Returns the same list when nothing would change.
    /// </summary>
    public static IReadOnlyList<T> Move<T>(IReadOnlyList<T> items, int from, int to)
    {
        if (from < 0 || from >= items.Count)
            return items;
        to = Math.Clamp(to, 0, items.Count - 1);
        if (to == from)
            return items;

        var result = new List<T>(items);
        var item = result[from];
        result.RemoveAt(from);
        result.Insert(to, item);
        return result;
    }

    /// <summary>A display name for <paramref name="path"/>: its last segment, or the drive/share itself.</summary>
    public static string AliasFor(string path)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(path.Trim());
        var name = Path.GetFileName(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }

    /// <summary>Creates the pin for <paramref name="path"/> as the <paramref name="index"/>-th tile.</summary>
    public static PinnedFolder CreatePin(string path, int index) => new()
    {
        Path = path,
        Alias = AliasFor(path),
        Color = Palette[index % Palette.Count],
    };

    /// <summary>"1 item", "58 items", "1,204 items", "10,000+ items".</summary>
    public static string FormatCount(int count) => count switch
    {
        1 => "1 item",
        >= CountCap => string.Create(CultureInfo.InvariantCulture, $"{CountCap:N0}+ items"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{count:N0} items"),
    };

    /// <summary>Path of a well-known folder, or <c>null</c> when it does not exist on this PC.</summary>
    public static string? GetKnownFolderPath(KnownFolder folder)
    {
        var path = folder switch
        {
            KnownFolder.Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            KnownFolder.Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            KnownFolder.Pictures => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            KnownFolder.Music => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            KnownFolder.Videos => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            KnownFolder.Downloads => ShellInterop.GetDownloadsPath(),
            _ => null,
        };
        return !string.IsNullOrEmpty(path) && Directory.Exists(path) ? path : null;
    }

    /// <summary>The pins a brand-new install starts with: the user's own well-known folders.</summary>
    public static IReadOnlyList<PinnedFolder> CreateStarterPins()
    {
        var pins = new List<PinnedFolder>();
        foreach (var folder in Enum.GetValues<KnownFolder>())
        {
            if (GetKnownFolderPath(folder) is { } path)
                pins.Add(CreatePin(path, pins.Count));
        }

        return pins;
    }

    /// <summary>Whether the folder is reachable right now (false for a deleted folder or unplugged drive).</summary>
    public static bool Exists(string path) => Directory.Exists(path);

    /// <summary>
    /// Counts the entries directly inside <paramref name="path"/> on a background thread, up to
    /// <see cref="CountCap"/>. Returns <c>null</c> when the folder is missing or not readable.
    /// Results are cached for 60 s.
    /// </summary>
    public async Task<int?> GetItemCountAsync(string path, CancellationToken cancellationToken = default)
    {
        if (_counts.TryGetValue(path, out var cached)
            && Environment.TickCount64 - cached.Tick < CountLifetime.TotalMilliseconds)
        {
            return cached.Count;
        }

        var count = await Task.Run(() => Count(path, cancellationToken), cancellationToken).ConfigureAwait(false);
        if (count is { } value)
            _counts[path] = (value, Environment.TickCount64);
        return count;
    }

    /// <summary>Opens the folder in File Explorer.</summary>
    public static void OpenInExplorer(string path) =>
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();

    /// <summary>Opens a terminal in the folder: Windows Terminal if installed, otherwise PowerShell.</summary>
    public static void OpenInTerminal(string path)
    {
        try
        {
            var terminal = new ProcessStartInfo("wt.exe") { UseShellExecute = true };
            terminal.ArgumentList.Add("-d");
            terminal.ArgumentList.Add(path);
            Process.Start(terminal)?.Dispose();
        }
        catch (Win32Exception)
        {
            Process.Start(new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = true,
                WorkingDirectory = path,
            })?.Dispose();
        }
    }

    /// <summary>Whether the <c>code</c> command (Visual Studio Code) is on the PATH.</summary>
    public static bool IsVsCodeAvailable { get; } = FindOnPath("code.cmd") is not null;

    /// <summary>Opens the folder in Visual Studio Code.</summary>
    public static void OpenInVsCode(string path)
    {
        var start = new ProcessStartInfo(FindOnPath("code.cmd") ?? "code")
        {
            UseShellExecute = true,
            WindowStyle = ProcessWindowStyle.Hidden, // hides the launcher's console flash, not VS Code
        };
        start.ArgumentList.Add(path);
        Process.Start(start)?.Dispose();
    }

    /// <summary>
    /// Copies (or moves) files and folders into <paramref name="destinationFolder"/> with Explorer's
    /// own progress and conflict dialogs. Returns <c>false</c> if the user cancelled.
    /// </summary>
    public Task<bool> TransferAsync(
        IReadOnlyList<string> sources, string destinationFolder, bool move, bool silent = false)
    {
        var flags = FileOperationInterop.FOF_ALLOWUNDO | FileOperationInterop.FOF_NOCONFIRMMKDIR;
        if (silent)
        {
            flags |= FileOperationInterop.FOF_SILENT | FileOperationInterop.FOF_NOCONFIRMATION
                | FileOperationInterop.FOF_NOERRORUI;
        }

        // The shell's file operation shows UI and needs a single-threaded apartment of its own.
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                completion.SetResult(FileOperationInterop.Transfer(sources, destinationFolder, move, flags));
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "AuraBar file transfer",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        // Counts of the destination (and of a moved-from pinned folder) are stale now.
        _counts.Clear();
        return completion.Task;
    }

    private static string? FindOnPath(string fileName)
    {
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (directory.Length == 0)
                continue;
            try
            {
                var candidate = Path.Combine(directory.Trim(), fileName);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
                // A malformed PATH entry; skip it.
            }
        }

        return null;
    }

    private static int? Count(string path, CancellationToken cancellationToken)
    {
        try
        {
            var count = 0;
            foreach (var _ in Directory.EnumerateFileSystemEntries(path))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++count >= CountCap)
                    break;
            }

            return count;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
