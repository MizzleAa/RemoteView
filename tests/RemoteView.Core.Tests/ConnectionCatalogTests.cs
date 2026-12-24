using System.Diagnostics;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

public sealed class ConnectionCatalogTests
{
    private readonly InMemoryConnectionStore _store = new();
    private readonly ConnectionCatalog _catalog;
    private readonly List<CatalogChangedEventArgs> _events = [];

    public ConnectionCatalogTests()
    {
        _catalog = new ConnectionCatalog(_store);
        _catalog.Changed += (_, e) => _events.Add(e);
    }

    [Fact]
    public void Load_EmptyStore_HasNoNodesAndRaisesReset()
    {
        _catalog.Load();

        Assert.Equal(0, _catalog.Count);
        Assert.Empty(_catalog.GetChildren(null));
        Assert.Equal(SettingsSet.Default, _catalog.Defaults);
        var change = Assert.Single(_events);
        Assert.Equal(CatalogChangeKind.Reset, change.Kind);
    }

    [Fact]
    public void Load_RestoresTreeDefaultsAndProfiles()
    {
        var folder = TestData.Folder("ops");
        var a = TestData.Connection("a", folder.Id) with { Order = 1 };
        var b = TestData.Connection("b", folder.Id) with { Order = 0 };
        var profile = new CredentialProfile { Id = Guid.NewGuid(), Name = "admin", UserName = "dummy-user" };
        var defaults = SettingsSet.Default with { Security = SecuritySettings.Default with { Nla = false } };
        var catalog = new ConnectionCatalog(new InMemoryConnectionStore(new ConnectionDocument
        {
            Defaults = defaults,
            CredentialProfiles = [profile],
            Nodes = [a, folder, b],
        }));

        catalog.Load();

        Assert.Equal(3, catalog.Count);
        Assert.Equal(defaults, catalog.Defaults);
        Assert.Equal([profile], catalog.CredentialProfiles);
        Assert.Equal([folder.Id], catalog.GetChildren(null).Select(n => n.Id));
        Assert.Equal(["b", "a"], catalog.GetChildren(folder.Id).Select(n => n.Name));
    }

    [Fact]
    public void Load_InconsistentData_RepairsWithoutLosingNodes()
    {
        var duplicateId = Guid.NewGuid();
        var cycleA = Guid.NewGuid();
        var cycleB = Guid.NewGuid();
        var first = new ConnectionNode { Id = duplicateId, Name = "first", Host = "h1" };
        var duplicate = new ConnectionNode { Id = duplicateId, Name = "duplicate", Host = "h2" };
        var empty = new ConnectionNode { Id = Guid.Empty, Name = "empty-id", Host = "h3" };
        var orphan = new ConnectionNode { Id = Guid.NewGuid(), ParentId = Guid.NewGuid(), Name = "orphan", Host = "h4" };
        var underConnection = new ConnectionNode { Id = Guid.NewGuid(), ParentId = duplicateId, Name = "under-connection", Host = "h5" };
        var folderA = new FolderNode { Id = cycleA, ParentId = cycleB, Name = "cycle-a" };
        var folderB = new FolderNode { Id = cycleB, ParentId = cycleA, Name = "cycle-b" };
        var catalog = new ConnectionCatalog(new InMemoryConnectionStore(new ConnectionDocument
        {
            Nodes = [first, duplicate, empty, orphan, underConnection, folderA, folderB],
        }));

        catalog.Load();

        Assert.Equal(7, catalog.Count);
        Assert.Equal("first", catalog.Find(duplicateId)!.Name);
        var all = catalog.CreateSnapshot().Nodes;
        Assert.DoesNotContain(all, n => n.Id == Guid.Empty);
        Assert.Equal(7, all.Select(n => n.Id).Distinct().Count());
        Assert.Contains(all, n => n.Name == "duplicate");
        Assert.Null(all.Single(n => n.Name == "orphan").ParentId);
        Assert.Null(all.Single(n => n.Name == "under-connection").ParentId);
        Assert.Null(catalog.Find(cycleA)!.ParentId);
        Assert.Equal(cycleA, catalog.Find(cycleB)!.ParentId);
    }

    [Fact]
    public void Load_RenumbersSiblingOrderFromZero()
    {
        var a = TestData.Connection("a") with { Order = 7 };
        var b = TestData.Connection("b") with { Order = 3 };
        var c = TestData.Connection("c") with { Order = 7 };
        var catalog = new ConnectionCatalog(new InMemoryConnectionStore(new ConnectionDocument { Nodes = [a, b, c] }));

        catalog.Load();

        var children = catalog.GetChildren(null);
        Assert.Equal(["b", "a", "c"], children.Select(n => n.Name));
        Assert.Equal([0, 1, 2], children.Select(n => n.Order));
    }

    [Fact]
    public void Load_StoreThrows_KeepsCurrentContent()
    {
        var kept = _catalog.AddFolder("keep", null);
        _store.LoadException = new InvalidOperationException("load failed");

        Assert.Throws<InvalidOperationException>(_catalog.Load);
        Assert.Equal(1, _catalog.Count);
        Assert.Equal(kept, _catalog.Find(kept.Id));
    }

    [Fact]
    public void AddFolder_AppendsAtEndOfParentAndRaisesAdded()
    {
        var first = _catalog.AddFolder("first", null);
        var second = _catalog.AddFolder("  second  ", null);
        var child = _catalog.AddFolder("child", first.Id);

        Assert.Equal("second", second.Name);
        Assert.Equal([0, 1], _catalog.GetChildren(null).Select(n => n.Order));
        Assert.Equal(first.Id, child.ParentId);
        Assert.Equal([child], _catalog.GetChildren(first.Id));
        Assert.Equal(CatalogChangeKind.Added, _events[^1].Kind);
        Assert.Equal([child.Id], _events[^1].NodeIds);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AddFolder_BlankName_Throws(string name)
    {
        Assert.Throws<ArgumentException>(() => _catalog.AddFolder(name, null));
        Assert.Equal(0, _catalog.Count);
    }

    [Fact]
    public void AddFolder_InvalidParent_Throws()
    {
        var connection = _catalog.AddConnection(TestData.Connection());

        Assert.Throws<ArgumentException>(() => _catalog.AddFolder("x", Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => _catalog.AddFolder("x", connection.Id));
        Assert.Equal(1, _catalog.Count);
    }

    [Fact]
    public void AddConnection_StoresTrimmedCopyAtEnd()
    {
        var folder = _catalog.AddFolder("ops", null);
        _catalog.AddConnection(TestData.Connection("existing", folder.Id));
        var input = new ConnectionNode
        {
            Id = Guid.NewGuid(),
            ParentId = folder.Id,
            Name = "  web-02  ",
            Host = " web-02.example.test ",
            Description = "   ",
            Order = 99,
        };

        var stored = _catalog.AddConnection(input);

        Assert.Equal("web-02", stored.Name);
        Assert.Equal("web-02.example.test", stored.Host);
        Assert.Null(stored.Description);
        Assert.Equal(1, stored.Order);
        Assert.Equal(stored, _catalog.Find(input.Id));
    }

    [Fact]
    public void AddConnection_InvalidNode_ThrowsAndAddsNothing()
    {
        var invalid = TestData.Connection() with { Port = 0 };

        var ex = Assert.Throws<ArgumentException>(() => _catalog.AddConnection(invalid));
        Assert.Contains("Port", ex.Message, StringComparison.Ordinal);
        Assert.Equal(0, _catalog.Count);
        Assert.Empty(_events);
    }

    [Fact]
    public void AddConnection_EmptyOrDuplicateId_Throws()
    {
        var existing = _catalog.AddConnection(TestData.Connection());

        Assert.Throws<ArgumentException>(() => _catalog.AddConnection(TestData.Connection() with { Id = Guid.Empty }));
        Assert.Throws<ArgumentException>(() => _catalog.AddConnection(TestData.Connection("other") with { Id = existing.Id }));
        Assert.Equal(1, _catalog.Count);
    }

    [Fact]
    public void Update_ReplacesContentKeepsPositionAndRaisesUpdated()
    {
        var a = _catalog.AddConnection(TestData.Connection("a"));
        var b = _catalog.AddConnection(TestData.Connection("b"));

        var updated = _catalog.Update(a with { Name = "a2", Port = 3390, Order = 5 });

        Assert.Equal("a2", updated.Name);
        Assert.Equal(0, updated.Order);
        Assert.Equal(3390, Assert.IsType<ConnectionNode>(_catalog.Find(a.Id)).Port);
        Assert.Equal([a.Id, b.Id], _catalog.GetChildren(null).Select(n => n.Id));
        Assert.Equal(CatalogChangeKind.Updated, _events[^1].Kind);
        Assert.Equal([a.Id], _events[^1].NodeIds);
    }

    [Fact]
    public void Update_NewParent_MovesToEndAndRenumbersOldSiblings()
    {
        var folder = _catalog.AddFolder("ops", null);
        _catalog.AddConnection(TestData.Connection("in-folder", folder.Id));
        var a = _catalog.AddConnection(TestData.Connection("a"));
        var b = _catalog.AddConnection(TestData.Connection("b"));

        var moved = _catalog.Update(a with { ParentId = folder.Id });

        Assert.Equal(folder.Id, moved.ParentId);
        Assert.Equal(1, moved.Order);
        Assert.Equal(["in-folder", "a"], _catalog.GetChildren(folder.Id).Select(n => n.Name));
        Assert.Equal([folder.Id, b.Id], _catalog.GetChildren(null).Select(n => n.Id));
        Assert.Equal([0, 1], _catalog.GetChildren(null).Select(n => n.Order));
    }

    [Fact]
    public void Update_InvalidChanges_Throw()
    {
        var folder = _catalog.AddFolder("ops", null);
        var child = _catalog.AddFolder("child", folder.Id);
        var connection = _catalog.AddConnection(TestData.Connection());

        Assert.Throws<KeyNotFoundException>(() => _catalog.Update(TestData.Connection()));
        Assert.Throws<ArgumentException>(() => _catalog.Update(new FolderNode { Id = connection.Id, Name = "type change" }));
        Assert.Throws<ArgumentException>(() => _catalog.Update(connection with { Host = "" }));
        Assert.Throws<ArgumentException>(() => _catalog.Update(folder with { ParentId = child.Id }));
        Assert.Throws<ArgumentException>(() => _catalog.Update(folder with { ParentId = folder.Id }));
        Assert.Throws<ArgumentException>(() => _catalog.Update(connection with { ParentId = Guid.NewGuid() }));
        Assert.Null(_catalog.Find(folder.Id)!.ParentId);
        Assert.Equal(connection, _catalog.Find(connection.Id));
    }

    [Fact]
    public void Delete_Connection_ReturnsOneAndRenumbersSiblings()
    {
        var a = _catalog.AddConnection(TestData.Connection("a"));
        var b = _catalog.AddConnection(TestData.Connection("b"));

        var deleted = _catalog.Delete(a.Id);

        Assert.Equal(1, deleted);
        Assert.Null(_catalog.Find(a.Id));
        var remaining = Assert.Single(_catalog.GetChildren(null));
        Assert.Equal(b.Id, remaining.Id);
        Assert.Equal(0, remaining.Order);
        Assert.Equal(CatalogChangeKind.Removed, _events[^1].Kind);
    }

    [Fact]
    public void Delete_Folder_DeletesWholeSubtree()
    {
        var root = _catalog.AddFolder("root", null);
        var keep = _catalog.AddConnection(TestData.Connection("keep"));
        var sub = _catalog.AddFolder("sub", root.Id);
        var subSub = _catalog.AddFolder("sub-sub", sub.Id);
        var c1 = _catalog.AddConnection(TestData.Connection("c1", root.Id));
        var c2 = _catalog.AddConnection(TestData.Connection("c2", sub.Id));
        var c3 = _catalog.AddConnection(TestData.Connection("c3", subSub.Id));

        Assert.Equal(5, _catalog.CountDescendants(root.Id));
        var deleted = _catalog.Delete(root.Id);

        Guid[] removedIds = [root.Id, sub.Id, subSub.Id, c1.Id, c2.Id, c3.Id];
        Assert.Equal(6, deleted);
        Assert.Equal(1, _catalog.Count);
        var remaining = Assert.Single(_catalog.GetChildren(null));
        Assert.Equal(keep.Id, remaining.Id);
        Assert.Equal(0, remaining.Order);
        Assert.All(removedIds, id => Assert.Null(_catalog.Find(id)));
        Assert.Empty(_catalog.GetChildren(sub.Id));
        Assert.Equal(CatalogChangeKind.Removed, _events[^1].Kind);
        Assert.Equal(removedIds.Order(), _events[^1].NodeIds.Order());
        Assert.Empty(_catalog.Search("c1"));
    }

    [Fact]
    public void Delete_UnknownId_ReturnsZero()
    {
        Assert.Equal(0, _catalog.Delete(Guid.NewGuid()));
        Assert.Empty(_events);
    }

    [Fact]
    public void Move_WithinParent_ReordersAndRenumbers()
    {
        var a = _catalog.AddConnection(TestData.Connection("a"));
        _catalog.AddConnection(TestData.Connection("b"));
        _catalog.AddConnection(TestData.Connection("c"));

        _catalog.Move(a.Id, null, 2);

        Assert.Equal(["b", "c", "a"], _catalog.GetChildren(null).Select(n => n.Name));
        Assert.Equal([0, 1, 2], _catalog.GetChildren(null).Select(n => n.Order));
        Assert.Equal(CatalogChangeKind.Moved, _events[^1].Kind);
        Assert.Equal([a.Id], _events[^1].NodeIds);
    }

    [Fact]
    public void Move_ToOtherFolderAtIndex()
    {
        var target = _catalog.AddFolder("target", null);
        _catalog.AddConnection(TestData.Connection("t0", target.Id));
        _catalog.AddConnection(TestData.Connection("t1", target.Id));
        var moving = _catalog.AddConnection(TestData.Connection("moving"));
        var other = _catalog.AddConnection(TestData.Connection("other"));

        _catalog.Move(moving.Id, target.Id, 1);

        Assert.Equal(["t0", "moving", "t1"], _catalog.GetChildren(target.Id).Select(n => n.Name));
        Assert.Equal([0, 1, 2], _catalog.GetChildren(target.Id).Select(n => n.Order));
        Assert.Equal(target.Id, _catalog.Find(moving.Id)!.ParentId);
        Assert.Equal([target.Id, other.Id], _catalog.GetChildren(null).Select(n => n.Id));
        Assert.Equal(1, _catalog.Find(other.Id)!.Order);
    }

    [Theory]
    [InlineData(-5, new[] { "c", "a", "b" })]
    [InlineData(99, new[] { "a", "b", "c" })]
    public void Move_IndexOutOfRange_IsClamped(int index, string[] expected)
    {
        _catalog.AddConnection(TestData.Connection("a"));
        _catalog.AddConnection(TestData.Connection("b"));
        var c = _catalog.AddConnection(TestData.Connection("c"));

        _catalog.Move(c.Id, null, index);

        Assert.Equal(expected, _catalog.GetChildren(null).Select(n => n.Name));
    }

    [Fact]
    public void Move_FolderToRoot()
    {
        var parent = _catalog.AddFolder("parent", null);
        var child = _catalog.AddFolder("child", parent.Id);

        _catalog.Move(child.Id, null, 0);

        Assert.Null(_catalog.Find(child.Id)!.ParentId);
        Assert.Equal([child.Id, parent.Id], _catalog.GetChildren(null).Select(n => n.Id));
        Assert.Empty(_catalog.GetChildren(parent.Id));
    }

    [Fact]
    public void Move_InvalidTargets_ThrowAndLeaveTreeUnchanged()
    {
        var parent = _catalog.AddFolder("parent", null);
        var child = _catalog.AddFolder("child", parent.Id);
        var grandChild = _catalog.AddFolder("grand-child", child.Id);
        var connection = _catalog.AddConnection(TestData.Connection());
        var before = _catalog.CreateSnapshot().Nodes;

        Assert.Throws<ArgumentException>(() => _catalog.Move(parent.Id, parent.Id, 0));
        Assert.Throws<ArgumentException>(() => _catalog.Move(parent.Id, grandChild.Id, 0));
        Assert.Throws<ArgumentException>(() => _catalog.Move(child.Id, connection.Id, 0));
        Assert.Throws<ArgumentException>(() => _catalog.Move(child.Id, Guid.NewGuid(), 0));
        Assert.Throws<KeyNotFoundException>(() => _catalog.Move(Guid.NewGuid(), null, 0));
        Assert.Equal(before, _catalog.CreateSnapshot().Nodes);
    }

    [Fact]
    public void Search_MatchesNameHostAndDescription_IgnoringCase()
    {
        _catalog.AddConnection(TestData.Connection("Web-Frontend", host: "192.0.2.1"));
        _catalog.AddConnection(TestData.Connection("db", host: "SQL01.example.test"));
        _catalog.AddConnection(TestData.Connection("misc", host: "192.0.2.9") with { Description = "Backup Server" });
        _catalog.AddFolder("web folder", null);

        Assert.Equal(["Web-Frontend"], _catalog.Search("wEb").Select(n => n.Name));
        Assert.Equal(["db"], _catalog.Search("sql01").Select(n => n.Name));
        Assert.Equal(["misc"], _catalog.Search("BACKUP").Select(n => n.Name));
        Assert.Empty(_catalog.Search("nothing-matches"));
    }

    [Fact]
    public void Search_EveryTermMustMatch()
    {
        _catalog.AddConnection(TestData.Connection("web-01", host: "192.0.2.1"));
        _catalog.AddConnection(TestData.Connection("web-02", host: "192.0.2.2"));

        Assert.Equal(["web-01"], _catalog.Search("web 01").Select(n => n.Name));
        Assert.Equal(["web-02"], _catalog.Search("  web   192.0.2.2 ").Select(n => n.Name));
    }

    [Fact]
    public void Search_BlankQuery_ReturnsAllConnectionsInTreeOrder()
    {
        var folder = _catalog.AddFolder("folder", null);
        var root1 = _catalog.AddConnection(TestData.Connection("root-1"));
        var inside = _catalog.AddConnection(TestData.Connection("inside", folder.Id));
        _catalog.Move(root1.Id, null, 0);

        Assert.Equal([root1.Id, inside.Id], _catalog.Search("").Select(n => n.Id));
        Assert.Equal([root1.Id, inside.Id], _catalog.Search("   ").Select(n => n.Id));
    }

    [Fact]
    public void Search_ReflectsLaterChanges()
    {
        var a = _catalog.AddConnection(TestData.Connection("alpha"));
        Assert.Single(_catalog.Search("alpha"));

        _catalog.Update(a with { Name = "beta" });
        Assert.Empty(_catalog.Search("alpha"));
        Assert.Single(_catalog.Search("beta"));

        _catalog.Delete(a.Id);
        Assert.Empty(_catalog.Search("beta"));
    }

    [Fact]
    public void Search_1000Connections_CompletesWithin100Milliseconds()
    {
        var folders = Enumerable.Range(0, 20).Select(i => _catalog.AddFolder($"folder-{i}", null)).ToArray();
        for (var i = 0; i < 1000; i++)
        {
            _catalog.AddConnection(new ConnectionNode
            {
                Id = Guid.NewGuid(),
                ParentId = folders[i % folders.Length].Id,
                Name = $"server-{i:D4}",
                Host = $"10.0.{i / 250}.{(i % 250) + 1}",
                Description = i % 7 == 0 ? "database primary" : null,
            });
        }

        // Warm up (JIT), then invalidate the cache so the measured search includes rebuilding it.
        Assert.Equal(1000, _catalog.Search("").Count);
        var first = _catalog.Search("server-0000")[0];
        _catalog.Update(first with { Description = "edited" });

        var stopwatch = Stopwatch.StartNew();
        var results = _catalog.Search("SERVER-09");
        stopwatch.Stop();

        Assert.Equal(100, results.Count);
        Assert.True(stopwatch.ElapsedMilliseconds < 100, $"Search took {stopwatch.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public void Resolve_UsesCatalogFoldersAndDefaults()
    {
        var display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1600, Height = 900 };
        var folder = _catalog.AddFolder("ops", null);
        _catalog.Update(folder with { Settings = new SettingsOverrides { Display = display } });
        var connection = _catalog.AddConnection(TestData.Connection(parentId: folder.Id));

        var resolved = _catalog.Resolve(connection.Id);

        Assert.Equal(display, resolved.Display);
        Assert.Equal(SettingOrigin.Folder(folder.Id, "ops"), resolved.Origins[SettingsGroup.Display]);
        Assert.Throws<KeyNotFoundException>(() => _catalog.Resolve(Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => _catalog.Resolve(folder.Id));
    }

    [Fact]
    public void Resolve_Draft_UsesParentWithoutBeingAdded()
    {
        var resources = ResourceSettings.Default with { Drives = DriveRedirection.All };
        var folder = _catalog.AddFolder("ops", null);
        _catalog.Update(folder with { Settings = new SettingsOverrides { Resources = resources } });
        var draft = TestData.Connection(parentId: folder.Id);

        var resolved = _catalog.Resolve(draft);

        Assert.Equal(resources, resolved.Resources);
        Assert.Null(_catalog.Find(draft.Id));
    }

    [Fact]
    public void Defaults_SetDifferentValue_RaisesChangedAndAffectsResolve()
    {
        var connection = _catalog.AddConnection(TestData.Connection());
        _events.Clear();
        var defaults = SettingsSet.Default with { Experience = ExperienceSettings.Default with { AutoReconnect = false } };

        _catalog.Defaults = defaults;
        _catalog.Defaults = defaults with { };

        var change = Assert.Single(_events);
        Assert.Equal(CatalogChangeKind.DefaultsChanged, change.Kind);
        Assert.False(_catalog.Resolve(connection.Id).Experience.AutoReconnect);
    }

    [Fact]
    public void GetAncestors_ReturnsFoldersFromRootToParent()
    {
        var root = _catalog.AddFolder("root", null);
        var sub = _catalog.AddFolder("sub", root.Id);
        var connection = _catalog.AddConnection(TestData.Connection(parentId: sub.Id));

        Assert.Equal(["root", "sub"], _catalog.GetAncestors(connection.Id).Select(f => f.Name));
        Assert.Empty(_catalog.GetAncestors(root.Id));
        Assert.Empty(_catalog.GetAncestors(Guid.NewGuid()));
        Assert.Empty(_catalog.GetChildren(Guid.NewGuid()));
        Assert.Equal(0, _catalog.CountDescendants(Guid.NewGuid()));
    }

    [Fact]
    public async Task SaveAsync_SavesDetachedSnapshotInTreeOrder()
    {
        var folder = _catalog.AddFolder("folder", null);
        var inside = _catalog.AddConnection(TestData.Connection("inside", folder.Id));
        var root = _catalog.AddConnection(TestData.Connection("root"));

        await _catalog.SaveAsync(TestContext.Current.CancellationToken);
        _catalog.AddConnection(TestData.Connection("after-save"));

        var saved = Assert.Single(_store.Saved);
        Assert.Equal(ConnectionDocument.CurrentSchemaVersion, saved.SchemaVersion);
        Assert.Equal([folder.Id, inside.Id, root.Id], saved.Nodes.Select(n => n.Id));
    }

    [Fact]
    public async Task SaveAsync_OverlappingSaves_NewestSnapshotIsWrittenLast()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blockFirst = true;
        _store.BeforeSave = _ =>
        {
            if (!blockFirst)
            {
                return Task.CompletedTask;
            }

            blockFirst = false;
            return release.Task;
        };

        _catalog.AddConnection(TestData.Connection("one"));
        var first = _catalog.SaveAsync(TestContext.Current.CancellationToken);
        _catalog.AddConnection(TestData.Connection("two"));
        var second = _catalog.SaveAsync(TestContext.Current.CancellationToken);
        _catalog.AddConnection(TestData.Connection("three"));
        var third = _catalog.SaveAsync(TestContext.Current.CancellationToken);

        release.SetResult();
        await Task.WhenAll(first, second, third);

        Assert.Equal(["one", "two", "three"], _store.Document.Nodes.Select(n => n.Name));
        Assert.Equal(3, _store.Saved[^1].Nodes.Count);
    }

    [Fact]
    public async Task SaveAsync_StoreFailure_Propagates()
    {
        var catalog = new ConnectionCatalog(new ThrowingStore());

        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.SaveAsync(TestContext.Current.CancellationToken));
    }

    private sealed class ThrowingStore : Abstractions.IConnectionStore
    {
        public ConnectionDocument Load() => throw new InvalidOperationException("load failed");

        public void Save(ConnectionDocument doc) => throw new InvalidOperationException("save failed");
    }
}
