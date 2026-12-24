using RemoteView.Core.Sessions;
using RemoteView.Rdp.Settings;

namespace RemoteView.Rdp.ActiveX;

/// <summary>Result of <see cref="IRdpControl.RequestClose"/> (ActiveX <c>ControlCloseStatus</c>).</summary>
internal enum RdpCloseStatus
{
    /// <summary><c>controlCloseCanProceed</c>: close now (also returned when the connection already ended).</summary>
    CanProceed = 0,

    /// <summary><c>controlCloseWaitForEvents</c>: wait for OnDisconnected or OnConfirmClose.</summary>
    WaitForEvents = 1,
}

/// <summary>
/// <c>IMsTscAx.Connected</c> (a short). Values from Microsoft Learn, IMsTscAx::Connected (checked 2026-12-18).
/// </summary>
internal enum RdpConnectionState
{
    /// <summary>0: the control is not connected.</summary>
    NotConnected = 0,

    /// <summary>1: the control is connected.</summary>
    Connected = 1,

    /// <summary>2: the control is establishing a connection.</summary>
    Connecting = 2,
}

/// <summary>Arguments of <c>IMsRdpClient9.UpdateSessionDisplaySettings</c>, already validated by <see cref="RdpDisplayMath"/>.</summary>
internal readonly record struct RdpDisplayUpdate(
    uint DesktopWidth,
    uint DesktopHeight,
    uint PhysicalWidthMm,
    uint PhysicalHeightMm,
    uint DesktopScaleFactor,
    uint DeviceScaleFactor);

/// <summary>
/// One RDP ActiveX instance as <see cref="RdpSession"/> sees it. <see cref="RdpAxControl"/> is the only implementation
/// over MSTSCLib (tests use a fake). Members throw the COM-mapped exception on failure; RdpSession guards and logs
/// every call. UI thread only.
/// </summary>
internal interface IRdpControl : IDisposable
{
    /// <summary>The CoClass the control was created from (for logs and diagnostics).</summary>
    string ClassName { get; }

    /// <summary>Applies every pre-connect setting. Returns false when a required setting (server, port) failed.</summary>
    bool Apply(RdpConnectPlan plan);

    void Connect();

    void Disconnect();

    RdpCloseStatus RequestClose();

    /// <summary><c>Connected</c>: whether the control still holds (or is establishing) a connection.</summary>
    RdpConnectionState GetConnectionState();

    int GetExtendedDisconnectReason();

    /// <summary><c>GetErrorDescription</c>: the OS-localized text (may be empty).</summary>
    string GetErrorDescription(int reason, int extendedReason);

    void UpdateSessionDisplaySettings(RdpDisplayUpdate update);

    /// <summary><c>Reconnect(w, h)</c> (resize fallback). Returns true when the reconnect started.</summary>
    bool Reconnect(uint width, uint height);

    void SetSmartSizing(bool enabled);

    void SetFullScreen(bool fullScreen);

    /// <summary><c>IMsRdpClientNonScriptable.SendKeys</c> with scan codes (parallel arrays, at most 20 keys).</summary>
    void SendKeys(int[] scanCodes, bool[] keyUp);

    /// <summary>Moves keyboard focus into the control.</summary>
    void Focus();

    /// <summary>
    /// The monitor the control is on: its size in physical pixels and its scale in percent (100 = 96 dpi). The ActiveX
    /// goes full screen on that monitor (RDP-HOSTING-GUIDE §6). Not an ActiveX call: WinForms screen and DPI data.
    /// </summary>
    SessionDisplay GetMonitorDisplay();
}

/// <summary>
/// The ActiveX events RdpSession reacts to (IMsTscAxEvents, forwarded by RdpEventSink on the UI thread).
/// </summary>
internal interface IRdpControlEvents
{
    void OnConnecting();

    void OnConnected();

    void OnLoginComplete();

    void OnDisconnected(int reason);

    void OnFatalError(int errorCode);

    void OnWarning(int warningCode);

    void OnLogonError(int errorCode);

    void OnAutoReconnecting(int reason, bool networkAvailable, int attempt, int maxAttempts);

    void OnAutoReconnected();

    void OnEnterFullScreenMode();

    void OnLeaveFullScreenMode();

    void OnRequestFullScreenChange(bool goFullScreen);

    void OnRequestContainerMinimize();

    void OnFocusReleased(int direction);

    /// <summary>OnConfirmClose. Returns <c>pfAllowClose</c>.</summary>
    bool OnConfirmClose();

    void OnRemoteDesktopSizeChange(int width, int height);

    void OnAuthenticationWarning(bool displayed);

    void OnNetworkStatusChanged(uint qualityLevel, int bandwidth, int roundTripTime);
}
