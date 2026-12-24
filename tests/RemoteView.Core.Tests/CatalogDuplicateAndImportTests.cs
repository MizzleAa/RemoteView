using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

/// <summary>CM-05 duplicate (D9), CM-08 ResolveInherited and the import commit (all or nothing).</summary>
public sealed class CatalogDuplicateAndImportTests
{
    private readonly InMemoryConnectionStore _store = new();
    private readonly ConnectionCatalog _catalog;
    private readonly List<CatalogChangedEventArgs> _events = [];

    public CatalogDuplicateAndImportTests()
    {
        _catalog = new ConnectionCatalog(_store);
        _catalog.Changed += (_, e) => _events.Add(e);
    }

    [Fact]
    public void Duplicate_CopiesSettingsAndSecret_PlacesAfterSource()
    {
        var folder = _catalog.AddFolder("ops", null);
        var first = _catalog.AddConnection(TestData.Connection("first", folder.Id));
        var secret = new ProtectedSecret("dpapi-user-v1", "QUJDREVGR0hJSktMTU5PUA==");
        var source = _catalog.AddConnection(new ConnectionNode
        {
            Id = Guid.NewGuid(),
            ParentId = folder.Id,
            Name = "web-01",
            Host = "192.0.2.1",
            Port = 3390,
            Description = "주 웹 서버",
            Settings = new SettingsOverrides
            {
                Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user", Password = secret },
                Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1600, Height = 900 },
            },
        });
        var last = _catalog.AddConnection(TestData.Connection("last", folder.Id));
        _events.Clear();

        var copy = _catalog.Duplicate(source.Id, "  web-01 (복사본)  ");

        Assert.NotEqual(source.Id, copy.Id);
        Assert.Equal("web-01 (복사본)", copy.Name);
        Assert.Equal(source with { Id = copy.Id, Name = copy.Name, Order = 2 }, copy);
        Assert.Same(secret, copy.Settings.Credentials!.Password);
        Assert.Equal([first.Id, source.Id, copy.Id, last.Id], _catalog.GetChildren(folder.Id).Select(n => n.Id));
        Assert.Equal([0, 1, 2, 3], _catalog.GetChildren(folder.Id).Select(n => n.Order));
        Assert.Equal(source, _catalog.Find(source.Id));
        var change = Assert.Single(_events);
        Assert.Equal(CatalogChangeKind.Added, change.Kind);
        Assert.Equal([copy.Id], change.NodeIds);
        Assert.Equal(2, _catalog.Search("192.0.2.1").Count);
    }

    [Fact]
    public void Duplicate_LastRootConnection_GoesToTheEnd()
    {
        var a = _catalog.AddConnection(TestData.Connection("a"));
        var b = _catalog.AddConnection(TestData.Connection("b"));

        var copy = _catalog.Duplicate(b.Id, "b (복사본)");

        Assert.Equal([a.Id, b.Id, copy.Id], _catalog.GetChildren(null).Select(n => n.Id));
        Assert.Null(copy.ParentId);
        Assert.Equal(2, copy.Order);
    }

    [Fact]
    public void Duplicate_InvalidArguments_ThrowAndChangeNothing()
    {
        var folder = _catalog.AddFolder("ops", null);
        var connection = _catalog.AddConnection(TestData.Connection());
        _events.Clear();

        Assert.Throws<KeyNotFoundException>(() => _catalog.Duplicate(Guid.NewGuid(), "x"));
        Assert.Throws<ArgumentException>(() => _catalog.Duplicate(folder.Id, "x"));
        Assert.Throws<ArgumentException>(() => _catalog.Duplicate(connection.Id, "   "));
        Assert.Throws<ArgumentException>(() => _catalog.Duplicate(connection.Id, null!));

        Assert.Equal(2, _catalog.Count);
        Assert.Empty(_events);
    }

    [Fact]
    public void ResolveInherited_UsesCatalogFoldersAndDefaults()
    {
        var display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1280, Height = 720 };
        _catalog.Defaults = SettingsSet.Default with { Security = SecuritySettings.Default with { Nla = false } };
        var folder = _catalog.AddFolder("ops", null);
        _catalog.Update(folder with { Settings = new SettingsOverrides { Display = display } });
        var sub = _catalog.AddFolder("sub", folder.Id);

        var inherited = _catalog.ResolveInherited(sub.Id);
        var topLevel = _catalog.ResolveInherited(null);
        var unknown = _catalog.ResolveInherited(Guid.NewGuid());

        Assert.Equal(display, inherited.Values.Display);
        Assert.Equal(SettingOrigin.Folder(folder.Id, "ops"), inherited.Origins[SettingsGroup.Display]);
        Assert.False(inherited.Values.Security.Nla);
        Assert.Equal(SettingOrigin.Defaults, inherited.Origins[SettingsGroup.Security]);
        Assert.Equal(_catalog.Defaults, topLevel.Values);
        Assert.Equal(_catalog.Defaults, unknown.Values);
    }

    [Fact]
    public void AddImported_TreeUnderParent_KeepsOrderAndRaisesOneAdded()
    {
        var target = _catalog.AddFolder("target", null);
        var existing = _catalog.AddConnection(TestData.Connection("existing", target.Id));
        var plan = Plan(out var ids);
        _events.Clear();

        var commit = _catalog.AddImported(plan, target.Id);

        // Roots sorted by Order: "imported" folder (Order 0) before "loose" (Order 1); children likewise.
        Assert.Equal([ids.Folder, ids.Loose], commit.RootIds);
        Assert.Equal(3, commit.Connections);
        Assert.Equal(2, commit.Folders);
        Assert.Equal([existing.Id, ids.Folder, ids.Loose], _catalog.GetChildren(target.Id).Select(n => n.Id));
        Assert.Equal([0, 1, 2], _catalog.GetChildren(target.Id).Select(n => n.Order));
        Assert.Equal([ids.Sub, ids.First, ids.Second], _catalog.GetChildren(ids.Folder).Select(n => n.Id));
        Assert.Equal([0, 1, 2], _catalog.GetChildren(ids.Folder).Select(n => n.Order));
        Assert.Equal(target.Id, _catalog.Find(ids.Folder)!.ParentId);
        Assert.Equal(ids.Folder, _catalog.Find(ids.First)!.ParentId);
        Assert.Equal("web-01", _catalog.Find(ids.First)!.Name);
        Assert.Equal("web-01.example.test", Assert.IsType<ConnectionNode>(_catalog.Find(ids.First)).Host);
        Assert.Equal(7, _catalog.Count);

        var change = Assert.Single(_events);
        Assert.Equal(CatalogChangeKind.Added, change.Kind);
        Assert.Equal([ids.Folder, ids.Sub, ids.First, ids.Second, ids.Loose], change.NodeIds);
        Assert.Equal(4, _catalog.Search("").Count);
    }

    [Fact]
    public void AddImported_TopLevel_AppendsAtTheRoot()
    {
        var existing = _catalog.AddConnection(TestData.Connection("existing"));

        var commit = _catalog.AddImported(Plan(out var ids), null);

        Assert.Equal([existing.Id, ids.Folder, ids.Loose], _catalog.GetChildren(null).Select(n => n.Id));
        Assert.Null(_catalog.Find(ids.Loose)!.ParentId);
        Assert.Equal(2, commit.RootIds.Count);
    }

    [Fact]
    public void AddImported_WithRootFolder_AddsOneFolderHoldingEverything()
    {
        var plan = Plan(out var ids).WithRootFolder("가져온 .rdp");

        var commit = _catalog.AddImported(plan, null);

        var root = Assert.Single(commit.RootIds);
        Assert.Equal("가져온 .rdp", _catalog.Find(root)!.Name);
        Assert.Equal([ids.Folder, ids.Loose], _catalog.GetChildren(root).Select(n => n.Id));
        Assert.Equal(3, commit.Folders);
    }

    public static TheoryData<string> InvalidPlans => new()
    {
        "invalid-port",
        "blank-host",
        "blank-folder-name",
        "empty-id",
        "duplicate-id",
        "existing-id",
        "parent-outside-plan",
        "parent-after-child",
        "parent-is-connection",
        "missing-profile",
        "profile-without-id",
        "null-node",
    };

    [Theory]
    [MemberData(nameof(InvalidPlans))]
    public void AddImported_InvalidNode_ChangesNothing(string variant)
    {
        var existing = _catalog.AddConnection(TestData.Connection("existing"));
        var before = _catalog.CreateSnapshot().Nodes;
        _events.Clear();
        var folder = new FolderNode { Id = Guid.NewGuid(), Name = "imported" };
        var valid = new ConnectionNode { Id = Guid.NewGuid(), ParentId = folder.Id, Name = "ok", Host = "ok.example.test" };
        Node bad = variant switch
        {
            "invalid-port" => valid with { Id = Guid.NewGuid(), Port = 0 },
            "blank-host" => valid with { Id = Guid.NewGuid(), Host = " " },
            "blank-folder-name" => new FolderNode { Id = Guid.NewGuid(), Name = "" },
            "empty-id" => valid with { Id = Guid.Empty },
            "duplicate-id" => valid with { Name = "same id" },
            "existing-id" => valid with { Id = existing.Id },
            "parent-outside-plan" => valid with { Id = Guid.NewGuid(), ParentId = Guid.NewGuid() },
            "parent-after-child" => valid with { Id = Guid.NewGuid(), ParentId = Guid.Parse("00000000-0000-0000-0000-0000000000ff") },
            "parent-is-connection" => valid with { Id = Guid.NewGuid(), ParentId = valid.Id },
            "missing-profile" => valid with
            {
                Id = Guid.NewGuid(),
                Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = Guid.NewGuid() } },
            },
            "profile-without-id" => valid with
            {
                Id = Guid.NewGuid(),
                Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile } },
            },
            "null-node" => null!,
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };
        List<Node> nodes = [folder, valid, bad];
        if (variant == "parent-after-child")
        {
            nodes.Add(new FolderNode { Id = Guid.Parse("00000000-0000-0000-0000-0000000000ff"), Name = "late" });
        }

        var plan = new ImportPlan(ImportSource.RdpFile, nodes, [], 0);

        Assert.Throws<ArgumentException>(() => _catalog.AddImported(plan, null));
        Assert.Equal(before, _catalog.CreateSnapshot().Nodes);
        Assert.Equal(1, _catalog.Count);
        Assert.Null(_catalog.Find(folder.Id));
        Assert.Empty(_events);
    }

    [Fact]
    public void AddImported_InvalidParent_Throws()
    {
        var connection = _catalog.AddConnection(TestData.Connection());

        Assert.Throws<ArgumentException>(() => _catalog.AddImported(Plan(out _), connection.Id));
        Assert.Throws<ArgumentException>(() => _catalog.AddImported(Plan(out _), Guid.NewGuid()));
        Assert.Throws<ArgumentNullException>(() => _catalog.AddImported(null!, null));
        Assert.Equal(1, _catalog.Count);
    }

    [Fact]
    public void AddImported_KnownProfile_IsAccepted()
    {
        var profile = _catalog.AddProfile(new CredentialProfile { Id = Guid.NewGuid(), Name = "ops", UserName = "dummy-ops" });
        var connection = TestData.Connection() with
        {
            Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = profile.Id } },
        };

        _catalog.AddImported(new ImportPlan(ImportSource.MremoteNg, [connection], [], 0), null);

        Assert.Equal("dummy-ops", _catalog.Resolve(connection.Id).Credentials.UserName);
    }

    [Fact]
    public void AddImported_EmptyPlan_ChangesNothingAndRaisesNothing()
    {
        _events.Clear();

        var commit = _catalog.AddImported(new ImportPlan(ImportSource.RdpFile, [], [new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.MissingHost, "a.rdp")], 0), null);

        Assert.Empty(commit.RootIds);
        Assert.Equal(0, commit.Connections);
        Assert.Equal(0, commit.Folders);
        Assert.Equal(0, _catalog.Count);
        Assert.Empty(_events);
    }

    [Fact]
    public async Task AddImported_IsSavedLikeAnyOtherChange()
    {
        _catalog.AddImported(Plan(out var ids), null);

        await _catalog.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal([ids.Folder, ids.Sub, ids.First, ids.Second, ids.Loose], Assert.Single(_store.Saved).Nodes.Select(n => n.Id));
    }

    /// <summary>
    /// A plan in pre-order with Orders that differ from the list order: folder(0) { first(1), second(2), sub(0) }, loose(1).
    /// </summary>
    private static ImportPlan Plan(out (Guid Folder, Guid Sub, Guid First, Guid Second, Guid Loose) ids)
    {
        var folder = new FolderNode { Id = Guid.NewGuid(), Name = " imported ", Order = 0 };
        var first = new ConnectionNode { Id = Guid.NewGuid(), ParentId = folder.Id, Name = " web-01 ", Host = " web-01.example.test ", Order = 1 };
        var second = new ConnectionNode { Id = Guid.NewGuid(), ParentId = folder.Id, Name = "web-02", Host = "web-02.example.test", Order = 2 };
        var sub = new FolderNode { Id = Guid.NewGuid(), ParentId = folder.Id, Name = "sub", Order = 0 };
        var loose = new ConnectionNode { Id = Guid.NewGuid(), Name = "loose", Host = "192.0.2.9", Order = 1 };
        ids = (folder.Id, sub.Id, first.Id, second.Id, loose.Id);
        return new ImportPlan(ImportSource.MremoteNg, [folder, first, second, sub, loose], [], 0);
    }
}
