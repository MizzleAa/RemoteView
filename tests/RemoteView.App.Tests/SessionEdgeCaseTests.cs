using RemoteView.App.Resources;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// Status screen and tab text for the states the first pass did not cover (MVP test pass, step 5): auto-reconnect
/// (SS-05, RD-B06), disconnecting, connected-time boundaries, user names as Windows shows them, Windows text on a
/// normal ending (SS-04), and a closed session that no longer forwards anything.
/// </summary>
public sealed class SessionViewModelStateTests
{
    [Fact]
    public void Reconnecting_KeepsTheRemoteDesktopAndShowsTheReconnectingState()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        var session = app.Sessions.Sessions[0];
        var rdp = app.Rdp(session);
        rdp.BecomeConnected(app.Time.Now, (1920, 1080));

        rdp.BeginReconnecting();

        // The ActiveX draws its own reconnect overlay: the host stays visible, no status screen on top (DESIGN-SYSTEM §2.3).
        Assert.Equal(SessionScreen.Remote, session.Screen);
        Assert.True(session.ShowsRemote);
        Assert.False(session.IsEnded);
        Assert.False(session.CanCancel);
        Assert.False(session.IsConnected);
        Assert.Equal(Strings.SessionState_Reconnecting, session.StateText);
        Assert.Contains(string.Format(Strings.SessionInfo_StateLine, Strings.SessionState_Reconnecting), session.ToolTip, StringComparison.Ordinal);

        // SS-03: the connection list shows the same state; full screen waits for the connection.
        Assert.Equal(SessionState.Reconnecting, app.Sessions.GetState(TestApp.Web01));
        Assert.False(app.Sessions.CanToggleFullScreen);

        rdp.BecomeConnected(app.Time.Now, (1920, 1080));

        Assert.True(session.IsConnected);
        Assert.True(app.Sessions.CanToggleFullScreen);
    }

    [Fact]
    public void Disconnecting_ShowsTheProgressScreenWithoutCancel()
    {
        var app = new TestApp().With(out var session);
        var rdp = app.Rdp(session);
        rdp.BecomeConnected(app.Time.Now);

        rdp.BeginDisconnecting();

        Assert.Equal(SessionScreen.Progress, session.Screen);
        Assert.False(session.ShowsRemote);
        Assert.Equal(Strings.Session_Disconnecting, session.StatusTitle);
        Assert.False(session.CanCancel);
        Assert.False(session.IsEnded);
    }

    [Theory]
    [InlineData(0, "0분")]
    [InlineData(59, "59분")]
    [InlineData(60, "1시간 0분")]
    [InlineData(61, "1시간 1분")]
    [InlineData(-5, "0분")] // The clock moved back (sync, time zone): never a negative duration.
    public void ConnectedForText_MinutesThenHoursAndMinutes(int minutes, string expected)
    {
        var app = new TestApp().With(out var session);
        app.Rdp(session).BecomeConnected(app.Time.Now);

        app.Time.Now += TimeSpan.FromMinutes(minutes);
        session.RefreshTimes();

        Assert.Equal(expected, session.ConnectedForText);
    }

    [Theory]
    [InlineData(@"CONTOSO\admin", "OTHER", @"CONTOSO\admin")]
    [InlineData("admin@contoso.test", "CONTOSO", "admin@contoso.test")]
    [InlineData("  admin  ", "  ", "admin")]
    [InlineData("admin", " CONTOSO ", @"CONTOSO\admin")]
    [InlineData("   ", "CONTOSO", null)]
    public void UserName_IsShownTheWayWindowsUsesIt(string user, string domain, string? expected)
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick() with
        {
            Credentials = new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = user, Domain = domain },
        });

        Assert.Equal(expected, app.Sessions.Sessions[0].UserName);
    }

    [Fact]
    public void NormalEnding_WithWindowsText_ShowsTheTextButNoErrorCode()
    {
        var app = new TestApp().With(out var session);

        app.Rdp(session).End(DisconnectKind.Server, "원격 컴퓨터에서 로그오프되었습니다.");

        Assert.Equal(SessionScreen.Disconnected, session.Screen);
        Assert.Equal(Strings.Session_Ended_Server, session.StatusTitle);
        Assert.Equal("원격 컴퓨터에서 로그오프되었습니다.", session.StatusDetail);
        Assert.Null(session.StatusCode);
    }

    [Fact]
    public async Task ClosedSession_NoLongerForwardsViewEventsToTheRdpSession()
    {
        var app = new TestApp().With(out var session);
        var rdp = app.Rdp(session);

        await app.Sessions.CloseAsync(session);

        // Late SizeChanged / Loaded / focus calls from a view that is being torn down.
        session.Start();
        session.UpdateDisplay(1600, 900, 100);
        session.Focus();
        rdp.BecomeConnected(app.Time.Now); // A late event from the released session changes nothing either.

        Assert.Equal(["CloseAsync", "Dispose"], rdp.Calls);
        Assert.Empty(rdp.Displays);
        Assert.Equal(SessionState.Idle, session.State);
    }
}

/// <summary>
/// Workspace corner cases: editing a connected session keeps it connected (LY-04), a saved connection reopened while its
/// tab is closing, closing twice or with a failing session (SS-11), title numbering, focus after closing a tab (SH-02),
/// and actions on a closing session.
/// </summary>
public sealed class SessionWorkspaceEdgeTests
{
    [Fact]
    public async Task EditAsync_ConnectedSession_SavesWithoutTouchingTheConnection()
    {
        var app = TestApp.WithSample();
        app.Dialogs.Factory = type => type == typeof(ConnectionEditorViewModel) ? app.CreateEditor() : null;
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            var editor = (ConnectionEditorViewModel)viewModel!;
            editor.Host = "10.0.0.13";
            editor.PrimaryCommand.ExecuteAsync(null).GetAwaiter().GetResult();
            return editor.Result;
        };
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Db01));
        var session = app.Sessions.Sessions[0];
        var rdp = app.Rdp(session);
        session.Start();
        rdp.BecomeConnected(app.Time.Now);

        await app.Sessions.RunAsync(session, SessionAction.Edit);

        // Saved, but the running connection is left alone: the new settings wait for the next [다시 연결].
        Assert.Equal("10.0.0.13", ((ConnectionNode)app.Catalog.Find(TestApp.Db01)!).Host);
        Assert.Same(session, Assert.Single(app.Sessions.Sessions));
        Assert.Single(app.Factory.Created);
        Assert.Equal(["Connect"], rdp.Calls);
        Assert.True(session.HasNewSettings);
        Assert.True(session.IsConnected);
    }

    [Fact]
    public async Task Open_SavedConnectionWhileItsTabIsClosing_OpensAFreshSession()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        var closing = app.Sessions.Sessions[0];
        var disconnected = new TaskCompletionSource();
        app.Rdp(closing).CloseResult = disconnected.Task;
        var close = app.Sessions.CloseAsync(closing);

        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));

        var fresh = app.Sessions.ActiveSession!;
        Assert.NotSame(closing, fresh);
        Assert.Equal("web-01", fresh.Title); // A closing tab does not hold on to the name.
        Assert.Same(fresh, app.Sessions.FindByConnection(TestApp.Web01));
        Assert.Equal(2, app.Factory.Created.Count);

        disconnected.SetResult();
        await close;

        Assert.Same(fresh, Assert.Single(app.Sessions.Sessions));
        Assert.True(app.Rdp(closing).IsDisposed);
        Assert.False(app.Rdp(fresh).IsDisposed);
        Assert.Equal(SessionState.Idle, app.Sessions.GetState(TestApp.Web01));
    }

    [Fact]
    public async Task CloseAsync_CalledAgainWhileClosing_ClosesOnce()
    {
        var app = new TestApp().With(out var session);
        var rdp = app.Rdp(session);
        var disconnected = new TaskCompletionSource();
        rdp.CloseResult = disconnected.Task;

        var first = app.Sessions.CloseAsync(session);
        var second = app.Sessions.CloseAsync(session); // Middle click again, Ctrl+W, [닫기]…

        // The second request is the running close (awaiting it means "closed"), not a second CloseAsync.
        Assert.Same(first, second);
        Assert.False(first.IsCompleted);
        Assert.Equal(["CloseAsync"], rdp.Calls);
        disconnected.SetResult();
        await first;

        Assert.Equal(["CloseAsync", "Dispose"], rdp.Calls);
        Assert.Equal([session.Id], app.Views.Released);
    }

    [Fact]
    public async Task CloseAllAsync_ASessionFailsToClose_StillReleasesAndDisposesEverySession()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        app.Rdp(app.Sessions.Sessions[0]).CloseResult = Task.FromException(new InvalidOperationException("The session was closed."));

        await app.Sessions.CloseAllAsync();

        Assert.All(app.Factory.Created, rdp => Assert.True(rdp.IsDisposed));
        Assert.Equal(2, app.Views.Released.Count);
        Assert.Empty(app.Sessions.Sessions);
        Assert.False(app.Sessions.HasSessions);
    }

    [Fact]
    public void Open_SameHostInAnotherCase_GetsANumberedTitle()
    {
        var app = new TestApp();

        app.Sessions.Open(app.Quick("RV-SMOKE.invalid"));
        app.Sessions.Open(app.Quick("rv-smoke.invalid"));

        Assert.Equal(["RV-SMOKE.invalid", "rv-smoke.invalid (2)"], app.Sessions.Sessions.Select(session => session.Title));
    }

    [Fact]
    public async Task ClosingTheShownTab_RequestsFocusForTheNextOne_ClosingAHiddenTabDoesNot()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        app.Sessions.Open(app.Quick("c.invalid"));
        var focus = 0;
        app.Sessions.FocusRequested += (_, _) => focus++;

        await app.Sessions.CloseAsync(app.Sessions.Sessions[0]); // a: a hidden tab
        Assert.Equal(0, focus);
        Assert.Equal("c.invalid", app.Sessions.ActiveSession?.Title);

        await app.Sessions.CloseActiveAsync(); // c: the shown tab → b is shown and focused (SH-02)
        Assert.Equal(1, focus);
        Assert.Equal("b.invalid", app.Sessions.ActiveSession?.Title);
    }

    [Fact]
    public void ToggleFullScreen_TheActiveSessionIsClosing_DoesNothing()
    {
        var app = new TestApp().With(out var session);
        var rdp = app.Rdp(session);
        rdp.BecomeConnected(app.Time.Now);
        rdp.CloseResult = new TaskCompletionSource().Task;
        _ = app.Sessions.CloseAsync(session);

        Assert.False(app.Sessions.CanToggleFullScreen);
        app.Sessions.ToggleFullScreen();

        Assert.Equal(["CloseAsync"], rdp.Calls);
    }

    [Fact]
    public async Task RunAsync_MoveWithoutAValidPane_AndActionsOnAClosingSession_DoNothing()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        app.Sessions.ApplyPreset(LayoutPreset.Columns2);
        var session = app.Sessions.ActiveSession!;
        var rdp = app.Rdp(session);
        rdp.BecomeConnected(app.Time.Now);
        var before = Layout(app);

        await app.Sessions.RunAsync(session, SessionAction.Move);
        await app.Sessions.RunAsync(session, SessionAction.Move, Guid.NewGuid());
        Assert.Equal(before, Layout(app));

        rdp.CloseResult = new TaskCompletionSource().Task;
        _ = app.Sessions.CloseAsync(session);
        await app.Sessions.RunAsync(session, SessionAction.SendCtrlAltDel);
        await app.Sessions.RunAsync(session, SessionAction.Reconnect);
        await app.Sessions.RunAsync(session, SessionAction.FullScreen);
        await app.Sessions.RunAsync(session, SessionAction.Move, app.Sessions.Panes[1].Id);

        Assert.Equal(["CloseAsync"], rdp.Calls);
        Assert.Equal(before, Layout(app));
    }

    [Fact]
    public async Task SessionActions_EmptyActivePane_OpensNothingAndTheTitleHasNoSession()
    {
        var app = new TestApp();
        var shell = app.CreateShell();
        app.Sessions.Open(app.Quick());
        app.Sessions.ApplyPreset(LayoutPreset.Columns2); // [s] []
        app.Sessions.Panes[1].Activate();               // The user clicked the empty pane.

        await shell.OpenSessionActionsCommand.ExecuteAsync(null);

        Assert.Empty(app.Dialogs.Requested);
        Assert.Null(app.Sessions.ActiveSession);
        Assert.Equal(Strings.App_Title, shell.Title);
        Assert.False(shell.FullScreen.Command.CanExecute(null));
    }

    private static string Layout(TestApp app) =>
        string.Join(" | ", app.Sessions.Panes.Select(pane => string.Join(",", pane.Sessions.Select(session => session.Title))));
}
