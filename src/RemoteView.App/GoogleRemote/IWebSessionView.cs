using System.Windows;

namespace RemoteView.App.GoogleRemote;

/// <summary>
/// The view side of an in-app Google Remote session (B, docs/plans/GR.md §5.7). Only <c>Views.Sessions.SessionView</c>
/// uses it: view models never see this type. <see cref="HostElement"/> holds the session's one WPF WebView2 control — made
/// with the session, moved between panes and windows together with the session view, never recreated; the session
/// disposes it.
/// </summary>
internal interface IWebSessionView
{
    /// <summary>
    /// The frame of the session's WebView2 (WPF): the control moves into it once its browser has started in the app's start
    /// window (review fix M1·M2). The WebView2 is an HwndHost: nothing WPF is drawn over it, and the frame is hidden while
    /// the status screen shows (DESIGN-SYSTEM §6).
    /// </summary>
    FrameworkElement HostElement { get; }

    /// <summary>
    /// The web page has the keyboard focus: WPF GotFocus / LostFocus of the control, which raises them from its controller
    /// (no reflection on the controller, GR-S0 pre-test). When the browser ends, it turns false only after the session
    /// raised its error, so the view can still tell that the page had the keyboard (review fix m1).
    /// </summary>
    bool HasFocus { get; }
}
