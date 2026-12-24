using System.Text.Json;
using Microsoft.Extensions.Logging;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Infrastructure.Storage;

namespace RemoteView.Infrastructure.Tests;

/// <summary>CM-11 / M4 D11: listing, inspecting and restoring backups of connections.json.</summary>
public sealed class ConnectionBackupStoreTests : IDisposable
{
    private const string Corrupt = """{ "schemaVersion": 3, "nodes": [ { "kind": "conn""";
    private const string NewerSchema = """{ "schemaVersion": 4, "nodes": [] }""";

    private readonly TempDirectory _temp = new();
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 19, 1, 0, 0, TimeSpan.Zero));
    private readonly JsonConnectionStore _store;

    public ConnectionBackupStoreTests() => _store = new JsonConnectionStore(_temp.Combine("connections.json"), _clock);

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void ListBackups_NoBackupFolder_ReturnsEmpty()
    {
        Assert.Empty(_store.ListBackups());

        _store.Save(Document("only"));

        Assert.Empty(_store.ListBackups());
    }

    [Fact]
    public void ListBackups_NewestFirst_OnlyBackupFiles()
    {
        for (var i = 0; i < 4; i++)
        {
            _store.Save(Document($"v{i}"));
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        File.WriteAllText(Path.Combine(_store.BackupDirectory, "notes.txt"), "not a backup");
        File.WriteAllText(Path.Combine(_store.BackupDirectory, "settings-20261219T010000000Z.json"), "{}");
        File.WriteAllText(Path.Combine(_store.BackupDirectory, "connections-20261219T010000000Z.json.tmp"), "{}");
        File.WriteAllText(_temp.Combine("connections.unreadable-20261219T000000000Z.json"), "{}");

        var backups = _store.ListBackups();

        Assert.Equal(
            ["connections-20261219T010300000Z.json", "connections-20261219T010200000Z.json", "connections-20261219T010100000Z.json"],
            backups.Select(b => Path.GetFileName(b.FilePath)));
        Assert.All(backups, backup =>
        {
            Assert.True(Path.IsPathFullyQualified(backup.FilePath));
            Assert.Equal(new FileInfo(backup.FilePath).Length, backup.SizeBytes);
            Assert.Equal(File.GetLastWriteTimeUtc(backup.FilePath), backup.SavedAt.UtcDateTime);
            Assert.Equal(TimeSpan.Zero, backup.SavedAt.Offset);
        });

        // Newest first: the newest backup holds the content saved just before the current file.
        Assert.Equal("v2", Assert.Single(new JsonConnectionStore(backups[0].FilePath).Load().Nodes).Name);
    }

    [Fact]
    public void ListBackups_SavedAt_IsTheTimeTheContentWasSaved()
    {
        _store.Save(Document("v0"));
        var savedAt = new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(_store.FilePath, savedAt);
        _clock.Advance(TimeSpan.FromDays(1));

        _store.Save(Document("v1"));

        var backup = Assert.Single(_store.ListBackups());
        Assert.Equal(new DateTimeOffset(savedAt), backup.SavedAt);
    }

    [Fact]
    public void ListBackups_SameTimestamp_SuffixedNamesAreNewer()
    {
        for (var i = 0; i < 4; i++)
        {
            _store.Save(Document($"v{i}"));
        }

        Assert.Equal(
            ["connections-20261219T010000000Z_002.json", "connections-20261219T010000000Z_001.json", "connections-20261219T010000000Z.json"],
            _store.ListBackups().Select(b => Path.GetFileName(b.FilePath)));
    }

    [Fact]
    public void TryInspect_ValidBackup_ReturnsVersionAndCounts()
    {
        var folder = new FolderNode { Id = Guid.NewGuid(), Name = "ops" };
        _store.Save(new ConnectionDocument
        {
            CredentialProfiles = [new CredentialProfile { Id = Guid.NewGuid(), Name = "a" }, new CredentialProfile { Id = Guid.NewGuid(), Name = "b" }],
            Nodes = [folder, Connection("c1", folder.Id), Connection("c2", folder.Id), Connection("c3")],
        });
        _clock.Advance(TimeSpan.FromSeconds(1));
        _store.Save(Document("next"));

        var content = _store.TryInspect(Assert.Single(_store.ListBackups()));

        Assert.Equal(new BackupContent(3, 3, 1, 2), content);
    }

    [Fact]
    public void TryInspect_V1Backup_ReportsStoredVersion()
    {
        var backup = WriteBackup("connections-20261218T000000000Z.json", V1Document("legacy"));

        Assert.Equal(new BackupContent(1, 1, 0, 0), _store.TryInspect(backup));
    }

    [Fact]
    public void TryInspect_V2Backup_ReportsStoredVersion()
    {
        var backup = WriteBackup("connections-20261218T000000000Z.json", V2Document("m4"));

        Assert.Equal(new BackupContent(2, 1, 0, 0), _store.TryInspect(backup));
    }

    [Fact]
    public void TryInspect_GoogleRemoteBackup_CountsItAsAConnection()
    {
        _store.Save(new ConnectionDocument
        {
            Nodes =
            [
                Connection("rdp"),
                new ConnectionNode
                {
                    Id = Guid.NewGuid(),
                    Name = "집 PC",
                    Order = 1,
                    Host = string.Empty,
                    Protocol = ConnectionProtocol.GoogleRemote,
                    GoogleRemote = new GoogleRemoteSettings(),
                },
            ],
        });
        _clock.Advance(TimeSpan.FromSeconds(1));
        _store.Save(Document("next"));

        Assert.Equal(new BackupContent(3, 2, 0, 0), _store.TryInspect(Assert.Single(_store.ListBackups())));
    }

    [Theory]
    [InlineData(Corrupt)]
    [InlineData(NewerSchema)]
    [InlineData("")]
    [InlineData("""{ "schemaVersion": 3, "nodes": null }""")]
    public void TryInspect_CorruptOrNewer_ReturnsNull(string content)
    {
        var backup = WriteBackup("connections-20261218T000000000Z.json", content);

        Assert.Null(_store.TryInspect(backup));
    }

    [Fact]
    public void TryInspect_MissingOrLockedFile_ReturnsNull()
    {
        var missing = new ConnectionBackup(_temp.Combine("backups", "connections-20261218T000000000Z.json"), DateTimeOffset.UnixEpoch, 0);
        Assert.Null(_store.TryInspect(missing));

        var locked = WriteBackup("connections-20261218T000000001Z.json", V1Document("x"));
        using (new FileStream(locked.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(_store.TryInspect(locked));
        }
    }

    [Fact]
    public void Restore_ReadableCurrent_IsKeptAsBackup()
    {
        _store.Save(Document("old"));
        _clock.Advance(TimeSpan.FromMinutes(1));
        _store.Save(Document("current"));
        var currentBytes = File.ReadAllBytes(_store.FilePath);
        var backup = Assert.Single(_store.ListBackups());
        _clock.Advance(TimeSpan.FromMinutes(1));

        _store.Restore(backup);

        Assert.Equal("old", Assert.Single(_store.Load().Nodes).Name);
        var backups = _store.ListBackups();
        Assert.Equal(2, backups.Count);
        Assert.Equal("connections-20261219T010200000Z.json", Path.GetFileName(backups[0].FilePath));
        Assert.Equal(currentBytes, File.ReadAllBytes(backups[0].FilePath));
        Assert.False(File.Exists(_store.FilePath + ".tmp"));
        Assert.Empty(Directory.GetFiles(_store.DataDirectory, "*" + JsonConnectionStore.UnreadableMarker + "*"));
    }

    [Fact]
    public void Restore_BackupFolderCannotBeListed_RestoresAndOnlyWarns()
    {
        // Pruning runs after the file is replaced: a failure there must not report a restore that happened as failed.
        var logger = new ListLogger<JsonConnectionStore>();
        var store = new JsonConnectionStore(_store.FilePath, _clock, logger);
        store.Save(Document("old"));
        _clock.Advance(TimeSpan.FromMinutes(1));
        store.Save(Document("current"));
        var currentBytes = File.ReadAllBytes(store.FilePath);
        var backup = Assert.Single(store.ListBackups());
        _clock.Advance(TimeSpan.FromMinutes(1));

        using (new DenyDirectoryListing(store.BackupDirectory))
        {
            Assert.Throws<UnauthorizedAccessException>(() => Directory.GetFiles(store.BackupDirectory));

            store.Restore(backup);
        }

        Assert.Equal("old", Assert.Single(store.Load().Nodes).Name);
        var backups = store.ListBackups();
        Assert.Equal(2, backups.Count);
        Assert.Equal(currentBytes, File.ReadAllBytes(backups[0].FilePath));
        Assert.False(File.Exists(store.FilePath + ".tmp"));
        var warning = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Null(warning.Exception);
        Assert.Contains(store.BackupDirectory, warning.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(UnauthorizedAccessException), warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Restore_ReadableCurrent_KeepsAtMostTenBackups()
    {
        for (var i = 0; i < 12; i++)
        {
            _store.Save(Document($"v{i}"));
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        var oldest = _store.ListBackups()[^1];
        var oldestName = Assert.Single(new JsonConnectionStore(oldest.FilePath).Load().Nodes).Name;

        _store.Restore(oldest);

        Assert.Equal(oldestName, Assert.Single(_store.Load().Nodes).Name);
        Assert.Equal(JsonConnectionStore.MaxBackups, _store.ListBackups().Count);
    }

    [Theory]
    [InlineData(Corrupt)]
    [InlineData(NewerSchema)]
    public void Restore_UnreadableCurrent_IsKeptAsUnreadableCopy(string current)
    {
        var backup = WriteBackup("connections-20261218T000000000Z.json", V1Document("restored"));
        File.WriteAllText(_store.FilePath, current);
        var currentBytes = File.ReadAllBytes(_store.FilePath);

        _store.Restore(backup);

        Assert.Equal("restored", Assert.Single(_store.Load().Nodes).Name);
        var preserved = Assert.Single(Directory.GetFiles(_store.DataDirectory, "connections.unreadable-*.json"));
        Assert.Equal("connections.unreadable-20261219T010000000Z.json", Path.GetFileName(preserved));
        Assert.Equal(currentBytes, File.ReadAllBytes(preserved));

        // Not a backup: never listed, never pruned.
        Assert.Equal([backup.FilePath], _store.ListBackups().Select(b => b.FilePath));
        for (var i = 0; i < 12; i++)
        {
            _clock.Advance(TimeSpan.FromMinutes(1));
            _store.Save(Document($"v{i}"));
        }

        Assert.True(File.Exists(preserved));
    }

    [Fact]
    public void Restore_UnreadableCurrentTwiceInTheSameMillisecond_KeepsBothCopies()
    {
        var backup = WriteBackup("connections-20261218T000000000Z.json", V1Document("restored"));
        File.WriteAllText(_store.FilePath, Corrupt);
        _store.Restore(backup);
        File.WriteAllText(_store.FilePath, Corrupt + " second");

        _store.Restore(backup);

        Assert.Equal(
            ["connections.unreadable-20261219T010000000Z.json", "connections.unreadable-20261219T010000000Z_001.json"],
            Directory.GetFiles(_store.DataDirectory, "connections.unreadable-*.json").Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Restore_NewerSchemaBackup_ThrowsAndChangesNothing()
    {
        _store.Save(Document("current"));
        var backup = WriteBackup("connections-20261218T000000000Z.json", NewerSchema);
        var before = Snapshot();

        var ex = Assert.Throws<DataStoreException>(() => _store.Restore(backup));

        Assert.Equal(DataStoreErrorKind.UnsupportedSchemaVersion, ex.Kind);
        Assert.Equal(backup.FilePath, ex.FilePath);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Restore_CorruptBackup_ThrowsInvalidFormatAndChangesNothing()
    {
        _store.Save(Document("current"));
        var backup = WriteBackup("connections-20261218T000000000Z.json", Corrupt);
        var before = Snapshot();

        var ex = Assert.Throws<DataStoreException>(() => _store.Restore(backup));

        Assert.Equal(DataStoreErrorKind.InvalidFormat, ex.Kind);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Restore_MissingBackup_ThrowsInaccessibleAndChangesNothing()
    {
        _store.Save(Document("current"));
        var before = Snapshot();
        var missing = new ConnectionBackup(_temp.Combine("backups", "connections-20261218T000000000Z.json"), DateTimeOffset.UnixEpoch, 0);

        var ex = Assert.Throws<DataStoreException>(() => _store.Restore(missing));

        Assert.Equal(DataStoreErrorKind.Inaccessible, ex.Kind);
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void Restore_V1Backup_IsMigrated()
    {
        var backup = WriteBackup("connections-20261218T000000000Z.json", V1Document("legacy"));

        _store.Restore(backup);

        using (var json = JsonDocument.Parse(File.ReadAllBytes(_store.FilePath)))
        {
            Assert.Equal(3, json.RootElement.GetProperty("schemaVersion").GetInt32());
        }

        var connection = Assert.IsType<ConnectionNode>(Assert.Single(_store.Load().Nodes));
        Assert.Equal("legacy", connection.Name);
        Assert.Equal(3390, connection.Port);
        Assert.Equal(V1Document("legacy"), File.ReadAllText(backup.FilePath));
    }

    [Fact]
    public void Restore_V2Backup_IsMigratedToV3()
    {
        var backup = WriteBackup("connections-20261218T000000000Z.json", V2Document("m4"));

        _store.Restore(backup);

        using (var json = JsonDocument.Parse(File.ReadAllBytes(_store.FilePath)))
        {
            Assert.Equal(3, json.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.Equal("rdp", json.RootElement.GetProperty("nodes")[0].GetProperty("protocol").GetString());
        }

        var connection = Assert.IsType<ConnectionNode>(Assert.Single(_store.Load().Nodes));
        Assert.Equal(("m4", ConnectionProtocol.Rdp), (connection.Name, connection.Protocol));
        Assert.Equal(V2Document("m4"), File.ReadAllText(backup.FilePath));
    }

    [Fact]
    public void Restore_NoCurrentFile_WritesWithoutKeepingAnything()
    {
        var backup = WriteBackup("connections-20261218T000000000Z.json", V1Document("restored"));

        _store.Restore(backup);

        Assert.Equal("restored", Assert.Single(_store.Load().Nodes).Name);
        Assert.Equal([backup.FilePath], _store.ListBackups().Select(b => b.FilePath));
        Assert.Empty(Directory.GetFiles(_store.DataDirectory, "*" + JsonConnectionStore.UnreadableMarker + "*"));
    }

    [Fact]
    public void Restore_CurrentFileLocked_ThrowsIOExceptionAndChangesNothing()
    {
        _store.Save(Document("current"));
        var backup = WriteBackup("connections-20261218T000000000Z.json", V1Document("restored"));
        var currentBytes = File.ReadAllBytes(_store.FilePath);

        using (new FileStream(_store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => _store.Restore(backup));
        }

        Assert.Equal(currentBytes, File.ReadAllBytes(_store.FilePath));
        Assert.False(File.Exists(_store.FilePath + ".tmp"));
        Assert.Equal([backup.FilePath], _store.ListBackups().Select(b => b.FilePath));
        Assert.Empty(Directory.GetFiles(_store.DataDirectory, "*" + JsonConnectionStore.UnreadableMarker + "*"));
    }

    private static ConnectionDocument Document(string connectionName) => new() { Nodes = [Connection(connectionName)] };

    private static ConnectionNode Connection(string name, Guid? parentId = null) =>
        new() { Id = Guid.NewGuid(), ParentId = parentId, Name = name, Host = "192.0.2.1" };

    private static string V1Document(string name) => $$"""
        {
          "schemaVersion": 1,
          "nodes": [ { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "{{name}}", "host": "192.0.2.1", "port": 3390 } ]
        }
        """;

    /// <summary>A file written by the M4 build: schema 2, no "protocol".</summary>
    private static string V2Document(string name) => $$"""
        {
          "schemaVersion": 2,
          "nodes": [ { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f02", "name": "{{name}}", "host": "192.0.2.2", "settings": {} } ]
        }
        """;

    private ConnectionBackup WriteBackup(string fileName, string content)
    {
        Directory.CreateDirectory(_store.BackupDirectory);
        var path = Path.Combine(_store.BackupDirectory, fileName);
        File.WriteAllText(path, content);
        var info = new FileInfo(path);
        return new ConnectionBackup(info.FullName, new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero), info.Length);
    }

    /// <summary>Every file under the data folder with its content (to prove nothing changed).</summary>
    private string Snapshot() => string.Join(
        "\n",
        Directory.GetFiles(_store.DataDirectory, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(path => Path.GetRelativePath(_store.DataDirectory, path) + "=" + Convert.ToBase64String(File.ReadAllBytes(path))));
}
