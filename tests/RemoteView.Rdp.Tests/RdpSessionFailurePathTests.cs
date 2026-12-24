using RemoteView.Core.Sessions;
using RemoteView.Rdp.ActiveX;

namespace RemoteView.Rdp.Tests;

/// <summary>
/// Failure paths and edge cases of the session state machine (MVP test pass, step 5): auto-reconnect that gives up
/// (SS-05), commands while reconnecting or disconnecting, close and dispose corner cases (SS-11), leaving full screen
/// back to the pane size (SS-08 + SS-06), monitor scale changes (NFR-05), and ActiveX getters that fail.
/// Same fake ActiveX and hand-driven dispatcher/timers as <see cref="RdpSessionTests"/>.
/// </summary>
public sealed partial class RdpSessionTests
{
    [Fact]
    public void AutoReconnect_GivesUp_EndsInErrorWithTheNetworkReason() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();

        h.Events.OnAutoReconnecting(2308, true, 1, 20);
        h.Events.OnAutoReconnecting(2308, false, 20, 20);
        Assert.Equal(SessionState.Reconnecting, h.Session.State);
        h.Events.OnDisconnected(2308);

        Assert.Equal(SessionState.Error, h.Session.State);
        Assert.Equal(new DisconnectInfo(2308, 0, DisconnectKind.Network, "description 2308/0"), h.Session.LastDisconnect);
        Assert.Null(h.Session.ConnectedAt);
        Assert.Equal([SessionState.Connecting, SessionState.LoggingOn, SessionState.Connected, SessionState.Reconnecting, SessionState.Error], h.States);

        // Nothing starts a new connection by itself after the ActiveX gave up: the user decides ([다시 연결]).
        h.Dispatcher.RunPending();
        Assert.Equal(1, h.Control.Count("Connect"));
    });

    [Fact]
    public void Disconnect_WhileAutoReconnecting_EndsAsAUserDisconnect() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Events.OnAutoReconnecting(2308, true, 3, 20);

        h.Session.Disconnect();
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        h.Events.OnDisconnected(1);

        Assert.Equal(1, h.Control.Count("Disconnect"));
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(DisconnectKind.LocalUser, h.Session.LastDisconnect!.Kind);
    });

    [Fact]
    public void CloseAsync_WhileAutoReconnecting_DisconnectsWithoutWaitingForConfirmation() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Events.OnAutoReconnecting(2308, true, 1, 20);
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;

        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["RequestClose", "Disconnect"], h.Control.Calls[^2..]);
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
    });

    [Fact]
    public void SendCtrlAltDel_WhileAutoReconnecting_SendsNothing() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Events.OnAutoReconnecting(2308, true, 1, 20);

        h.Session.SendCtrlAltDel();

        Assert.Empty(h.Control.Keys);
        Assert.Equal(0, h.Control.Count("SendKeys"));
    });

    [Fact]
    public void Reconnect_WhileDisconnecting_ConnectsAfterTheDisconnectEvent() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Session.Disconnect();

        h.Session.Reconnect();
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        Assert.Equal(1, h.Control.Count("Connect"));
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.Equal(SessionState.Connecting, h.Session.State);
        Assert.Equal(2, h.Control.Count("Connect"));
        Assert.Equal(1, h.Control.Count("Disconnect"));
    });

    [Fact]
    public void Disconnect_AfterAReconnectWasRequested_CancelsTheReconnect() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Session.Reconnect(); // Disconnects first; would connect again after OnDisconnected.

        h.Session.Disconnect(); // The user changed their mind.
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(1, h.Control.Count("Connect"));
        Assert.Equal(1, h.Control.Count("Disconnect"));
    });

    [Fact]
    public void Disconnect_ControlHasNoConnection_EndsWithoutWaitingForAnEvent() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.Connect();
        h.Control.DisconnectException = FakeRdpControl.Failure; // E_FAIL and Connected 0: no OnDisconnected will follow.

        h.Session.Disconnect();

        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(new DisconnectInfo(1, 0, DisconnectKind.LocalUser, string.Empty), h.Session.LastDisconnect);
        Assert.Contains("HRESULT 0x80004005", h.Logs.AllText, StringComparison.Ordinal);
        Assert.Equal(1, h.Logs.Count("the control has no connection (Connected NotConnected); ending without OnDisconnected"));
    });

    [Fact]
    public void Disconnect_WhenNothingIsConnected_DoesNothing() => StaThread.Run(() =>
    {
        using var h = new Harness();

        h.Session.Disconnect();
        Assert.Empty(h.Controls);
        Assert.Equal(SessionState.Idle, h.Session.State);

        h.Session.Connect();
        h.Events.OnDisconnected(260);
        h.Session.Disconnect();

        Assert.Equal(0, h.Control.Count("Disconnect"));
        Assert.Equal(SessionState.Error, h.Session.State);
        Assert.Equal(DisconnectKind.Network, h.Session.LastDisconnect!.Kind);
    });

    [Fact]
    public void Connect_WhileConnectingOrConnected_IsIgnored() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.Connect();
        h.Session.Connect();
        Assert.Equal(["Apply", "Connect"], h.Control.Calls);

        h.Events.OnLoginComplete();
        h.Session.Connect();

        Assert.Equal(["Apply", "Connect"], h.Control.Calls);
        Assert.Single(h.Controls);
        Assert.Equal(SessionState.Connected, h.Session.State);
    });

    [Fact]
    public void Connect_FirstConnectCallFails_IsErrorWithoutARetry() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.NextControl = () => new FakeRdpControl { ConnectException = FakeRdpControl.Failure };

        h.Session.Connect();

        Assert.Equal(SessionState.Error, h.Session.State);
        Assert.Equal(DisconnectKind.Unknown, h.Session.LastDisconnect!.Kind);
        Assert.Single(h.Controls); // Only a reused control is retried with a fresh one.
    });

    [Fact]
    public void Disconnected_ExtendedReasonAndDescriptionGettersFail_StillReportTheReason() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.ExtendedReasonException = FakeRdpControl.Failure;
        h.Control.Description = (_, _) => throw FakeRdpControl.Failure;

        h.Events.OnDisconnected(264);

        Assert.Equal(SessionState.Error, h.Session.State);
        Assert.Equal(new DisconnectInfo(264, 0, DisconnectKind.Network, string.Empty), h.Session.LastDisconnect);
    });

    [Fact]
    public void FatalError_WhileClosing_StillCompletesTheClose() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;
        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));

        h.Events.OnFatalError(4);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(SessionState.Error, h.Session.State);
        Assert.Equal(DisconnectKind.Fatal, h.Session.LastDisconnect!.Kind);
    });

    [Fact]
    public void CloseAsync_InfiniteTimeout_WaitsForTheDisconnectEvent() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;

        var close = h.Session.CloseAsync(Timeout.InfiniteTimeSpan);
        h.Time.Advance(TimeSpan.FromHours(1));
        h.Dispatcher.RunPending();
        Assert.False(close.IsCompleted);
        Assert.False(h.Control.Disposed);

        Assert.True(h.Events.OnConfirmClose());
        h.Dispatcher.RunPending();
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
    });

    [Fact]
    public void CloseAsync_NegativeTimeout_Throws_AndAClosedSessionCannotReconnect() => StaThread.Run(() =>
    {
        using var h = new Harness();

        // Thrown synchronously, before any task exists.
        Assert.Throws<ArgumentOutOfRangeException>(() => { _ = h.Session.CloseAsync(TimeSpan.FromSeconds(-1)); });
        var close = h.Session.CloseAsync(TimeSpan.Zero);

        Assert.True(close.IsCompletedSuccessfully);
        Assert.Throws<InvalidOperationException>(h.Session.Reconnect);
        Assert.Throws<InvalidOperationException>(h.Session.Connect);
    });

    [Fact]
    public void CloseAsync_ConfirmationNeverComes_DisconnectsAtTheTimeout_ThenReleasesOnTheEvent() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;

        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));
        h.Time.Advance(TimeSpan.FromSeconds(5));
        h.Dispatcher.RunPending();

        // R4: the control is still connected, so it is disconnected instead of being released while connected.
        Assert.Equal(1, h.Control.Count("Disconnect"));
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        Assert.False(close.IsCompleted);
        Assert.False(h.Control.Disposed);
        Assert.Equal(1, h.Logs.Count("the control is still connected"));

        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(DisconnectKind.LocalUser, h.Session.LastDisconnect!.Kind);
        Assert.Equal(0, h.Logs.Count("before the close timeout"));
    });

    [Fact]
    public void CloseAsync_DisconnectAtTheTimeoutGetsNoEvent_ReleasesAfterTheGracePeriod() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;
        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));
        h.Time.Advance(TimeSpan.FromSeconds(5));
        h.Dispatcher.RunPending();
        Assert.Equal(1, h.Control.Count("Disconnect"));

        h.Time.Advance(RdpSession.CloseDisconnectGrace - TimeSpan.FromMilliseconds(1));
        h.Dispatcher.RunPending();
        Assert.False(close.IsCompleted);
        h.Time.Advance(TimeSpan.FromMilliseconds(1));
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(1, h.Control.Count("Disconnect"));
        Assert.Equal(1, h.Logs.Count("before the close timeout"));
        Assert.True(RdpSession.CloseDisconnectGrace <= TimeSpan.FromSeconds(2));
    });

    [Fact]
    public void CloseAsync_ControlIgnoredTheFirstDisconnect_DisconnectsAgainBeforeReleasing() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5)); // controlCloseCanProceed → Disconnect() right away.
        Assert.Equal(1, h.Control.Count("Disconnect"));
        h.Control.ConnectionState = RdpConnectionState.Connected; // ... but the control still reports a connection.

        h.Time.Advance(TimeSpan.FromSeconds(5));
        h.Dispatcher.RunPending();
        Assert.Equal(2, h.Control.Count("Disconnect"));
        Assert.False(close.IsCompleted);

        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
    });

    [Fact]
    public void CloseAsync_DisconnectFailsAtTheTimeout_ReleasesRightAway() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;
        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));
        h.Control.DisconnectException = FakeRdpControl.Failure; // E_FAIL: no connection after all, no event will follow.

        h.Time.Advance(TimeSpan.FromSeconds(5));
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(DisconnectKind.LocalUser, h.Session.LastDisconnect!.Kind);
    });

    [Fact]
    public void CloseAsync_ConnectionStateUnreadable_StillDisconnectsWhenNotYetDisconnecting() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;
        h.Control.ConnectionStateException = FakeRdpControl.Failure;
        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));

        h.Time.Advance(TimeSpan.FromSeconds(5));
        h.Dispatcher.RunPending();

        // Connected (Disconnect() never called) counts as still connected when the getter fails.
        Assert.Equal(1, h.Control.Count("Disconnect"));
        Assert.Contains("RDP call Connected failed", h.Logs.AllText, StringComparison.Ordinal);
        h.Time.Advance(RdpSession.CloseDisconnectGrace);
        h.Dispatcher.RunPending();
        Assert.True(close.IsCompletedSuccessfully);
    });

    [Fact]
    public void Dispose_Twice_ThenCloseAndResize_AreHarmless() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();

        h.Session.Dispose();
        h.Session.Dispose();
        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));
        h.Session.UpdateDisplay(new SessionDisplay(1000, 700, 100));
        h.Time.Advance(Debounce);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.Equal(1, h.Control.Count("Dispose"));
        Assert.Equal(1, h.Control.Count("Disconnect"));
        Assert.Empty(h.Control.DisplayUpdates);
    });

    [Fact]
    public void LeaveFullScreen_FitsTheRemoteDesktopToThePaneAgain() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Resize(1200, 800);
        Assert.Single(h.Control.DisplayUpdates);

        h.Session.SetFullScreen(true);
        h.Events.OnEnterFullScreenMode();
        h.Events.OnRemoteDesktopSizeChange(1920, 1080);
        h.Events.OnLeaveFullScreenMode();
        h.Dispatcher.RunPending();

        // SS-08: back in its pane, the remote desktop is resized to the pane (not left at the monitor size).
        Assert.False(h.Session.IsFullScreen);
        Assert.Equal(2, h.Control.DisplayUpdates.Count);
        Assert.Equal((1200u, 800u), (h.Control.DisplayUpdates[^1].DesktopWidth, h.Control.DisplayUpdates[^1].DesktopHeight));
        Assert.Equal(1, h.Control.FocusCount);
    });

    [Fact]
    public void SetFullScreen_Off_WhileFullScreen_AsksTheControlToLeave() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Session.SetFullScreen(true);
        h.Events.OnEnterFullScreenMode();

        h.Session.SetFullScreen(true); // Already full screen: nothing to do.
        h.Session.SetFullScreen(false);

        Assert.Equal(2, h.Control.Count("SetFullScreen"));
        Assert.False(h.Control.FullScreen);
    });

    [Fact]
    public void UpdateDisplay_MovedToAMonitorWithAnotherScale_SendsTheNewScale() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Resize(1500, 1000);

        // NFR-05: same pane in physical pixels, but the window moved to a 150 % monitor.
        h.Session.UpdateDisplay(new SessionDisplay(1500, 1000, 150));
        h.Time.Advance(Debounce);
        h.Dispatcher.RunPending();

        Assert.Equal(2, h.Control.DisplayUpdates.Count);
        var update = h.Control.DisplayUpdates[^1];
        Assert.Equal((1500u, 1000u, 150u, 140u), (update.DesktopWidth, update.DesktopHeight, update.DesktopScaleFactor, update.DeviceScaleFactor));
    });

    [Fact]
    public void UpdateDisplay_WhileTheUserKeepsResizing_SendsOnlyTheLastSize_WithinOneSecond() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();

        // A window drag: a new pane size every 50 ms for one second.
        for (var i = 0; i < 20; i++)
        {
            h.Session.UpdateDisplay(new SessionDisplay(1000 + (i * 10), 700, 100));
            h.Time.Advance(TimeSpan.FromMilliseconds(50));
            h.Dispatcher.RunPending();
        }

        Assert.Empty(h.Control.DisplayUpdates);

        // SS-06: fitted less than one second after the last change.
        Assert.True(Debounce < TimeSpan.FromSeconds(1));
        h.Time.Advance(TimeSpan.FromSeconds(1) - TimeSpan.FromMilliseconds(50));
        h.Dispatcher.RunPending();
        Assert.Equal(1190u, Assert.Single(h.Control.DisplayUpdates).DesktopWidth);
    });

    [Fact]
    public void ResizeReconnect_KeepsTheOriginalConnectionTime() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        var connectedAt = h.Session.ConnectedAt;
        h.Time.Advance(TimeSpan.FromMinutes(10));
        h.Control.UpdateDisplayException = FakeRdpControl.Failure;

        h.Resize(1200, 800);
        Assert.Single(h.Control.Reconnects);
        h.Events.OnLoginComplete();

        Assert.Equal(SessionState.Connected, h.Session.State);
        Assert.Equal(connectedAt, h.Session.ConnectedAt);
    });
}
