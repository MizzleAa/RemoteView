using RemoteView.App.Resources;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// The logon step (review fix U1, 2026-12-18; DESIGN-SYSTEM §2.3, ARCHITECTURE §5): between OnConnected and
/// OnLoginComplete the session is LoggingOn. The remote logon screen is shown (no NLA, a logon banner or a password
/// change need input there), the tab says "로그온하는 중" with the connecting color, Ctrl+Alt+Del and disconnect are
/// offered, full screen waits for the login.
/// </summary>
public sealed class SessionLoggingOnTests
{
    [Fact]
    public void LoggingOn_ShowsTheRemoteLogonScreen_NotTheConnectingScreen()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        var session = app.Sessions.Sessions[0];
        session.Start();

        app.Rdp(session).BeginLoggingOn();

        Assert.Equal(SessionState.LoggingOn, session.State);
        Assert.Equal(SessionScreen.Remote, session.Screen);
        Assert.True(session.ShowsRemote);
        Assert.False(session.IsEnded);
        Assert.False(session.CanCancel);
        Assert.False(session.IsConnected);
        Assert.Equal(string.Empty, session.StatusTitle);
        Assert.Equal("로그온하는 중", session.StateText);
        Assert.Equal(
            string.Join(Environment.NewLine, "web-01", "호스트: web-01.contoso.test", @"사용자: CONTOSO\admin", "상태: 로그온하는 중"),
            session.ToolTip);

        // SS-03: the connection list shows the state; full screen waits for the login.
        Assert.Equal(SessionState.LoggingOn, app.Sessions.GetState(TestApp.Web01));
        Assert.False(app.Sessions.CanToggleFullScreen);
    }

    [Fact]
    public void EveryState_HasItsOwnText_AndOnlyErrorIsCalledAnError()
    {
        var app = new TestApp().With(out var session);
        var rdp = app.Rdp(session);
        var texts = new Dictionary<SessionState, string>();

        foreach (var state in Enum.GetValues<SessionState>())
        {
            rdp.Enter(state);
            texts[state] = session.StateText;
        }

        // A state added to the contract without a text would fall back to its enum name; the old fallback said "오류".
        Assert.All(texts, pair => Assert.NotEqual(pair.Key.ToString(), pair.Value));
        Assert.Equal(texts.Count, texts.Values.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal([SessionState.Error], texts.Where(pair => pair.Value == Strings.SessionState_Error).Select(pair => pair.Key));
    }

    [Theory]
    [InlineData(SessionState.Idle, SessionScreen.Progress)]
    [InlineData(SessionState.Connecting, SessionScreen.Progress)]
    [InlineData(SessionState.LoggingOn, SessionScreen.Remote)]
    [InlineData(SessionState.Connected, SessionScreen.Remote)]
    [InlineData(SessionState.Reconnecting, SessionScreen.Remote)]
    [InlineData(SessionState.Disconnecting, SessionScreen.Progress)]
    [InlineData(SessionState.Disconnected, SessionScreen.Disconnected)]
    [InlineData(SessionState.Error, SessionScreen.Error)]
    public void Screen_PerState_TheRemoteDesktopFromTheLogonScreenOn(SessionState state, SessionScreen screen)
    {
        var app = new TestApp().With(out var session);

        app.Rdp(session).Enter(state);

        Assert.Equal(screen, session.Screen);
        Assert.Equal(screen == SessionScreen.Remote, session.ShowsRemote);
    }

    [Theory]
    [InlineData(SessionState.Idle, false)]
    [InlineData(SessionState.Connecting, false)]
    [InlineData(SessionState.LoggingOn, true)]
    [InlineData(SessionState.Connected, true)]
    [InlineData(SessionState.Reconnecting, true)]
    [InlineData(SessionState.Disconnecting, false)]
    [InlineData(SessionState.Disconnected, false)]
    [InlineData(SessionState.Error, false)]
    public void Focus_FocusesTheRemoteDesktopWheneverItIsShown(SessionState state, bool focuses)
    {
        var app = new TestApp().With(out var session);
        var rdp = app.Rdp(session);
        rdp.Enter(state);
        rdp.Calls.Clear();

        session.Focus();

        Assert.Equal(focuses, rdp.Calls.Contains("FocusSession"));
        Assert.Equal(focuses, session.ShowsRemote);
    }

    [Fact]
    public void SessionActions_LoggingOn_OfferDisconnectAndCtrlAltDel_ButNotFullScreen()
    {
        var app = new TestApp().With(out var session);
        session.Start();
        var actions = new SessionActionsViewModel(app.Sessions, app.CatalogService);
        actions.Initialize(session);
        Assert.True(actions.DisconnectCommand.CanExecute(null)); // Connecting: [연결 끊기] cancels.
        Assert.False(actions.SendCtrlAltDelCommand.CanExecute(null));

        app.Rdp(session).BeginLoggingOn();

        // The modal follows the session while it is open.
        Assert.True(actions.DisconnectCommand.CanExecute(null));
        Assert.True(actions.SendCtrlAltDelCommand.CanExecute(null));
        Assert.False(actions.FullScreenCommand.CanExecute(null));
        Assert.True(actions.ReconnectCommand.CanExecute(null));
        Assert.Equal("로그온하는 중", actions.Session?.StateText);

        app.Rdp(session).BecomeConnected(app.Time.Now);
        Assert.True(actions.FullScreenCommand.CanExecute(null));
    }

    [Fact]
    public async Task RunAsync_LoggingOn_SendsCtrlAltDelAndDisconnects_ButIgnoresFullScreen()
    {
        var app = new TestApp().With(out var session);
        var rdp = app.Rdp(session);
        session.Start();
        rdp.BeginLoggingOn();
        rdp.Calls.Clear();

        await app.Sessions.RunAsync(session, SessionAction.SendCtrlAltDel);
        await app.Sessions.RunAsync(session, SessionAction.FullScreen);
        await app.Sessions.RunAsync(session, SessionAction.Disconnect);

        Assert.Equal(["SendCtrlAltDel", "Disconnect"], rdp.Calls);
    }

    [Fact]
    public void FullScreenCommand_LoggingOn_IsDisabledUntilTheLoginCompletes()
    {
        var app = new TestApp();
        var shell = app.CreateShell();
        app.Sessions.Open(app.Quick());
        var rdp = app.Rdp(app.Sessions.Sessions[0]);
        app.Sessions.Sessions[0].Start();

        rdp.BeginLoggingOn();
        Assert.False(shell.FullScreen.Command.CanExecute(null));
        Assert.True(shell.SessionActions.Command.CanExecute(null));

        rdp.BecomeConnected(app.Time.Now);
        Assert.True(shell.FullScreen.Command.CanExecute(null));
    }

    [Fact]
    public void HostAccessibleName_IsTheLocalizedNameOfTheTab_AndFollowsRenames()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        app.Sessions.Open(app.Quick());
        app.Sessions.Open(app.Quick());
        var (web, second) = (app.Sessions.Sessions[0], app.Sessions.Sessions[2]);
        var changed = new List<string?>();
        web.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal("원격 화면: web-01", web.HostAccessibleName);
        Assert.Equal("원격 화면: rv-smoke.invalid (2)", second.HostAccessibleName);

        app.Catalog.Update((ConnectionNode)app.Catalog.Find(TestApp.Web01)! with { Name = "web-01 (운영)" });

        Assert.Equal("원격 화면: web-01 (운영)", web.HostAccessibleName);
        Assert.Contains(nameof(SessionViewModel.HostAccessibleName), changed);
    }
}

/// <summary>
/// Who gets the keyboard focus when a session becomes usable (review fixes U1, M1, m1; ARCHITECTURE §6.3): the ActiveX
/// no longer takes it itself (GrabFocusOnConnect = false), so the workspace asks for the focus when the active session
/// reaches LoggingOn or Connected — only while the main window is active, no modal is open, and the user has not put the
/// focus anywhere: not in a session (this one or another), and once the remote desktop was shown, not on the shell.
/// A remote desktop that appeared while another app was in front gets the focus when the main window is active again.
/// Hidden tabs and sessions of other panes never take it.
/// </summary>
public sealed class SessionReadyFocusTests
{
    private static (TestApp App, List<string> Focus) Workspace()
    {
        var app = new TestApp();
        var focus = new List<string>();
        app.Sessions.FocusRequested += (_, _) => focus.Add(app.Sessions.ActiveSession?.Title ?? "(none)");
        return (app, focus);
    }

    /// <summary>The main window becomes active again; the window calls this once the activation settled.</summary>
    private static void Activate(TestApp app)
    {
        app.Focus.IsMainWindowActive = true;
        app.Sessions.OnMainWindowActivated();
    }

    [Fact]
    public void ActiveSession_LogonScreenThenDesktop_TakesTheFocusOnlyWhileNobodyHasIt()
    {
        var (app, focus) = Workspace();
        app.Sessions.Open(app.Quick("a.invalid"));
        var session = app.Sessions.Sessions[0];
        var rdp = app.Rdp(session);

        session.Start(); // Connecting: nothing to type into yet.
        Assert.Empty(focus);

        rdp.BeginLoggingOn(); // The remote logon screen replaces the connecting screen.
        Assert.Equal(["a.invalid"], focus);

        // m1: the user types at the logon screen; the login completes without focusing again.
        app.Focus.FocusedSessionId = session.Id;
        rdp.BecomeConnected(app.Time.Now);
        Assert.Single(focus);

        // m1: Ctrl+Alt+← put the focus on the sidebar; an automatic reconnection leaves it there.
        app.Focus.FocusedSessionId = null;
        app.Focus.ShellHasFocus = true;
        rdp.BeginReconnecting();
        rdp.BecomeConnected(app.Time.Now);
        Assert.Single(focus);

        // Nobody has the focus (the reconnection lost it): the desktop gets it back.
        app.Focus.ShellHasFocus = false;
        rdp.BeginReconnecting();
        rdp.BecomeConnected(app.Time.Now);
        Assert.Equal(["a.invalid", "a.invalid"], focus);
    }

    [Fact]
    public void LogonScreenAppears_ShellControlHasTheFocus_StillGetsIt()
    {
        var (app, focus) = Workspace();
        app.Sessions.Open(app.Quick("a.invalid"));
        var session = app.Sessions.Sessions[0];
        session.Start();

        // The sidebar button that opened the connection still has the focus (nothing else could take it while the
        // session was connecting); the remote logon screen needs the input (QA-24 step 4).
        app.Focus.ShellHasFocus = true;
        app.Rdp(session).BeginLoggingOn();

        Assert.Equal(["a.invalid"], focus);
    }

    [Fact]
    public void OtherChanges_DoNotMoveTheFocus()
    {
        var (app, focus) = Workspace();
        app.Sessions.Open(app.Quick("a.invalid"));
        var session = app.Sessions.Sessions[0];
        var rdp = app.Rdp(session);
        session.Start();
        rdp.BecomeConnected(app.Time.Now);
        focus.Clear();

        rdp.ChangeRemoteSize(1600, 900);
        rdp.EnterFullScreen();
        rdp.BeginDisconnecting();
        rdp.End(DisconnectKind.LocalUser);
        rdp.Fail(260, DisconnectKind.Network, string.Empty);

        Assert.Empty(focus);
    }

    [Fact]
    public void HiddenTab_BecomingUsable_DoesNotTakeTheFocus()
    {
        var (app, focus) = Workspace();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid")); // b is shown, a is a hidden tab
        var a = app.Sessions.Sessions[0];
        a.Start();

        app.Rdp(a).BeginLoggingOn();
        app.Rdp(a).BecomeConnected(app.Time.Now);

        Assert.Empty(focus);
        Assert.Equal("b.invalid", app.Sessions.ActiveSession?.Title);
    }

    [Fact]
    public void SessionOfAnotherPane_BecomingUsable_DoesNotTakeTheFocus()
    {
        var (app, focus) = Workspace();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        app.Sessions.ApplyPreset(LayoutPreset.Columns2); // [b] [a]: a is shown in the inactive pane
        var a = app.Sessions.Sessions[0];
        Assert.True(a.IsSelected);
        Assert.False(a.IsActive);
        a.Start();

        app.Rdp(a).BeginLoggingOn();

        Assert.Empty(focus);
    }

    [Fact]
    public void ModalOpen_OrAppInTheBackground_LeavesTheFocusAlone()
    {
        var (app, focus) = Workspace();
        app.Sessions.Open(app.Quick("a.invalid"));
        var session = app.Sessions.Sessions[0];
        var rdp = app.Rdp(session);
        session.Start();

        app.Dialogs.IsModalOpen = true; // The modal keeps the focus; it is given back when the modal closes.
        rdp.BeginLoggingOn();
        Assert.Empty(focus);

        app.Dialogs.IsModalOpen = false;
        app.Focus.IsMainWindowActive = false; // Another app is in front: never steal its focus.
        rdp.BecomeConnected(app.Time.Now);
        Assert.Empty(focus);

        // The desktop was already shown when the user left: Windows gives back the focus they had, the app adds nothing.
        Activate(app);
        Assert.Empty(focus);
    }

    /// <summary>A session whose remote logon screen appeared while another app was in front (review fix M1).</summary>
    private static (TestApp App, List<string> Focus, SessionViewModel Session) LogonScreenInTheBackground()
    {
        var (app, focus) = Workspace();
        app.Sessions.Open(app.Quick("a.invalid"));
        var session = app.Sessions.Sessions[0];
        session.Start();
        app.Focus.IsMainWindowActive = false; // The user switched to another app while it was connecting.
        app.Rdp(session).BeginLoggingOn();
        return (app, focus, session);
    }

    [Fact]
    public void LogonScreenWhileAnotherAppIsInFront_GetsTheFocusWhenTheAppIsActiveAgain()
    {
        var (app, focus, session) = LogonScreenInTheBackground();
        Assert.Empty(focus);
        app.Rdp(session).BecomeConnected(app.Time.Now); // NLA: the login may complete before the user is back.
        Assert.Empty(focus);

        // The check runs after the activation settled; the user switched away again before it ran: still waiting.
        app.Sessions.OnMainWindowActivated();
        Assert.Empty(focus);

        // Alt+Tab back: the remote desktop gets the keys (never the shell, where Ctrl+W would close the tab).
        Activate(app);
        Assert.Equal(["a.invalid"], focus);

        // Used up: later activations leave the focus to Windows.
        app.Focus.IsMainWindowActive = false;
        Activate(app);
        Assert.Single(focus);
    }

    [Fact]
    public void PendingFocus_UserClickedIntoAPaneOrSwitchedTabs_IsForgotten()
    {
        var (app, focus, session) = LogonScreenInTheBackground();
        app.Sessions.Open(app.Quick("b.invalid")); // Opened before the user left (a hidden tab now).
        app.Sessions.Activate(session);
        focus.Clear();
        app.Focus.IsMainWindowActive = false;
        app.Sessions.DeferFocusUntilActivated(); // The views could not focus it: the app was in the background.

        // The click that activated the window went into the pane (handled before the activation check).
        app.Sessions.Panes[0].Activate(focus: false);
        Activate(app);
        Assert.Empty(focus);

        // A tab switch while waiting: only the tab switch asks for the focus.
        app.Focus.IsMainWindowActive = false;
        app.Sessions.DeferFocusUntilActivated();
        app.Sessions.ActivateNext(forward: true);
        Activate(app);
        Assert.Equal(["b.invalid"], focus);
    }

    [Fact]
    public void PendingFocus_SessionNoLongerShowsTheRemoteDesktopOrIsClosing_IsDropped()
    {
        var (app, focus, session) = LogonScreenInTheBackground();
        var rdp = app.Rdp(session);

        // The connection failed before the user came back: the error screen is not the remote desktop.
        rdp.Fail(2308, DisconnectKind.Network, string.Empty);
        Activate(app);
        Assert.Empty(focus);

        // Reconnected, logon screen in the background again, but the tab is closing when the user is back.
        app.Sessions.Reconnect(session);
        app.Focus.IsMainWindowActive = false;
        rdp.BeginLoggingOn();
        rdp.CloseResult = new TaskCompletionSource().Task;
        _ = app.Sessions.CloseAsync(session);
        Activate(app);
        Assert.Empty(focus);
    }

    [Fact]
    public void PendingFocus_AnotherSessionHasTheFocusAfterTheActivation_IsDropped()
    {
        var (app, focus, _) = LogonScreenInTheBackground();

        // Windows gave the focus back to the session the user typed into before they left.
        app.Focus.FocusedSessionId = Guid.NewGuid();
        Activate(app);
        app.Focus.FocusedSessionId = null;
        Activate(app);

        Assert.Empty(focus);
    }

    [Fact]
    public void PendingFocus_ModalOpenWhenTheAppIsActivated_WaitsForTheModalToClose()
    {
        var (app, focus, _) = LogonScreenInTheBackground();

        // An error message opened meanwhile: it has the focus while it is open.
        app.Dialogs.IsModalOpen = true;
        Activate(app);
        Assert.Empty(focus);

        // Closed: the main window is active again.
        app.Dialogs.IsModalOpen = false;
        Activate(app);
        Assert.Equal(["a.invalid"], focus);
    }

    [Fact]
    public void FocusDeferredByTheViews_TheActiveSessionGetsItWhenTheAppIsActiveAgain()
    {
        var (app, focus) = Workspace();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Rdp(app.Sessions.Sessions[0]).BecomeConnected(app.Time.Now);
        focus.Clear();

        // A modal closed (or a tab was closed) just as the user switched away: the views could not give the focus.
        app.Focus.IsMainWindowActive = false;
        app.Sessions.DeferFocusUntilActivated();
        Activate(app);

        Assert.Equal(["a.invalid"], focus);
    }

    [Fact]
    public void UserTypingIntoAnotherSession_KeepsTheFocus()
    {
        var (app, focus) = Workspace();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        app.Sessions.ApplyPreset(LayoutPreset.Columns2); // [b] [a]
        var (a, b) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1]);
        b.Start();

        // The user types into a (the other pane) while b, the active session, reaches its logon screen.
        app.Focus.FocusedSessionId = a.Id;
        app.Rdp(b).BeginLoggingOn();
        Assert.Empty(focus);

        // m1: typing into b itself (its logon screen): b already has the focus, nothing is focused again.
        app.Focus.FocusedSessionId = b.Id;
        app.Rdp(b).BecomeConnected(app.Time.Now);
        Assert.Empty(focus);

        // Nobody has the focus any more: the desktop of b takes it after an automatic reconnection.
        app.Focus.FocusedSessionId = null;
        app.Rdp(b).BeginReconnecting();
        app.Rdp(b).BecomeConnected(app.Time.Now);
        Assert.Equal(["b.invalid"], focus);
    }

    [Fact]
    public void ClosingSession_BecomingUsable_DoesNotTakeTheFocus()
    {
        var (app, focus) = Workspace();
        app.Sessions.Open(app.Quick("a.invalid"));
        var session = app.Sessions.Sessions[0];
        var rdp = app.Rdp(session);
        session.Start();
        rdp.CloseResult = new TaskCompletionSource().Task;
        _ = app.Sessions.CloseAsync(session);

        rdp.BeginLoggingOn(); // A late OnConnected while the tab waits for its disconnect.

        Assert.Empty(focus);
    }

    [Fact]
    public void ReadyEvent_IsRaisedAfterTheStateWasUpdated_AndSaysWhetherTheRemoteDesktopWasShown()
    {
        var app = new TestApp().With(out var session);
        var seen = new List<(SessionState State, bool ShowsRemote, bool WasShown)>();
        session.Ready += (_, e) => seen.Add((session.State, session.ShowsRemote, e.RemoteWasShown));
        session.Start();

        app.Rdp(session).BeginLoggingOn();
        app.Rdp(session).BecomeConnected(app.Time.Now);
        app.Rdp(session).BeginReconnecting();
        app.Rdp(session).BecomeConnected(app.Time.Now);

        Assert.Equal(
            [(SessionState.LoggingOn, true, false), (SessionState.Connected, true, true), (SessionState.Connected, true, true)],
            seen);
    }

    [Fact]
    public void PropertyChangedForTheState_TellsTheViewToShowTheRemoteDesktop()
    {
        var app = new TestApp().With(out var session);
        var changed = new List<string?>();
        session.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        session.Start();
        changed.Clear();

        app.Rdp(session).BeginLoggingOn();

        Assert.Contains(nameof(SessionViewModel.Screen), changed);
        Assert.Contains(nameof(SessionViewModel.ShowsRemote), changed);
        Assert.Contains(nameof(SessionViewModel.StateText), changed);
        Assert.Contains(nameof(SessionViewModel.ToolTip), changed);
    }
}
