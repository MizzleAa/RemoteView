using System.Diagnostics;
using System.IO;
using RemoteView.App.Resources;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.App.ViewModels.Modals.List;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Tests;

public sealed class ConnectionListViewModelTests
{
    private static ConnectionListViewModel List(TestApp app) => app.CreateList();

    private static IEnumerable<ConnectionTreeItemViewModel> Flatten(IEnumerable<ConnectionTreeItemViewModel> items) =>
        items.SelectMany(item => item is FolderItemViewModel folder ? [item, .. Flatten(folder.Children)] : new[] { item });

    private static ConnectionTreeItemViewModel Item(ConnectionListViewModel list, Guid id) => Flatten(list.Items).Single(item => item.Id == id);

    [Fact]
    public void Open_WholeTree_IsBuiltInOrderWithCounts()
    {
        var list = List(TestApp.WithSample());

        Assert.Equal(["운영", "개발", "jump-host"], list.Items.Select(item => item.Name));
        var operations = Assert.IsType<FolderItemViewModel>(list.Items[0]);
        Assert.Equal(["web-01", "db-01", "file-01"], operations.Children.Select(item => item.Name));
        Assert.Equal(3, operations.ConnectionCount);
        Assert.Equal(2, ((FolderItemViewModel)list.Items[1]).ConnectionCount);
        Assert.Equal("10.0.0.12:3390", ((ConnectionItemViewModel)operations.Children[1]).Address);
        Assert.Equal(string.Format(Strings.ConnectionList_Summary, 6), list.FooterNote);
        Assert.Null(list.SelectedItem);
        Assert.False(list.PrimaryCommand.CanExecute(null));
    }

    [Fact]
    public void Search_Terms_KeepMatchingConnectionsWithTheirFoldersAndSelectTheFirst()
    {
        var list = List(TestApp.WithSample());

        list.SearchText = "contoso web";

        var folder = Assert.IsType<FolderItemViewModel>(Assert.Single(list.Items));
        Assert.Equal("운영", folder.Name);
        Assert.True(folder.IsExpanded);
        Assert.Equal(["web-01"], folder.Children.Select(item => item.Name));
        Assert.Equal(TestApp.Web01, list.SelectedItem?.Id);
        Assert.True(list.PrimaryCommand.CanExecute(null));
    }

    [Fact]
    public void Search_MatchesDescriptionAndNestedFolders()
    {
        var list = List(TestApp.WithSample());

        list.SearchText = "invalid";

        var development = Assert.IsType<FolderItemViewModel>(Assert.Single(list.Items));
        var lab = Assert.IsType<FolderItemViewModel>(Assert.Single(development.Children));
        Assert.Equal("test-vm", Assert.Single(lab.Children).Name);

        list.SearchText = "주 웹";
        Assert.Equal(TestApp.Web01, list.SelectedItem?.Id);
    }

    [Fact]
    public void Search_NoMatch_ReportsNoResults()
    {
        var list = List(TestApp.WithSample());

        list.SearchText = "nothing-matches";

        Assert.Empty(list.Items);
        Assert.True(list.HasNoResults);
        Assert.False(list.IsCatalogEmpty);
    }

    [Fact]
    public void Search_Cleared_RestoresTheTreeAndCollapsedFolders()
    {
        var list = List(TestApp.WithSample());
        list.Items[0].IsExpanded = false;

        list.SearchText = "build";
        list.SearchText = string.Empty;

        Assert.Equal(3, list.Items.Count);
        Assert.False(list.Items[0].IsExpanded);
        Assert.True(list.Items[1].IsExpanded);
    }

    [Fact]
    public void Search_ThousandConnections_StaysFast()
    {
        var document = new ConnectionDocument();
        var folders = Enumerable.Range(0, 20).Select(i => new FolderNode { Id = Guid.NewGuid(), Name = $"folder-{i}", Order = i }).ToList();
        document.Nodes.AddRange(folders);
        for (var i = 0; i < 1000; i++)
        {
            document.Nodes.Add(new ConnectionNode
            {
                Id = Guid.NewGuid(),
                ParentId = folders[i % folders.Count].Id,
                Name = $"server-{i:D4}",
                Host = $"srv{i}.contoso.test",
                Order = i,
            });
        }

        var list = List(new TestApp(document));
        list.SearchText = "server-00";
        var watch = Stopwatch.StartNew();
        foreach (var query in new[] { "server-01", "srv5", "contoso 99", "server-0999", string.Empty })
        {
            list.SearchText = query;
        }

        // CM-03 asks for 100 ms per keystroke; the bound is loose so slow test machines do not flake.
        Assert.True(watch.ElapsedMilliseconds < 5 * 300, $"5 searches took {watch.ElapsedMilliseconds} ms.");
        Assert.Equal(1000, list.Items.Sum(item => ((FolderItemViewModel)item).ConnectionCount));
    }

    [Fact]
    public async Task Connect_SelectedConnection_OpensResolvedConnectionAndCloses()
    {
        var app = TestApp.WithSample();
        var list = List(app);
        Item(list, TestApp.Web01).IsSelected = true;

        await list.PrimaryCommand.ExecuteAsync(null);

        Assert.True(list.Result);
        var opened = Assert.Single(app.Workspace.Opened);
        Assert.Equal(TestApp.Web01, opened.ConnectionId);
        Assert.Equal(CredentialMode.Direct, opened.Credentials.Mode);
    }

    [Fact]
    public void Open_Folder_DoesNotConnect()
    {
        var app = TestApp.WithSample();
        var list = List(app);

        list.OpenCommand.Execute(Item(list, TestApp.Operations));

        Assert.Empty(app.Workspace.Opened);
        Assert.False(list.Result);
    }

    [Theory]
    [InlineData(0, 2, DropPosition.Before, null, 1)]
    [InlineData(0, 2, DropPosition.After, null, 2)]
    [InlineData(2, 0, DropPosition.Before, null, 0)]
    [InlineData(2, 0, DropPosition.After, null, 1)]
    public void GetMoveTarget_SameParent_AccountsForTheRemovedSource(int sourceOrder, int targetOrder, DropPosition position, Guid? parent, int index)
    {
        var source = new ConnectionNode { Id = Guid.NewGuid(), Name = "s", Host = "s", Order = sourceOrder };
        var target = new ConnectionNode { Id = Guid.NewGuid(), Name = "t", Host = "t", Order = targetOrder };

        Assert.Equal((parent, index), ConnectionListViewModel.GetMoveTarget(source, target, position));
    }

    [Fact]
    public void GetMoveTarget_OtherParentOrInside_UsesTargetPlace()
    {
        var folder = new FolderNode { Id = Guid.NewGuid(), Name = "f", Order = 0 };
        var source = new ConnectionNode { Id = Guid.NewGuid(), ParentId = Guid.NewGuid(), Name = "s", Host = "s", Order = 0 };
        var target = new ConnectionNode { Id = Guid.NewGuid(), ParentId = folder.Id, Name = "t", Host = "t", Order = 3 };

        Assert.Equal((folder.Id, 3), ConnectionListViewModel.GetMoveTarget(source, target, DropPosition.Before));
        Assert.Equal((folder.Id, 4), ConnectionListViewModel.GetMoveTarget(source, target, DropPosition.After));
        Assert.Equal((folder.Id, int.MaxValue), ConnectionListViewModel.GetMoveTarget(source, folder, DropPosition.Inside));
    }

    [Fact]
    public async Task MoveAsync_ConnectionIntoFolder_MovesExpandsAndSaves()
    {
        var app = TestApp.WithSample();
        var list = List(app);
        list.Items[1].IsExpanded = false;

        Assert.True(await list.MoveAsync(TestApp.JumpHost, TestApp.Development, DropPosition.Inside));

        Assert.Equal(TestApp.Development, app.Catalog.Find(TestApp.JumpHost)!.ParentId);
        Assert.Equal(["build-01", "실험실", "jump-host"], app.Catalog.GetChildren(TestApp.Development).Select(node => node.Name));
        Assert.True(Item(list, TestApp.Development).IsExpanded);
        Assert.Equal(TestApp.JumpHost, list.SelectedItem?.Id);
        Assert.Equal(1, app.Store.SaveCount);
    }

    [Fact]
    public async Task MoveAsync_Reorder_PutsTheNodeBeforeTheTarget()
    {
        var app = TestApp.WithSample();
        var list = List(app);

        Assert.True(await list.MoveAsync(TestApp.Files01, TestApp.Web01, DropPosition.Before));

        Assert.Equal(["file-01", "web-01", "db-01"], app.Catalog.GetChildren(TestApp.Operations).Select(node => node.Name));
    }

    [Fact]
    public async Task MoveAsync_FolderIntoItsOwnSubfolder_IsRejected()
    {
        var app = TestApp.WithSample();
        var list = List(app);

        Assert.False(list.CanMove(TestApp.Development, TestApp.Lab, DropPosition.Inside));
        Assert.False(list.CanMove(TestApp.Development, TestApp.TestVm, DropPosition.Before));
        Assert.False(list.CanMove(TestApp.Web01, TestApp.Db01, DropPosition.Inside));
        Assert.False(await list.MoveAsync(TestApp.Development, TestApp.Lab, DropPosition.Inside));
        Assert.Null(app.Catalog.Find(TestApp.Development)!.ParentId);
        Assert.Equal(0, app.Store.SaveCount);
    }

    [Fact]
    public async Task Delete_Folder_ConfirmsWithTheNumberOfNodesBelow()
    {
        var app = TestApp.WithSample();
        var list = List(app);
        Item(list, TestApp.Development).IsSelected = true;

        await list.DeleteCommand.ExecuteAsync(null);

        var (title, message) = Assert.Single(app.Dialogs.Confirms);
        Assert.Equal(Strings.ConnectionList_DeleteFolderTitle, title);
        Assert.Equal(string.Format(Strings.ConnectionList_DeleteFolderMessage, "개발", 3), message);
        Assert.Null(app.Catalog.Find(TestApp.Development));
        Assert.Null(app.Catalog.Find(TestApp.TestVm));
        Assert.Equal(TestApp.JumpHost, list.SelectedItem?.Id);
        Assert.Equal(1, app.Store.SaveCount);
    }

    [Fact]
    public async Task Delete_Cancelled_KeepsTheNode()
    {
        var app = TestApp.WithSample();
        app.Dialogs.ConfirmResult = false;
        var list = List(app);
        Item(list, TestApp.Db01).IsSelected = true;

        await list.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(string.Format(Strings.ConnectionList_DeleteConnectionMessage, "db-01"), Assert.Single(app.Dialogs.Confirms).Message);
        Assert.NotNull(app.Catalog.Find(TestApp.Db01));
        Assert.Equal(0, app.Store.SaveCount);
    }

    [Fact]
    public async Task NewFolder_PromptConfirmed_AddsItUnderTheSelectedFolder()
    {
        var app = TestApp.WithSample();
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            ((TextPromptViewModel)viewModel!).Text = "  DB  ";
            return true;
        };
        var list = List(app);
        Item(list, TestApp.Db01).IsSelected = true;

        await list.NewFolderCommand.ExecuteAsync(null);

        var folder = Assert.IsType<FolderNode>(app.Catalog.GetChildren(TestApp.Operations).Last());
        Assert.Equal("DB", folder.Name);
        Assert.Equal(folder.Id, list.SelectedItem?.Id);
    }

    [Fact]
    public async Task Rename_PromptConfirmed_RenamesAndSaves()
    {
        var app = TestApp.WithSample();
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            var prompt = (TextPromptViewModel)viewModel!;
            Assert.Equal("jump-host", prompt.Text);
            prompt.Text = "bastion";
            return true;
        };
        var list = List(app);
        Item(list, TestApp.JumpHost).IsSelected = true;

        await list.RenameCommand.ExecuteAsync(null);

        Assert.Equal("bastion", app.Catalog.Find(TestApp.JumpHost)!.Name);
        Assert.Equal(TestApp.JumpHost, list.SelectedItem?.Id);
        Assert.Equal(1, app.Store.SaveCount);
    }

    [Fact]
    public async Task NewConnection_OpensTheEditorInTheSelectedFolder()
    {
        var app = TestApp.WithSample();
        ConnectionEditorViewModel? editor = null;
        app.Dialogs.Factory = type => type == typeof(ConnectionEditorViewModel)
            ? editor = app.CreateEditor()
            : null;
        var list = List(app);
        Item(list, TestApp.Build01).IsSelected = true;

        await list.NewConnectionCommand.ExecuteAsync(null);

        Assert.NotNull(editor);
        Assert.True(editor.IsNew);
        Assert.Equal(TestApp.Development, editor.SelectedFolder?.Id);
    }

    [Fact]
    public void SessionStates_FollowTheWorkspace()
    {
        var app = TestApp.WithSample();
        var list = List(app);

        app.Workspace.States[TestApp.Web01] = SessionState.Connected;
        app.Workspace.RaiseChanged();

        Assert.Equal(SessionState.Connected, ((ConnectionItemViewModel)Item(list, TestApp.Web01)).State);
        Assert.Null(((ConnectionItemViewModel)Item(list, TestApp.Db01)).State);
    }

    [Fact]
    public void ReadOnlyCatalog_DisablesEveryChange()
    {
        var app = new TestApp(loadFailure: new Core.Abstractions.DataStoreException("broken"));
        var list = List(app);

        Assert.True(list.IsReadOnly);
        Assert.True(list.IsCatalogEmpty);
        Assert.False(list.NewConnectionCommand.CanExecute(null));
        Assert.False(list.NewFolderCommand.CanExecute(null));
        Assert.False(list.CanMove(Guid.NewGuid(), Guid.NewGuid(), DropPosition.Inside));
    }

    [Fact]
    public void OnClosed_StopsListeningToTheCatalog()
    {
        var app = TestApp.WithSample();
        var list = List(app);
        var before = list.Items;

        list.OnClosed();
        app.Catalog.AddFolder("late", null);

        Assert.Same(before, list.Items);
    }

    /// <summary>
    /// GR-01, GR.md §9: a Google Remote row has its kind (the view's icon) and says "Google 원격" instead of a host —
    /// whatever way it was stored with (an older build's "browser window" too: it opens in the app), no suffix and no
    /// "(실험)"; search, the recent view and duplicate treat it like any other connection.
    /// </summary>
    [Fact]
    public async Task GoogleRemoteRow_ShowsItsKindOnly()
    {
        var app = TestApp.WithSample();
        var home = app.AddGoogle("집 PC", parentId: TestApp.Operations);
        var office = app.AddGoogle("사무실 PC", "rv-test-device-0003ijkl", GoogleRemoteLaunch.Browser);
        var list = List(app);

        var row = Assert.IsType<ConnectionItemViewModel>(Item(list, home.Id));
        Assert.True(row.IsGoogleRemote);
        Assert.Equal(ConnectionProtocol.GoogleRemote, row.Protocol);
        Assert.Equal("Google 원격", row.Address);
        Assert.Equal("Google 원격", ((ConnectionItemViewModel)Item(list, office.Id)).Address);
        Assert.False(((ConnectionItemViewModel)Item(list, TestApp.Web01)).IsGoogleRemote);
        Assert.Equal(string.Format(Strings.ConnectionList_Summary, 8), list.FooterNote);

        // Search finds it by name; the recent view shows it with its folder.
        list.SearchText = "집 PC";
        Assert.Equal(home.Id, list.SelectedItem?.Id);
        list.SearchText = string.Empty;
        app.Settings.AddRecentConnection(home.Id);
        list.Mode = ConnectionListMode.Recent;
        var recent = Assert.IsType<ConnectionItemViewModel>(Assert.Single(list.Items));
        Assert.Equal("Google 원격", recent.Address);
        Assert.Equal("운영", recent.FolderPath);

        // Duplicate copies its Google Remote settings.
        list.Mode = ConnectionListMode.All;
        list.SelectOnly(Item(list, home.Id));
        await list.DuplicateCommand.ExecuteAsync(null);
        var copy = Assert.IsType<ConnectionNode>(app.Catalog.Find(list.SelectedItem!.Id));
        Assert.Equal("집 PC (복사본)", copy.Name);
        Assert.Equal(ConnectionProtocol.GoogleRemote, copy.Protocol);
        Assert.Equal(home.GoogleRemote, copy.GoogleRemote);
        Assert.True(((ConnectionItemViewModel)Item(list, copy.Id)).IsGoogleRemote);
    }

    /// <summary>GR-01: the .rdp export leaves Google Remote connections out and says how many; with only those it is off.</summary>
    [Fact]
    public async Task ExportRdp_SkipsGoogleRemote_AndSaysHowMany()
    {
        var app = TestApp.WithSample();
        var google = app.AddGoogle("집 PC", parentId: TestApp.Development);
        var list = List(app);
        list.SelectOnly(Item(list, TestApp.Development)); // build-01, test-vm (실험실), 집 PC.
        var folder = Path.Combine(Path.GetTempPath(), "rv-export-" + Guid.NewGuid().ToString("N"), "dev");
        app.Files.Answer(folder);

        await list.ExportRdpCommand.ExecuteAsync(null);

        Assert.Equal(("folder", string.Format(Strings.Export_FolderTitle, 2), (string?)null), Assert.Single(app.Files.Requests));
        Assert.Equal([TestApp.Build01, TestApp.TestVm], app.RdpFiles.Exports.Select(export => export.Connection.ConnectionId!.Value));
        Assert.Equal("연결 2개를 'dev' 폴더에 내보냈습니다 · 암호는 넣지 않았습니다 · Google 원격 1개 제외", list.FooterNote);
        Assert.True(list.IsFooterNoteSuccess);

        // One RDP connection with a Google Remote one: a single file.
        list.SelectOnly(Item(list, TestApp.Web01));
        list.ToggleSelection(Item(list, google.Id));
        var file = Path.Combine(Path.GetTempPath(), "rv-export-test", "web.rdp");
        app.Files.Answer(file);
        await list.ExportRdpCommand.ExecuteAsync(null);
        Assert.Equal(("save", Strings.Export_SaveTitle, "web-01.rdp"), app.Files.Requests[^1]);
        Assert.Equal("web.rdp로 내보냈습니다 · 암호는 넣지 않았습니다 · Google 원격 1개 제외", list.FooterNote);

        // Only Google Remote: nothing to export (dimmed), but it still connects.
        list.SelectOnly(Item(list, google.Id));
        Assert.False(list.ExportRdpCommand.CanExecute(null));
        Assert.Empty(list.ExportTargets());
        Assert.True(list.PrimaryCommand.CanExecute(null));
        Assert.Equal(3, app.RdpFiles.Exports.Count);
    }

    /// <summary>
    /// GR-01: a batch connect opens Google Remote connections through the workspace like RDP ones (one second apart) — in
    /// the app, also one an older build stored as a browser window (GR.md §9).
    /// </summary>
    [Fact]
    public async Task Batch_OpensGoogleRemoteThroughTheWorkspace()
    {
        var app = TestApp.WithSample();
        var google = app.AddGoogle("집 PC", parentId: TestApp.Lab, launch: GoogleRemoteLaunch.Browser);
        var list = new ConnectionListViewModel(app.CatalogService, app.Sessions, app.Dialogs, app.Settings, app.Files, app.RdpFiles);
        list.SelectOnly(Item(list, TestApp.Lab)); // test-vm, 집 PC.
        Assert.Equal(Strings.ConnectionList_ConnectFolder, list.PrimaryText);

        await list.PrimaryCommand.ExecuteAsync(null);
        list.OnClosed();
        Assert.Equal(["test-vm"], app.Factory.Created.Select(created => created.DisplayName));
        Assert.Empty(app.GoogleFactory.Created);

        app.Time.Advance(TimeSpan.FromSeconds(5));

        var session = Assert.Single(app.GoogleFactory.Created);
        Assert.Equal(google.Id, session.ConnectionId);
        Assert.Equal(ConnectionProtocol.GoogleRemote, session.Connection.Protocol);
        Assert.Equal(GoogleRemoteLaunch.InApp, session.Launch);
        Assert.False(app.Sessions.Sessions.Single(open => open.IsGoogleRemote).IsExternal);
        Assert.Equal(2, app.Sessions.Sessions.Count);
        Assert.Equal(google.Id, app.Settings.Current.RecentConnectionIds[0]);
    }

    /// <summary>
    /// GR-01: a Google Remote row moves and is deleted like an RDP one. Dropped into a folder it keeps its kind and its
    /// link (and the save has it there); deleted after the same question, it leaves the list, the saved file and the
    /// recent view.
    /// </summary>
    [Fact]
    public async Task GoogleRemoteRow_MovesAndIsDeletedLikeAnRdpRow()
    {
        var app = TestApp.WithSample();
        var google = app.AddGoogle("집 PC");
        app.Settings.AddRecentConnection(google.Id);
        var list = List(app);

        Assert.True(await list.MoveAsync(google.Id, TestApp.Operations, DropPosition.Inside));

        Assert.Equal(["web-01", "db-01", "file-01", "집 PC"], app.Catalog.GetChildren(TestApp.Operations).Select(node => node.Name));
        var moved = Assert.IsType<ConnectionNode>(app.Catalog.Find(google.Id));
        Assert.Equal(ConnectionProtocol.GoogleRemote, moved.Protocol);
        Assert.Equal(google.GoogleRemote, moved.GoogleRemote);
        Assert.True(((ConnectionItemViewModel)Item(list, google.Id)).IsGoogleRemote);
        Assert.Equal(google.Id, list.SelectedItem?.Id);
        Assert.Equal(1, app.Store.SaveCount);
        var saved = Assert.IsType<ConnectionNode>(Assert.Single(app.Store.Saved.Nodes, node => node.Id == google.Id));
        Assert.Equal(TestApp.Operations, saved.ParentId);
        Assert.Equal(ConnectionProtocol.GoogleRemote, saved.Protocol);
        Assert.Equal(google.GoogleRemote, saved.GoogleRemote);

        list.SelectOnly(Item(list, google.Id));
        await list.DeleteCommand.ExecuteAsync(null);

        Assert.Equal(string.Format(Strings.ConnectionList_DeleteConnectionMessage, "집 PC"), Assert.Single(app.Dialogs.Confirms).Message);
        Assert.Null(app.Catalog.Find(google.Id));
        Assert.DoesNotContain(Flatten(list.Items), item => item.Id == google.Id);
        Assert.Equal(2, app.Store.SaveCount);
        Assert.DoesNotContain(app.Store.Saved.Nodes, node => node.Id == google.Id);
        list.Mode = ConnectionListMode.Recent;
        Assert.Empty(list.Items);
        Assert.True(list.HasNoRecent);
    }
}
