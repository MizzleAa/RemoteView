using RemoteView.App.Resources;
using RemoteView.App.ViewModels;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.App.ViewModels.Modals.List;

namespace RemoteView.App.Tests;

public sealed class ShellViewModelTests
{
    private static ShellViewModel Shell(TestApp app) => app.CreateShell();

    [Fact]
    public void Sidebar_HasTheSevenButtonsInOrderWithShortcutTooltips()
    {
        var shell = Shell(new TestApp());

        Assert.Equal(
            ["Sidebar.Connections", "Sidebar.NewConnection", "Sidebar.QuickConnect", "Sidebar.Layout", "Sidebar.SessionActions", "Sidebar.FullScreen", "Sidebar.Settings"],
            shell.SidebarItems.Select(item => item.AutomationId));
        Assert.Equal("연결 목록 (Ctrl+K)", shell.Connections.ToolTip);
        Assert.Equal(string.Format(Strings.Sidebar_ToolTipFormat, Strings.Sidebar_FullScreen, "F11"), shell.FullScreen.ToolTip);
    }

    [Fact]
    public void SessionButtons_NoSessions_AreDisabled()
    {
        var shell = Shell(new TestApp());

        Assert.False(shell.SessionActions.Command.CanExecute(null));
        Assert.False(shell.FullScreen.Command.CanExecute(null));
        Assert.True(shell.Connections.Command.CanExecute(null));
        Assert.True(shell.Layout.Command.CanExecute(null));
        Assert.True(shell.Settings.Command.CanExecute(null));
        Assert.True(shell.ShowEmptyState);
    }

    [Fact]
    public void SessionButtons_SessionOpened_BecomeEnabledAndHideTheEmptyState()
    {
        var app = new TestApp();
        var shell = Shell(app);
        var changed = 0;
        shell.SessionActions.Command.CanExecuteChanged += (_, _) => changed++;

        app.Sessions.Open(app.Quick());

        Assert.True(shell.HasSessions);
        Assert.True(shell.SessionActions.Command.CanExecute(null));
        Assert.False(shell.ShowEmptyState);
        Assert.True(changed > 0);

        // Full screen needs a connected session (the ActiveX ignores it otherwise).
        Assert.False(shell.FullScreen.Command.CanExecute(null));
        app.Rdp(app.Sessions.Sessions[0]).BecomeConnected(app.Time.Now);
        Assert.True(shell.FullScreen.Command.CanExecute(null));
    }

    [Fact]
    public async Task Title_FollowsTheActiveSession()
    {
        var app = new TestApp();
        var shell = Shell(app);
        Assert.Equal("RemoteView", shell.Title);

        app.Sessions.Open(app.Quick());
        app.Sessions.Open(app.Quick());
        Assert.Equal("RemoteView — rv-smoke.invalid (2)", shell.Title);

        app.Sessions.ActivateNext(forward: true);
        Assert.Equal("RemoteView — rv-smoke.invalid", shell.Title);

        await app.Sessions.CloseAllAsync();
        Assert.Equal("RemoteView", shell.Title);
    }

    [Fact]
    public async Task TabShortcuts_SwitchAndCloseTheActiveTab()
    {
        var app = new TestApp();
        var shell = Shell(app);
        Assert.False(shell.NextTabCommand.CanExecute(null));
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));

        shell.NextTabCommand.Execute(null);
        Assert.Equal("a.invalid", app.Sessions.ActiveSession?.Title);
        shell.PreviousTabCommand.Execute(null);
        Assert.Equal("b.invalid", app.Sessions.ActiveSession?.Title);

        await shell.CloseTabCommand.ExecuteAsync(null);
        Assert.Equal(["a.invalid"], app.Sessions.Sessions.Select(session => session.Title));
    }

    [Fact]
    public async Task ConfirmExit_WithoutSessions_ExitsWithoutAsking()
    {
        var app = new TestApp();
        var shell = Shell(app);

        Assert.True(await shell.ConfirmExitAsync());
        Assert.Empty(app.Dialogs.Confirms);
    }

    [Fact]
    public async Task ConfirmExit_WithSessions_AsksWithTheCountThenClosesThemAll()
    {
        var app = new TestApp();
        var shell = Shell(app);
        app.Sessions.Open(app.Quick());
        app.Sessions.Open(app.Quick());

        Assert.True(await shell.ConfirmExitAsync());

        Assert.Equal(("RemoteView 종료", "활성 세션 2개를 닫고 종료할까요?"), Assert.Single(app.Dialogs.Confirms));
        Assert.Empty(app.Sessions.Sessions);
        Assert.All(app.Factory.Created, rdp => Assert.Equal(["CloseAsync", "Dispose"], rdp.Calls));
    }

    [Fact]
    public async Task ConfirmExit_Declined_KeepsTheSessions()
    {
        var app = new TestApp();
        var shell = Shell(app);
        app.Sessions.Open(app.Quick());
        app.Dialogs.ConfirmResult = false;

        Assert.False(await shell.ConfirmExitAsync());

        Assert.Single(app.Sessions.Sessions);
        Assert.Empty(app.Factory.Created[0].Calls);
    }

    [Fact]
    public async Task SessionActions_TheChosenActionRunsAfterTheModalClosed()
    {
        var app = new TestApp();
        var shell = Shell(app);
        app.Sessions.Open(app.Quick());
        var rdp = app.Rdp(app.Sessions.Sessions[0]);
        rdp.BecomeConnected(app.Time.Now);
        string[]? callsWhileOpen = null;
        app.Dialogs.Factory = type => type == typeof(SessionActionsViewModel) ? new SessionActionsViewModel(app.Sessions, app.CatalogService) : null;
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            var actions = (SessionActionsViewModel)viewModel!;
            Assert.Same(app.Sessions.ActiveSession, actions.Session);
            actions.SendCtrlAltDelCommand.Execute(null);
            callsWhileOpen = [.. rdp.Calls];
            return actions.Result;
        };

        await shell.OpenSessionActionsCommand.ExecuteAsync(null);

        Assert.Empty(callsWhileOpen!);
        Assert.Equal(["SendCtrlAltDel"], rdp.Calls);
        Assert.Null(shell.ActiveItem);
    }

    [Fact]
    public async Task OpenConnections_WhileItsModalIsOpen_MarksOnlyThatButtonActive()
    {
        var app = new TestApp();
        var shell = Shell(app);
        bool[]? activeWhileOpen = null;
        app.Dialogs.OnShow = (_, _) =>
        {
            activeWhileOpen = [.. shell.SidebarItems.Select(item => item.IsActive)];
            return false;
        };

        await ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)shell.Connections.Command).ExecuteAsync(null);

        Assert.NotNull(activeWhileOpen);
        Assert.Equal([true, false, false, false, false, false, false], activeWhileOpen);
        Assert.All(shell.SidebarItems, item => Assert.False(item.IsActive));
        Assert.Null(shell.ActiveItem);
        Assert.Equal([typeof(ConnectionListViewModel)], app.Dialogs.Requested);
    }

    [Fact]
    public async Task SidebarCommands_OpenTheirModals()
    {
        var app = new TestApp();
        var shell = Shell(app);

        await shell.NewConnectionCommand.ExecuteAsync(null);
        await shell.QuickConnectCommand.ExecuteAsync(null);
        await shell.OpenSettingsCommand.ExecuteAsync(null);
        await shell.OpenLayoutCommand.ExecuteAsync(null);

        Assert.Equal(
            [typeof(ConnectionEditorViewModel), typeof(QuickConnectViewModel), typeof(SettingsViewModel), typeof(LayoutViewModel)],
            app.Dialogs.Requested);
    }

    [Fact]
    public async Task SidebarCommand_WhileAModalIsOpen_IsIgnored()
    {
        var app = new TestApp();
        app.Dialogs.IsModalOpen = true;
        var shell = Shell(app);

        await shell.OpenConnectionsCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Requested);
        Assert.Null(shell.ActiveItem);
    }

    [Fact]
    public void NewConnection_ReadOnlyCatalog_IsDisabled()
    {
        var app = new TestApp(loadFailure: new Core.Abstractions.DataStoreException("broken"));

        var shell = Shell(app);

        Assert.False(shell.NewConnection.Command.CanExecute(null));
        Assert.True(shell.QuickConnect.Command.CanExecute(null));
    }

    [Fact]
    public void RecentConnections_ShowUpToFiveExistingConnectionsInOrder()
    {
        var app = TestApp.WithSample();
        foreach (var id in new[] { TestApp.TestVm, Guid.NewGuid(), TestApp.JumpHost, TestApp.Files01, TestApp.Build01, TestApp.Db01, TestApp.Web01 })
        {
            app.Settings.AddRecentConnection(id);
        }

        var shell = Shell(app);

        Assert.Equal(["web-01", "db-01", "build-01", "file-01", "jump-host"], shell.RecentConnections.Select(recent => recent.Name));
        Assert.Equal("10.0.0.12:3390", shell.RecentConnections[1].Address);
        Assert.True(shell.HasRecentConnections);
        Assert.True(shell.HasConnections);
    }

    [Fact]
    public void RecentConnections_DeletedConnection_LeavesTheListAndTheSettings()
    {
        var app = TestApp.WithSample();
        app.Settings.AddRecentConnection(TestApp.Db01);
        app.Settings.AddRecentConnection(TestApp.Web01);
        var shell = Shell(app);

        app.Catalog.Delete(TestApp.Operations);

        Assert.Empty(shell.RecentConnections);
        Assert.False(shell.HasRecentConnections);
        Assert.Empty(app.Settings.Current.RecentConnectionIds);
    }

    [Fact]
    public void OpenRecent_ExistingConnection_OpensItInTheWorkspace()
    {
        var app = TestApp.WithSample();
        app.Settings.AddRecentConnection(TestApp.Db01);
        var shell = Shell(app);

        shell.OpenRecentCommand.Execute(shell.RecentConnections[0]);

        var opened = Assert.Single(app.Sessions.Sessions);
        Assert.Equal(TestApp.Db01, opened.ConnectionId);
        Assert.Equal(3390, opened.Connection.Port);
    }

    [Fact]
    public void HasConnections_FirstRun_IsFalse()
    {
        Assert.False(Shell(new TestApp()).HasConnections);
    }

    /// <summary>GR-01: Google Remote connections are recent connections too; they have no host, so the row says "Google 원격".</summary>
    [Fact]
    public void RecentConnections_GoogleRemote_ShowTheKindAndOpenThroughTheWorkspace()
    {
        var app = TestApp.WithSample();
        var home = app.AddGoogle("집 PC");
        app.Settings.AddRecentConnection(TestApp.Db01);
        app.Settings.AddRecentConnection(home.Id);
        var shell = Shell(app);

        Assert.Equal(["집 PC", "db-01"], shell.RecentConnections.Select(recent => recent.Name));
        Assert.Equal("Google 원격", shell.RecentConnections[0].Address);
        Assert.True(shell.RecentConnections[0].IsGoogleRemote);
        Assert.False(shell.RecentConnections[1].IsGoogleRemote);

        shell.OpenRecentCommand.Execute(shell.RecentConnections[0]);

        var opened = Assert.Single(app.Sessions.Sessions);
        Assert.True(opened.IsGoogleRemote);
        Assert.Equal(home.Id, Assert.Single(app.GoogleFactory.Created).ConnectionId);
    }
}
