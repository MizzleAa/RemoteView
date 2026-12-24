using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Infrastructure.Storage;

namespace RemoteView.Infrastructure.Tests;

public sealed class JsonConnectionStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 18, 6, 30, 0, TimeSpan.Zero));
    private readonly JsonConnectionStore _store;

    public JsonConnectionStoreTests() => _store = new JsonConnectionStore(_temp.Combine("connections.json"), _clock);

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Load_MissingFile_ReturnsEmptyDocument()
    {
        var doc = _store.Load();

        Assert.Equal(ConnectionDocument.CurrentSchemaVersion, doc.SchemaVersion);
        Assert.Equal(SettingsSet.Default, doc.Defaults);
        Assert.Empty(doc.Nodes);
        Assert.Empty(doc.CredentialProfiles);
        Assert.False(File.Exists(_store.FilePath));
    }

    [Fact]
    public void SaveThenLoad_RoundTripsEveryField()
    {
        var original = CreateRichDocument();

        _store.Save(original);
        var loaded = _store.Load();

        Assert.Equal(original.SchemaVersion, loaded.SchemaVersion);
        Assert.Equal(original.Defaults, loaded.Defaults);
        Assert.Equal(original.CredentialProfiles, loaded.CredentialProfiles);
        Assert.Equal(original.Nodes, loaded.Nodes);
        Assert.IsType<FolderNode>(loaded.Nodes[0]);
        Assert.IsType<ConnectionNode>(loaded.Nodes[1]);
    }

    [Fact]
    public void Save_WritesSchemaVersionKindDiscriminatorAndReadableValues()
    {
        _store.Save(CreateRichDocument());

        var text = File.ReadAllText(_store.FilePath, Encoding.UTF8);
        using var json = JsonDocument.Parse(text);
        var root = json.RootElement;
        Assert.Equal("schemaVersion", root.EnumerateObject().First().Name);
        Assert.Equal(3, root.GetProperty("schemaVersion").GetInt32());

        var folder = root.GetProperty("nodes")[0];
        var connection = root.GetProperty("nodes")[1];
        Assert.Equal(["kind", "id", "name", "order", "settings"], folder.EnumerateObject().Select(p => p.Name));
        Assert.Equal("folder", folder.GetProperty("kind").GetString());
        Assert.Equal("connection", connection.GetProperty("kind").GetString());
        Assert.Equal(
            ["kind", "id", "parentId", "name", "order", "protocol", "host", "port", "description", "settings"],
            connection.EnumerateObject().Select(p => p.Name));
        Assert.Equal("rdp", connection.GetProperty("protocol").GetString());

        var display = folder.GetProperty("settings").GetProperty("display");
        Assert.Equal("fixed", display.GetProperty("sizeMode").GetString());
        Assert.Equal(16, display.GetProperty("colorDepth").GetInt32());
        Assert.Equal("smartSizing", display.GetProperty("resizeMode").GetString());
        Assert.Equal("fullScreenOnly", root.GetProperty("defaults").GetProperty("resources").GetProperty("keyboard").GetString());

        Assert.Contains("운영 서버", text, StringComparison.Ordinal);
        Assert.DoesNotContain("isEmpty", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Save_EmptyOverrides_AreWrittenAsEmptyObject()
    {
        var connection = new ConnectionNode { Id = Guid.NewGuid(), Name = "n", Host = "h" };
        _store.Save(new ConnectionDocument { Nodes = [connection] });

        using var json = JsonDocument.Parse(File.ReadAllBytes(_store.FilePath));
        var node = json.RootElement.GetProperty("nodes")[0];
        Assert.Empty(node.GetProperty("settings").EnumerateObject());
        Assert.False(node.TryGetProperty("parentId", out _));
        Assert.False(node.TryGetProperty("description", out _));
    }

    [Fact]
    public void Save_OldSchemaVersionInDocument_WritesCurrentVersionWithoutChangingCaller()
    {
        var doc = new ConnectionDocument { SchemaVersion = 0 };

        _store.Save(doc);

        Assert.Equal(0, doc.SchemaVersion);
        Assert.Equal(ConnectionDocument.CurrentSchemaVersion, _store.Load().SchemaVersion);
    }

    [Fact]
    public void Save_FirstSave_CreatesFileWithoutBackupOrTempFile()
    {
        _store.Save(new ConnectionDocument());

        Assert.True(File.Exists(_store.FilePath));
        Assert.False(File.Exists(_store.FilePath + ".tmp"));
        Assert.False(Directory.Exists(_store.BackupDirectory));
    }

    [Fact]
    public void Save_ExistingFile_IsReplacedAndPreviousVersionBackedUp()
    {
        _store.Save(new ConnectionDocument { Nodes = [Connection("v1")] });
        var firstContent = File.ReadAllBytes(_store.FilePath);
        _clock.Advance(TimeSpan.FromSeconds(1));

        _store.Save(new ConnectionDocument { Nodes = [Connection("v2")] });

        Assert.Equal("v2", Assert.Single(_store.Load().Nodes).Name);
        Assert.False(File.Exists(_store.FilePath + ".tmp"));
        var backup = Assert.Single(Directory.GetFiles(_store.BackupDirectory));
        Assert.Equal("connections-20261218T063001000Z.json", Path.GetFileName(backup));
        Assert.Equal(firstContent, File.ReadAllBytes(backup));
    }

    [Fact]
    public void Save_ManySaves_KeepsOnlyNewestTenBackups()
    {
        for (var i = 0; i < 13; i++)
        {
            _store.Save(new ConnectionDocument { Nodes = [Connection($"v{i}")] });
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        var backups = Directory.GetFiles(_store.BackupDirectory).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(JsonConnectionStore.MaxBackups, backups.Length);
        Assert.Equal("connections-20261218T063300000Z.json", backups[0]);
        Assert.Equal("connections-20261218T064200000Z.json", backups[^1]);

        var newestBackup = new JsonConnectionStore(Path.Combine(_store.BackupDirectory, backups[^1]!), _clock).Load();
        Assert.Equal("v11", Assert.Single(newestBackup.Nodes).Name);
        Assert.Equal("v12", Assert.Single(_store.Load().Nodes).Name);
    }

    [Fact]
    public void Save_SameTimestamp_CreatesDistinctBackupNames()
    {
        for (var i = 0; i < 4; i++)
        {
            _store.Save(new ConnectionDocument { Nodes = [Connection($"v{i}")] });
        }

        var names = Directory.GetFiles(_store.BackupDirectory).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(
            ["connections-20261218T063000000Z.json", "connections-20261218T063000000Z_001.json", "connections-20261218T063000000Z_002.json"],
            names);
    }

    [Fact]
    public void Save_DoesNotDeleteUnrelatedFilesInBackupFolder()
    {
        Directory.CreateDirectory(_store.BackupDirectory);
        var unrelated = Path.Combine(_store.BackupDirectory, "notes.txt");
        File.WriteAllText(unrelated, "keep me");

        for (var i = 0; i < 13; i++)
        {
            _store.Save(new ConnectionDocument());
            _clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.True(File.Exists(unrelated));
    }

    [Fact]
    public void Save_StaleTempFileFromCrash_IsOverwritten()
    {
        _store.Save(new ConnectionDocument { Nodes = [Connection("v1")] });
        File.WriteAllText(_store.FilePath + ".tmp", "partial garbage from a crash");

        _store.Save(new ConnectionDocument { Nodes = [Connection("v2")] });

        Assert.Equal("v2", Assert.Single(_store.Load().Nodes).Name);
        Assert.False(File.Exists(_store.FilePath + ".tmp"));
    }

    [Fact]
    public void Load_NewerSchemaVersion_ThrowsUnsupportedAndLeavesFileUntouched()
    {
        const string Content = """{ "schemaVersion": 4, "nodes": [] }""";
        File.WriteAllText(_store.FilePath, Content);

        var ex = Assert.Throws<DataStoreException>(() => _store.Load());

        Assert.Equal(DataStoreErrorKind.UnsupportedSchemaVersion, ex.Kind);
        Assert.Equal(_store.FilePath, ex.FilePath);
        Assert.Equal(Content, File.ReadAllText(_store.FilePath));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{ "schemaVersion": 0 }""")]
    [InlineData("""{ "schemaVersion": "1" }""")]
    [InlineData("""{ "schemaVersion": 1.5 }""")]
    [InlineData("""{ "schemaVersion": 1, "nodes": [ { "kind": "ssh", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "x" } ] }""")]
    [InlineData("""{ "schemaVersion": 1, "nodes": [ { "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "x", "host": "h" } ] }""")]
    [InlineData("""{ "schemaVersion": 1, "nodes": [ { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "host": "h" } ] }""")]
    [InlineData("""{ "schemaVersion": 1, "nodes": [ { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": null, "host": "h" } ] }""")]
    [InlineData("""{ "schemaVersion": 1, "nodes": [ { "kind": "connection", "id": "not-a-guid", "name": "x", "host": "h" } ] }""")]
    [InlineData("""{ "schemaVersion": 1, "defaults": { "display": { "colorDepth": 8 } } }""")]
    [InlineData("""{ "schemaVersion": 1, "defaults": { "display": { "sizeMode": 1 } } }""")]
    [InlineData("""{ "schemaVersion": 1, "defaults": { "display": { "sizeMode": "huge" } } }""")]
    [InlineData("""{ "schemaVersion": 1, "defaults": { "display": null } }""")]
    [InlineData("""{ "schemaVersion": 1, "nodes": null }""")]
    [InlineData("""{ "schemaVersion": 1, "credentialProfiles": [ { "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "p", "password": { "scheme": "dpapi-user-v1" } } ] }""")]
    [InlineData("""{ "schemaVersion": 3, "nodes": [ { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "x", "host": "", "protocol": "googleRemote", "googleRemote": { "launch": "tab" } } ] }""")]
    [InlineData("""{ "schemaVersion": 3, "nodes": [ { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "x", "host": "", "protocol": "googleRemote", "googleRemote": { "launch": 1 } } ] }""")]
    [InlineData("""{ "schemaVersion": 3, "nodes": [ { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "x", "host": "", "protocol": "googleRemote", "googleRemote": { "launch": null } } ] }""")]
    [InlineData("""{ "schemaVersion": 3, "nodes": [ { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "x", "host": "", "protocol": "googleRemote", "googleRemote": { "deviceUrl": 5 } } ] }""")]
    [InlineData("""{ "schemaVersion": 3, "nodes": [ { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "x", "host": "", "protocol": "googleRemote", "googleRemote": "browser" } ] }""")]
    public void Load_InvalidContent_ThrowsInvalidFormat(string content)
    {
        File.WriteAllText(_store.FilePath, content);

        var ex = Assert.Throws<DataStoreException>(() => _store.Load());

        Assert.Equal(DataStoreErrorKind.InvalidFormat, ex.Kind);
        Assert.Equal(content, File.ReadAllText(_store.FilePath));
    }

    [Fact]
    public void Load_FileLockedByAnotherProgram_ThrowsInaccessibleNotInvalidFormat_AndLeavesTheFileUntouched()
    {
        _store.Save(new ConnectionDocument { Nodes = [Connection("locked")] });
        var content = File.ReadAllBytes(_store.FilePath);

        DataStoreException ex;
        using (new FileStream(_store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            ex = Assert.Throws<DataStoreException>(() => _store.Load());
        }

        // A lock (or missing permission) says nothing about the content: the App tells the user so (not "corrupt").
        Assert.Equal(DataStoreErrorKind.Inaccessible, ex.Kind);
        Assert.Equal(_store.FilePath, ex.FilePath);
        Assert.IsAssignableFrom<IOException>(ex.InnerException);
        Assert.Equal(content, File.ReadAllBytes(_store.FilePath));
        Assert.Equal("locked", Assert.Single(_store.Load().Nodes).Name);
    }

    [Fact]
    public void Load_InvalidContent_MessageDoesNotContainFileContent()
    {
        File.WriteAllText(_store.FilePath, """{ "schemaVersion": 1, "nodes": [ { "kind": "connection", "id": "x", "name": "Dummy-Leak-Marker", "host": "h" } ] }""");

        var ex = Assert.Throws<DataStoreException>(() => _store.Load());

        Assert.DoesNotContain("Dummy-Leak-Marker", ex.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Load_HandEditedFile_WithBomCommentsTrailingCommasAndKindNotFirst_Loads()
    {
        const string Content = """
            // edited by hand
            {
              "schemaVersion": 1,
              "nodes": [
                { "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "kind": "connection", "Name": "web-01", "host": "192.0.2.1", "port": 3390, },
              ],
            }
            """;
        File.WriteAllText(_store.FilePath, Content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        var node = Assert.IsType<ConnectionNode>(Assert.Single(_store.Load().Nodes));

        Assert.Equal("web-01", node.Name);
        Assert.Equal(3390, node.Port);
    }

    [Fact]
    public void Load_MissingOptionalProperties_UseDefaults()
    {
        File.WriteAllText(_store.FilePath, """
            {
              "schemaVersion": 1,
              "defaults": { "display": { "sizeMode": "fixed" } },
              "nodes": [
                { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "web-01", "host": "192.0.2.1" },
                { "kind": "folder", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f02", "name": "ops" }
              ]
            }
            """);

        var doc = _store.Load();

        Assert.Equal(DisplaySettings.Default with { SizeMode = DisplaySizeMode.Fixed }, doc.Defaults.Display);
        Assert.Equal(SettingsSet.Default.Resources, doc.Defaults.Resources);
        Assert.Empty(doc.CredentialProfiles);
        var connection = Assert.IsType<ConnectionNode>(doc.Nodes[0]);
        Assert.Equal(3389, connection.Port);
        Assert.Equal(SettingsOverrides.Empty, connection.Settings);
        Assert.Equal(SettingsOverrides.Empty, Assert.IsType<FolderNode>(doc.Nodes[1]).Settings);
    }

    [Fact]
    public void SaveAndLoad_FromSeveralThreads_DoNotCorruptTheFile()
    {
        var options = new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = TestContext.Current.CancellationToken };

        Parallel.For(0, 20, options, i =>
        {
            _store.Save(new ConnectionDocument { Nodes = [Connection($"v{i}")] });
            _ = _store.Load();
        });

        Assert.Single(_store.Load().Nodes);
        Assert.True(Directory.GetFiles(_store.BackupDirectory).Length <= JsonConnectionStore.MaxBackups);
    }

    [Fact]
    public void Load_SchemaV1_MigratesToV3()
    {
        // A file written by the MVP build (schema 1): folders, a connection with direct credentials and a profile.
        const string Content = """
            {
              "schemaVersion": 1,
              "defaults": { "security": { "serverAuth": "connect", "nla": true, "adminSession": false } },
              "credentialProfiles": [
                { "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f10", "name": "관리자", "userName": "dummy-admin",
                  "password": { "scheme": "dpapi-user-v1", "data": "QUJDREVGR0hJSktMTU5PUA==" } }
              ],
              "nodes": [
                { "kind": "folder", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "운영", "order": 0,
                  "settings": { "display": { "sizeMode": "fixed", "width": 1600, "height": 900 } } },
                { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f02", "parentId": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01",
                  "name": "web-01", "order": 0, "host": "192.0.2.1", "port": 3390,
                  "settings": { "credentials": { "mode": "direct", "userName": "dummy-user" } } }
              ]
            }
            """;
        File.WriteAllText(_store.FilePath, Content);

        var doc = _store.Load();

        Assert.Equal(3, doc.SchemaVersion);
        Assert.Equal(ServerAuthentication.Connect, doc.Defaults.Security.ServerAuth);
        var profile = Assert.Single(doc.CredentialProfiles);
        Assert.Equal("관리자", profile.Name);
        Assert.Equal(new ProtectedSecret("dpapi-user-v1", "QUJDREVGR0hJSktMTU5PUA=="), profile.Password);
        var folder = Assert.IsType<FolderNode>(doc.Nodes[0]);
        Assert.Equal(DisplaySizeMode.Fixed, folder.Settings.Display!.SizeMode);
        var connection = Assert.IsType<ConnectionNode>(doc.Nodes[1]);
        Assert.Equal(folder.Id, connection.ParentId);
        Assert.Equal(3390, connection.Port);
        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user" }, connection.Settings.Credentials);
        Assert.Equal(ConnectionProtocol.Rdp, connection.Protocol);
        Assert.Null(connection.GoogleRemote);

        // Loading never writes: the file keeps version 1 until the next save, which writes version 3.
        Assert.Equal(Content, File.ReadAllText(_store.FilePath));
        _store.Save(doc);
        using var json = JsonDocument.Parse(File.ReadAllBytes(_store.FilePath));
        Assert.Equal(3, json.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(doc.Nodes, _store.Load().Nodes);
    }

    [Fact]
    public void Load_SchemaV2_MigratesToV3()
    {
        // A file written by the M4 build (schema 2): no "protocol" anywhere, so every connection is RDP.
        const string Content = """
            {
              "schemaVersion": 2,
              "credentialProfiles": [ { "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f10", "name": "ops", "userName": "dummy-ops" } ],
              "nodes": [
                { "kind": "folder", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "운영", "order": 0,
                  "settings": { "credentials": { "mode": "profile", "profileId": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f10" } } },
                { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f02", "parentId": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01",
                  "name": "web-01", "order": 0, "host": "192.0.2.1", "port": 3390, "settings": {} }
              ]
            }
            """;
        File.WriteAllText(_store.FilePath, Content);

        var doc = _store.Load();

        Assert.Equal(3, doc.SchemaVersion);
        var connection = Assert.IsType<ConnectionNode>(doc.Nodes[1]);
        Assert.Equal(ConnectionProtocol.Rdp, connection.Protocol);
        Assert.Null(connection.GoogleRemote);
        Assert.Equal(("192.0.2.1", 3390), (connection.Host, connection.Port));
        Assert.Equal(CredentialMode.Profile, Assert.IsType<FolderNode>(doc.Nodes[0]).Settings.Credentials!.Mode);

        // Loading never writes; the next save writes version 3 with "protocol": "rdp" on the connection.
        Assert.Equal(Content, File.ReadAllText(_store.FilePath));
        _store.Save(doc);
        using (var json = JsonDocument.Parse(File.ReadAllBytes(_store.FilePath)))
        {
            Assert.Equal(3, json.RootElement.GetProperty("schemaVersion").GetInt32());
            var saved = json.RootElement.GetProperty("nodes")[1];
            Assert.Equal("rdp", saved.GetProperty("protocol").GetString());
            Assert.False(saved.TryGetProperty("googleRemote", out _));
            Assert.False(json.RootElement.GetProperty("nodes")[0].TryGetProperty("protocol", out _));
        }

        Assert.Equal(doc.Nodes, _store.Load().Nodes);
    }

    [Fact]
    public void Load_SchemaV4_IsUnsupported()
    {
        const string Content = """{ "schemaVersion": 4, "nodes": [], "somethingNew": { "x": 1 } }""";
        File.WriteAllText(_store.FilePath, Content);

        var ex = Assert.Throws<DataStoreException>(() => _store.Load());

        Assert.Equal(DataStoreErrorKind.UnsupportedSchemaVersion, ex.Kind);
        Assert.Contains("4", ex.Message, StringComparison.Ordinal);
        Assert.Equal(Content, File.ReadAllText(_store.FilePath));
    }

    [Fact]
    public void Load_SchemaV3_IsCurrent()
    {
        File.WriteAllText(_store.FilePath, """{ "schemaVersion": 3, "nodes": [] }""");

        var doc = _store.Load();

        Assert.Equal(3, doc.SchemaVersion);
        Assert.Empty(doc.Nodes);
    }

    [Fact]
    public void Save_GoogleRemote_RoundTrips()
    {
        var google = new ConnectionNode
        {
            Id = Guid.NewGuid(),
            Name = "집 PC",
            Order = 0,
            Protocol = ConnectionProtocol.GoogleRemote,
            Host = string.Empty,
            Description = "거실",
            GoogleRemote = new GoogleRemoteSettings { DeviceUrl = GoogleDeviceLink, Launch = GoogleRemoteLaunch.InApp },
        };
        var deviceList = google with
        {
            Id = Guid.NewGuid(),
            Name = "장치 목록",
            Order = 1,
            Description = null,
            GoogleRemote = new GoogleRemoteSettings(),
        };

        _store.Save(new ConnectionDocument { Nodes = [google, deviceList, Connection("web-01") with { Order = 2 }] });

        using (var json = JsonDocument.Parse(File.ReadAllBytes(_store.FilePath)))
        {
            var nodes = json.RootElement.GetProperty("nodes");
            var first = nodes[0];
            Assert.Equal(
                ["kind", "id", "name", "order", "protocol", "host", "port", "description", "googleRemote", "settings"],
                first.EnumerateObject().Select(p => p.Name));
            Assert.Equal("googleRemote", first.GetProperty("protocol").GetString());
            Assert.Equal(string.Empty, first.GetProperty("host").GetString());
            Assert.Equal(3389, first.GetProperty("port").GetInt32());
            Assert.Empty(first.GetProperty("settings").EnumerateObject());
            var settings = first.GetProperty("googleRemote");
            Assert.Equal(["deviceUrl", "launch"], settings.EnumerateObject().Select(p => p.Name));
            Assert.Equal(GoogleDeviceLink, settings.GetProperty("deviceUrl").GetString());
            Assert.Equal("inApp", settings.GetProperty("launch").GetString());

            // No device link: the device list. Only the launch is written.
            Assert.Equal(["launch"], nodes[1].GetProperty("googleRemote").EnumerateObject().Select(p => p.Name));
            Assert.Equal("browser", nodes[1].GetProperty("googleRemote").GetProperty("launch").GetString());
            Assert.Equal("rdp", nodes[2].GetProperty("protocol").GetString());
        }

        var loaded = _store.Load();
        Assert.Equal([google, deviceList], loaded.Nodes.Take(2));
        Assert.Equal(GoogleDeviceLink, Assert.IsType<ConnectionNode>(loaded.Nodes[0]).GoogleRemote!.DeviceUrl);
    }

    [Fact]
    public void Load_HandWrittenGoogleRemote_DefaultsLaunchAndAcceptsAnyCase()
    {
        File.WriteAllText(_store.FilePath, $$"""
            {
              "schemaVersion": 3,
              "nodes": [
                { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "a", "host": "", "protocol": "googleRemote",
                  "googleRemote": { "deviceUrl": "{{GoogleDeviceLink}}" } },
                { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f02", "name": "b", "host": "", "protocol": "GoogleRemote",
                  "googleRemote": { "launch": "InApp" } },
                { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f03", "name": "c", "host": "h", "protocol": "RDP" },
                { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f04", "name": "d", "host": "", "protocol": "googleRemote", "googleRemote": null }
              ]
            }
            """);

        var nodes = _store.Load().Nodes.Cast<ConnectionNode>().ToArray();

        Assert.Equal(new GoogleRemoteSettings { DeviceUrl = GoogleDeviceLink }, nodes[0].GoogleRemote);
        Assert.Equal(new GoogleRemoteSettings { Launch = GoogleRemoteLaunch.InApp }, nodes[1].GoogleRemote);
        Assert.Equal(ConnectionProtocol.Rdp, nodes[2].Protocol);

        // A missing settings object loads as stored; the catalog gives it the defaults (ConnectionCatalog.Load).
        Assert.Equal(ConnectionProtocol.GoogleRemote, nodes[3].Protocol);
        Assert.Null(nodes[3].GoogleRemote);
    }

    [Theory]
    [InlineData("\"ssh\"")]
    [InlineData("\"vnc\"")]
    [InlineData("\"\"")]
    [InlineData("\"google remote\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("{}")]
    public void Load_UnknownProtocol_IsInvalidFormat(string protocol)
    {
        var content = $$"""{ "schemaVersion": 3, "nodes": [ { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "x", "host": "h", "protocol": {{protocol}} } ] }""";
        File.WriteAllText(_store.FilePath, content);

        var ex = Assert.Throws<DataStoreException>(() => _store.Load());

        Assert.Equal(DataStoreErrorKind.InvalidFormat, ex.Kind);
        Assert.Equal(content, File.ReadAllText(_store.FilePath));
    }

    [Fact]
    public void SaveThenLoad_ProfileModeAndProfileId_RoundTripAsCamelCase()
    {
        var profileId = Guid.NewGuid();
        var connection = Connection("uses-profile") with
        {
            Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = profileId } },
        };
        var doc = new ConnectionDocument
        {
            CredentialProfiles = [new CredentialProfile { Id = profileId, Name = "ops", UserName = "dummy-ops" }],
            Nodes = [connection],
        };

        _store.Save(doc);

        using (var json = JsonDocument.Parse(File.ReadAllBytes(_store.FilePath)))
        {
            var credentials = json.RootElement.GetProperty("nodes")[0].GetProperty("settings").GetProperty("credentials");
            Assert.Equal("profile", credentials.GetProperty("mode").GetString());
            Assert.Equal(profileId, credentials.GetProperty("profileId").GetGuid());
        }

        var loaded = Assert.IsType<ConnectionNode>(Assert.Single(_store.Load().Nodes));
        Assert.Equal(connection.Settings.Credentials, loaded.Settings.Credentials);
    }

    [Fact]
    public void Save_CredentialsWithoutProfile_OmitsProfileId()
    {
        var connection = Connection("direct") with
        {
            Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user" } },
        };

        _store.Save(new ConnectionDocument { Nodes = [connection] });

        using var json = JsonDocument.Parse(File.ReadAllBytes(_store.FilePath));
        var credentials = json.RootElement.GetProperty("nodes")[0].GetProperty("settings").GetProperty("credentials");
        Assert.False(credentials.TryGetProperty("profileId", out _));
    }

    [Fact]
    public void Load_ProfileModeWithoutIdOrWithMissingProfile_LoadsAsStored()
    {
        // Damaged references are allowed on load (they resolve to "ask"); the catalog repairs nothing here.
        File.WriteAllText(_store.FilePath, """
            {
              "schemaVersion": 2,
              "nodes": [
                { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f01", "name": "a", "host": "h",
                  "settings": { "credentials": { "mode": "profile" } } },
                { "kind": "connection", "id": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f02", "name": "b", "host": "h",
                  "settings": { "credentials": { "mode": "profile", "profileId": "6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f99" } } }
              ]
            }
            """);

        var nodes = _store.Load().Nodes.Cast<ConnectionNode>().ToArray();

        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Profile }, nodes[0].Settings.Credentials);
        Assert.Equal(new Guid("6b8f0a3e-3f43-4d0e-9a2c-2f0f0f0f0f99"), nodes[1].Settings.Credentials!.ProfileId);
    }

    [Fact]
    public void Save_FailedReplace_LeavesTargetAndNoTempFile()
    {
        _store.Save(new ConnectionDocument { Nodes = [Connection("kept")] });
        var before = File.ReadAllBytes(_store.FilePath);
        _clock.Advance(TimeSpan.FromSeconds(1));

        using (new FileStream(_store.FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => _store.Save(new ConnectionDocument { Nodes = [Connection("lost")] }));
        }

        Assert.Equal(before, File.ReadAllBytes(_store.FilePath));
        Assert.False(File.Exists(_store.FilePath + ".tmp"));
        Assert.Equal("kept", Assert.Single(_store.Load().Nodes).Name);
    }

    [Fact]
    public void Save_BackupFolderCannotBeListed_SavesAndOnlyWarns()
    {
        // M4 re-review: pruning runs after the new content is in place. When it threw, the App reported the save as failed
        // and undid an import the file already had (it came back after a restart, and importing again duplicated it).
        var logger = new ListLogger<JsonConnectionStore>();
        var store = new JsonConnectionStore(_store.FilePath, _clock, logger);
        store.Save(new ConnectionDocument { Nodes = [Connection("v1")] });
        _clock.Advance(TimeSpan.FromSeconds(1));
        store.Save(new ConnectionDocument { Nodes = [Connection("v2")] });
        _clock.Advance(TimeSpan.FromSeconds(1));

        using (new DenyDirectoryListing(store.BackupDirectory))
        {
            Assert.Throws<UnauthorizedAccessException>(() => Directory.GetFiles(store.BackupDirectory));

            store.Save(new ConnectionDocument { Nodes = [Connection("v3")] });
        }

        Assert.Equal("v3", Assert.Single(store.Load().Nodes).Name);
        Assert.False(File.Exists(store.FilePath + ".tmp"));
        Assert.Equal(
            ["connections-20261218T063001000Z.json", "connections-20261218T063002000Z.json"],
            Directory.GetFiles(store.BackupDirectory).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        var warning = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Null(warning.Exception);
        Assert.Contains(store.BackupDirectory, warning.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(UnauthorizedAccessException), warning.Message, StringComparison.Ordinal);

        // Listing works again: the next save prunes as usual, without a warning.
        _clock.Advance(TimeSpan.FromSeconds(1));
        store.Save(new ConnectionDocument { Nodes = [Connection("v4")] });
        Assert.Single(logger.Entries);
    }

    [Fact]
    public void Save_LockedOldBackup_SavesWarnsAndDeletesItOnTheNextSave()
    {
        var logger = new ListLogger<JsonConnectionStore>();
        var store = new JsonConnectionStore(_store.FilePath, _clock, logger);
        for (var i = 0; i <= JsonConnectionStore.MaxBackups; i++)
        {
            store.Save(new ConnectionDocument { Nodes = [Connection($"v{i}")] });
            _clock.Advance(TimeSpan.FromMinutes(1));
        }

        var oldest = Directory.GetFiles(store.BackupDirectory).Order(StringComparer.Ordinal).First();
        Assert.Equal(JsonConnectionStore.MaxBackups, Directory.GetFiles(store.BackupDirectory).Length);

        using (new FileStream(oldest, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Save(new ConnectionDocument { Nodes = [Connection("v11")] });
        }

        Assert.Equal("v11", Assert.Single(store.Load().Nodes).Name);
        Assert.True(File.Exists(oldest));
        Assert.Equal(JsonConnectionStore.MaxBackups + 1, Directory.GetFiles(store.BackupDirectory).Length);
        var warning = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Null(warning.Exception);
        Assert.Contains(oldest, warning.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(IOException), warning.Message, StringComparison.Ordinal);

        _clock.Advance(TimeSpan.FromMinutes(1));
        store.Save(new ConnectionDocument { Nodes = [Connection("v12")] });

        Assert.False(File.Exists(oldest));
        Assert.Equal(JsonConnectionStore.MaxBackups, Directory.GetFiles(store.BackupDirectory).Length);
        Assert.Single(logger.Entries);
    }

    private const string GoogleDeviceLink = "https://remotedesktop.google.com/access/session/Dummy-Device-01";

    private static ConnectionNode Connection(string name) => new() { Id = Guid.NewGuid(), Name = name, Host = "192.0.2.1" };

    private static ConnectionDocument CreateRichDocument()
    {
        var folderId = Guid.NewGuid();
        var secret = new ProtectedSecret("dpapi-user-v1", "QUJDREVGR0hJSktMTU5PUA==");
        var folder = new FolderNode
        {
            Id = folderId,
            Name = "운영 서버",
            Order = 0,
            Settings = new SettingsOverrides
            {
                Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1600, Height = 900, ColorDepth = ColorDepth.Bpp16, ResizeMode = ResizeMode.SmartSizing },
                Gateway = new GatewaySettings { Usage = GatewayUsage.Detect, Host = "gw.example.test", Credentials = GatewayCredentials.Separate, UserName = "dummy-gw", Password = secret },
            },
        };
        var connection = new ConnectionNode
        {
            Id = Guid.NewGuid(),
            ParentId = folderId,
            Name = "web-01",
            Order = 0,
            Host = "2001:db8::10",
            Port = 3390,
            Description = "설명 text",
            Settings = new SettingsOverrides
            {
                Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user", Domain = "EXAMPLE", Password = secret },
                Resources = new ResourceSettings { Clipboard = false, Drives = DriveRedirection.All, Printers = false, SmartCards = false, Ports = true, Audio = AudioPlayback.None, Microphone = true, Keyboard = KeyboardHook.Remote },
                Experience = new ExperienceSettings { ConnectionType = NetworkConnectionType.Lan, BitmapCaching = false, AutoReconnect = false, MaxReconnectAttempts = 3 },
                Security = new SecuritySettings { ServerAuth = ServerAuthentication.DoNotConnect, Nla = false, AdminSession = true },
            },
        };

        return new ConnectionDocument
        {
            Defaults = SettingsSet.Default with { Security = SecuritySettings.Default with { ServerAuth = ServerAuthentication.Connect } },
            CredentialProfiles = [new CredentialProfile { Id = Guid.NewGuid(), Name = "관리자", UserName = "dummy-admin", Domain = "EXAMPLE", Password = secret }],
            Nodes = [folder, connection],
        };
    }
}
