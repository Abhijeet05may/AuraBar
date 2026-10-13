using System.Data.OleDb;
using System.Diagnostics;
using System.Text.Json;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Interop;
using AuraBar.Core.Json;
using AuraBar.Core.Models;

namespace AuraBar.Core.Services;

/// <summary>
/// The list of installed apps. Reading it from Windows takes a moment, so it is cached in
/// <c>apps.json</c> and shown from there at once; when the Apps tab opens and the cache is more than
/// an hour old it is re-read in the background. Nothing watches for installs in between.
/// </summary>
public sealed class AppCatalog(IAppLogger? logger = null, string? directory = null)
{
    private readonly string _path = Path.Combine(directory ?? AppPaths.DataDirectory, "apps.json");
    private AppCache? _cache;
    private Task? _scan;

    /// <summary>The apps as last known (from memory or the cache file); empty before the first scan.</summary>
    public IReadOnlyList<AppEntry> Apps => (_cache ??= Load()).Apps;

    /// <summary>
    /// Re-reads the list from Windows if it is stale. Returns <c>true</c> when the list changed.
    /// Safe to call every time the tab opens: a fresh cache costs nothing, and only one scan runs at a time.
    /// </summary>
    public async Task<bool> RefreshIfStaleAsync()
    {
        _cache ??= Load();
        if (!_cache.IsStale(DateTimeOffset.Now))
            return false;

        var before = _cache.Apps;
        await (_scan ??= ScanAsync()).ConfigureAwait(true);
        _scan = null;
        return !before.SequenceEqual(_cache.Apps);
    }

    /// <summary>Lets go of the list in memory; it comes back from the cache file when next needed.</summary>
    public void Unload() => _cache = null;

    private async Task ScanAsync()
    {
        try
        {
            var found = await RunOnStaThreadAsync(AppsFolderInterop.Enumerate).ConfigureAwait(true);
            var apps = found
                .Select(a => new AppEntry(a.Name, a.Id))
                .DistinctBy(a => a.Id, StringComparer.OrdinalIgnoreCase)
                .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (apps.Count == 0)
                return; // the shell gave nothing: keep what we had rather than forget everything

            _cache = new AppCache { ScannedAt = DateTimeOffset.Now, Apps = apps };
            Save(_cache);
            logger?.Debug($"Apps scanned: {apps.Count}.");
        }
        catch (Exception ex)
        {
            logger?.Warn("The installed apps could not be listed.", ex);
        }
    }

    /// <summary>The shell's objects want a single-threaded apartment; the thread pool is not one.</summary>
    private static Task<T> RunOnStaThreadAsync<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "AuraBar apps scan",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private AppCache Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                using var stream = File.OpenRead(_path);
                return JsonSerializer.Deserialize(stream, AppJsonContext.Default.AppCache) ?? new AppCache();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger?.Warn("apps.json could not be read; it will be rebuilt.", ex);
        }

        return new AppCache();
    }

    private void Save(AppCache cache)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = _path + ".tmp";
            using (var stream = File.Create(temp))
            using (var writer = new Utf8JsonWriter(stream, AppJsonContext.ReadableWriterOptions))
                JsonSerializer.Serialize(writer, cache, AppJsonContext.Default.AppCache);
            File.Move(temp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.Warn("apps.json could not be saved.", ex);
        }
    }
}

/// <summary>
/// Finds files and folders by name through the Windows Search index — the same index the Start menu
/// and Explorer use — so nothing here crawls the disk. Returns nothing (never throws) when indexing
/// is switched off or the search service is not running.
/// </summary>
public sealed class FileSearchService(IAppLogger? logger = null)
{
    private const string ConnectionString = "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';";

    private bool _unavailableLogged;

    /// <summary>Up to <paramref name="limit"/> indexed files and folders whose name contains <paramref name="query"/>.</summary>
    public Task<IReadOnlyList<LauncherResult>> SearchAsync(string query, int limit, CancellationToken cancellationToken)
    {
        var term = LauncherMath.SearchTerm(query);
        return term.Length < 2
            ? Task.FromResult<IReadOnlyList<LauncherResult>>([])
            : Task.Run(() => Search(term, query, limit, cancellationToken), cancellationToken);
    }

    // OLE DB is the only door to the Windows Search index and is not AOT-compatible. AuraBar ships
    // as a normal (ReadyToRun, untrimmed) app, so that is fine — but it is the one place in Core
    // that would have to be replaced before a NativeAOT build.
    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage(
        "AOT", "IL3050:RequiresDynamicCode", Justification = "The app is not published with NativeAOT; see the comment above.")]
    private IReadOnlyList<LauncherResult> Search(string term, string query, int limit, CancellationToken cancellationToken)
    {
        var results = new List<LauncherResult>();
        try
        {
            using var connection = new OleDbConnection(ConnectionString);
            connection.Open();
            // Windows Search's SQL takes no parameters; `term` has been reduced to plain name characters.
            using var command = new OleDbCommand(
                $"SELECT TOP {limit} System.ItemPathDisplay, System.ItemNameDisplay, System.ItemType FROM SystemIndex " +
                $"WHERE scope='file:' AND System.ItemNameDisplay LIKE '%{term}%' ORDER BY System.Search.Rank DESC",
                connection);
            using var registration = cancellationToken.Register(command.Cancel);
            using var reader = command.ExecuteReader();
            while (reader.Read() && !cancellationToken.IsCancellationRequested)
            {
                var path = reader.IsDBNull(0) ? "" : reader.GetString(0);
                var name = reader.IsDBNull(1) ? "" : reader.GetString(1);
                var type = reader.IsDBNull(2) ? "" : reader.GetString(2);
                if (path.Length == 0 || name.Length == 0)
                    continue;

                var isFolder = type.Equals("Directory", StringComparison.OrdinalIgnoreCase);
                results.Add(new LauncherResult(
                    isFolder ? LauncherKind.Folder : LauncherKind.File,
                    name,
                    Path.GetDirectoryName(path) ?? path,
                    path,
                    LauncherMath.Score(query, name)));
            }
        }
        catch (Exception ex) when (ex is OleDbException or InvalidOperationException or OperationCanceledException)
        {
            if (!cancellationToken.IsCancellationRequested && !_unavailableLogged)
            {
                _unavailableLogged = true; // once, not on every keystroke
                logger?.Warn($"Windows Search is not available ({ex.GetType().Name}); file results are off.");
            }
        }

        return results;
    }
}

/// <summary>Starts what the launcher found.</summary>
public static class LauncherActions
{
    /// <summary>Opens an app by its id from the apps folder.</summary>
    /// <param name="appId">The app's id (<see cref="AppEntry.Id"/>).</param>
    /// <param name="asAdministrator">Ask Windows to run it elevated (shows the UAC prompt). Not every app supports it.</param>
    /// <returns><c>false</c> when Windows would not start it that way.</returns>
    public static bool OpenApp(string appId, bool asAdministrator)
    {
        try
        {
            var start = new ProcessStartInfo($@"shell:AppsFolder\{appId}") { UseShellExecute = true };
            if (asAdministrator)
                start.Verb = "runas";
            Process.Start(start)?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false; // no such verb for this app, or the user said no to the UAC prompt
        }
    }

    /// <summary>Opens a file or folder with its default app.</summary>
    public static bool OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Shows a file or folder selected in Explorer.</summary>
    public static bool ShowInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }
}
