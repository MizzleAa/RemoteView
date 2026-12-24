using System.Windows;

namespace RemoteView.App.Views.Sessions;

/// <summary>
/// The decisions of a tab drag (LY-07) that <see cref="PaneView"/> applies, kept pure so they are unit tested without a
/// desktop: when WPF cancels the drag, and whether a drag that ended detaches the tab into its own window. Where that
/// window goes is <see cref="RemoteView.App.Sessions.ScreenRect.FitInto"/>.
/// </summary>
internal static class TabDragRules
{
    /// <summary>
    /// Whether WPF cancels the drag at this point (DragAction.Cancel, its default QueryContinueDrag handling): Esc is
    /// pressed, or two or more mouse buttons are down. A cancelled drag ends without a drop, and must not detach the tab
    /// either (review fix m8: a second button pressed during the drag cancelled it, yet the tab still detached when the
    /// pointer was outside the app).
    /// </summary>
    public static bool IsCancel(bool escapePressed, DragDropKeyStates keyStates)
    {
        var buttons = (keyStates.HasFlag(DragDropKeyStates.LeftMouseButton) ? 1 : 0)
            + (keyStates.HasFlag(DragDropKeyStates.MiddleMouseButton) ? 1 : 0)
            + (keyStates.HasFlag(DragDropKeyStates.RightMouseButton) ? 1 : 0);
        return escapePressed || buttons >= 2;
    }

    /// <summary>
    /// Whether a tab drag that ended detaches the tab. Not when it was cancelled (<see cref="IsCancel"/>) or the session
    /// is closing; otherwise the drop point decides: over a window of this app nothing more happens (a tab strip or an
    /// empty pane took the tab, or it was the session area or the sidebar, which take no tab — no request); anywhere else,
    /// the desktop or another app's window, the tab detaches. The drop effect does not count: an app under the pointer (a
    /// browser, an editor) may accept any drag and report Move.
    /// </summary>
    public static bool ShouldDetach(bool cancelled, bool sessionClosing, bool overOwnWindow) =>
        !cancelled && !sessionClosing && !overOwnWindow;
}

/// <summary>
/// Whether the running tab drag was cancelled — the state <see cref="PaneView"/> keeps for one drag (review fix m8): WPF
/// ends a drag as cancelled at the first QueryContinueDrag that is a cancel (<see cref="TabDragRules.IsCancel"/>), so a
/// second button pressed and released again before the drop still cancelled it. One cancel latches until the next drag
/// starts; the drag that ended then detaches the tab only by <see cref="TabDragRules.ShouldDetach"/>.
/// </summary>
internal sealed class TabDragCancelLatch
{
    /// <summary>The running (or last) drag was cancelled.</summary>
    public bool IsCancelled { get; private set; }

    /// <summary>A new drag starts: not cancelled.</summary>
    public void Start() => IsCancelled = false;

    /// <summary>One QueryContinueDrag of the drag: a cancel latches.</summary>
    public void Query(bool escapePressed, DragDropKeyStates keyStates)
    {
        if (TabDragRules.IsCancel(escapePressed, keyStates))
        {
            IsCancelled = true;
        }
    }

    /// <summary>The drag ended: whether the tab detaches (never after a cancel).</summary>
    public bool ShouldDetach(bool sessionClosing, bool overOwnWindow) =>
        TabDragRules.ShouldDetach(IsCancelled, sessionClosing, overOwnWindow);
}
