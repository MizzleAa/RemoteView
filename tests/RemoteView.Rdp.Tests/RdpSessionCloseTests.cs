using RemoteView.Core.Sessions;
using RemoteView.Rdp.ActiveX;

namespace RemoteView.Rdp.Tests;

/// <summary>
/// The close after OnConfirmClose, and a Disconnect() that fails while the control is still ending the connection
/// (real-server finding 2026-12-19, RDP-HOSTING-GUIDE §2-5). Once the close is confirmed the control drops the
/// connection by itself, so the session waits for OnDisconnected and keeps its reason. Before, it called Disconnect(),
/// got E_FAIL, took that for "already disconnected" and released the ActiveX before the event came.
/// Same fake ActiveX and hand-driven dispatcher/timers as <see cref="RdpSessionTests"/>.
/// </summary>
public sealed partial class RdpSessionTests
{
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public void ConfirmedClose_ReleasesOnlyAfterOnDisconnected_KeepingItsReason() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;
        var close = h.Session.CloseAsync(CloseTimeout);

        Assert.True(h.Events.OnConfirmClose());
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        h.Time.Advance(RdpSession.ConfirmedCloseGrace - TimeSpan.FromMilliseconds(1));
        h.Dispatcher.RunPending();

        // The control is dropping the connection by itself: nothing called, nothing released, no reason made up.
        Assert.Equal(["Apply", "Connect", "RequestClose"], h.Control.Calls);
        Assert.False(close.IsCompleted);
        Assert.Null(h.Session.LastDisconnect);

        h.Events.OnDisconnected(1);
        Assert.False(h.Control.Disposed); // Never released inside its own event.
        h.Dispatcher.RunPending();

        // The reason is the event's (with its Windows description), and the ActiveX went only after it.
        Assert.True(close.IsCompletedSuccessfully);
        Assert.Equal(["Apply", "Connect", "RequestClose", "Dispose"], h.Control.Calls);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(new DisconnectInfo(1, 0, DisconnectKind.LocalUser, "description 1/0"), h.Session.LastDisconnect);
        Assert.Equal(1, h.Logs.Count("disconnected: reason 1 (0x1)"));
        Assert.Equal(
            [SessionState.Connecting, SessionState.LoggingOn, SessionState.Connected, SessionState.Disconnecting, SessionState.Disconnected],
            h.States);

        // The wait ended with the connection: nothing calls Disconnect() later.
        h.Time.Advance(TimeSpan.FromSeconds(10));
        h.Dispatcher.RunPending();
        Assert.Equal(0, h.Control.Count("Disconnect"));
        Assert.Equal(0, h.Logs.Count("before the close timeout"));
    });

    [Fact]
    public void ConfirmedClose_NoEventWithinTheGrace_CallsDisconnectOnce_ThenReleasesOnTheEvent() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;
        h.Control.ConnectionState = RdpConnectionState.Connected; // The disconnection has not started.
        var close = h.Session.CloseAsync(CloseTimeout);
        Assert.True(h.Events.OnConfirmClose());

        h.Time.Advance(RdpSession.ConfirmedCloseGrace);
        h.Dispatcher.RunPending();

        Assert.Equal(1, h.Control.Count("Disconnect"));
        Assert.Equal(1, h.Logs.Count("after the close was confirmed and the control still reports Connected"));
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        Assert.False(close.IsCompleted);

        h.Time.Advance(TimeSpan.FromSeconds(1)); // Still inside the close timeout.
        h.Dispatcher.RunPending();
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(new DisconnectInfo(1, 0, DisconnectKind.LocalUser, "description 1/0"), h.Session.LastDisconnect);
        Assert.Equal(1, h.Control.Count("Disconnect"));
        Assert.Equal(0, h.Logs.Count("before the close timeout"));
    });

    [Fact]
    public void ConfirmedClose_DisconnectFailsWithEFail_KeepsWaitingForOnDisconnected() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;
        h.Control.ConnectionState = RdpConnectionState.Connected;
        h.Control.DisconnectException = FakeRdpControl.Failure; // E_FAIL, as on the real server …
        h.Control.ConnectionStateWhenDisconnectFails = RdpConnectionState.Connected; // … while the control ends the connection.
        var close = h.Session.CloseAsync(CloseTimeout);
        Assert.True(h.Events.OnConfirmClose());

        h.Time.Advance(RdpSession.ConfirmedCloseGrace);
        h.Dispatcher.RunPending();

        // Not taken for "already disconnected": the session keeps waiting and keeps the ActiveX.
        Assert.Equal(1, h.Control.Count("Disconnect"));
        Assert.Contains("RDP call Disconnect failed: COMException HRESULT 0x80004005", h.Logs.AllText, StringComparison.Ordinal);
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        Assert.Null(h.Session.LastDisconnect);
        Assert.False(h.Control.Disposed);
        Assert.False(close.IsCompleted);

        h.Time.Advance(TimeSpan.FromSeconds(1));
        h.Dispatcher.RunPending();
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(new DisconnectInfo(1, 0, DisconnectKind.LocalUser, "description 1/0"), h.Session.LastDisconnect);
        Assert.Equal(1, h.Logs.Count("disconnected: reason 1 (0x1)"));
        Assert.Equal(1, h.Control.Count("Disconnect"));
    });

    [Fact]
    public void ConfirmedClose_ControlAlreadyDroppedTheConnection_WaitsForTheLateEventWithoutCallingDisconnect() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;
        var close = h.Session.CloseAsync(CloseTimeout);
        Assert.True(h.Events.OnConfirmClose());
        h.Control.ConnectionState = RdpConnectionState.NotConnected; // Dropped; OnDisconnected is late.

        h.Time.Advance(RdpSession.ConfirmedCloseGrace);
        h.Dispatcher.RunPending();
        Assert.Equal(0, h.Control.Count("Disconnect"));
        Assert.Equal(1, h.Logs.Count("the control already dropped the connection"));
        Assert.False(close.IsCompleted);

        h.Time.Advance(TimeSpan.FromSeconds(1));
        h.Dispatcher.RunPending();
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.Equal(new DisconnectInfo(1, 0, DisconnectKind.LocalUser, "description 1/0"), h.Session.LastDisconnect);
        Assert.Equal(["Apply", "Connect", "RequestClose", "Dispose"], h.Control.Calls);
    });

    [Fact]
    public void ConfirmedClose_ControlDroppedTheConnectionButNoEventCame_ReleasesAtTheCloseTimeout() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;
        var close = h.Session.CloseAsync(CloseTimeout);
        Assert.True(h.Events.OnConfirmClose());
        h.Control.ConnectionState = RdpConnectionState.NotConnected;

        h.Time.Advance(RdpSession.ConfirmedCloseGrace);
        h.Dispatcher.RunPending();
        h.Time.Advance(CloseTimeout - RdpSession.ConfirmedCloseGrace - TimeSpan.FromMilliseconds(1));
        h.Dispatcher.RunPending();
        Assert.False(close.IsCompleted);
        h.Time.Advance(TimeSpan.FromMilliseconds(1));
        h.Dispatcher.RunPending();

        // Nothing to disconnect any more (Connected 0), so no grace period either.
        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(new DisconnectInfo(1, 0, DisconnectKind.LocalUser, string.Empty), h.Session.LastDisconnect);
        Assert.Equal(0, h.Control.Count("Disconnect"));
        Assert.Equal(1, h.Logs.Count("before the close timeout"));
    });

    [Fact]
    public void ConfirmedClose_OnDisconnectedNeverComes_ReleasesAtTheCloseTimeoutPlusTheGrace() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;
        h.Control.ConnectionState = RdpConnectionState.Connected;
        h.Control.DisconnectException = FakeRdpControl.Failure;
        h.Control.ConnectionStateWhenDisconnectFails = RdpConnectionState.Connected; // Reports a connection to the end.
        var close = h.Session.CloseAsync(CloseTimeout);
        Assert.True(h.Events.OnConfirmClose());

        // After ConfirmedCloseGrace: Disconnect() fails, the session keeps waiting.
        h.Time.Advance(RdpSession.ConfirmedCloseGrace);
        h.Dispatcher.RunPending();

        // The close timeout: still connected → Disconnect() again (fails again) → the grace period, no early release.
        h.Time.Advance(CloseTimeout - RdpSession.ConfirmedCloseGrace);
        h.Dispatcher.RunPending();
        Assert.Equal(2, h.Control.Count("Disconnect"));
        Assert.Equal(1, h.Logs.Count("the control is still connected"));
        Assert.False(close.IsCompleted);
        Assert.False(h.Control.Disposed);

        h.Time.Advance(RdpSession.CloseDisconnectGrace - TimeSpan.FromMilliseconds(1));
        h.Dispatcher.RunPending();
        Assert.False(close.IsCompleted);
        h.Time.Advance(TimeSpan.FromMilliseconds(1));
        h.Dispatcher.RunPending();

        // Released at the existing worst case (timeout + at most 2 s), with the local reason since no event came.
        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(new DisconnectInfo(1, 0, DisconnectKind.LocalUser, string.Empty), h.Session.LastDisconnect);
        Assert.Equal(1, h.Logs.Count("before the close timeout"));
        Assert.Equal(0, h.Logs.Count("disconnected: reason"));
        Assert.True(RdpSession.CloseDisconnectGrace <= TimeSpan.FromSeconds(2));
        Assert.True(RdpSession.ConfirmedCloseGrace < CloseTimeout);
    });

    [Fact]
    public void ConfirmedClose_CloseTimeoutShorterThanTheGrace_TheTimeoutTakesOver() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;
        h.Control.ConnectionState = RdpConnectionState.Connected;
        var timeout = TimeSpan.FromSeconds(1);
        var close = h.Session.CloseAsync(timeout);
        Assert.True(h.Events.OnConfirmClose());

        h.Time.Advance(timeout);
        h.Dispatcher.RunPending();
        Assert.Equal(1, h.Control.Count("Disconnect")); // The timeout's Disconnect(); the shorter wait is over.

        h.Time.Advance(RdpSession.CloseDisconnectGrace);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.Equal(1, h.Control.Count("Disconnect"));
        Assert.Equal(0, h.Logs.Count("after the close was confirmed"));
    });

    [Fact]
    public void ConfirmCloseRaisedInsideRequestClose_LeavesTheDisconnectToTheControl() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;
        var allowed = false;
        h.Control.DuringRequestClose = () => allowed = h.Events.OnConfirmClose();

        var close = h.Session.CloseAsync(CloseTimeout);
        h.Dispatcher.RunPending();

        Assert.True(allowed);
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        Assert.Equal(0, h.Control.Count("Disconnect"));
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.Equal(["Apply", "Connect", "RequestClose", "Dispose"], h.Control.Calls);
        Assert.Equal(DisconnectKind.LocalUser, h.Session.LastDisconnect!.Kind);
    });

    [Fact]
    public void ConfirmClose_WhenNotClosing_IsAllowedWithoutChangingTheState() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();

        Assert.True(h.Events.OnConfirmClose());
        h.Time.Advance(TimeSpan.FromSeconds(10));
        h.Dispatcher.RunPending();

        Assert.Equal(SessionState.Connected, h.Session.State);
        Assert.Equal(0, h.Control.Count("Disconnect"));
    });

    [Fact]
    public void CloseAsync_DisconnectFailsWhileTheControlStillReportsAConnection_WaitsForTheEvent() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.DisconnectException = FakeRdpControl.Failure;
        h.Control.ConnectionStateWhenDisconnectFails = RdpConnectionState.Connected;

        var close = h.Session.CloseAsync(CloseTimeout); // controlCloseCanProceed → Disconnect() → E_FAIL.

        Assert.Equal(["RequestClose", "Disconnect"], h.Control.Calls[^2..]);
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        Assert.Equal(1, h.Logs.Count("Disconnect() failed but the control still reports Connected"));
        h.Time.Advance(CloseTimeout - TimeSpan.FromSeconds(1)); // Past DisconnectFailureGrace: a close waits for its timeout.
        h.Dispatcher.RunPending();
        Assert.False(close.IsCompleted);
        Assert.Null(h.Session.LastDisconnect);

        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(new DisconnectInfo(1, 0, DisconnectKind.LocalUser, "description 1/0"), h.Session.LastDisconnect);
        Assert.Equal(1, h.Control.Count("Disconnect"));
    });

    [Fact]
    public void Disconnect_FailsWhileTheControlIsStillEndingTheConnection_WaitsForTheEventAndKeepsItsReason() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.DisconnectException = FakeRdpControl.Failure;
        h.Control.ConnectionStateWhenDisconnectFails = RdpConnectionState.Connected;

        h.Session.Disconnect();

        // E_FAIL, but the control still reports a connection: not ended yet, no reason made up.
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        Assert.Null(h.Session.LastDisconnect);
        h.Time.Advance(RdpSession.DisconnectFailureGrace - TimeSpan.FromMilliseconds(1));
        h.Dispatcher.RunPending();
        Assert.Equal(SessionState.Disconnecting, h.Session.State);

        h.Control.ExtendedReason = 3;
        h.Events.OnDisconnected(3); // For example the server ended it meanwhile: its reason is the one recorded.

        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(new DisconnectInfo(3, 3, DisconnectKind.Server, "description 3/3"), h.Session.LastDisconnect);
        Assert.Equal(
            [SessionState.Connecting, SessionState.LoggingOn, SessionState.Connected, SessionState.Disconnecting, SessionState.Disconnected],
            h.States);

        // The wait ended with the event: nothing ends the connection a second time.
        h.Time.Advance(TimeSpan.FromSeconds(10));
        h.Dispatcher.RunPending();
        Assert.Equal(5, h.States.Count);
        Assert.Equal(0, h.Logs.Count("ending the connection without it"));
    });

    [Fact]
    public void Reconnect_DisconnectFailsAndNoEventComes_EndsAfterTheGrace_ThenConnectsAgain() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.DisconnectException = FakeRdpControl.Failure;
        h.Control.ConnectionStateWhenDisconnectFails = RdpConnectionState.Connected;

        h.Session.Reconnect(); // Disconnects first: E_FAIL while the control still reports a connection.
        h.Time.Advance(RdpSession.DisconnectFailureGrace - TimeSpan.FromMilliseconds(1));
        h.Dispatcher.RunPending();
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        Assert.Equal(1, h.Control.Count("Connect"));

        h.Time.Advance(TimeSpan.FromMilliseconds(1));
        h.Dispatcher.RunPending();

        // No event came: ended as a local disconnect, then the pending reconnect started.
        Assert.Equal(1, h.Logs.Count("ending the connection without it"));
        Assert.Equal(SessionState.Connecting, h.Session.State);
        Assert.Equal(2, h.Control.Count("Connect"));
        Assert.Equal(
            [SessionState.Connecting, SessionState.LoggingOn, SessionState.Connected, SessionState.Disconnecting, SessionState.Disconnected, SessionState.Connecting],
            h.States);
    });

    [Fact]
    public void Disconnect_FailedAndWaiting_ThenClosed_TheCloseTimeoutDecides() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.DisconnectException = FakeRdpControl.Failure;
        h.Control.ConnectionStateWhenDisconnectFails = RdpConnectionState.Connected;
        h.Session.Disconnect();

        var close = h.Session.CloseAsync(CloseTimeout);
        h.Time.Advance(RdpSession.DisconnectFailureGrace);
        h.Dispatcher.RunPending();

        // The shorter wait does not end a close: OnDisconnected or the close timeout does.
        Assert.False(close.IsCompleted);
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.Equal(new DisconnectInfo(1, 0, DisconnectKind.LocalUser, "description 1/0"), h.Session.LastDisconnect);
        Assert.Equal(1, h.Control.Count("Disconnect"));
        Assert.Equal(0, h.Control.Count("RequestClose")); // Already disconnecting: no close request.
    });
}
