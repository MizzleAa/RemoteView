using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

/// <summary>GR-01 / D2: how the catalog stores, changes, copies, imports and loads Google Remote connections.</summary>
public sealed class ConnectionCatalogGoogleRemoteTests
{
    private const string Link = "https://remotedesktop.google.com/access/session/Dummy-Device-01";

    private readonly InMemoryConnectionStore _store = new();
    private readonly ConnectionCatalog _catalog;
    private readonly List<CatalogChangedEventArgs> _events = [];

    public ConnectionCatalogGoogleRemoteTests()
    {
        _catalog = new ConnectionCatalog(_store);
        _catalog.Changed += (_, e) => _events.Add(e);
    }

    [Fact]
    public void Add_GoogleRemote_NormalizesRdpFields()
    {
        var folder = _catalog.AddFolder("home", null);
        var draft = GoogleRemote("  집 PC  ", folder.Id, " <" + Link + "/?code=one-time#x> ", GoogleRemoteLaunch.InApp) with
        {
            Host = "web-01.example.test",
            Port = 3390,
            Description = "  ",
            Settings = new SettingsOverrides
            {
                Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1600, Height = 900 },
                Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user" },
            },
        };

        var stored = _catalog.AddConnection(draft);

        Assert.Equal(ConnectionProtocol.GoogleRemote, stored.Protocol);
        Assert.Equal("집 PC", stored.Name);
        Assert.Equal(string.Empty, stored.Host);
        Assert.Equal(ConnectionNode.DefaultPort, stored.Port);
        Assert.Null(stored.Description);
        Assert.Same(SettingsOverrides.Empty, stored.Settings);
        Assert.Equal(new GoogleRemoteSettings { DeviceUrl = Link, Launch = GoogleRemoteLaunch.InApp }, stored.GoogleRemote);
        Assert.Equal(stored, _catalog.Find(stored.Id));
        Assert.Equal(folder.Id, stored.ParentId);
        Assert.Equal(CatalogChangeKind.Added, _events[^1].Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Add_GoogleRemoteWithoutLink_OpensTheDeviceList(string? deviceUrl)
    {
        var stored = _catalog.AddConnection(GoogleRemote("목록", deviceUrl: deviceUrl));

        Assert.Equal(new GoogleRemoteSettings(), stored.GoogleRemote);
        Assert.Equal(GoogleRemoteLink.AccessUrl, GoogleRemoteLink.StartUrl(stored.GoogleRemote!));
    }

    [Fact]
    public void Add_Rdp_DropsGoogleRemoteSettings()
    {
        var stored = _catalog.AddConnection(TestData.Connection() with { GoogleRemote = new GoogleRemoteSettings { DeviceUrl = Link } });

        Assert.Equal(ConnectionProtocol.Rdp, stored.Protocol);
        Assert.Null(stored.GoogleRemote);
        Assert.Equal("web-01.example.test", stored.Host);
    }

    [Fact]
    public void Add_InvalidGoogleRemote_ThrowsAndChangesNothing()
    {
        var withoutSettings = GoogleRemote("a") with { GoogleRemote = null };
        var badLink = GoogleRemote("b", deviceUrl: "https://evil.example.test/access/session/x");
        var blankName = GoogleRemote("  ");
        var unknownProtocol = TestData.Connection() with { Protocol = (ConnectionProtocol)7 };

        var missing = Assert.Throws<ArgumentException>(() => _catalog.AddConnection(withoutSettings));
        var invalid = Assert.Throws<ArgumentException>(() => _catalog.AddConnection(badLink));
        Assert.Throws<ArgumentException>(() => _catalog.AddConnection(blankName));
        Assert.Throws<ArgumentException>(() => _catalog.AddConnection(unknownProtocol));

        Assert.Contains(ValidationFields.GoogleRemote + ":" + nameof(ValidationErrorKind.Required), missing.Message, StringComparison.Ordinal);
        Assert.Contains(ValidationFields.GoogleRemoteDeviceUrl + ":" + nameof(ValidationErrorKind.Invalid), invalid.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("evil", invalid.Message, StringComparison.Ordinal);
        Assert.Equal(0, _catalog.Count);
        Assert.Empty(_events);
    }

    [Fact]
    public void Add_GoogleRemote_HostPortAndRdpSettingsAreNotValidated()
    {
        // The catalog clears them, so values that would be invalid for RDP do not block a Google Remote connection.
        var draft = GoogleRemote("집 PC", deviceUrl: Link) with
        {
            Host = "not a host",
            Port = 0,
            Settings = new SettingsOverrides
            {
                Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 10, Height = 10 },
                Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = Guid.NewGuid() },
            },
        };

        var stored = _catalog.AddConnection(draft);

        Assert.Equal(string.Empty, stored.Host);
        Assert.Equal(ConnectionNode.DefaultPort, stored.Port);
        Assert.True(stored.Settings.IsEmpty);
    }

    [Fact]
    public void Update_ProtocolChange_Throws()
    {
        var rdp = _catalog.AddConnection(TestData.Connection("rdp"));
        var google = _catalog.AddConnection(GoogleRemote("google", deviceUrl: Link));
        _events.Clear();

        var toGoogle = Assert.Throws<ArgumentException>(() =>
            _catalog.Update(rdp with { Protocol = ConnectionProtocol.GoogleRemote, GoogleRemote = new GoogleRemoteSettings() }));
        var toRdp = Assert.Throws<ArgumentException>(() =>
            _catalog.Update(google with { Protocol = ConnectionProtocol.Rdp, Host = "web-01.example.test", GoogleRemote = null }));

        Assert.Contains("protocol cannot change", toGoogle.Message, StringComparison.Ordinal);
        Assert.Contains("protocol cannot change", toRdp.Message, StringComparison.Ordinal);
        Assert.Equal(rdp, _catalog.Find(rdp.Id));
        Assert.Equal(google, _catalog.Find(google.Id));
        Assert.Empty(_events);
    }

    [Fact]
    public void Update_GoogleRemote_KeepsProtocolAndNormalizes()
    {
        var folder = _catalog.AddFolder("home", null);
        var stored = _catalog.AddConnection(GoogleRemote("집 PC", deviceUrl: Link));
        _events.Clear();

        var updated = (ConnectionNode)_catalog.Update(stored with
        {
            Name = " 집 PC 2 ",
            ParentId = folder.Id,
            Host = "stale",
            Settings = new SettingsOverrides { Resources = ResourceSettings.Default },
            GoogleRemote = new GoogleRemoteSettings { DeviceUrl = "\"" + Link + "2?x=1\"", Launch = GoogleRemoteLaunch.InApp },
        });

        Assert.Equal("집 PC 2", updated.Name);
        Assert.Equal(folder.Id, updated.ParentId);
        Assert.Equal(string.Empty, updated.Host);
        Assert.True(updated.Settings.IsEmpty);
        Assert.Equal(new GoogleRemoteSettings { DeviceUrl = Link + "2", Launch = GoogleRemoteLaunch.InApp }, updated.GoogleRemote);
        Assert.Equal(CatalogChangeKind.Updated, Assert.Single(_events).Kind);
    }

    [Fact]
    public void Update_GoogleRemoteBadLink_ThrowsAndKeepsTheStoredNode()
    {
        var stored = _catalog.AddConnection(GoogleRemote("집 PC", deviceUrl: Link));

        Assert.Throws<ArgumentException>(() =>
            _catalog.Update(stored with { GoogleRemote = new GoogleRemoteSettings { DeviceUrl = "https://remotedesktop.google.com/support" } }));

        Assert.Equal(stored, _catalog.Find(stored.Id));
    }

    [Fact]
    public void Duplicate_GoogleRemote_KeepsItsSettings()
    {
        var source = _catalog.AddConnection(GoogleRemote("집 PC", deviceUrl: Link, launch: GoogleRemoteLaunch.InApp) with { Description = "거실" });
        var next = _catalog.AddConnection(TestData.Connection("next"));
        _events.Clear();

        var copy = _catalog.Duplicate(source.Id, " 집 PC (복사본) ");

        Assert.Equal(source with { Id = copy.Id, Name = "집 PC (복사본)", Order = 1 }, copy);
        Assert.Equal(ConnectionProtocol.GoogleRemote, copy.Protocol);
        Assert.Same(source.GoogleRemote, copy.GoogleRemote);
        Assert.Equal([source.Id, copy.Id, next.Id], _catalog.GetChildren(null).Select(n => n.Id));
        Assert.Equal([copy.Id], Assert.Single(_events).NodeIds);
    }

    [Fact]
    public void AddImported_GoogleRemote_IsNormalizedLikeAdd()
    {
        var folderId = Guid.NewGuid();
        var plan = new ImportPlan(
            ImportSource.RdpFile,
            [
                new FolderNode { Id = folderId, Name = "imported" },
                GoogleRemote("google", folderId, Link + "?x=1") with { Host = "stale", Port = 1 },
                TestData.Connection("rdp", folderId) with { GoogleRemote = new GoogleRemoteSettings { DeviceUrl = Link } },
            ],
            [],
            0);

        var commit = _catalog.AddImported(plan, null);

        Assert.Equal(2, commit.Connections);
        var children = _catalog.GetChildren(folderId).Cast<ConnectionNode>().ToArray();
        Assert.Equal(new GoogleRemoteSettings { DeviceUrl = Link }, children[0].GoogleRemote);
        Assert.Equal((string.Empty, ConnectionNode.DefaultPort), (children[0].Host, children[0].Port));
        Assert.Null(children[1].GoogleRemote);
    }

    [Fact]
    public void AddImported_InvalidGoogleRemote_ChangesNothing()
    {
        var plan = new ImportPlan(
            ImportSource.MremoteNg,
            [TestData.Connection("ok"), GoogleRemote("bad", deviceUrl: "http://remotedesktop.google.com/access/session/x")],
            [],
            0);

        Assert.Throws<ArgumentException>(() => _catalog.AddImported(plan, null));

        Assert.Equal(0, _catalog.Count);
    }

    [Fact]
    public void Load_RepairsProtocolFields()
    {
        var withRdpFields = GoogleRemote("rdp fields", deviceUrl: " " + Link + "?code=one-time ") with
        {
            Host = "web-01.example.test",
            Port = 3390,
            Settings = new SettingsOverrides { Display = DisplaySettings.Default },
        };
        var withoutSettings = GoogleRemote("no settings") with { GoogleRemote = null };
        var badLink = GoogleRemote("bad link", deviceUrl: "https://evil.example.test/access/session/x", launch: GoogleRemoteLaunch.InApp);
        var rdpWithGoogle = TestData.Connection("rdp") with { GoogleRemote = new GoogleRemoteSettings { DeviceUrl = Link } };
        var plainRdp = TestData.Connection("plain");
        var catalog = new ConnectionCatalog(new InMemoryConnectionStore(new ConnectionDocument
        {
            Nodes = [withRdpFields, withoutSettings, badLink, rdpWithGoogle, plainRdp],
        }));

        catalog.Load();

        var repaired = (ConnectionNode)catalog.Find(withRdpFields.Id)!;
        Assert.Equal((string.Empty, ConnectionNode.DefaultPort, true), (repaired.Host, repaired.Port, repaired.Settings.IsEmpty));
        Assert.Equal(Link, repaired.GoogleRemote!.DeviceUrl);
        Assert.Equal(new GoogleRemoteSettings(), ((ConnectionNode)catalog.Find(withoutSettings.Id)!).GoogleRemote);

        // A link that is no device link is dropped (the device list opens), the launch is kept.
        Assert.Equal(new GoogleRemoteSettings { Launch = GoogleRemoteLaunch.InApp }, ((ConnectionNode)catalog.Find(badLink.Id)!).GoogleRemote);
        Assert.Null(((ConnectionNode)catalog.Find(rdpWithGoogle.Id)!).GoogleRemote);
        Assert.Equal(plainRdp with { Order = 4 }, catalog.Find(plainRdp.Id));

        // Every Google Remote node now passes validation, so unrelated edits (a rename) work.
        Assert.All(catalog.Search(string.Empty), node => Assert.Empty(ConnectionValidator.Validate(node)));
        catalog.Update(catalog.Find(badLink.Id)! with { Name = "renamed" });
    }

    [Fact]
    public void Load_NormalizedGoogleRemoteNode_KeepsItsInstance()
    {
        var node = GoogleRemote("집 PC", deviceUrl: Link);
        var catalog = new ConnectionCatalog(new InMemoryConnectionStore(new ConnectionDocument { Nodes = [node] }));

        catalog.Load();

        Assert.Same(node, catalog.Find(node.Id));
    }

    [Fact]
    public void Load_ReportsTheConnectionsWhoseDeviceLinkWasDropped()
    {
        // GR review m2: the next save removes a dropped link from the file, so Load says which connections lost one.
        var folder = TestData.Folder("home") with { Order = 1 };
        var kept = GoogleRemote("kept", deviceUrl: " <" + Link + "?code=one-time> ");
        var http = GoogleRemote("http", folder.Id, "http://remotedesktop.google.com/access/session/Dummy-Device-02", GoogleRemoteLaunch.InApp);
        var otherHost = GoogleRemote("other host", folder.Id, "https://evil.example.test/access/session/Dummy-Device-03") with { Order = 1 };

        // A shape a newer build might accept: an older build drops it (hence: widen the format → raise the schema version).
        var newerShape = GoogleRemote("newer shape", deviceUrl: "https://remotedesktop.google.com/access/session/v2/Dummy-Device-04") with { Order = 2 };
        var blank = GoogleRemote("blank", deviceUrl: "   ") with { Order = 3 };
        var noSettings = GoogleRemote("no settings") with { GoogleRemote = null, Order = 4 };
        var rdpWithLink = TestData.Connection("rdp") with { Order = 5, GoogleRemote = new GoogleRemoteSettings { DeviceUrl = "https://evil.example.test/" } };
        var catalog = new ConnectionCatalog(new InMemoryConnectionStore(new ConnectionDocument
        {
            Nodes = [otherHost, rdpWithLink, kept, newerShape, http, folder, blank, noSettings],
        }));

        var result = catalog.Load();

        // Tree order (the order of the list), not file order.
        Assert.Equal([http.Id, otherHost.Id, newerShape.Id], result.DroppedDeviceLinkIds);
        Assert.Equal(3, result.DroppedDeviceLinkCount);
        Assert.Equal(new GoogleRemoteSettings { Launch = GoogleRemoteLaunch.InApp }, ((ConnectionNode)catalog.Find(http.Id)!).GoogleRemote);
        Assert.All(result.DroppedDeviceLinkIds, id => Assert.Null(((ConnectionNode)catalog.Find(id)!).GoogleRemote!.DeviceUrl));
        Assert.Equal(Link, ((ConnectionNode)catalog.Find(kept.Id)!).GoogleRemote!.DeviceUrl);

        // Ids only: nothing of the links (a log line built from the result cannot leak them).
        var text = result.ToString();
        Assert.DoesNotContain("Dummy-Device", text, StringComparison.Ordinal);
        Assert.DoesNotContain("evil", text, StringComparison.Ordinal);
        Assert.DoesNotContain("remotedesktop", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_NothingDropped_ReportsNone()
    {
        var catalog = new ConnectionCatalog(new InMemoryConnectionStore(new ConnectionDocument
        {
            Nodes =
            [
                GoogleRemote("copied", deviceUrl: "​\"" + Link + "/?code=one-time\"﻿"),
                GoogleRemote("empty", deviceUrl: string.Empty) with { Order = 1 },
                GoogleRemote("list", deviceUrl: null) with { Order = 2 },
                TestData.Connection("rdp") with { Order = 3 },
            ],
        }));

        var result = catalog.Load();

        Assert.Empty(result.DroppedDeviceLinkIds);
        Assert.Equal(0, result.DroppedDeviceLinkCount);
        Assert.Equal(Link, ((ConnectionNode)catalog.GetChildren(null)[0]).GoogleRemote!.DeviceUrl);
        Assert.Equal(0, new ConnectionCatalog(new InMemoryConnectionStore()).Load().DroppedDeviceLinkCount);
    }

    [Fact]
    public void Load_DroppedLinkOfANodeWithANewId_ReportsTheNewId()
    {
        var first = GoogleRemote("first", deviceUrl: Link);
        var duplicate = GoogleRemote("duplicate", deviceUrl: Link + "​/x") with { Id = first.Id, Order = 1 };
        var emptyId = GoogleRemote("empty id", deviceUrl: "javascript:alert(1)") with { Id = Guid.Empty, Order = 2 };
        var catalog = new ConnectionCatalog(new InMemoryConnectionStore(new ConnectionDocument { Nodes = [first, duplicate, emptyId] }));

        var result = catalog.Load();

        Assert.Equal(2, result.DroppedDeviceLinkCount);
        Assert.DoesNotContain(first.Id, result.DroppedDeviceLinkIds);
        Assert.DoesNotContain(Guid.Empty, result.DroppedDeviceLinkIds);
        Assert.Equal(["duplicate", "empty id"], result.DroppedDeviceLinkIds.Select(id => catalog.Find(id)!.Name));
    }

    [Fact]
    public async Task Load_DroppedLink_IsGoneAfterTheNextSave_AndTheNextLoadReportsNothing()
    {
        var bad = GoogleRemote("bad", deviceUrl: "https://evil.example.test/access/session/Dummy-Device-01");
        var store = new InMemoryConnectionStore(new ConnectionDocument { Nodes = [bad] });
        var catalog = new ConnectionCatalog(store);

        Assert.Equal([bad.Id], catalog.Load().DroppedDeviceLinkIds);
        await catalog.SaveAsync(TestContext.Current.CancellationToken);

        var saved = Assert.IsType<ConnectionNode>(Assert.Single(Assert.Single(store.Saved).Nodes));
        Assert.Null(saved.GoogleRemote!.DeviceUrl);
        Assert.Empty(catalog.Load().DroppedDeviceLinkIds);
    }

    [Fact]
    public void Add_LinkCopiedWithInvisibleCharactersAtTheEnds_IsStoredNormalized()
    {
        // GR review n3: zero-width and direction characters around a copied link are removed; inside they stay an error.
        var stored = _catalog.AddConnection(GoogleRemote("copied", deviceUrl: "⁦​" + Link + "?code=one-time﻿⁩"));
        var inside = GoogleRemote("inside", deviceUrl: Link.Replace("Dummy-", "Dummy​-", StringComparison.Ordinal));

        Assert.Equal(Link, stored.GoogleRemote!.DeviceUrl);
        var ex = Assert.Throws<ArgumentException>(() => _catalog.AddConnection(inside));
        Assert.Contains(ValidationFields.GoogleRemoteDeviceUrl + ":" + nameof(ValidationErrorKind.Invalid), ex.Message, StringComparison.Ordinal);
        Assert.Equal(1, _catalog.Count);
    }

    [Fact]
    public void Search_GoogleRemote_MatchesNameAndDescriptionOnly()
    {
        var google = _catalog.AddConnection(GoogleRemote("집 PC", deviceUrl: Link) with { Description = "거실 데스크톱" });
        _catalog.AddConnection(TestData.Connection("web-01"));

        Assert.Equal([google.Id], _catalog.Search("집").Select(n => n.Id));
        Assert.Equal([google.Id], _catalog.Search("거실").Select(n => n.Id));
        Assert.Empty(_catalog.Search("Dummy-Device-01"));
        Assert.Empty(_catalog.Search("remotedesktop"));
        Assert.Equal(2, _catalog.Search(string.Empty).Count);
    }

    [Fact]
    public void Resolve_GoogleRemoteInAFolderWithRdpSettings_CarriesProtocolAndSettings()
    {
        var display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1280, Height = 720 };
        var folder = _catalog.AddFolder("ops", null);
        _catalog.Update(folder with { Settings = new SettingsOverrides { Display = display } });
        var stored = _catalog.AddConnection(GoogleRemote("집 PC", folder.Id, Link, GoogleRemoteLaunch.InApp));

        var resolved = _catalog.Resolve(stored.Id);

        Assert.Equal(ConnectionProtocol.GoogleRemote, resolved.Protocol);
        Assert.Same(stored.GoogleRemote, resolved.GoogleRemote);
        Assert.Equal((stored.Id, "집 PC", string.Empty, ConnectionNode.DefaultPort), (resolved.ConnectionId!.Value, resolved.Name, resolved.Host, resolved.Port));

        // The RDP groups are still resolved as usual (nothing reads them for Google Remote).
        Assert.Equal(display, resolved.Display);
    }

    [Fact]
    public async Task SaveAsync_WritesGoogleRemoteNodesAsStored()
    {
        var stored = _catalog.AddConnection(GoogleRemote("집 PC", deviceUrl: Link));

        await _catalog.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal([stored], Assert.Single(_store.Saved).Nodes);
        Assert.Equal(3, _store.Saved[0].SchemaVersion);
    }

    private static ConnectionNode GoogleRemote(
        string name,
        Guid? parentId = null,
        string? deviceUrl = null,
        GoogleRemoteLaunch launch = GoogleRemoteLaunch.Browser) => new()
        {
            Id = Guid.NewGuid(),
            ParentId = parentId,
            Name = name,
            Host = string.Empty,
            Protocol = ConnectionProtocol.GoogleRemote,
            GoogleRemote = new GoogleRemoteSettings { DeviceUrl = deviceUrl, Launch = launch },
        };
}
