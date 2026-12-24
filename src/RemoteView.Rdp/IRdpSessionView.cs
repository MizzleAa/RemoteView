namespace RemoteView.Rdp;

/// <summary>
/// View-side access to an RDP session's WinForms host (docs/plans/MVP.md §4.3). Implemented by every session that
/// <see cref="RdpSessionFactory"/> creates. Only the App's SessionView casts <c>IRdpSession</c> to this interface.
/// </summary>
public interface IRdpSessionView
{
    /// <summary>
    /// The host panel to place in <c>WindowsFormsHost.Child</c>. It lives as long as the session (the ActiveX inside it
    /// is replaced only for a new connection after a fatal error), so keep the same instance across tab switches and
    /// layout changes: show/hide it, never recreate it. It is disposed by <c>IRdpSession.Dispose</c>; detach it from
    /// the WindowsFormsHost before disposing the session.
    /// </summary>
    /// <remarks>
    /// The panel carries no UI text. Set its <c>AccessibleName</c> (and <c>AccessibleDescription</c> if useful) from the
    /// App's localized strings after creating the session, for example "원격 화면: web-01". Both can be set at any time
    /// without recreating the handle. Do not change properties that recreate the handle (RightToLeft and the like).
    /// </remarks>
    System.Windows.Forms.Control HostControl { get; }
}
