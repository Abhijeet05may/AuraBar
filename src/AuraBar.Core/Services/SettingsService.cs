using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Json;
using AuraBar.Core.Models;

namespace AuraBar.Core.Services;

/// <summary>
/// File-backed <see cref="ISettingsService"/> storing <c>settings.json</c> in a data directory.
/// Saves are atomic (temp file + rename) and debounced after <see cref="Update"/>.
/// </summary>
public sealed class SettingsService : ISettingsService, IDisposable
{
    /// <summary>Delay between the last <see cref="Update"/> and the write to disk.</summary>
    public static readonly TimeSpan DefaultSaveDebounce = TimeSpan.FromMilliseconds(500);

    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly string _directory;
    private readonly IAppLogger? _logger;
    private readonly TimeSpan _saveDebounce;
    private readonly SemaphoreSlim _io = new(1, 1);
    private readonly Lock _gate = new();
    private readonly Timer _debounce;
    private volatile AppSettings _current = new();
    private volatile bool _dirty;
    private bool _disposed;

    /// <summary>Creates the service over <paramref name="directory"/> (created on first save).</summary>
    public SettingsService(string directory, IAppLogger? logger = null, TimeSpan? saveDebounce = null)
    {
        _directory = directory;
        _logger = logger;
        _saveDebounce = saveDebounce ?? DefaultSaveDebounce;
        FilePath = Path.Combine(directory, "settings.json");
        // One-shot timer, armed only by Update — it never ticks while settings are unchanged.
        _debounce = new Timer(OnDebounceElapsed, null, Timeout.Infinite, Timeout.Infinite);
    }

    /// <summary>Full path of <c>settings.json</c>.</summary>
    public string FilePath { get; }

    /// <inheritdoc />
    public AppSettings Current => _current;

    /// <inheritdoc />
    public event EventHandler<AppSettings>? Changed;

    /// <inheritdoc />
    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        AppSettings loaded;
        await _io.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            (loaded, var needsSave) = await ReadAsync(cancellationToken).ConfigureAwait(false);
            _current = loaded;
            if (needsSave)
                await WriteAsync(loaded, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _io.Release();
        }

        Changed?.Invoke(this, loaded);
        return loaded;
    }

    /// <inheritdoc />
    public AppSettings Update(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);

        AppSettings next;
        lock (_gate)
        {
            var previous = _current;
            next = change(previous).Normalize();
            if (next == previous)
                return previous;
            _current = next;
            _dirty = true;
        }

        _debounce.Change(_saveDebounce, Timeout.InfiniteTimeSpan);
        Changed?.Invoke(this, next);
        return next;
    }

    /// <inheritdoc />
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        _debounce.Change(Timeout.Infinite, Timeout.Infinite);
        await _io.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            _dirty = false;
            await WriteAsync(_current, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            _dirty = true;
            throw;
        }
        finally
        {
            _io.Release();
        }
    }

    /// <summary>Flushes a pending debounced save and releases the timer.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_dirty)
        {
            try
            {
                SaveAsync().GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger?.Error("Could not flush settings on shutdown.", ex);
            }
        }

        _debounce.Dispose();
        _io.Dispose();
    }

    private async void OnDebounceElapsed(object? state)
    {
        try
        {
            await SaveAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            _logger?.Error("Could not save settings.", ex);
        }
    }

    private async Task<(AppSettings Settings, bool NeedsSave)> ReadAsync(CancellationToken cancellationToken)
    {
        if (!File.Exists(FilePath))
            return (new AppSettings(), true);

        string json;
        try
        {
            json = await File.ReadAllTextAsync(FilePath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable right now (locked, permissions): run on defaults but leave the file alone.
            _logger?.Error("Could not read settings; using defaults for this session.", ex);
            return (new AppSettings(), false);
        }

        try
        {
            if (JsonNode.Parse(json, NodeOptions, DocumentOptions) is not JsonObject root)
                throw new JsonException("Settings root is not a JSON object.");

            var version = SettingsMigrator.ReadVersion(root);
            var needsSave = false;
            if (version > AppSettings.CurrentSchemaVersion)
            {
                // Written by a newer build: read what we understand, but keep the original so
                // options this build does not know about are not lost.
                var backup = Path.Combine(_directory, $"settings.v{version}.bak.json");
                File.Copy(FilePath, backup, overwrite: true);
                _logger?.Warn($"Settings schema v{version} is newer than v{AppSettings.CurrentSchemaVersion}; original kept as {Path.GetFileName(backup)}.");
                needsSave = true;
            }
            else if (SettingsMigrator.Migrate(root))
            {
                _logger?.Info($"Settings migrated from schema v{version} to v{AppSettings.CurrentSchemaVersion}.");
                needsSave = true;
            }

            var settings = root.Deserialize(AppJsonContext.Default.AppSettings)
                ?? throw new JsonException("Settings deserialized to null.");
            return (settings.Normalize(), needsSave);
        }
        catch (JsonException ex)
        {
            var backup = Path.Combine(
                _directory,
                $"settings.corrupt-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}.json");
            File.Move(FilePath, backup, overwrite: true);
            _logger?.Error($"Settings file was corrupt; backed up as {Path.GetFileName(backup)} and reset to defaults.", ex);
            return (new AppSettings(), true);
        }
    }

    private async Task WriteAsync(AppSettings settings, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_directory);
        var temp = FilePath + ".tmp";
        await using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, useAsync: true))
        await using (var writer = new Utf8JsonWriter(stream, AppJsonContext.ReadableWriterOptions))
        {
            // The document is tiny, so it is serialized into the writer's buffer and flushed once.
            JsonSerializer.Serialize(writer, settings, AppJsonContext.Default.AppSettings);
            await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        File.Move(temp, FilePath, overwrite: true);
    }
}
