using System.Text.Json;
using System.Text.Json.Nodes;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;

namespace RemoteView.Infrastructure.Storage;

/// <summary>
/// <c>settings.json</c> store: <c>{ "schemaVersion": 1, "theme": "system", "recentConnectionIds": [...],
/// "googleRemoteDefaultLaunch": "browser", "googleRemoteBrowser": "auto" }</c>, written atomically. Recent ids are
/// de-duplicated and capped at <see cref="AppSettings.MaxRecentConnections"/>.
/// </summary>
public sealed class JsonAppSettingsStore : IAppSettingsStore
{
    /// <summary>
    /// Still 1 (GR D3): new settings are only added properties. A missing one means its default, and an older build
    /// ignores (and does not keep) the ones it does not know.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    internal static readonly IReadOnlyList<JsonSchemaMigration> Migrations = [];

    private readonly JsonSchemaMigrator _migrator = new(CurrentSchemaVersion, Migrations);
    private readonly Lock _gate = new();

    /// <param name="filePath">Usually <see cref="AppPaths.SettingsFile"/>.</param>
    public JsonAppSettingsStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
    }

    public string FilePath { get; }

    public AppSettings Load()
    {
        lock (_gate)
        {
            if (!File.Exists(FilePath))
            {
                return new AppSettings();
            }

            var bytes = File.ReadAllBytes(FilePath);
            try
            {
                var root = StorageJson.ParseObject(bytes)
                    ?? throw new DataStoreException(DataStoreErrorKind.InvalidFormat, "The settings file is not a JSON object.", FilePath);
                _migrator.Migrate(root, FilePath);
                root.Remove(JsonSchemaMigrator.VersionProperty);
                var settings = root.Deserialize<AppSettings>(StorageJson.Options)
                    ?? throw new DataStoreException(DataStoreErrorKind.InvalidFormat, "The settings file is empty.", FilePath);
                settings.TrimRecentConnections();
                return settings;
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException)
            {
                throw new DataStoreException(DataStoreErrorKind.InvalidFormat, "The settings file could not be read.", FilePath, ex);
            }
        }
    }

    /// <summary>
    /// Writes atomically. The write is the last step (no backups to prune), so an exception always means the new content
    /// is not in place — keep it that way: cleanup added after the write must not throw (see <see cref="JsonConnectionStore"/>).
    /// </summary>
    public void Save(AppSettings s)
    {
        ArgumentNullException.ThrowIfNull(s);
        var copy = s.Clone();
        copy.TrimRecentConnections();

        var root = new JsonObject { [JsonSchemaMigrator.VersionProperty] = CurrentSchemaVersion };
        var body = JsonSerializer.SerializeToNode(copy, StorageJson.Options)!.AsObject();
        foreach (var (name, value) in body)
        {
            root[name] = value?.DeepClone();
        }

        var content = JsonSerializer.SerializeToUtf8Bytes(root, StorageJson.Options);
        lock (_gate)
        {
            AtomicFile.Write(FilePath, content);
        }
    }
}
