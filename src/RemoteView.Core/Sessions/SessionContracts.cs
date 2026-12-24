using RemoteView.Core.Model;

namespace RemoteView.Core.Sessions;

// Session contracts (docs/plans/MVP.md §4.2, docs/plans/GR.md §5.3). Interfaces and types only. RDP sessions are
// implemented by RemoteView.Rdp, Google Remote sessions by RemoteView.App (GoogleRemote folder).

/// <summary>
/// Session lifecycle (docs/ARCHITECTURE.md §5, Google Remote §5A). Google Remote sessions use a subset: no
/// <see cref="Reconnecting"/>, and <see cref="LoggingOn"/> only for the in-app Google sign-in page.
/// </summary>
public enum SessionState
{
    /// <summary>Created; not connected yet.</summary>
    Idle,

    /// <summary>Connecting: name resolution, transport, credentials (NLA) and the server certificate.</summary>
    Connecting,

    /// <summary>
    /// The transport is connected (OnConnected) but nobody is logged on yet (OnLoginComplete). The remote logon screen
    /// can show here and need input (no NLA, a logon banner, a password change): show the remote desktop and let the
    /// keyboard in. Dynamic resolution and full screen wait for <see cref="Connected"/>.
    /// </summary>
    LoggingOn,

    /// <summary>Logged on (OnLoginComplete).</summary>
    Connected,

    /// <summary>The ActiveX is re-establishing a dropped connection by itself (automatic reconnection).</summary>
    Reconnecting,

    /// <summary>Disconnect requested; waiting for OnDisconnected.</summary>
    Disconnecting,

    /// <summary>Ended normally: this user, a remote log off or disconnect, or the server.</summary>
    Disconnected,

    /// <summary>
    /// Ended with an error (<see cref="IRdpSession.LastDisconnect"/> or <see cref="IGoogleRemoteSession.Problem"/> says why).
    /// </summary>
    Error,
}

public enum DisconnectKind
{
    LocalUser,
    RemoteUser,
    Server,
    Network,
    Authentication,
    Fatal,
    Unknown,
}

/// <summary>Why a session ended: ActiveX discReason, ExtendedDisconnectReason, classification and Windows description.</summary>
public sealed record DisconnectInfo(int Reason, int ExtendedReason, DisconnectKind Kind, string Description);

/// <summary>Display size in physical pixels. <see cref="ScalePercent"/> 100 = 96 dpi.</summary>
public readonly record struct SessionDisplay(int Width, int Height, int ScalePercent);

/// <summary>
/// What every remote session has in common (RDP and Google Remote, D12). Every member must be called on the UI (STA)
/// thread. Events are raised on that thread after the session has finished its own bookkeeping; a subscriber that
/// throws is logged and skipped (the other subscribers still run and the exception does not reach the caller).
/// </summary>
public interface IRemoteSession : IDisposable
{
    Guid Id { get; }

    /// <summary>Saved connection id, or null for a quick connection.</summary>
    Guid? ConnectionId { get; }

    string DisplayName { get; }

    SessionState State { get; }

    DateTimeOffset? ConnectedAt { get; }

    event EventHandler? StateChanged;

    /// <summary>Raised on Ctrl+Alt+Left/Right (focus release hotkeys), after the control's own event has returned.</summary>
    event EventHandler? FocusReleased;

    /// <summary>UI thread. Applies every pre-connect setting, then connects (or opens).</summary>
    void Connect();

    void Disconnect();

    void Reconnect();

    /// <summary>
    /// Gives the keyboard focus to the remote desktop. The control does not take it by itself when it connects, so call
    /// this for the active session (also once it reaches <see cref="SessionState.LoggingOn"/> or <see cref="SessionState.Connected"/>).
    /// A session without a remote screen in the app (a browser window) ignores it.
    /// </summary>
    void FocusSession();

    /// <summary>
    /// Called when the pane size changes. RDP debounces inside the session and applies it while
    /// <see cref="SessionState.Connected"/>; Google Remote ignores it.
    /// </summary>
    void UpdateDisplay(SessionDisplay display);

    /// <summary>
    /// Ends the session and cleans up. RDP: RequestClose/Disconnect, wait for OnDisconnected (up to
    /// <paramref name="timeout"/>); when the timeout passes while the control is still connected, it disconnects first
    /// and waits a short grace period more. Google Remote: closes only what it opened, without waiting for it.
    /// </summary>
    Task CloseAsync(TimeSpan timeout);
}

/// <summary>
/// An RDP session: the RDP-only members. The shared ones are on <see cref="IRemoteSession"/> (moved there unchanged, so
/// existing implementations still compile).
/// </summary>
public interface IRdpSession : IRemoteSession
{
    string Host { get; }

    DisconnectInfo? LastDisconnect { get; }

    (int Width, int Height)? RemoteSize { get; }

    bool IsFullScreen { get; }

    event EventHandler? FullScreenChanged;

    /// <summary>The full-screen connection bar asked to minimize the app (raised after the ActiveX event has returned).</summary>
    event EventHandler? MinimizeRequested;

    event EventHandler? RemoteSizeChanged;

    /// <summary>Sends Ctrl+Alt+Del to the remote computer while <see cref="SessionState.Connected"/> or <see cref="SessionState.LoggingOn"/>.</summary>
    void SendCtrlAltDel();

    /// <summary>Enters or leaves full screen while <see cref="SessionState.Connected"/>.</summary>
    void SetFullScreen(bool fullScreen);
}

public interface IRdpSessionFactory
{
    IRdpSession Create(ResolvedConnection connection);
}

/// <summary>Why a Google Remote session is in <see cref="SessionState.Error"/> or <see cref="SessionState.Disconnected"/> (GR-02, GR-03).</summary>
public enum GoogleRemoteProblem
{
    /// <summary>No problem.</summary>
    None,

    /// <summary>(A) Neither Edge nor Chrome is installed (the emergency browser window picks one automatically, D16).</summary>
    BrowserMissing,

    /// <summary>(A) The browser process could not be started.</summary>
    LaunchFailed,

    /// <summary>(A) The tracked browser window was closed (together with <see cref="SessionState.Disconnected"/>).</summary>
    WindowClosed,

    /// <summary>(B) The WebView2 runtime is not installed.</summary>
    WebViewRuntimeMissing,

    /// <summary>(B) The WebView2 environment or control could not be created, or its browser process ended.</summary>
    WebViewFailed,

    /// <summary>(B) The page could not be opened (network and the like).</summary>
    NavigationFailed,

    /// <summary>(B) Google refused to sign in inside this browser.</summary>
    SignInBlocked,

    /// <summary>(B) The page tried to go outside the allow list (for example a company single sign-on page).</summary>
    UnsupportedPage,
}

/// <summary>
/// A Google Remote session: a browser window (A) or an in-app WebView2 (B). <see cref="IRemoteSession.StateChanged"/>
/// is raised when any of <see cref="IRemoteSession.State"/>, <see cref="Problem"/>, <see cref="DeviceUrl"/> or
/// <see cref="CanBringToFront"/> changes. <see cref="SessionState.Reconnecting"/> is never used.
/// </summary>
public interface IGoogleRemoteSession : IRemoteSession
{
    /// <summary>
    /// How this session opened: (B) in the app, or (A) the emergency browser window ("브라우저로 열기"). Never the
    /// connection's stored way (docs/plans/GR.md §9).
    /// </summary>
    GoogleRemoteLaunch Launch { get; }

    /// <summary>
    /// The device link that is open (normalized). (B) changes it when the user picks a device in the device list. Null
    /// while the device list is open.
    /// </summary>
    string? DeviceUrl { get; }

    GoogleRemoteProblem Problem { get; }

    /// <summary>(A) The browser window was found and is tracked: [Go to window] works. Always false for (B).</summary>
    bool CanBringToFront { get; }

    /// <summary>(A) Restores the tracked window and brings it to the front. False when there is no such window.</summary>
    bool BringToFront();
}

public interface IGoogleRemoteSessionFactory
{
    /// <summary>
    /// Creates a session for <paramref name="connection"/> (its <see cref="ResolvedConnection.Protocol"/> must be
    /// <see cref="ConnectionProtocol.GoogleRemote"/>). UI thread.
    /// </summary>
    IGoogleRemoteSession Create(ResolvedConnection connection);
}
