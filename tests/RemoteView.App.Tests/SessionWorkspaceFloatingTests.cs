using RemoteView.App.Services;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// LY-07 in the session workspace: detached windows (view models with their pane and title), detach / merge / close,
/// the active session across windows (the sidebar may act on a detached window's session), the modal owner of each
/// window, the focus rules with several windows, and exit (detached sessions are closed too).
/// </summary>
public sealed class SessionWorkspaceFloatingTests
{
    private static readonly ScreenRect Suggested = new(400, 300, 1200, 760);

    /// <summary>Two quick connections a and b (b shown) and b detached into its own window.</summary>
    private static (TestApp App, SessionViewModel A, SessionViewModel B, FloatingWindowViewModel Window) WithDetachedB()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var (a, b) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1]);
        app.Sessions.DetachSession(b);
        return (app, a, b, Assert.Single(app.Sessions.FloatingWindows));
    }

    [Fact]
    public void DetachSession_OpensAWindowWithTheSession_WhereTheViewsSuggest_AndFocusesIt()
    {
        var app = new TestApp();
        app.Views.DetachedBounds = Suggested;
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var (a, b) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1]);
        var focus = new List<string>();
        app.Sessions.FocusRequested += (_, _) => focus.Add(app.Sessions.ActiveSession?.Title ?? "(none)");
        var layoutChanged = 0;
        app.Sessions.LayoutChanged += (_, _) => layoutChanged++;

        app.Sessions.DetachSession(b);

        var window = Assert.Single(app.Sessions.FloatingWindows);
        Assert.Equal([b], window.Pane.Sessions);
        Assert.Same(b, window.Session);
        Assert.True(window.Pane.IsFloating);
        Assert.Equal("분리된 창", window.Pane.Label);
        Assert.Equal(Suggested, window.Bounds);
        Assert.Equal([b.Id], app.Views.BoundsRequested); // Asked before the session moved.
        Assert.Equal("b.invalid", window.Title);
        Assert.Equal("b.invalid — RemoteView", window.WindowTitle);
        Assert.Equal(DialogOwner.ForWindow(window.Id), window.Owner);
        Assert.Equal([a], Assert.Single(app.Sessions.Panes).Sessions);

        // b is the active session (sidebar, F11, accent); the main window shows a (its title, Ctrl+W, new sessions).
        Assert.Same(b, app.Sessions.ActiveSession);
        Assert.Same(a, app.Sessions.MainActiveSession);
        Assert.True(b.IsActive);
        Assert.False(a.IsActive);
        Assert.True(a.IsSelected && b.IsSelected);
        Assert.Same(window, app.Sessions.WindowOf(b));
        Assert.Null(app.Sessions.WindowOf(a));
        Assert.Equal(window.Owner, app.Sessions.OwnerOf(b));
        Assert.Equal(DialogOwner.Main, app.Sessions.OwnerOf(a));
        Assert.Equal(["b.invalid"], focus);
        Assert.True(layoutChanged > 0);
        Assert.Contains(app.WorkspaceLog.Entries, entry => entry.Message.Contains("detached to window", StringComparison.Ordinal));
    }

    [Fact]
    public void DetachSession_WithADropPoint_UsesIt()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var drop = new ScreenRect(1700, 250, 900, 640);

        app.Sessions.Panes[0].Detach(app.Sessions.Sessions[0], drop);

        Assert.Equal(drop, Assert.Single(app.Sessions.FloatingWindows).Bounds);
        Assert.Empty(app.Views.BoundsRequested);
        Assert.Equal("a.invalid", app.Sessions.ActiveSession?.Title);
    }

    [Fact]
    public void DetachSession_AloneInItsWindow_ClosingOrShuttingDown_ChangesNothing()
    {
        var (app, a, b, window) = WithDetachedB();

        app.Sessions.DetachSession(b); // Already alone in its window.
        Assert.Same(window, Assert.Single(app.Sessions.FloatingWindows));

        app.Rdp(a).CloseResult = new TaskCompletionSource().Task;
        _ = app.Sessions.CloseAsync(a); // Closing: stays where it is.
        app.Sessions.DetachSession(a);
        Assert.Single(app.Sessions.FloatingWindows);
    }

    [Fact]
    public void MergeFloating_SessionsReturnToTheMainActivePane_TheWindowGoes_AndTheSessionIsFocused()
    {
        var (app, a, b, window) = WithDetachedB();
        var focus = 0;
        app.Sessions.FocusRequested += (_, _) => focus++;

        window.MergeCommand.Execute(null);

        Assert.Empty(app.Sessions.FloatingWindows);
        var main = Assert.Single(app.Sessions.Panes);
        Assert.Equal([a, b], main.Sessions);
        Assert.Same(b, main.SelectedSession);
        Assert.Same(b, app.Sessions.ActiveSession);
        Assert.Same(b, app.Sessions.MainActiveSession);
        Assert.Empty(window.Pane.Sessions);
        Assert.Equal(1, focus);
        Assert.Empty(app.Factory.Created.SelectMany(rdp => rdp.Calls)); // Nothing reached the sessions: no reconnect.
    }

    [Fact]
    public void ReturnToMain_UserClosedTheWindow_IsAMerge()
    {
        var (app, a, b, window) = WithDetachedB();

        window.ReturnToMain();
        window.ReturnToMain(); // The window is gone already: nothing more happens.

        Assert.Empty(app.Sessions.FloatingWindows);
        Assert.Equal([a, b], app.Sessions.Panes[0].Sessions);
    }

    [Fact]
    public void MergeAllFloating_ReturnsEveryWindow_AndShowsTheActiveSession()
    {
        var app = new TestApp();
        foreach (var host in new[] { "a.invalid", "b.invalid", "c.invalid" })
        {
            app.Sessions.Open(app.Quick(host));
        }

        var (a, b, c) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1], app.Sessions.Sessions[2]);
        app.Sessions.DetachSession(b);
        app.Sessions.DetachSession(c);
        Assert.Equal(2, app.Sessions.FloatingWindows.Count);
        app.Sessions.Activate(b); // The user works in b's window.

        app.Sessions.MergeAllFloating();

        Assert.Empty(app.Sessions.FloatingWindows);
        Assert.Equal([a, b, c], app.Sessions.Panes[0].Sessions);
        Assert.Same(b, app.Sessions.ActiveSession);
        Assert.Same(b, app.Sessions.Panes[0].SelectedSession);
    }

    [Fact]
    public void Drop_TabOfAWindowOntoTheMainTabStrip_ClosesTheWindow()
    {
        var (app, a, b, window) = WithDetachedB();

        app.Sessions.Panes[0].Drop(b, 0);

        Assert.Empty(app.Sessions.FloatingWindows);
        Assert.Equal([b, a], app.Sessions.Panes[0].Sessions);
        Assert.Same(b, app.Sessions.ActiveSession);
    }

    [Fact]
    public void Drop_MainTabOntoAWindowsTabStrip_JoinsThatWindow()
    {
        var (app, a, b, window) = WithDetachedB();

        window.Pane.Drop(a, 1);

        Assert.Equal([b, a], window.Pane.Sessions);
        Assert.Empty(app.Sessions.Panes[0].Sessions);
        Assert.Same(a, app.Sessions.ActiveSession);
        Assert.Null(app.Sessions.MainActiveSession);
        Assert.Equal("a.invalid", window.Title);
    }

    [Fact]
    public async Task CloseAsync_LastTabOfAWindow_ClosesTheWindow()
    {
        var (app, a, b, window) = WithDetachedB();

        await window.CloseTabCommand.ExecuteAsync(null);

        Assert.Empty(app.Sessions.FloatingWindows);
        Assert.Equal([a], app.Sessions.Sessions);
        Assert.True(app.Rdp(b).IsDisposed);
        Assert.Contains(b.Id, app.Views.Released);
        Assert.Same(a, app.Sessions.ActiveSession);
    }

    [Fact]
    public async Task CloseAllAsync_ClosesTheSessionsOfTheDetachedWindowsToo()
    {
        var (app, _, _, _) = WithDetachedB();

        await app.Sessions.CloseAllAsync();

        Assert.Empty(app.Sessions.Sessions);
        Assert.Empty(app.Sessions.FloatingWindows);
        Assert.All(app.Factory.Created, rdp => Assert.Equal(["CloseAsync", "Dispose"], rdp.Calls));
    }

    [Fact]
    public void ApplyPreset_LeavesTheDetachedWindowAndItsActiveSession()
    {
        var app = new TestApp();
        foreach (var host in new[] { "a.invalid", "b.invalid", "c.invalid" })
        {
            app.Sessions.Open(app.Quick(host));
        }

        var c = app.Sessions.Sessions[2];
        app.Sessions.DetachSession(c);

        app.Sessions.ApplyPreset(LayoutPreset.Columns2);

        Assert.Equal(2, app.Sessions.Panes.Count);
        Assert.Equal([c], Assert.Single(app.Sessions.FloatingWindows).Pane.Sessions);
        Assert.Same(c, app.Sessions.ActiveSession);
    }

    [Fact]
    public void ActiveSession_FollowsTheWindowActivatedLast_TheMainWindowOnlyWhenItsSessionHasTheKeyboard()
    {
        var (app, a, b, window) = WithDetachedB();
        var focus = 0;
        app.Sessions.FocusRequested += (_, _) => focus++;

        app.Sessions.Activate(a); // Tab click in the main window.
        Assert.Same(a, app.Sessions.ActiveSession);
        focus = 0;

        window.OnActivated(); // The user switched to the detached window.
        Assert.Same(b, app.Sessions.ActiveSession);
        Assert.Equal(0, focus); // Windows puts the focus back; nothing is requested.

        // The main window is activated through its sidebar: the active session stays (the sidebar acts on b).
        app.Sessions.OnMainWindowActivated();
        Assert.Same(b, app.Sessions.ActiveSession);

        // Windows gave the keyboard back to a (the user clicked the main window's title bar): a is active again.
        app.Focus.FocusedSessionId = a.Id;
        app.Sessions.OnMainWindowActivated();
        Assert.Same(a, app.Sessions.ActiveSession);
        Assert.Equal(0, focus);
    }

    [Fact]
    public async Task RunAsync_Detach_ThenModalsFromTheWindowAreOwnedByIt()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        app.Sessions.Open(app.Quick());
        var (saved, quick) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1]);

        await app.Sessions.RunAsync(saved, SessionAction.Detach);
        var window = Assert.Single(app.Sessions.FloatingWindows);
        Assert.Same(saved, window.Session);

        // [편집] on the error screen of the detached session: over its window.
        await saved.EditCommand.ExecuteAsync(null);

        // "연결 편집" chosen in session actions opened from the sidebar: over the main window, like the modal before it.
        await app.Sessions.RunAsync(saved, SessionAction.Edit, owner: DialogOwner.Main);

        // "연결 저장" of a quick connection chosen in a detached window's session actions: over that window.
        await app.Sessions.RunAsync(quick, SessionAction.Save, owner: window.Owner);

        Assert.Equal(
            [(typeof(ConnectionEditorViewModel), window.Owner), (typeof(ConnectionEditorViewModel), DialogOwner.Main), (typeof(ConnectionEditorViewModel), window.Owner)],
            app.Dialogs.Owners);
    }

    [Fact]
    public void SessionReady_InADetachedWindowInTheBackground_GetsTheFocusWhenThatWindowIsActivated()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var (a, b) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1]);
        b.Start();
        app.Sessions.DetachSession(b);
        var window = app.Sessions.FloatingWindows[0];
        app.Sessions.Activate(a); // The user went back to the main window.
        var focus = new List<string>();
        app.Sessions.FocusRequested += (_, _) => focus.Add(app.Sessions.ActiveSession?.Title ?? "(none)");
        app.Focus.WindowActive = id => id != b.Id; // The main window is in front, b's window behind it.

        app.Rdp(b).BeginLoggingOn(); // b's logon screen appears in the background window: no focus stolen.
        Assert.Empty(focus);
        Assert.Same(a, app.Sessions.ActiveSession);

        app.Sessions.OnMainWindowActivated(); // b's window is still in the background: b keeps waiting.
        Assert.Empty(focus);

        app.Focus.WindowActive = id => id == b.Id; // The user switches to b's window.
        window.OnActivated();
        Assert.Equal(["b.invalid"], focus);
        Assert.Same(b, app.Sessions.ActiveSession);
    }

    [Fact]
    public void SessionReady_ShownInTheActiveMainWindow_TakesTheFocus_AndBecomesTheActiveSession()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var (a, b) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1]);
        a.Start();
        app.Sessions.DetachSession(b); // b active; the main window shows a.
        var focus = new List<string>();
        app.Sessions.FocusRequested += (_, _) => focus.Add(app.Sessions.ActiveSession?.Title ?? "(none)");
        app.Focus.WindowActive = id => id == a.Id; // The user is in the main window (clicked its sidebar).

        app.Rdp(a).BeginLoggingOn();

        Assert.Equal(["a.invalid"], focus); // The keyboard and the sidebar agree: a is the active session now.
        Assert.Same(a, app.Sessions.ActiveSession);
    }

    [Fact]
    public void SessionReady_HiddenTabOfADetachedWindow_DoesNotTakeTheFocus()
    {
        var (app, a, b, window) = WithDetachedB();
        window.Pane.Drop(a, 0); // [a, b] in the window …
        app.Sessions.Activate(b); // … b shown.
        a.Start();
        var focus = 0;
        app.Sessions.FocusRequested += (_, _) => focus++;

        app.Rdp(a).BeginLoggingOn();

        Assert.Equal(0, focus);
        Assert.Same(b, window.Session);
    }

    [Fact]
    public void FocusReleaseAndMinimize_OfADetachedSession_GoToItsWindow()
    {
        var (app, a, b, window) = WithDetachedB();
        var (shell, released, minimized) = (0, 0, 0);
        app.Sessions.FocusReleased += (_, _) => shell++;
        app.Sessions.MinimizeRequested += (_, _) => shell++;
        window.FocusReleased += (_, _) => released++;
        window.MinimizeRequested += (_, _) => minimized++;

        app.Rdp(b).ReleaseFocus();
        app.Rdp(b).RequestMinimize();
        Assert.Equal((0, 1, 1), (shell, released, minimized));

        app.Rdp(a).ReleaseFocus(); // A main window session: the sidebar takes the focus as before.
        Assert.Equal(1, shell);
    }

    [Fact]
    public void OpenAgain_ASavedConnectionShownInADetachedWindow_BringsThatWindowToTheFront()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Db01));
        var web = app.Sessions.Sessions[0];
        app.Sessions.DetachSession(web);
        var window = app.Sessions.FloatingWindows[0];
        app.Sessions.Activate(app.Sessions.Sessions[1]);
        var raised = 0;
        window.ActivationRequested += (_, _) => raised++;

        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01)); // SS-02 from the connection list.
        Assert.True(app.Sessions.TryActivate(TestApp.Web01));

        Assert.Equal(2, raised);
        Assert.Same(web, app.Sessions.ActiveSession);
        Assert.Equal(2, app.Factory.Created.Count);
    }

    [Fact]
    public async Task MainWindowShortcuts_ActOnTheMainWindow_NotOnADetachedSession()
    {
        var app = new TestApp();
        foreach (var host in new[] { "a.invalid", "b.invalid", "c.invalid" })
        {
            app.Sessions.Open(app.Quick(host));
        }

        var (a, b, c) = (app.Sessions.Sessions[0], app.Sessions.Sessions[1], app.Sessions.Sessions[2]);
        app.Sessions.DetachSession(c); // The main window shows b; c (detached) is active.

        app.Sessions.ActivateNext(forward: true); // Ctrl+Tab in the main window.
        Assert.Same(a, app.Sessions.MainActiveSession);
        Assert.Same(a, app.Sessions.ActiveSession);

        app.Sessions.Activate(c);
        await app.Sessions.CloseActiveAsync(); // Ctrl+W in the main window closes its tab, not c.
        Assert.Equal([b, c], app.Sessions.Sessions);
        Assert.Single(app.Sessions.FloatingWindows);
    }

    [Fact]
    public void UpdateFloatingBounds_IsKeptForTheWindow()
    {
        var (app, _, _, window) = WithDetachedB();
        var moved = new ScreenRect(2000, 100, 1280, 800);

        window.ReportBounds(moved);

        Assert.Equal(moved, app.Sessions.Layout.FindFloatingWindow(window.Id)?.Bounds);
    }

    [Fact]
    public void Recreate_ASessionInADetachedWindow_StaysInThatWindow()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Db01));
        app.Sessions.Open(app.Quick());
        var old = app.Sessions.Sessions[0];
        app.Sessions.DetachSession(old);
        app.Rdp(old).Fail(260, DisconnectKind.Network, string.Empty);
        var node = (ConnectionNode)app.Catalog.Find(TestApp.Db01)!;
        app.Catalog.Update(node with { Host = "db-01.contoso.test" });

        app.Sessions.Reconnect(old);

        var window = Assert.Single(app.Sessions.FloatingWindows);
        var replacement = Assert.Single(window.Pane.Sessions);
        Assert.NotSame(old, replacement);
        Assert.Equal("db-01.contoso.test", replacement.Connection.Host);
        Assert.Equal(SessionState.Idle, replacement.State);
    }
}
