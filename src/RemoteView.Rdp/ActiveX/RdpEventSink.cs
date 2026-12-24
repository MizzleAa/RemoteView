using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using MSTSCLib;

namespace RemoteView.Rdp.ActiveX;

/// <summary>
/// <c>IMsTscAxEvents</c> sink, connected with <see cref="AxHost.ConnectionPointCookie"/> (the same mechanism as
/// AxImp-generated wrappers). Events arrive on the UI thread. Every handler is guarded: an exception is logged and
/// never crosses the COM boundary. Unused events are implemented as no-ops (RDP-HOSTING-GUIDE §1.1).
/// </summary>
/// <remarks>
/// Verified 2026-12-18 on .NET 10 with mstscax 10.0.26100.10248: the runtime's IDispatch CCW delivers the events for
/// an internal class with <see cref="ClassInterfaceType.None"/>.
/// </remarks>
[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
internal sealed class RdpEventSink(IRdpControlEvents target, ILogger logger) : IMsTscAxEvents
{
    public void OnConnecting() => Guard(nameof(OnConnecting), target.OnConnecting);

    public void OnConnected() => Guard(nameof(OnConnected), target.OnConnected);

    public void OnLoginComplete() => Guard(nameof(OnLoginComplete), target.OnLoginComplete);

    public void OnDisconnected(int discReason) => Guard(nameof(OnDisconnected), () => target.OnDisconnected(discReason));

    public void OnEnterFullScreenMode() => Guard(nameof(OnEnterFullScreenMode), target.OnEnterFullScreenMode);

    public void OnLeaveFullScreenMode() => Guard(nameof(OnLeaveFullScreenMode), target.OnLeaveFullScreenMode);

    public void OnChannelReceivedData(string chanName, string data)
    {
        // Virtual channels are not used.
    }

    public void OnRequestGoFullScreen() =>
        Guard(nameof(OnRequestGoFullScreen), () => target.OnRequestFullScreenChange(goFullScreen: true));

    public void OnRequestLeaveFullScreen() =>
        Guard(nameof(OnRequestLeaveFullScreen), () => target.OnRequestFullScreenChange(goFullScreen: false));

    public void OnFatalError(int errorCode) => Guard(nameof(OnFatalError), () => target.OnFatalError(errorCode));

    public void OnWarning(int warningCode) => Guard(nameof(OnWarning), () => target.OnWarning(warningCode));

    public void OnRemoteDesktopSizeChange(int width, int height) =>
        Guard(nameof(OnRemoteDesktopSizeChange), () => target.OnRemoteDesktopSizeChange(width, height));

    public void OnIdleTimeoutNotification() => logger.LogInformation("RDP idle timeout notification");

    public void OnRequestContainerMinimize() => Guard(nameof(OnRequestContainerMinimize), target.OnRequestContainerMinimize);

    public void OnConfirmClose(out bool pfAllowClose)
    {
        var allowClose = true;
        Guard(nameof(OnConfirmClose), () => allowClose = target.OnConfirmClose());
        pfAllowClose = allowClose;
    }

    public void OnReceivedTSPublicKey(string publicKey, out bool pfContinueLogon)
    {
        // Only raised when NotifyTSPublicKey is enabled (it is not). Continue the logon.
        pfContinueLogon = true;
    }

    public void OnAutoReconnecting(int disconnectReason, int attemptCount, out AutoReconnectContinueState pArcContinueStatus)
    {
        // Legacy event; OnAutoReconnecting2 carries the same information and drives the state.
        pArcContinueStatus = AutoReconnectContinueState.autoReconnectContinueAutomatic;
    }

    public void OnAuthenticationWarningDisplayed() =>
        Guard(nameof(OnAuthenticationWarningDisplayed), () => target.OnAuthenticationWarning(displayed: true));

    public void OnAuthenticationWarningDismissed() =>
        Guard(nameof(OnAuthenticationWarningDismissed), () => target.OnAuthenticationWarning(displayed: false));

    public void OnRemoteProgramResult(string bstrRemoteProgram, RemoteProgramResult lError, bool vbIsExecutable)
    {
        // RemoteApp is not used.
    }

    public void OnRemoteProgramDisplayed(bool vbDisplayed, uint uDisplayInformation)
    {
        // RemoteApp is not used.
    }

    public void OnRemoteWindowDisplayed(bool vbDisplayed, ref _RemotableHandle hwnd, RemoteWindowDisplayedAttribute windowAttribute)
    {
        // RemoteApp is not used.
    }

    public void OnLogonError(int lError) => Guard(nameof(OnLogonError), () => target.OnLogonError(lError));

    public void OnFocusReleased(int iDirection) => Guard(nameof(OnFocusReleased), () => target.OnFocusReleased(iDirection));

    public void OnUserNameAcquired(string bstrUserName)
    {
        // The user name is not logged (personal data).
    }

    public void OnMouseInputModeChanged(bool fMouseModeRelative)
    {
        // Relative mouse mode is not used.
    }

    public void OnServiceMessageReceived(string serviceMessage) => logger.LogInformation("RDP service message received");

    public void OnConnectionBarPullDown()
    {
        // Nothing to do: the connection bar is handled by the control.
    }

    public void OnNetworkStatusChanged(uint qualityLevel, int bandwidth, int rtt) =>
        Guard(nameof(OnNetworkStatusChanged), () => target.OnNetworkStatusChanged(qualityLevel, bandwidth, rtt));

    public void OnDevicesButtonPressed()
    {
        // Nothing to do: device redirection is configured before connecting.
    }

    public void OnAutoReconnected() => Guard(nameof(OnAutoReconnected), target.OnAutoReconnected);

    public void OnAutoReconnecting2(int disconnectReason, bool networkAvailable, int attemptCount, int maxAttemptCount) =>
        Guard(
            nameof(OnAutoReconnecting2),
            () => target.OnAutoReconnecting(disconnectReason, networkAvailable, attemptCount, maxAttemptCount));

    private void Guard(string eventName, Action handler)
    {
        try
        {
            handler();
        }
        catch (Exception ex)
        {
            // An exception must not reach the ActiveX (it would be swallowed there anyway, leaving no trace).
            logger.LogError(ex, "RDP event handler {EventName} failed", eventName);
        }
    }
}
