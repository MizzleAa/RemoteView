using System.Windows;
using RemoteView.App.Sessions;
using RemoteView.App.Views.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// LY-07 review fix M2: where a detached window opens, as a pure rule over a monitor's work area — inside the work area
/// of the monitor where the tab was dropped, over the drop point, never under the taskbar or across to the neighboring
/// monitor (the UI test <c>DetachedWindowTests</c> depends on the desk's monitors; this does not).
/// </summary>
public sealed class DetachPlacementTests
{
    // Three monitors as Windows reports their work areas: the primary with the taskbar at the bottom, a taller one on
    // its right (starting above it), and a smaller one on its left (negative coordinates).
    private static readonly ScreenRect Primary = new(0, 0, 1920, 1032);
    private static readonly ScreenRect RightMonitor = new(1920, -200, 2560, 1400);
    private static readonly ScreenRect LeftMonitor = new(-1600, 100, 1600, 860);

    /// <summary>A detached window of 1024×720 whose tab the pointer held 40 px from the left and 50 px from the top.</summary>
    private static ScreenRect WindowAt(int dropX, int dropY, int width = 1024, int height = 720) =>
        new(dropX - 40, dropY - 50, width, height);

    private static bool Inside(ScreenRect rect, ScreenRect area) =>
        rect.Left >= area.Left && rect.Top >= area.Top
        && rect.Left + rect.Width <= area.Left + area.Width && rect.Top + rect.Height <= area.Top + area.Height;

    private static bool Covers(ScreenRect rect, int x, int y) =>
        x >= rect.Left && x < rect.Left + rect.Width && y >= rect.Top && y < rect.Top + rect.Height;

    [Fact]
    public void FitInto_AWindowThatFits_StaysWhereItWasDropped()
    {
        var window = WindowAt(600, 200);

        Assert.Equal(new ScreenRect(560, 150, 1024, 720), window);
        Assert.Equal(window, window.FitInto(Primary));
    }

    [Fact]
    public void FitInto_PastTheRightEdge_MovesBackOntoTheMonitorOfTheDropPoint_StillUnderThePointer()
    {
        // Dropped 20 px from the primary monitor's right edge: the window would mostly cover the right monitor. It stays
        // on the primary monitor (the drop point's), moved left just enough, and the pointer is still over it.
        var fitted = WindowAt(1900, 300).FitInto(Primary);

        Assert.Equal(new ScreenRect(1920 - 1024, 250, 1024, 720), fitted);
        Assert.True(Inside(fitted, Primary));
        Assert.True(Covers(fitted, 1900, 300));
    }

    [Fact]
    public void FitInto_PastTheBottom_MovesAboveTheTaskbar()
    {
        var fitted = WindowAt(600, 1020).FitInto(Primary);

        Assert.Equal(new ScreenRect(560, 1032 - 720, 1024, 720), fitted);
        Assert.True(Covers(fitted, 600, 1020));
    }

    [Fact]
    public void FitInto_PastTheRightAndTheBottomAtOnce_MovesIntoTheCorner()
    {
        var fitted = WindowAt(1910, 1025).FitInto(Primary);

        Assert.Equal(new ScreenRect(1920 - 1024, 1032 - 720, 1024, 720), fitted);
        Assert.True(Covers(fitted, 1910, 1025));
    }

    [Fact]
    public void FitInto_PastTheLeftAndTheTop_OfAMonitorWithNegativeCoordinates()
    {
        var fitted = WindowAt(-1590, 110, 800, 600).FitInto(LeftMonitor);

        Assert.Equal(new ScreenRect(-1600, 100, 800, 600), fitted);
        Assert.True(Covers(fitted, -1590, 110));
    }

    [Fact]
    public void FitInto_OnAMonitorThatStartsAboveThePrimary_UsesThatMonitorsTop()
    {
        var fitted = WindowAt(2000, -190).FitInto(RightMonitor);

        Assert.Equal(new ScreenRect(1960, -200, 1024, 720), fitted);
        Assert.True(Inside(fitted, RightMonitor));
    }

    [Fact]
    public void FitInto_LargerThanTheWorkArea_ShrinksToIt()
    {
        // Both sides larger: the whole work area.
        Assert.Equal(Primary, new ScreenRect(-300, -100, 2400, 1500).FitInto(Primary));

        // Only the height: shrunk to the work area's height, moved up to its top; the width and left stay.
        Assert.Equal(new ScreenRect(-1500, 100, 1200, 860), new ScreenRect(-1500, 300, 1200, 1400).FitInto(LeftMonitor));
    }

    [Fact]
    public void FitInto_AnEmptyWorkArea_ChangesNothing()
    {
        var window = WindowAt(600, 400);

        Assert.Equal(window, window.FitInto(new ScreenRect(0, 0, 0, 0)));
        Assert.Equal(window, window.FitInto(new ScreenRect(0, 0, 1920, -5)));
    }

    /// <summary>Wherever on a monitor the tab is dropped, the window ends up inside that monitor's work area, over the drop point.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void FitInto_AnyDropPointOfAMonitor_IsInsideItAndCoversThePoint(int monitor)
    {
        var area = new[] { Primary, RightMonitor, LeftMonitor }[monitor];
        var xs = new[] { area.Left, area.Left + 1, area.Left + (area.Width / 2), area.Left + area.Width - 2, area.Left + area.Width - 1 };
        var ys = new[] { area.Top, area.Top + 1, area.Top + (area.Height / 2), area.Top + area.Height - 2, area.Top + area.Height - 1 };
        foreach (var x in xs)
        {
            foreach (var y in ys)
            {
                var fitted = WindowAt(x, y).FitInto(area);

                Assert.True(Inside(fitted, area), $"({x}, {y}) on monitor {monitor}: {fitted} is not inside {area}");
                Assert.True(Covers(fitted, x, y), $"({x}, {y}) on monitor {monitor}: {fitted} does not cover the drop point");
                Assert.Equal((1024, 720), (fitted.Width, fitted.Height)); // Every monitor here is larger than the window.
            }
        }
    }
}

/// <summary>
/// LY-07 review fixes M2 and m8: when a tab drag counts as cancelled (WPF's default rule: Esc, or a second mouse button),
/// and whether a drag that ended detaches the tab — only an uncancelled drop outside the app's windows does.
/// </summary>
public sealed class TabDragRulesTests
{
    private const DragDropKeyStates Left = DragDropKeyStates.LeftMouseButton;
    private const DragDropKeyStates Right = DragDropKeyStates.RightMouseButton;
    private const DragDropKeyStates Middle = DragDropKeyStates.MiddleMouseButton;

    [Theory]
    [InlineData(false, Left, false)] // Dragging with the left button.
    [InlineData(false, Left | DragDropKeyStates.ShiftKey | DragDropKeyStates.ControlKey | DragDropKeyStates.AltKey, false)] // Keys do not count.
    [InlineData(false, DragDropKeyStates.None, false)] // Released: a drop, not a cancel.
    [InlineData(true, Left, true)] // Esc.
    [InlineData(true, DragDropKeyStates.None, true)]
    [InlineData(false, Left | Right, true)] // A second button (m8).
    [InlineData(false, Left | Middle, true)]
    [InlineData(false, Right | Middle, true)]
    [InlineData(false, Left | Right | Middle, true)]
    [InlineData(false, Right, false)] // One button, whichever: still dragging.
    public void IsCancel_EscOrTwoMouseButtons(bool escapePressed, DragDropKeyStates keys, bool cancelled) =>
        Assert.Equal(cancelled, TabDragRules.IsCancel(escapePressed, keys));

    [Theory]
    [InlineData(false, false, false, true)] // Dropped outside the app (the desktop, another app's window): detach.
    [InlineData(false, false, true, false)] // Over a window of the app: a tab strip or an empty pane took it, or no request.
    [InlineData(true, false, false, false)] // Cancelled (Esc, a second button) with the pointer outside the app (m8).
    [InlineData(true, false, true, false)]
    [InlineData(false, true, false, false)] // The session is closing.
    public void ShouldDetach_OnlyAnUncancelledDropOutsideTheApp(bool cancelled, bool sessionClosing, bool overOwnWindow, bool detaches) =>
        Assert.Equal(detaches, TabDragRules.ShouldDetach(cancelled, sessionClosing, overOwnWindow));

    /// <summary>
    /// The pane's latch (the state <c>PaneView</c> keeps for one drag) records a cancel from any QueryContinueDrag of the
    /// drag: a second button pressed and released again before the drop still cancelled the drag (WPF ended it at that
    /// moment), so the tab does not detach. The next drag starts uncancelled.
    /// </summary>
    [Fact]
    public void ADragThatWasCancelledOnce_DoesNotDetach_WhateverFollows_UntilTheNextDrag()
    {
        var drag = new TabDragCancelLatch();
        drag.Start();
        drag.Query(false, Left);
        drag.Query(false, Left);
        Assert.False(drag.IsCancelled);

        drag.Query(false, Left | Right); // The second button: WPF cancels here.
        drag.Query(false, Left);
        drag.Query(false, DragDropKeyStates.None); // Released: would be a drop.

        Assert.True(drag.IsCancelled);
        Assert.False(drag.ShouldDetach(sessionClosing: false, overOwnWindow: false));

        drag.Start(); // A new drag.
        drag.Query(false, Left);
        drag.Query(false, DragDropKeyStates.None);
        Assert.False(drag.IsCancelled);
        Assert.True(drag.ShouldDetach(sessionClosing: false, overOwnWindow: false));
        Assert.False(drag.ShouldDetach(sessionClosing: false, overOwnWindow: true));
        Assert.False(drag.ShouldDetach(sessionClosing: true, overOwnWindow: false));
    }

    /// <summary>Esc during the drag latches like a second button.</summary>
    [Fact]
    public void Escape_Latches()
    {
        var drag = new TabDragCancelLatch();
        drag.Start();

        drag.Query(true, Left);
        drag.Query(false, Left);

        Assert.True(drag.IsCancelled);
        Assert.False(drag.ShouldDetach(sessionClosing: false, overOwnWindow: false));
    }
}
