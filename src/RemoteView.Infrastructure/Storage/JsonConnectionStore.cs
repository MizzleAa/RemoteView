using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;

namespace RemoteView.Infrastructure.Storage;

/// <summary>
/// <c>connections.json</c> store: atomic writes (.tmp → File.Replace), the previous file is kept in
/// <c>backups\connections-&lt;UTC timestamp&gt;.json</c> (newest <see cref="MaxBackups"/>), <c>schemaVersion</c> with
/// migrations, and node polymorphism through <c>kind</c>. Also lists, inspects and restores the backups (CM-11, D11).
/// <see cref="Save"/> and <see cref="Restore"/> throw only when the new content could not be put in place; pruning old
/// backups afterwards is best effort (a warning with the path and the exception type, retried on the next save).
/// Thread-safe.
/// </summary>
public sealed class JsonConnectionStore : IConnectionStore, IConnectionBackupStore
{
    public const int MaxBackups = 10;
    public const string BackupFilePrefix = "connections-";

    /// <summary>Marker inside the name of a preserved unreadable file: <c>connections.unreadable-&lt;UTC&gt;.json</c>.</summary>
    public const string UnreadableMarker = ".unreadable-";

    private const string BackupExtension = ".json";

    /// <summary>
    /// Upgrade steps for older schema versions; each one only changes the version number because the new properties are
    /// optional and their absence means the old behavior.
    /// 1 → 2 (M4): <c>CredentialMode.Profile</c> and <c>credentials.profileId</c> were added; version 1 files contain neither.
    /// 2 → 3 (M7, GR D3): connections got <c>protocol</c> ("rdp" | "googleRemote") and <c>googleRemote</c>; a connection
    /// without <c>protocol</c> is RDP. An unknown <c>protocol</c> value is <see cref="DataStoreErrorKind.InvalidFormat"/>.
    /// </summary>
    internal static readonly IReadOnlyList<JsonSchemaMigration> Migrations =
    [
        new JsonSchemaMigration(1, static _ => { }),
        new JsonSchemaMigration(2, static _ => { }),
    ];

    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly JsonSchemaMigrator _migrator = new(ConnectionDocument.CurrentSchemaVersion, Migrations);
    private readonly Lock _gate = new();

    /// <param name="filePath">Usually <see cref="AppPaths.ConnectionsFile"/>.</param>
    /// <param name="timeProvider">Clock for backup names (defaults to <see cref="TimeProvider.System"/>).</param>
    /// <param name="logger">Warnings about backups that could not be pruned (none when null).</param>
    public JsonConnectionStore(string filePath, TimeProvider? timeProvider = null, ILogger<JsonConnectionStore>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        FilePath = Path.GetFullPath(filePath);
        DataDirectory = Path.GetDirectoryName(FilePath)!;
        BackupDirectory = Path.Combine(DataDirectory, "backups");
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public string FilePath { get; }

    /// <summary>The folder of <see cref="FilePath"/> (unreadable files are preserved here).</summary>
    public string DataDirectory { get; }

    public string BackupDirectory { get; }

    public ConnectionDocument Load()
    {
        lock (_gate)
        {
            if (!File.Exists(FilePath))
            {
                return new ConnectionDocument();
            }

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(FilePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Locked by another program or no permission: the content may be fine, the caller says so (not "corrupt").
                throw new DataStoreException(DataStoreErrorKind.Inaccessible, "The connection file could not be opened.", FilePath, ex);
            }

            return Parse(bytes, FilePath).Document;
        }
    }

    public void Save(ConnectionDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var content = Serialize(doc);
        lock (_gate)
        {
            AtomicFile.Write(FilePath, content, File.Exists(FilePath) ? NextBackupPath() : null);

            // The new content is in place: from here on nothing throws (the caller would undo a saved change).
            PruneBackups();
        }
    }

    public IReadOnlyList<ConnectionBackup> ListBackups()
    {
        lock (_gate)
        {
            if (!Directory.Exists(BackupDirectory))
            {
                return [];
            }

            var backups = new List<ConnectionBackup>();
            foreach (var path in Directory.EnumerateFiles(BackupDirectory, BackupFilePrefix + "*" + BackupExtension))
            {
                if (!IsBackupFileName(Path.GetFileName(path)))
                {
                    continue;
                }

                try
                {
                    var info = new FileInfo(path);
                    if (info.Exists)
                    {
                        backups.Add(new ConnectionBackup(info.FullName, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero), info.Length));
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Deleted or locked while listing: leave it out.
                }
            }

            // The name carries the UTC time the content was replaced (plus _NNN for ties), so it sorts newest first.
            return [.. backups.OrderByDescending(backup => Path.GetFileName(backup.FilePath), StringComparer.OrdinalIgnoreCase)];
        }
    }

    public BackupContent? TryInspect(ConnectionBackup backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        try
        {
            var bytes = File.ReadAllBytes(backup.FilePath);
            var (document, version) = Parse(bytes, backup.FilePath);
            return new BackupContent(
                version,
                document.Nodes.Count(node => node is ConnectionNode),
                document.Nodes.Count(node => node is FolderNode),
                document.CredentialProfiles.Count);
        }
        catch (Exception ex) when (ex is DataStoreException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    public void Restore(ConnectionBackup backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        lock (_gate)
        {
            // 1) The backup must load completely (migration included) before anything is touched.
            byte[] backupBytes;
            try
            {
                backupBytes = File.ReadAllBytes(backup.FilePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                throw new DataStoreException(DataStoreErrorKind.Inaccessible, "The backup file could not be opened.", backup.FilePath, ex);
            }

            var content = Serialize(Parse(backupBytes, backup.FilePath).Document);

            // 2) Keep the current file: a normal backup when it loads, otherwise a preserved copy that is never pruned.
            //    A locked current file throws here (IOException) and nothing has changed.
            string? keepPath = null;
            if (File.Exists(FilePath))
            {
                keepPath = IsReadable(File.ReadAllBytes(FilePath)) ? NextBackupPath() : NextUnreadablePath();
            }

            AtomicFile.Write(FilePath, content, keepPath);

            // Restored: from here on nothing throws (the caller would report a restore that happened as failed).
            PruneBackups();
        }
    }

    /// <summary>Serializes with the current schema version (the caller's document is not modified).</summary>
    internal static byte[] Serialize(ConnectionDocument doc)
    {
        var current = doc.SchemaVersion == ConnectionDocument.CurrentSchemaVersion
            ? doc
            : new ConnectionDocument
            {
                SchemaVersion = ConnectionDocument.CurrentSchemaVersion,
                Defaults = doc.Defaults,
                CredentialProfiles = doc.CredentialProfiles,
                Nodes = doc.Nodes,
            };
        return JsonSerializer.SerializeToUtf8Bytes(current, StorageJson.Options);
    }

    private static bool IsBackupFileName(string name) =>
        name.StartsWith(BackupFilePrefix, StringComparison.OrdinalIgnoreCase) &&
        name.EndsWith(BackupExtension, StringComparison.OrdinalIgnoreCase);

    /// <summary>Parses, migrates and deserializes. Returns the document and the version stored in the file.</summary>
    /// <exception cref="DataStoreException">Invalid JSON or schema, or a newer schema version.</exception>
    private (ConnectionDocument Document, int StoredVersion) Parse(byte[] bytes, string path)
    {
        try
        {
            var root = StorageJson.ParseObject(bytes)
                ?? throw new DataStoreException(DataStoreErrorKind.InvalidFormat, "The connection file is not a JSON object.", path);
            var version = _migrator.Migrate(root, path);
            var document = root.Deserialize<ConnectionDocument>(StorageJson.Options)
                ?? throw new DataStoreException(DataStoreErrorKind.InvalidFormat, "The connection file is empty.", path);
            return (document, version);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            throw new DataStoreException(DataStoreErrorKind.InvalidFormat, "The connection file could not be read.", path, ex);
        }
    }

    private bool IsReadable(byte[] bytes)
    {
        try
        {
            _ = Parse(bytes, FilePath);
            return true;
        }
        catch (DataStoreException)
        {
            return false;
        }
    }

    private string Stamp() =>
        _timeProvider.GetUtcNow().UtcDateTime.ToString("yyyyMMdd'T'HHmmssfff'Z'", CultureInfo.InvariantCulture);

    private string NextBackupPath() => UniquePath(BackupDirectory, BackupFilePrefix + Stamp(), BackupExtension);

    /// <summary><c>connections.unreadable-&lt;UTC&gt;.json</c> next to the connection file.</summary>
    private string NextUnreadablePath() =>
        UniquePath(DataDirectory, Path.GetFileNameWithoutExtension(FilePath) + UnreadableMarker + Stamp(), Path.GetExtension(FilePath));

    private static string UniquePath(string directory, string baseName, string extension)
    {
        var candidate = Path.Combine(directory, baseName + extension);
        for (var i = 1; File.Exists(candidate); i++)
        {
            candidate = Path.Combine(directory, string.Create(CultureInfo.InvariantCulture, $"{baseName}_{i:D3}{extension}"));
        }

        return candidate;
    }

    /// <summary>
    /// Deletes the backups beyond the newest <see cref="MaxBackups"/>. Runs after the new content is in place, so it is
    /// best effort and never throws for I/O: a backup folder that cannot be listed, or a backup that cannot be deleted
    /// (locked, no permission), only logs a warning with the path and the exception type and is retried on the next save.
    /// </summary>
    private void PruneBackups()
    {
        string[] backups;
        try
        {
            if (!Directory.Exists(BackupDirectory))
            {
                return;
            }

            backups = Directory.GetFiles(BackupDirectory, BackupFilePrefix + "*" + BackupExtension);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(
                "Old backups in {BackupDirectory} could not be listed ({ExceptionType}); the file was written, pruning is retried on the next save",
                BackupDirectory,
                ex.GetType().Name);
            return;
        }

        var stale = backups
            .Where(path => IsBackupFileName(Path.GetFileName(path)))
            .OrderByDescending(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .Skip(MaxBackups);
        foreach (var path in stale)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(
                    "Old backup {BackupFile} could not be deleted ({ExceptionType}); it is retried on the next save",
                    path,
                    ex.GetType().Name);
            }
        }
    }
}
