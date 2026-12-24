namespace RemoteView.App.Services;

/// <summary>
/// Where the keyboard focus is, as far as the session workspace needs to know before it gives a session that just
/// became usable the focus (ARCHITECTURE §6.3): RemoteView never takes the focus from another app, from a session the
/// user is typing into, or from the shell control the user moved it to. Implemented by the view layer
/// (<c>Views.Sessions.KeyboardFocusState</c>). UI thread only.
/// </summary>
public interface IKeyboardFocusState
{
    /// <summary>
    /// The window that shows this session — the main window or the detached window it is in (LY-07) — is the active
    /// window (not minimized, not behind another app or another window of the app, no modal on top).
    /// </summary>
    bool IsWindowActive(Guid sessionId);

    /// <summary>
    /// The session whose remote desktop (its RDP window, or the page of an in-app Google Remote session) has the keyboard
    /// focus, or null. One on screen first: the page of a hidden tab may still count as focused, because its browser has
    /// not said otherwise yet or Windows gave it the focus back (docs/plans/GR.md §9.7 N1).
    /// </summary>
    Guid? FocusedSessionId { get; }

    /// <summary>
    /// A visible control of the active main window or detached window outside the sessions has the keyboard focus — the
    /// first sidebar button after Ctrl+Alt+← / →, or wherever the user moved it from there. The window itself does not
    /// count (WPF puts the focus there when the focused control disappears).
    /// </summary>
    bool ShellHasFocus { get; }
}
