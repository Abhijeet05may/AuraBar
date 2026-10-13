using AuraBar.Core.Models;

namespace AuraBar.Core.Abstractions;

/// <summary>Loads, exposes and persists <see cref="AppSettings"/>.</summary>
public interface ISettingsService
{
    /// <summary>The current settings snapshot. Defaults until <see cref="LoadAsync"/> completes.</summary>
    AppSettings Current { get; }

    /// <summary>Raised after <see cref="Current"/> changes. May fire on any thread.</summary>
    event EventHandler<AppSettings>? Changed;

    /// <summary>
    /// Reads settings from disk, migrating older schema versions. A missing file yields defaults
    /// (and writes them); a corrupt file is backed up and replaced by defaults. Never throws for
    /// bad file content.
    /// </summary>
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Applies <paramref name="change"/> to the current snapshot and schedules a debounced save.
    /// </summary>
    AppSettings Update(Func<AppSettings, AppSettings> change);

    /// <summary>Writes the current snapshot to disk immediately, cancelling any pending debounce.</summary>
    Task SaveAsync(CancellationToken cancellationToken = default);
}
