using System.Text.Json.Nodes;
using RemoteView.Core.Abstractions;

namespace RemoteView.Infrastructure.Storage;

/// <summary>One upgrade step on the raw JSON: from <see cref="FromVersion"/> to <c>FromVersion + 1</c>.</summary>
internal sealed record JsonSchemaMigration(int FromVersion, Action<JsonObject> Apply);

/// <summary>
/// Upgrades a JSON document to the current schema before it is deserialized.
/// A newer version than supported is rejected (and the file is left untouched) so an older build never overwrites it.
/// </summary>
internal sealed class JsonSchemaMigrator
{
    public const string VersionProperty = "schemaVersion";

    private readonly IReadOnlyList<JsonSchemaMigration> _migrations;

    public JsonSchemaMigrator(int currentVersion, IReadOnlyList<JsonSchemaMigration> migrations)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(currentVersion, 1);
        ArgumentNullException.ThrowIfNull(migrations);
        CurrentVersion = currentVersion;
        _migrations = migrations;
    }

    public int CurrentVersion { get; }

    /// <summary>Upgrades <paramref name="root"/> in place and returns the version it had.</summary>
    /// <exception cref="DataStoreException">Missing/invalid version, a newer version, or a missing migration step.</exception>
    public int Migrate(JsonObject root, string? filePath)
    {
        ArgumentNullException.ThrowIfNull(root);
        var original = ReadVersion(root, filePath);
        if (original > CurrentVersion)
        {
            throw new DataStoreException(
                DataStoreErrorKind.UnsupportedSchemaVersion,
                $"The file uses schema version {original}; this build supports up to {CurrentVersion}.",
                filePath);
        }

        for (var version = original; version < CurrentVersion; version++)
        {
            var step = _migrations.FirstOrDefault(m => m.FromVersion == version)
                ?? throw new DataStoreException(
                    DataStoreErrorKind.InvalidFormat,
                    $"There is no migration from schema version {version}.",
                    filePath);
            step.Apply(root);
            root[VersionProperty] = version + 1;
        }

        return original;
    }

    private static int ReadVersion(JsonObject root, string? filePath)
    {
        if (root[VersionProperty] is JsonValue value && value.TryGetValue<int>(out var version) && version >= 1)
        {
            return version;
        }

        throw new DataStoreException(DataStoreErrorKind.InvalidFormat, "schemaVersion is missing or invalid.", filePath);
    }
}
