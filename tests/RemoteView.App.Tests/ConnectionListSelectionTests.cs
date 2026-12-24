using System.IO;
using RemoteView.App.Resources;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.App.ViewModels.Modals.List;
using RemoteView.Core.Import;
using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

/// <summary>
/// M4 step 6 in the connection list (CM-05, CM-10): a selection of several rows kept by the view model (R11), batch
/// connect of the selection or a folder (D7) — which goes on after the list closed and stops with the notice's [중지] —,
/// '모두 | 최근' (D8), duplicate (D9), .rdp export (reported in the footer), the read-only state, folder editor from a
/// connection, delete of several rows and the import entry points.
/// </summary>
public sealed class ConnectionListSelectionTests
{
    private static readonly TimeSpan Interval = SessionWorkspace.BatchConnectInterval;

    private static IEnumerable<ConnectionTreeItemViewModel> Flatten(IEnumerable<ConnectionTreeItemViewModel> items) =>
        items.SelectMany(item => item is FolderItemViewModel folder ? [item, .. Flatten(folder.Children)] : new[] { item });

    private static ConnectionTreeItemViewModel Item(ConnectionListViewModel list, Guid id) => Flatten(list.Items).Single(item => item.Id == id);

    private static Guid[] Selected(ConnectionListViewModel list) => [.. list.SelectedItems.Select(item => item.Id)];

    [Fact]
    public void MultiSelect_CtrlShiftAndKeyboard_SelectExpectedItems()
    {
        var list = TestApp.WithSample().CreateList();

        // A plain click (the tree's own selection) selects one row.
        Item(list, TestApp.Web01).IsSelected = true;
        Assert.Equal([TestApp.Web01], Selected(list));

        // Ctrl+click adds a row and makes it the current one; Ctrl+click again takes it out (it stays current).
        list.ToggleSelection(Item(list, TestApp.Files01));
        Assert.Equal([TestApp.Web01, TestApp.Files01], Selected(list));
        Assert.Equal(TestApp.Files01, list.SelectedItem?.Id);
        list.ToggleSelection(Item(list, TestApp.Files01));
        Assert.Equal([TestApp.Web01], Selected(list));
        Assert.Equal(TestApp.Files01, list.SelectedItem?.Id);
        Assert.False(Item(list, TestApp.Files01).IsMarked);
        Assert.True(Item(list, TestApp.Files01).IsSelected);

        // Shift+click: the shown rows from the anchor (the row toggled last) to the clicked one.
        list.ExtendSelection(Item(list, TestApp.Build01));
        Assert.Equal([TestApp.Files01, TestApp.Development, TestApp.Build01], Selected(list));

        // Shift+↑ from there moves the end of the range; Ctrl+Shift+click adds a range to the selection.
        list.ExtendSelection(list.VisibleNeighbor(list.SelectedItem!, -1)!);
        Assert.Equal([TestApp.Files01, TestApp.Development], Selected(list));
        list.SelectOnly(Item(list, TestApp.Web01));
        list.ToggleSelection(Item(list, TestApp.TestVm));
        list.ExtendSelection(Item(list, TestApp.JumpHost), keepSelection: true);
        Assert.Equal([TestApp.Web01, TestApp.TestVm, TestApp.JumpHost], Selected(list));

        // Ctrl+↓ moves the current row only; Ctrl+Space then adds it.
        list.SelectOnly(Item(list, TestApp.Web01));
        list.MoveCurrent(list.VisibleNeighbor(list.SelectedItem!, 1)!);
        Assert.Equal([TestApp.Web01], Selected(list));
        Assert.Equal(TestApp.Db01, list.SelectedItem?.Id);
        list.ToggleSelection(list.SelectedItem!);
        Assert.Equal([TestApp.Web01, TestApp.Db01], Selected(list));

        // Ctrl+A: every row that is shown (a collapsed folder's children are not).
        Item(list, TestApp.Development).IsExpanded = false;
        list.SelectAll();
        Assert.Equal([TestApp.Operations, TestApp.Web01, TestApp.Db01, TestApp.Files01, TestApp.Development, TestApp.JumpHost], Selected(list));
        Assert.Equal(Selected(list).Length, list.SelectionCount);
        Assert.All(list.SelectedItems, item => Assert.Equal(Strings.ConnectionList_ItemSelected, item.SelectionStatus));
    }

    [Fact]
    public void VisibleNeighbor_SkipsCollapsedChildrenAndStopsAtTheEnds()
    {
        var list = TestApp.WithSample().CreateList();
        Item(list, TestApp.Operations).IsExpanded = false;

        Assert.Equal(TestApp.Development, list.VisibleNeighbor(Item(list, TestApp.Operations), 1)?.Id);
        Assert.Null(list.VisibleNeighbor(Item(list, TestApp.Operations), -1));
        Assert.Null(list.VisibleNeighbor(Item(list, TestApp.JumpHost), 1));
    }

    [Fact]
    public void PrimaryButton_NamesWhatItOpens()
    {
        var list = TestApp.WithSample().CreateList();

        list.SelectOnly(Item(list, TestApp.Db01));
        Assert.Equal(Strings.Common_Connect, list.PrimaryText);

        list.SelectOnly(Item(list, TestApp.Development));
        Assert.Equal(Strings.ConnectionList_ConnectFolder, list.PrimaryText);
        Assert.True(list.PrimaryCommand.CanExecute(null));

        list.ToggleSelection(Item(list, TestApp.JumpHost));
        Assert.Equal(string.Format(Strings.ConnectionList_ConnectMany, 3), list.PrimaryText);
        Assert.Equal(string.Format(Strings.ConnectionList_SummarySelected, string.Format(Strings.ConnectionList_Summary, 6), 2), list.FooterNote);
    }

    [Fact]
    public void PrimaryButton_EmptyFolder_IsDisabled()
    {
        var app = TestApp.WithSample();
        var empty = app.Catalog.AddFolder("빈 폴더", null);
        var list = app.CreateList();

        list.SelectOnly(Item(list, empty.Id));

        Assert.Equal(Strings.ConnectionList_ConnectFolder, list.PrimaryText);
        Assert.False(list.PrimaryCommand.CanExecute(null));
    }

    [Fact]
    public async Task Connect_SeveralRows_OpensThemOneAfterAnotherInTreeOrderAndCloses()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();
        list.SelectOnly(Item(list, TestApp.JumpHost));
        list.ToggleSelection(Item(list, TestApp.Web01));
        list.ToggleSelection(Item(list, TestApp.Lab));

        await list.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal([TestApp.Web01, TestApp.TestVm, TestApp.JumpHost], Assert.Single(app.Workspace.Batches));
        Assert.Empty(app.Workspace.Opened);
        Assert.True(list.Result);
        Assert.Empty(app.Dialogs.Confirms);
    }

    [Fact]
    public async Task ConnectFolder_OpensEveryConnectionBelowInTreeOrder()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();
        list.SelectOnly(Item(list, TestApp.Development));

        await list.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal([TestApp.Build01, TestApp.TestVm], Assert.Single(app.Workspace.Batches));
        Assert.True(list.Result);
    }

    [Fact]
    public async Task ConnectFolder_OneConnection_OpensItAtOnce()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();
        list.SelectOnly(Item(list, TestApp.Lab));

        await list.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(TestApp.TestVm, Assert.Single(app.Workspace.Opened).ConnectionId);
        Assert.Empty(app.Workspace.Batches);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConnectFolder_MoreThanTen_AsksFirst(bool confirmed)
    {
        var app = new TestApp();
        var folder = app.Catalog.AddFolder("서버", null);
        for (var i = 0; i < ConnectionListViewModel.BatchConfirmThreshold + 1; i++)
        {
            app.Catalog.AddConnection(new ConnectionNode { Id = Guid.NewGuid(), ParentId = folder.Id, Name = $"srv-{i:D2}", Host = "rv-smoke.invalid" });
        }

        app.Dialogs.ConfirmResult = confirmed;
        var list = app.CreateList();
        list.SelectOnly(Item(list, folder.Id));

        await list.PrimaryCommand.ExecuteAsync(null);

        var (title, message) = Assert.Single(app.Dialogs.Confirms);
        Assert.Equal(Strings.ConnectionList_ConnectManyTitle, title);
        Assert.Equal(string.Format(Strings.ConnectionList_ConnectManyMessage, 11), message);
        Assert.Equal(confirmed ? 1 : 0, app.Workspace.Batches.Count);
        Assert.Equal(confirmed, list.Result);
    }

    [Fact]
    public async Task ConnectTen_DoesNotAsk()
    {
        var app = new TestApp();
        var folder = app.Catalog.AddFolder("서버", null);
        for (var i = 0; i < ConnectionListViewModel.BatchConfirmThreshold; i++)
        {
            app.Catalog.AddConnection(new ConnectionNode { Id = Guid.NewGuid(), ParentId = folder.Id, Name = $"srv-{i:D2}", Host = "rv-smoke.invalid" });
        }

        var list = app.CreateList();
        list.SelectOnly(Item(list, folder.Id));
        await list.PrimaryCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Confirms);
        Assert.Equal(10, Assert.Single(app.Workspace.Batches).Count);
    }

    [Fact]
    public async Task DuplicateCommand_SelectsCopyWithFreeName()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();
        list.SelectOnly(Item(list, TestApp.Web01));

        await list.DuplicateCommand.ExecuteAsync(null);
        list.SelectOnly(Item(list, TestApp.Web01));
        await list.DuplicateCommand.ExecuteAsync(null);

        Assert.Equal(["web-01", "web-01 (복사본 2)", "web-01 (복사본)", "db-01", "file-01"], app.Catalog.GetChildren(TestApp.Operations).Select(node => node.Name));
        var copy = Assert.IsType<ConnectionNode>(app.Catalog.GetChildren(TestApp.Operations)[1]);
        Assert.Equal(copy.Id, list.SelectedItem?.Id);
        Assert.Equal([copy.Id], Selected(list));
        Assert.Equal(app.Catalog.Find(TestApp.Web01) is ConnectionNode original ? original.Settings : null, copy.Settings);
        Assert.Equal(2, app.Store.SaveCount);
    }

    [Fact]
    public void Duplicate_FolderOrSeveralRows_IsDisabled()
    {
        var list = TestApp.WithSample().CreateList();

        list.SelectOnly(Item(list, TestApp.Operations));
        Assert.False(list.DuplicateCommand.CanExecute(null));
        list.SelectOnly(Item(list, TestApp.Web01));
        Assert.True(list.DuplicateCommand.CanExecute(null));
        list.ToggleSelection(Item(list, TestApp.Db01));
        Assert.False(list.DuplicateCommand.CanExecute(null));
        Assert.False(list.EditCommand.CanExecute(null));
        Assert.False(list.RenameCommand.CanExecute(null));
        Assert.True(list.DeleteCommand.CanExecute(null));
        Assert.True(list.ExportRdpCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("web-01", new string[0], "web-01 (복사본)")]
    [InlineData("web-01", new[] { "web-01 (복사본)" }, "web-01 (복사본 2)")]
    [InlineData("web-01", new[] { "WEB-01 (복사본)", "web-01 (복사본 2)" }, "web-01 (복사본 3)")]
    public void CopyName_TakesTheFirstFreeName(string name, string[] siblings, string expected) =>
        Assert.Equal(expected, ConnectionListViewModel.CopyName(name, siblings));

    [Fact]
    public async Task ExportRdp_OneConnection_SavesTheResolvedConnectionWhereTheUserSaid()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();
        list.SelectOnly(Item(list, TestApp.Web01));
        var path = Path.Combine(Path.GetTempPath(), "rv-export-test", "web.rdp");
        app.Files.Answer(path);

        await list.ExportRdpCommand.ExecuteAsync(null);

        var request = Assert.Single(app.Files.Requests);
        Assert.Equal(("save", Strings.Export_SaveTitle, "web-01.rdp"), request);
        var (connection, written) = Assert.Single(app.RdpFiles.Exports);
        Assert.Equal(path, written);
        Assert.Equal(TestApp.Web01, connection.ConnectionId);
        Assert.Equal("web-01.contoso.test", connection.Host);

        // Done: said briefly in the footer (no extra modal), until the next selection.
        Assert.Empty(app.Dialogs.Infos);
        Assert.Equal(string.Format(Strings.Export_DoneOne, "web.rdp"), list.FooterNote);
        Assert.True(list.IsFooterNoteSuccess);
        Assert.False(list.Result); // The list stays open.
        list.SelectOnly(Item(list, TestApp.Db01));
        Assert.Equal(string.Format(Strings.ConnectionList_Summary, 6), list.FooterNote);
        Assert.False(list.IsFooterNoteSuccess);
    }

    [Fact]
    public async Task ExportRdp_Folder_WritesEveryConnectionIntoThePickedFolder()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();
        list.SelectOnly(Item(list, TestApp.Development));
        var folder = Path.Combine(Path.GetTempPath(), "rv-export-" + Guid.NewGuid().ToString("N"), "dev") + Path.DirectorySeparatorChar;
        app.Files.Answer(folder);

        await list.ExportRdpCommand.ExecuteAsync(null);

        Assert.Equal("folder", Assert.Single(app.Files.Requests).Kind);
        Assert.Equal(
            [(TestApp.Build01, Path.Combine(folder, "build-01.rdp")), (TestApp.TestVm, Path.Combine(folder, "test-vm.rdp"))],
            app.RdpFiles.Exports.Select(export => (export.Connection.ConnectionId!.Value, export.Path)));
        Assert.Empty(app.Dialogs.Infos);
        Assert.Equal(string.Format(Strings.Export_DoneMany, 2, "dev"), list.FooterNote); // The folder's own name.
        Assert.True(list.IsFooterNoteSuccess);
    }

    [Fact]
    public async Task ExportRdp_SeveralRows_UsesTheFolderDialogWithTheirCount()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();
        list.SelectOnly(Item(list, TestApp.JumpHost));
        list.ToggleSelection(Item(list, TestApp.Db01));
        var folder = Path.Combine(Path.GetTempPath(), "rv-export-" + Guid.NewGuid().ToString("N"));
        app.Files.Answer(folder);

        await list.ExportRdpCommand.ExecuteAsync(null);

        Assert.Equal(("folder", string.Format(Strings.Export_FolderTitle, 2), (string?)null), Assert.Single(app.Files.Requests));
        Assert.Equal([TestApp.Db01, TestApp.JumpHost], app.RdpFiles.Exports.Select(export => export.Connection.ConnectionId!.Value)); // Tree order.
        Assert.Equal(string.Format(Strings.Export_DoneMany, 2, Path.GetFileName(folder)), list.FooterNote);
    }

    [Fact]
    public async Task ExportRdp_Cancelled_WritesNothing()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();
        list.SelectOnly(Item(list, TestApp.Web01));

        await list.ExportRdpCommand.ExecuteAsync(null);

        Assert.Empty(app.RdpFiles.Exports);
        Assert.Empty(app.Dialogs.Errors);
        Assert.False(list.IsFooterNoteSuccess);
        Assert.Equal(string.Format(Strings.ConnectionList_Summary, 6), list.FooterNote);
    }

    [Fact]
    public void ExportRdp_EmptyFolder_IsDisabled()
    {
        var app = TestApp.WithSample();
        var empty = app.Catalog.AddFolder("빈 폴더", null);
        var list = app.CreateList();

        list.SelectOnly(Item(list, empty.Id));

        Assert.False(list.ExportRdpCommand.CanExecute(null));
    }

    [Fact]
    public async Task ExportRdp_WriteFails_SaysHowManyWereWritten()
    {
        var app = TestApp.WithSample();
        app.RdpFiles.ExportFailure = new IOException("Access denied");
        app.RdpFiles.FailAfter = 1;
        var list = app.CreateList();
        list.SelectOnly(Item(list, TestApp.Development));
        app.Files.Answer(Path.Combine(Path.GetTempPath(), "rv-export-" + Guid.NewGuid().ToString("N")));

        await list.ExportRdpCommand.ExecuteAsync(null);

        var (title, message, detail) = Assert.Single(app.Dialogs.Errors);
        Assert.Equal(Strings.Error_ExportTitle, title);
        Assert.Equal(string.Format(Strings.Error_ExportPartial, 1, 2), message);
        Assert.Equal("Access denied", detail);
        Assert.Empty(app.Dialogs.Infos);
        Assert.False(list.IsFooterNoteSuccess); // A failure is not reported as done.
    }

    [Fact]
    public void ExportPaths_UsesDefaultNamesAndNeverOverwrites()
    {
        var folder = Path.Combine(Path.GetTempPath(), "rv-export");
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(folder, "db-01.rdp") };

        var paths = ConnectionListViewModel.ExportPaths(folder, ["web:01", "db-01", "web:01", "CON"], existing.Contains);

        Assert.Equal(
            [
                Path.Combine(folder, "web_01.rdp"),
                Path.Combine(folder, "db-01 (2).rdp"),
                Path.Combine(folder, "web_01 (2).rdp"),
                Path.Combine(folder, "CON_.rdp"),
            ],
            paths);
    }

    [Fact]
    public void RecentView_ShowsTenMostRecent_SkipsDeleted()
    {
        var app = TestApp.WithSample();
        var extra = new List<Guid>();
        for (var i = 0; i < 9; i++)
        {
            extra.Add(app.Catalog.AddConnection(new ConnectionNode { Id = Guid.NewGuid(), Name = $"extra-{i}", Host = "rv-smoke.invalid" }).Id);
        }

        // Oldest first: jump-host, the extras, web-01, test-vm (in 실험실), a deleted id, db-01 last (the most recent).
        // The settings keep the ten most recent ids (jump-host and the first extras drop out).
        foreach (var id in (Guid[])[TestApp.JumpHost, .. extra, TestApp.Web01, TestApp.TestVm, Guid.NewGuid(), TestApp.Db01])
        {
            app.Settings.AddRecentConnection(id);
        }

        var list = app.CreateList();
        list.Mode = ConnectionListMode.Recent;

        var items = list.Items.Cast<ConnectionItemViewModel>().ToList();
        Assert.Equal(["db-01", "test-vm", "web-01", "extra-8", "extra-7", "extra-6", "extra-5", "extra-4", "extra-3"], items.Select(item => item.Name));
        Assert.Equal("운영", items[0].FolderPath);
        Assert.Equal("개발 / 실험실", items[1].FolderPath);
        Assert.Null(items[3].FolderPath);
        Assert.Equal(string.Format(Strings.ConnectionList_RecentSummary, 9), list.FooterNote);
        Assert.False(list.CanMove(TestApp.Db01, TestApp.Web01, DropPosition.Before));
        Assert.False(list.HasNoRecent);
    }

    [Fact]
    public void RecentView_Empty_ShowsTheHint_AndSearchFiltersIt()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();

        list.Mode = ConnectionListMode.Recent;
        Assert.Empty(list.Items);
        Assert.True(list.HasNoRecent);

        app.Settings.AddRecentConnection(TestApp.Web01);
        app.Settings.AddRecentConnection(TestApp.Db01);
        Assert.Equal(["db-01", "web-01"], list.Items.Select(item => item.Name)); // Follows the recent list.

        list.SearchText = "web";
        Assert.Equal(["web-01"], list.Items.Select(item => item.Name));
        Assert.Equal(TestApp.Web01, list.SelectedItem?.Id);

        list.Mode = ConnectionListMode.All;
        Assert.Equal("운영", list.Items[0].Name);
    }

    [Fact]
    public async Task RecentView_NewNodeElsewhere_SwitchesToTheTreeToShowIt()
    {
        var app = TestApp.WithSample();
        app.Settings.AddRecentConnection(TestApp.Web01);
        var list = app.CreateList();
        list.Mode = ConnectionListMode.Recent;
        list.SelectOnly(Item(list, TestApp.Web01));

        await list.DuplicateCommand.ExecuteAsync(null);

        Assert.Equal(ConnectionListMode.All, list.Mode);
        Assert.Equal("web-01 (복사본)", list.SelectedItem?.Name);
    }

    [Fact]
    public async Task Delete_SeveralRows_ConfirmsOnceAndDeletesTheTopMostNodes()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();
        list.SelectOnly(Item(list, TestApp.Db01));
        list.ToggleSelection(Item(list, TestApp.Development));
        list.ToggleSelection(Item(list, TestApp.TestVm)); // Inside 개발: goes with it.

        await list.DeleteCommand.ExecuteAsync(null);

        var (title, message) = Assert.Single(app.Dialogs.Confirms);
        Assert.Equal(Strings.ConnectionList_DeleteManyTitle, title);
        Assert.Equal(
            string.Format(Strings.ConnectionList_DeleteManyMessage, 2) + " " + string.Format(Strings.ConnectionList_DeleteManyBelow, 3),
            message);
        Assert.Null(app.Catalog.Find(TestApp.Db01));
        Assert.Null(app.Catalog.Find(TestApp.Development));
        Assert.Null(app.Catalog.Find(TestApp.TestVm));
        Assert.NotNull(app.Catalog.Find(TestApp.Web01));
        Assert.Equal(TestApp.JumpHost, list.SelectedItem?.Id);
        Assert.Equal(1, app.Store.SaveCount);
    }

    [Fact]
    public async Task EditFolder_Connection_OpensTheFolderItIsIn()
    {
        var app = TestApp.WithSample();
        FolderEditorViewModel? editor = null;
        app.Dialogs.Factory = type => type == typeof(FolderEditorViewModel) ? editor = app.CreateFolderEditor() : null;
        var list = app.CreateList();

        list.SelectOnly(Item(list, TestApp.JumpHost));
        Assert.False(list.EditFolderCommand.CanExecute(null)); // Top level: no folder.

        list.SelectOnly(Item(list, TestApp.TestVm));
        await list.EditFolderCommand.ExecuteAsync(null);

        Assert.NotNull(editor);
        Assert.Equal("실험실", editor.Name);
    }

    [Fact]
    public async Task Import_FromTheMoreMenu_OpensTheSourceStep_AndSelectsWhatWasImported()
    {
        var app = TestApp.WithSample();
        app.UseRealModals();
        app.MremoteNg.Session.Plan = ImportSamples.MremoteNgPlan();
        ImportViewModel? import = null;
        app.Dialogs.OnShowAsync = async (modal, _) =>
        {
            import = (ImportViewModel)modal!;
            Assert.Equal(ImportStep.Source, import.Step);
            app.Files.Answer(@"C:\rv-test\confCons.xml");
            await import.ChooseMremoteNgCommand.ExecuteAsync(null);
            await import.PrimaryCommand.ExecuteAsync(null); // 가져오기
            return true;
        };
        var list = app.CreateList();

        await list.ImportCommand.ExecuteAsync(null);

        Assert.Equal(ImportStep.Done, import?.Step);
        var folder = Assert.IsType<FolderNode>(app.Catalog.GetChildren(null).Last());
        Assert.Equal(Strings.Import_FolderMremoteNg, folder.Name);
        Assert.Equal(folder.Id, list.SelectedItem?.Id);
    }

    [Fact]
    public async Task ImportMremoteNg_FirstRun_PicksTheFileThenOpensTheModal()
    {
        var app = new TestApp();
        app.UseRealModals();
        ImportViewModel? import = null;
        app.Dialogs.OnShowAsync = async (modal, _) =>
        {
            import = (ImportViewModel)modal!;
            await import.Pending;
            return false;
        };
        var list = app.CreateList();
        Assert.True(list.CanOfferImport);

        await list.ImportMremoteNgCommand.ExecuteAsync(null);
        Assert.Null(import); // Cancelled dialog: nothing opens.

        app.Files.Answer(@"C:\rv-test\confCons.xml");
        await list.ImportMremoteNgCommand.ExecuteAsync(null);

        Assert.Equal([@"C:\rv-test\confCons.xml"], app.MremoteNg.Opened);
        Assert.Equal(ImportStep.Preview, import?.Step);
        Assert.False(import!.ToNewFolder); // An empty list takes the import at the top level (D4).
    }

    [Fact]
    public void BatchNotice_FollowsThePendingCount_AndStopDropsTheRest()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();
        var changed = new List<string?>();
        list.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.False(list.IsBatchRunning);
        Assert.False(list.StopBatchCommand.CanExecute(null));

        // A batch started elsewhere (an earlier list) is still opening: the notice counts down with every turn.
        app.Workspace.SetPending(3);
        Assert.True(list.IsBatchRunning);
        Assert.Equal(string.Format(Strings.ConnectionList_BatchRunning, 3), list.BatchNotice);
        Assert.True(list.StopBatchCommand.CanExecute(null));
        Assert.Contains(nameof(ConnectionListViewModel.BatchNotice), changed);
        app.Workspace.SetPending(2);
        Assert.Equal(string.Format(Strings.ConnectionList_BatchRunning, 2), list.BatchNotice);

        // [중지]: the rest is dropped, the footer says how many, the list stays open.
        list.StopBatchCommand.Execute(null);

        Assert.Equal(1, app.Workspace.Cancels);
        Assert.False(list.IsBatchRunning);
        Assert.False(list.StopBatchCommand.CanExecute(null));
        Assert.Equal(string.Format(Strings.ConnectionList_BatchStopped, 2), list.FooterNote);
        Assert.True(list.IsFooterNoteSuccess);
        Assert.False(list.Result);

        // The next selection brings the summary back.
        list.SelectOnly(Item(list, TestApp.Web01));
        Assert.Equal(string.Format(Strings.ConnectionList_Summary, 6), list.FooterNote);
        Assert.False(list.IsFooterNoteSuccess);
    }

    [Fact]
    public void BatchNotice_ClosedList_StopsListening()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();
        var changed = 0;
        list.PropertyChanged += (_, _) => changed++;

        list.OnClosed();
        app.Workspace.SetPending(4);

        Assert.Equal(0, changed);
    }

    [Fact]
    public async Task Connect_SeveralRows_KeepsOpeningAfterTheListClosed_OneSecondApartInTreeOrder()
    {
        var app = TestApp.WithSample();
        var list = new ConnectionListViewModel(app.CatalogService, app.Sessions, app.Dialogs, app.Settings, app.Files, app.RdpFiles);
        list.SelectOnly(Item(list, TestApp.JumpHost));
        list.ToggleSelection(Item(list, TestApp.Lab)); // A folder: test-vm.
        list.ToggleSelection(Item(list, TestApp.Db01));
        var start = app.Time.Now;

        await list.PrimaryCommand.ExecuteAsync(null);
        Assert.True(list.Result); // The modal closes at once…
        list.OnClosed();
        Assert.Equal(["db-01"], app.Factory.Created.Select(created => created.DisplayName));
        Assert.Equal(2, app.Sessions.PendingBatchCount);

        // …and the workspace opens the rest one interval apart.
        var openedAt = new List<DateTimeOffset>();
        app.Sessions.SessionsChanged += (_, _) =>
        {
            if (app.Factory.Created.Count > openedAt.Count + 1)
            {
                openedAt.Add(app.Time.Now);
            }
        };
        app.Time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(["db-01", "test-vm", "jump-host"], app.Factory.Created.Select(created => created.DisplayName));
        Assert.Equal([start + Interval, start + Interval + Interval], openedAt);
        Assert.Equal(0, app.Sessions.PendingBatchCount);
    }

    [Fact]
    public async Task StopBatch_FromTheReopenedList_OpensNoMore()
    {
        var app = TestApp.WithSample();
        var first = new ConnectionListViewModel(app.CatalogService, app.Sessions, app.Dialogs, app.Settings, app.Files, app.RdpFiles);
        first.SelectOnly(Item(first, TestApp.Operations)); // web-01, db-01, file-01.
        await first.PrimaryCommand.ExecuteAsync(null);
        first.OnClosed();
        app.Time.Advance(Interval);
        Assert.Equal(2, app.Factory.Created.Count);

        // The list opened again during the batch shows it, and [중지] drops the last one.
        var again = new ConnectionListViewModel(app.CatalogService, app.Sessions, app.Dialogs, app.Settings, app.Files, app.RdpFiles);
        Assert.True(again.IsBatchRunning);
        Assert.Equal(string.Format(Strings.ConnectionList_BatchRunning, 1), again.BatchNotice);
        again.StopBatchCommand.Execute(null);
        app.Time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(["web-01", "db-01"], app.Factory.Created.Select(created => created.DisplayName));
        Assert.False(again.IsBatchRunning);
        Assert.Equal(string.Format(Strings.ConnectionList_BatchStopped, 1), again.FooterNote);
        Assert.Equal(0, app.Time.PendingTimers);
    }

    [Fact]
    public void ReadOnly_AfterAFailedReload_TurnsTheChangesOff_ButKeepsConnectExportAndStop()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();
        list.SelectOnly(Item(list, TestApp.Web01));
        app.Workspace.SetPending(2);
        Assert.True(list.DuplicateCommand.CanExecute(null));
        var asked = new HashSet<string>();
        list.DuplicateCommand.CanExecuteChanged += (_, _) => asked.Add("Duplicate");
        list.EditFolderCommand.CanExecuteChanged += (_, _) => asked.Add("EditFolder");
        list.ExportRdpCommand.CanExecuteChanged += (_, _) => asked.Add("ExportRdp");
        list.StopBatchCommand.CanExecuteChanged += (_, _) => asked.Add("StopBatch");

        // The file cannot be read again (a restore whose reload failed): the nodes stay shown, read-only.
        app.Store.LoadFailure = new Core.Abstractions.DataStoreException("broken");
        app.CatalogService.Load();

        Assert.True(list.IsReadOnly);
        Assert.Equal(["Duplicate", "EditFolder", "ExportRdp", "StopBatch"], asked.Order(StringComparer.Ordinal));
        Assert.False(list.DuplicateCommand.CanExecute(null));
        Assert.False(list.EditFolderCommand.CanExecute(null));
        Assert.False(list.NewConnectionCommand.CanExecute(null));
        Assert.False(list.RenameCommand.CanExecute(null));
        Assert.False(list.DeleteCommand.CanExecute(null));
        Assert.False(list.ImportCommand.CanExecute(null));
        Assert.True(list.PrimaryCommand.CanExecute(null)); // Connecting does not write the file…
        Assert.True(list.ExportRdpCommand.CanExecute(null)); // …nor does the export…
        Assert.True(list.StopBatchCommand.CanExecute(null)); // …nor stopping a batch.
    }

    [Fact]
    public void ReadOnly_TurnsTheNewCommandsOff()
    {
        var app = new TestApp(loadFailure: new Core.Abstractions.DataStoreException("broken"));
        var list = app.CreateList();

        Assert.False(list.DuplicateCommand.CanExecute(null));
        Assert.False(list.EditFolderCommand.CanExecute(null));
        Assert.False(list.ImportCommand.CanExecute(null));
        Assert.False(list.ImportMremoteNgCommand.CanExecute(null));
        Assert.False(list.CanOfferImport);
    }

    [Fact]
    public void Rebuild_KeepsASelectionOfSeveralRows()
    {
        var app = TestApp.WithSample();
        var list = app.CreateList();
        list.SelectOnly(Item(list, TestApp.Web01));
        list.ToggleSelection(Item(list, TestApp.JumpHost));

        app.Catalog.Update(app.Catalog.Find(TestApp.Db01)! with { Name = "db-02" });

        Assert.Equal([TestApp.Web01, TestApp.JumpHost], Selected(list));
        Assert.True(Item(list, TestApp.JumpHost).IsMarked);
        Assert.Equal(TestApp.JumpHost, list.SelectedItem?.Id);
    }
}
