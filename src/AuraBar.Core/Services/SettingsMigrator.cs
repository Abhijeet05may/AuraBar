using System.Text.Json;
using System.Text.Json.Nodes;
using AuraBar.Core.Models;

namespace AuraBar.Core.Services;

/// <summary>
/// Upgrades a raw <c>settings.json</c> tree to <see cref="AppSettings.CurrentSchemaVersion"/> one
/// version at a time, before it is bound to the typed records.
/// </summary>
public static class SettingsMigrator
{
    private const string VersionProperty = "schemaVersion";

    // Steps[n] upgrades a version-n document to version n+1. Append a step whenever
    // AppSettings.CurrentSchemaVersion is bumped; never edit a shipped one.
    private static readonly Action<JsonObject>[] Steps =
    [
        // v0 → v1: files written before versioning existed already have the v1 shape.
        static _ => { },
    ];

    /// <summary>Reads the schema version; a file without one counts as version 0.</summary>
    public static int ReadVersion(JsonObject root) =>
        root[VersionProperty] is JsonValue value
        && value.GetValueKind() == JsonValueKind.Number
        && value.TryGetValue(out int version)
        && version >= 0
            ? version
            : 0;

    /// <summary>
    /// Runs every pending step on <paramref name="root"/> in place and stamps the current version.
    /// Documents from a newer build are left untouched.
    /// </summary>
    /// <returns><c>true</c> when the document was changed.</returns>
    public static bool Migrate(JsonObject root)
    {
        var version = ReadVersion(root);
        if (version >= AppSettings.CurrentSchemaVersion)
            return false;

        for (; version < AppSettings.CurrentSchemaVersion; version++)
            Steps[version](root);

        root[VersionProperty] = AppSettings.CurrentSchemaVersion;
        return true;
    }
}
