using RemoteView.App.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// LY-07 in the layout model (ARCHITECTURE §6.2): detached windows with one pane each, moves between windows, closing a
/// window (its sessions join the main window's active pane), emptied windows closing by themselves, the two active panes
/// (the main window's and the one activated last), and presets that only shape the main window.
/// </summary>
public sealed class LayoutServiceFloatingTests
{
    private static readonly Guid A = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = new("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = new("00000000-0000-0000-0000-00000000000c");
    private static readonly Guid D = new("00000000-0000-0000-0000-00000000000d");
    private static readonly ScreenRect Somewhere = new(100, 200, 800, 600);

    private static LayoutService WithSessions(params Guid[] sessions)
    {
        var layout = new LayoutService();
        foreach (var session in sessions)
        {
            layout.AddSession(session);
        }

        return layout;
    }

    private static Guid[][] MainTabs(LayoutService layout) => [.. layout.Panes.Select(pane => pane.SessionIds.ToArray())];

    private static Guid[][] FloatingTabs(LayoutService layout) => [.. layout.FloatingWindows.Select(window => window.Pane.SessionIds.ToArray())];

    [Fact]
    public void DetachSession_MovesTheSessionIntoANewWindow_ShowsIt_AndMakesThatPaneActive()
    {
        var layout = WithSessions(A, B, C); // [A, B, C], C shown
        var changes = 0;
        layout.Changed += (_, _) => changes++;

        var windowId = layout.DetachSession(C, Somewhere);

        var window = Assert.Single(layout.FloatingWindows);
        Assert.Equal(windowId, window.Id);
        Assert.Equal([C], window.Pane.SessionIds);
        Assert.Equal(C, window.Pane.ActiveSessionId);
        Assert.Equal(Somewhere, window.Bounds);
        Assert.Equal([[A, B]], MainTabs(layout));
        Assert.Equal(B, layout.Panes[0].ActiveSessionId); // The main pane shows the neighbour.

        // The detached session is the active one; the main window keeps its own active pane (new sessions open there).
        Assert.Equal(window.Pane.Id, layout.ActivePaneId);
        Assert.Equal(C, layout.ActiveSessionId);
        Assert.Equal(layout.Panes[0].Id, layout.MainActivePaneId);
        Assert.Equal(B, layout.MainActiveSessionId);
        Assert.Same(window, layout.FloatingWindowOf(C));
        Assert.Same(window.Pane, layout.PaneOf(C));
        Assert.False(layout.IsMainPane(window.Pane.Id));
        Assert.Equal(1, changes);
    }

    [Fact]
    public void DetachSession_UnknownSession_Throws()
    {
        var layout = WithSessions(A);

        Assert.Throws<KeyNotFoundException>(() => layout.DetachSession(B, null));
    }

    [Fact]
    public void DetachSession_LastSessionOfAWindow_ClosesThatWindow()
    {
        var layout = WithSessions(A, B);
        var first = layout.DetachSession(B, null);

        var second = layout.DetachSession(B, Somewhere);

        var window = Assert.Single(layout.FloatingWindows);
        Assert.Equal(second, window.Id);
        Assert.NotEqual(first, second);
        Assert.Null(layout.FindFloatingWindow(first));
        Assert.Equal([B], window.Pane.SessionIds);
    }

    [Fact]
    public void DetachSession_OneTabOfAWindowWithTwo_LeavesTheOtherThere()
    {
        var layout = WithSessions(A, B, C);
        layout.DetachSession(B, null);
        var first = layout.FloatingWindows[0];
        layout.MoveSession(C, first.Pane.Id, 99); // [A] | [B, C]

        layout.DetachSession(B, null);

        Assert.Equal([[C], [B]], FloatingTabs(layout));
        Assert.Equal(C, first.Pane.ActiveSessionId);
        Assert.Equal(B, layout.ActiveSessionId);
    }

    [Fact]
    public void MoveSession_FromAWindowToAMainPane_ClosesTheEmptyWindow_AndShowsItThere()
    {
        var layout = WithSessions(A, B, C);
        layout.DetachSession(C, null);
        var main = layout.Panes[0];

        layout.MoveSession(C, main.Id, 0);

        Assert.Empty(layout.FloatingWindows);
        Assert.Equal([[C, A, B]], MainTabs(layout));
        Assert.Equal(C, layout.ActiveSessionId);
        Assert.Equal(main.Id, layout.ActivePaneId);
        Assert.Equal(main.Id, layout.MainActivePaneId);
    }

    [Fact]
    public void MoveSession_FromAMainPaneIntoAWindow_AndBetweenWindows()
    {
        var layout = WithSessions(A, B, C, D);
        layout.DetachSession(D, null);
        layout.DetachSession(C, null); // [A, B] | [D] | [C]
        var (first, second) = (layout.FloatingWindows[0], layout.FloatingWindows[1]);

        layout.MoveSession(A, first.Pane.Id, 0); // Main tab into the first window, in front.
        Assert.Equal([[B]], MainTabs(layout));
        Assert.Equal([[A, D], [C]], FloatingTabs(layout));
        Assert.Equal(first.Pane.Id, layout.ActivePaneId);
        Assert.Equal(A, layout.ActiveSessionId);

        layout.MoveSession(C, first.Pane.Id, 99); // The second window's only tab: that window closes.
        Assert.Equal([[A, D, C]], FloatingTabs(layout));
        Assert.Null(layout.FindFloatingWindow(second.Id));
        Assert.Equal(C, layout.ActiveSessionId);
    }

    [Fact]
    public void MoveSession_LastTabOfTheMainActivePaneIntoAWindow_TheMainWindowShowsAnotherPane()
    {
        var layout = WithSessions(A, B, C);
        layout.ApplyPreset(LayoutPreset.Columns2); // [A, C] [B]
        layout.DetachSession(A, null);            // [C] [B] | [A]
        layout.Activate(C);
        var window = layout.FloatingWindows[0];

        layout.MoveSession(C, window.Pane.Id, 99); // The left pane empties: the main window falls back to the right pane.

        Assert.Equal([[], [B]], MainTabs(layout));
        Assert.Equal(layout.Panes[1].Id, layout.MainActivePaneId);
        Assert.Equal(B, layout.MainActiveSessionId);
        Assert.Equal(window.Pane.Id, layout.ActivePaneId);
        Assert.Equal(C, layout.ActiveSessionId);
    }

    [Fact]
    public void CloseFloating_SessionsJoinTheEndOfTheMainActivePane_AndItsShownSessionIsShown()
    {
        var layout = WithSessions(A, B, C, D);
        layout.DetachSession(C, null);
        var window = layout.FloatingWindows[0];
        layout.MoveSession(D, window.Pane.Id, 99); // [A, B] | [C, D]
        layout.Activate(C);                         // The window shows C.
        layout.Activate(A);                         // The user is back in the main window.

        layout.CloseFloating(window.Id);

        Assert.Empty(layout.FloatingWindows);
        Assert.Equal([[A, B, C, D]], MainTabs(layout));
        Assert.Equal(C, layout.ActiveSessionId);
        Assert.Equal(layout.Panes[0].Id, layout.ActivePaneId);
        Assert.Equal(layout.Panes[0].Id, layout.MainActivePaneId);
    }

    [Fact]
    public void CloseFloating_IntoTheMainActivePaneOfASplit_LeavesTheOtherPanes()
    {
        var layout = WithSessions(A, B, C);
        layout.ApplyPreset(LayoutPreset.Columns2); // [A, C] [B]
        layout.Activate(B);                       // Right pane active.
        layout.DetachSession(A, null);            // [C] [B] | [A]
        var window = layout.FloatingWindows[0];
        Assert.Equal(layout.Panes[1].Id, layout.MainActivePaneId);

        layout.CloseFloating(window.Id);

        Assert.Equal([[C], [B, A]], MainTabs(layout));
        Assert.Equal(A, layout.ActiveSessionId);
        Assert.Equal(layout.Panes[1].Id, layout.ActivePaneId);
    }

    [Fact]
    public void CloseFloating_UnknownWindow_RaisesNoChange()
    {
        var layout = WithSessions(A);
        var changes = 0;
        layout.Changed += (_, _) => changes++;

        layout.CloseFloating(Guid.NewGuid());
        layout.CloseAllFloating();

        Assert.Equal(0, changes);
    }

    [Fact]
    public void CloseAllFloating_ActiveSessionInAWindow_IsShownInTheMainWindowAfterwards()
    {
        var layout = WithSessions(A, B, C, D);
        layout.DetachSession(B, null);
        layout.DetachSession(D, null); // [A, C] | [B] | [D], D active
        layout.Activate(B);           // The user works in the first window.

        layout.CloseAllFloating();

        Assert.Empty(layout.FloatingWindows);
        Assert.Equal([[A, C, B, D]], MainTabs(layout));
        Assert.Equal(B, layout.ActiveSessionId);
        Assert.Equal(layout.Panes[0].Id, layout.ActivePaneId);
    }

    [Fact]
    public void CloseAllFloating_ActiveSessionInTheMainWindow_StaysShown()
    {
        var layout = WithSessions(A, B, C);
        layout.DetachSession(C, null);
        layout.Activate(A); // Back in the main window.

        layout.CloseAllFloating();

        Assert.Equal([[A, B, C]], MainTabs(layout));
        Assert.Equal(A, layout.ActiveSessionId);
    }

    [Fact]
    public void CloseAllFloating_IntoAnEmptyMainPane_ShowsAMergedSession()
    {
        var layout = WithSessions(A, B);
        layout.DetachSession(A, null);
        layout.DetachSession(B, null); // Main pane empty, two windows.
        layout.ActivatePane(layout.Panes[0].Id);
        Assert.Null(layout.ActiveSessionId);

        layout.CloseAllFloating();

        Assert.Equal([[A, B]], MainTabs(layout));
        Assert.Equal(A, layout.ActiveSessionId);
    }

    [Fact]
    public void RemoveSession_LastSessionOfAWindow_ClosesIt_AndTheMainWindowIsActiveAgain()
    {
        var layout = WithSessions(A, B);
        layout.DetachSession(B, null);

        layout.RemoveSession(B);

        Assert.Empty(layout.FloatingWindows);
        Assert.Equal(layout.Panes[0].Id, layout.ActivePaneId);
        Assert.Equal(A, layout.ActiveSessionId);
    }

    [Fact]
    public void RemoveSession_LastMainSessionWhileTheMainPaneIsActive_AWindowSessionBecomesActive()
    {
        var layout = WithSessions(A, B);
        layout.DetachSession(B, null);
        layout.Activate(A);

        layout.RemoveSession(A);

        Assert.Equal([[]], MainTabs(layout));
        Assert.Equal(B, layout.ActiveSessionId);
        Assert.Equal(layout.FloatingWindows[0].Pane.Id, layout.ActivePaneId);
        Assert.Equal(layout.Panes[0].Id, layout.MainActivePaneId); // New sessions still open in the main window.
    }

    [Fact]
    public void AddSession_WhileAWindowSessionIsActive_OpensInTheMainWindowAndBecomesActive()
    {
        var layout = WithSessions(A, B);
        layout.DetachSession(B, null);

        layout.AddSession(C);

        Assert.Equal([[A, C]], MainTabs(layout));
        Assert.Equal(C, layout.ActiveSessionId);
        Assert.Equal(layout.Panes[0].Id, layout.ActivePaneId);
    }

    /// <summary>GR.md §9.7 N2: a session can open in a given pane — a detached window's, or a main pane that is not the active one.</summary>
    [Fact]
    public void AddSession_IntoAGivenPane_OpensThere_AndMakesItActive()
    {
        var (inWindow, inMain, nowhere) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var layout = WithSessions(A, B, C);
        layout.ApplyPreset(LayoutPreset.Columns2); // [A, C] [B]
        layout.DetachSession(C, null);             // [A] [B] | [C]
        var (left, right, window) = (layout.Panes[0], layout.Panes[1], layout.FloatingWindows[0]);
        layout.Activate(A); // The user went back to the main window.
        var changes = 0;
        layout.Changed += (_, _) => changes++;

        layout.AddSession(inWindow, window.Pane.Id);

        Assert.Equal([[C, inWindow]], FloatingTabs(layout));
        Assert.Equal([[A], [B]], MainTabs(layout));
        Assert.Equal(inWindow, layout.ActiveSessionId);
        Assert.Equal(window.Pane.Id, layout.ActivePaneId);
        Assert.Equal(left.Id, layout.MainActivePaneId); // The main window keeps its own active pane.
        Assert.Equal(1, changes);

        layout.AddSession(inMain, right.Id);

        Assert.Equal([[A], [B, inMain]], MainTabs(layout));
        Assert.Equal(inMain, layout.ActiveSessionId);
        Assert.Equal(right.Id, layout.MainActivePaneId);

        Assert.Throws<KeyNotFoundException>(() => layout.AddSession(nowhere, Guid.NewGuid()));
        Assert.Null(layout.PaneOf(nowhere));
        Assert.Equal(2, changes);
    }

    [Fact]
    public void ApplyPreset_ShapesTheMainWindowOnly_AndKeepsAWindowSessionActive()
    {
        var layout = WithSessions(A, B, C, D);
        layout.DetachSession(D, null); // [A, B, C] | [D], D active
        var window = layout.FloatingWindows[0];

        layout.ApplyPreset(LayoutPreset.Columns2);

        Assert.Equal([[A, C], [B]], MainTabs(layout));
        Assert.Equal([[D]], FloatingTabs(layout));
        Assert.Equal(window.Pane.Id, layout.ActivePaneId);
        Assert.Equal(D, layout.ActiveSessionId);
        Assert.Equal(layout.Panes[0].Id, layout.MainActivePaneId);
        Assert.Equal(C, layout.MainActiveSessionId); // The main window kept showing its session.

        layout.ApplyPreset(LayoutPreset.Tabs);
        Assert.Equal([[A, C, B]], MainTabs(layout));
        Assert.Equal(D, layout.ActiveSessionId);
        Assert.Equal(C, layout.MainActiveSessionId);
    }

    [Fact]
    public void ApplyPreset_FewerPanes_TheMainActivePaneDisappears_TheKeptPaneTakesOver_WhileAWindowStaysActive()
    {
        var layout = WithSessions(A, B, C);
        layout.ApplyPreset(LayoutPreset.Columns2); // [A, C] [B]
        layout.Activate(B);                       // Right pane is the main active pane.
        layout.DetachSession(A, null);            // [C] [B] | [A]

        layout.ApplyPreset(LayoutPreset.Tabs);

        Assert.Equal([[C, B]], MainTabs(layout));
        Assert.Equal(layout.Panes[0].Id, layout.MainActivePaneId);
        Assert.Equal(B, layout.MainActiveSessionId);
        Assert.Equal(A, layout.ActiveSessionId);
    }

    [Fact]
    public void ActivatePane_AndActivate_MoveTheActivePaneBetweenWindows_TheMainActivePaneOnlyWithinTheMainWindow()
    {
        var layout = WithSessions(A, B, C);
        layout.ApplyPreset(LayoutPreset.Columns2); // [A, C] [B]
        layout.Activate(B);
        layout.DetachSession(C, null);            // [A] [B] | [C]
        var window = layout.FloatingWindows[0];

        layout.ActivatePane(layout.Panes[0].Id);
        Assert.Equal(layout.Panes[0].Id, layout.ActivePaneId);
        Assert.Equal(layout.Panes[0].Id, layout.MainActivePaneId);

        layout.ActivatePane(window.Pane.Id);
        Assert.Equal(window.Pane.Id, layout.ActivePaneId);
        Assert.Equal(layout.Panes[0].Id, layout.MainActivePaneId);

        layout.Activate(B);
        Assert.Equal(layout.Panes[1].Id, layout.ActivePaneId);
        Assert.Equal(layout.Panes[1].Id, layout.MainActivePaneId);
    }

    [Fact]
    public void ActivateNext_OfAPane_SwitchesThatPaneOnly_AndMakesItActive()
    {
        var layout = WithSessions(A, B, C);
        layout.DetachSession(C, null);
        var window = layout.FloatingWindows[0];
        layout.MoveSession(B, window.Pane.Id, 99); // [A] | [C, B], B active
        layout.ActivatePane(layout.Panes[0].Id);

        Assert.True(layout.ActivateNext(window.Pane.Id, forward: true));
        Assert.Equal(C, layout.ActiveSessionId);
        Assert.Equal(window.Pane.Id, layout.ActivePaneId);

        Assert.False(layout.ActivateNext(layout.MainActivePaneId, forward: true)); // One tab in the main window.
        Assert.False(layout.ActivateNext(Guid.NewGuid(), forward: true));
    }

    [Fact]
    public void WindowActiveSessionId_IsTheSessionEachWindowShows()
    {
        var layout = WithSessions(A, B, C, D);
        layout.ApplyPreset(LayoutPreset.Columns2); // [A, B, D] [C]
        layout.DetachSession(D, null);            // [A, B] [C] | [D]
        layout.Activate(B);

        Assert.Equal(B, layout.WindowActiveSessionId(A)); // Hidden tab of the main window: the main window shows B.
        Assert.Equal(B, layout.WindowActiveSessionId(C)); // Another main pane: still the main window's active session.
        Assert.Equal(D, layout.WindowActiveSessionId(D));
        Assert.Null(layout.WindowActiveSessionId(Guid.NewGuid()));
    }

    [Fact]
    public void SetFloatingBounds_RecordsTheNewPlace_WithoutAChange()
    {
        var layout = WithSessions(A, B);
        var id = layout.DetachSession(B, null);
        var changes = 0;
        layout.Changed += (_, _) => changes++;

        layout.SetFloatingBounds(id, Somewhere);
        layout.SetFloatingBounds(Guid.NewGuid(), Somewhere);

        Assert.Equal(Somewhere, layout.FindFloatingWindow(id)?.Bounds);
        Assert.Equal(0, changes);
    }

    [Fact]
    public void ReplaceSession_InAWindow_KeepsTheWindow()
    {
        var layout = WithSessions(A, B);
        layout.DetachSession(B, null);

        layout.ReplaceSession(B, C);

        Assert.Equal([[C]], FloatingTabs(layout));
        Assert.Equal(C, layout.ActiveSessionId);
    }
}
