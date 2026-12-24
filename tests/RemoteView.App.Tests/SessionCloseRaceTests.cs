using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// The exit after the user confirmed it (review fix m2, SS-11): no misleading warning when every close finished at
/// once, every failed close in the log, the window closes even when closing the sessions fails (or the question cannot
/// be shown), and nothing can be opened from the sidebar, its shortcuts or the empty state while the sessions close.
/// </summary>
public sealed class AppExitTests
{
    [Fact]
    public async Task CloseAllAsync_EveryCloseFinishesAtOnce_LogsNoWarning()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));

        await app.Sessions.CloseAllAsync();

        Assert.Empty(app.Sessions.Sessions);
        Assert.Empty(app.WorkspaceLog.At(LogLevel.Warning));
        Assert.Empty(app.WorkspaceLog.At(LogLevel.Error));
    }

    [Fact]
    public async Task CloseAllAsync_SeveralSessionsFailToClose_LogsEveryFailure_AndDisposesThemAll()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var (first, second) = (new TaskCompletionSource(), new TaskCompletionSource());
        app.Rdp(app.Sessions.Sessions[0]).CloseResult = first.Task;
        app.Rdp(app.Sessions.Sessions[1]).CloseResult = second.Task;

        var exit = app.Sessions.CloseAllAsync();
        first.SetException(new TimeoutException("a did not disconnect"));
        second.SetException(new COMException("b: RPC_E_DISCONNECTED"));
        await exit;

        // Awaiting Task.WhenAll rethrows only the first failure; both are in the log.
        Assert.Equal(
            ["a did not disconnect", "b: RPC_E_DISCONNECTED"],
            app.WorkspaceLog.At(LogLevel.Error).Select(entry => entry.Exception?.Message).Order(StringComparer.Ordinal));
        Assert.All(app.Factory.Created, rdp => Assert.True(rdp.IsDisposed));
        Assert.Empty(app.Sessions.Sessions);
        Assert.Empty(app.WorkspaceLog.At(LogLevel.Warning));
    }

    [Fact]
    public async Task ConfirmExit_ClosingTheSessionsFails_LogsIt_AndStillExits()
    {
        var app = new TestApp();
        var shell = app.CreateShell();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];
        // Releasing the view fails while the sessions close (subscriber failures are isolated, so this is the
        // failure left to simulate).
        app.Views.OnRelease = _ => throw new InvalidOperationException("The view failed.");

        // The exit was confirmed: the window closes anyway, the failure is logged, the RDP session is still disposed.
        Assert.True(await shell.ConfirmExitAsync());

        Assert.IsType<InvalidOperationException>(Assert.Single(app.WorkspaceLog.At(LogLevel.Error)).Exception);
        Assert.Equal(["CloseAsync", "Dispose"], app.Rdp(session).Calls);
        Assert.Empty(app.Sessions.Sessions);
    }

    [Fact]
    public async Task CloseAsync_ReleasingTheViewFails_StillDisposesTheRdpSession()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];
        app.Views.OnRelease = _ => throw new InvalidOperationException("The view failed.");

        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Sessions.CloseAsync(session));

        Assert.True(app.Rdp(session).IsDisposed);
        Assert.Empty(app.Sessions.Sessions);
    }

    [Fact]
    public async Task ConfirmExit_TheQuestionCannotBeShown_LogsIt_AndClosesTheSessionsSafely()
    {
        var app = new TestApp();
        var shell = app.CreateShell();
        app.Sessions.Open(app.Quick());
        app.Dialogs.ConfirmFailure = new InvalidOperationException("The modal could not be shown.");

        Assert.True(await shell.ConfirmExitAsync());

        Assert.IsType<InvalidOperationException>(Assert.Single(app.ShellLog.At(LogLevel.Error)).Exception);
        Assert.Equal(["CloseAsync", "Dispose"], app.Factory.Created[0].Calls);
        Assert.Empty(app.Sessions.Sessions);
    }

    [Fact]
    public async Task ExitConfirmed_SidebarAndOpenCommands_AreDisabledWhileTheSessionsClose()
    {
        var app = TestApp.WithSample();
        app.Settings.AddRecentConnection(TestApp.Db01);
        var shell = app.CreateShell();
        app.Sessions.Open(app.Quick());
        var rdp = app.Rdp(app.Sessions.Sessions[0]);
        rdp.BecomeConnected(app.Time.Now);
        var disconnected = new TaskCompletionSource();
        rdp.CloseResult = disconnected.Task;
        var commands = shell.SidebarItems.Select(item => item.Command).Append(shell.OpenRecentCommand).ToList();
        Assert.All(commands, command => Assert.True(command.CanExecute(null)));
        var notified = new List<string>();
        foreach (var item in shell.SidebarItems)
        {
            item.Command.CanExecuteChanged += (_, _) => notified.Add(item.AutomationId);
        }

        var exit = shell.ConfirmExitAsync();

        // The window stays open until the session closed: the sidebar (and its shortcuts) and the recent connections are off.
        Assert.False(exit.IsCompleted);
        Assert.All(commands, command => Assert.False(command.CanExecute(null)));
        Assert.Equal(shell.SidebarItems.Select(item => item.AutomationId), notified.Distinct());

        // Called anyway (a direct call does not check CanExecute): nothing opens.
        await shell.OpenConnectionsCommand.ExecuteAsync(null);
        await shell.QuickConnectCommand.ExecuteAsync(null);
        shell.OpenRecentCommand.Execute(shell.RecentConnections[0]);
        Assert.Empty(app.Dialogs.Requested);
        Assert.Null(shell.ActiveItem);
        Assert.Single(app.Factory.Created);

        disconnected.SetResult();
        Assert.True(await exit);
        Assert.All(commands, command => Assert.False(command.CanExecute(null)));
    }
}

/// <summary>
/// Closing tabs while the app exits (review fix U2, SS-11, QA-18 step 4): every running close is tracked, so the exit
/// waits for tabs that were already closing (a session must never be left undisposed); after the exit was confirmed no
/// session opens; the close-related commands run concurrently, so another tab can be closed (Ctrl+W, session actions)
/// while one still waits for its disconnect. A pending <see cref="FakeRdpSession.CloseResult"/> plays a session that
/// waits for OnDisconnected.
/// </summary>
public sealed class SessionCloseRaceTests
{
    private static ShellViewModel Shell(TestApp app) => app.CreateShell();

    [Fact]
    public async Task CloseAllAsync_WhileATabIsClosing_WaitsForThatClose()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var (a, b) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1]);
        var disconnected = new TaskCompletionSource();
        app.Rdp(a).CloseResult = disconnected.Task;
        var tabClose = app.Sessions.CloseAsync(a); // Middle click on a, then the window's ✕ right away.

        var exit = app.Sessions.CloseAllAsync();

        Assert.False(exit.IsCompleted);
        Assert.True(app.Rdp(b).IsDisposed);
        Assert.False(app.Rdp(a).IsDisposed);
        Assert.Same(a, Assert.Single(app.Sessions.Sessions));
        Assert.Equal(["CloseAsync"], app.Rdp(a).Calls); // Not closed a second time.

        disconnected.SetResult();
        await exit;

        Assert.True(tabClose.IsCompleted);
        Assert.Equal(["CloseAsync", "Dispose"], app.Rdp(a).Calls);
        Assert.Equal([b.Id, a.Id], app.Views.Released);
        Assert.Empty(app.Sessions.Sessions);
        Assert.False(app.Sessions.HasSessions);
    }

    [Fact]
    public async Task CloseAllAsync_WhileASessionIsReplacedWithNewSettings_WaitsForTheOldOne()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Db01));
        var old = app.Sessions.Sessions[0];
        app.Rdp(old).Fail(260, DisconnectKind.Network, string.Empty);
        app.Catalog.Update((ConnectionNode)app.Catalog.Find(TestApp.Db01)! with { Host = "db-01.contoso.test" });
        var disconnected = new TaskCompletionSource();
        app.Rdp(old).CloseResult = disconnected.Task;
        app.Sessions.Reconnect(old); // [다시 연결] with new settings: a new session, the old one closes in the background.
        var replacement = app.Sessions.Sessions.Single(session => !session.IsClosing);

        var exit = app.Sessions.CloseAllAsync();

        Assert.False(exit.IsCompleted);
        Assert.True(app.Rdp(replacement).IsDisposed);
        Assert.False(app.Rdp(old).IsDisposed);

        disconnected.SetResult();
        await exit;

        Assert.True(app.Rdp(old).IsDisposed);
        Assert.Empty(app.Sessions.Sessions);
    }

    [Fact]
    public async Task Open_AfterTheExitWasConfirmed_IsIgnored()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Quick());
        var disconnected = new TaskCompletionSource();
        app.Rdp(app.Sessions.Sessions[0]).CloseResult = disconnected.Task;
        var exit = app.Sessions.CloseAllAsync();

        // The window stays open until the sessions are closed: quick connect, the list or a recent connection.
        app.Sessions.Open(app.Quick());
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));

        Assert.True(app.Sessions.IsShuttingDown);
        Assert.Single(app.Factory.Created);
        Assert.Single(app.Sessions.Sessions);
        Assert.Empty(app.Settings.Current.RecentConnectionIds);

        disconnected.SetResult();
        await exit;

        Assert.Empty(app.Sessions.Sessions);
        Assert.Single(app.Factory.Created);
    }

    [Fact]
    public async Task ConfirmExit_OnlyClosingTabsLeft_DoesNotAsk_AndWaitsForTheirDispose()
    {
        var app = new TestApp();
        var shell = Shell(app);
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];
        var rdp = app.Rdp(session);
        var disconnected = new TaskCompletionSource();
        rdp.CloseResult = disconnected.Task;
        _ = app.Sessions.CloseAsync(session);

        var exit = shell.ConfirmExitAsync();

        Assert.Empty(app.Dialogs.Confirms);
        Assert.False(exit.IsCompleted);
        Assert.False(rdp.IsDisposed);

        disconnected.SetResult();

        Assert.True(await exit);
        Assert.True(rdp.IsDisposed);
        Assert.Empty(app.Sessions.Sessions);
    }

    [Fact]
    public async Task ConfirmExit_OpenAndClosingTabs_AsksForTheOpenOnes_AndWaitsForAll()
    {
        var app = new TestApp();
        var shell = Shell(app);
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var disconnected = new TaskCompletionSource();
        app.Rdp(app.Sessions.Sessions[0]).CloseResult = disconnected.Task;
        _ = app.Sessions.CloseAsync(app.Sessions.Sessions[0]);

        var exit = shell.ConfirmExitAsync();

        Assert.Equal("활성 세션 1개를 닫고 종료할까요?", Assert.Single(app.Dialogs.Confirms).Message);
        Assert.False(exit.IsCompleted);
        disconnected.SetResult();
        Assert.True(await exit);
        Assert.All(app.Factory.Created, rdp => Assert.Equal(["CloseAsync", "Dispose"], rdp.Calls));
    }

    [Fact]
    public async Task CtrlW_WhileAnotherTabIsClosing_ClosesTheTabShownNow()
    {
        var app = new TestApp();
        var shell = Shell(app);
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var (a, b) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1]);
        var disconnected = new TaskCompletionSource();
        app.Rdp(b).CloseResult = disconnected.Task;

        var first = shell.CloseTabCommand.ExecuteAsync(null); // b waits for OnDisconnected.
        app.Sessions.Activate(a);                              // The user shows a …

        Assert.False(first.IsCompleted);
        Assert.True(shell.CloseTabCommand.CanExecute(null));   // … and Ctrl+W still works.
        await shell.CloseTabCommand.ExecuteAsync(null);

        Assert.True(app.Rdp(a).IsDisposed);
        Assert.Same(b, Assert.Single(app.Sessions.Sessions));
        disconnected.SetResult();
        await first;
        Assert.Empty(app.Sessions.Sessions);
    }

    [Fact]
    public async Task SessionActions_WhileAChosenCloseIsRunning_StillOpenForTheNextTab()
    {
        var app = new TestApp();
        var shell = Shell(app);
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var (a, b) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1]);
        var disconnected = new TaskCompletionSource();
        app.Rdp(b).CloseResult = disconnected.Task;
        app.Dialogs.Factory = type => type == typeof(SessionActionsViewModel) ? new SessionActionsViewModel(app.Sessions, app.CatalogService) : null;
        var shownFor = new List<string?>();
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            var actions = (SessionActionsViewModel)viewModel!;
            shownFor.Add(actions.Session?.Title);
            if (ReferenceEquals(actions.Session, b))
            {
                actions.CloseTabCommand.Execute(null); // "탭 닫기" on b: runs after the modal closed and waits.
            }

            return actions.Result;
        };

        var closing = shell.OpenSessionActionsCommand.ExecuteAsync(null);
        Assert.False(closing.IsCompleted);
        Assert.True(b.IsClosing);
        app.Sessions.Activate(a); // The user shows the other tab while b still waits for its disconnect.

        Assert.True(shell.SessionActions.Command.CanExecute(null));
        await shell.OpenSessionActionsCommand.ExecuteAsync(null);

        Assert.Equal(["b.invalid", "a.invalid"], shownFor);
        disconnected.SetResult();
        await closing;
        Assert.Same(a, Assert.Single(app.Sessions.Sessions));
    }
}
