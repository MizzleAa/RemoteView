using RemoteView.Core.Sessions;
using RemoteView.Rdp.ActiveX;

namespace RemoteView.Rdp.Tests;

/// <summary>
/// The LoggingOn state (review fix R1, ARCHITECTURE §5): after OnConnected and before OnLoginComplete the remote logon
/// screen can need input (no NLA, a logon banner, a password change). The session says so, lets Ctrl+Alt+Del and the
/// focus through, closes without waiting for a confirmation, and keeps resize and full screen for after the login.
/// Same fake ActiveX and hand-driven dispatcher/timers as <see cref="RdpSessionTests"/>.
/// </summary>
public sealed partial class RdpSessionTests
{
    [Fact]
    public void LoggingOn_IsAnnounced_WithoutAConnectionTime() => StaThread.Run(() =>
    {
        using var h = new Harness();

        h.LogOnScreen();

        Assert.Equal(SessionState.LoggingOn, h.Session.State);
        Assert.Equal([SessionState.Connecting, SessionState.LoggingOn], h.States);
        Assert.Null(h.Session.ConnectedAt);
        Assert.Null(h.Session.LastDisconnect);
        Assert.Equal(1, h.Logs.Count("Connecting -> LoggingOn"));
    });

    [Fact]
    public void TransportConnected_OutsideConnecting_KeepsTheState() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();

        // A resize Reconnect(w, h) or an automatic reconnection can raise OnConnected again.
        h.Events.OnConnected();
        Assert.Equal(SessionState.Connected, h.Session.State);
        h.Events.OnAutoReconnecting(2308, true, 1, 20);
        h.Events.OnConnected();
        Assert.Equal(SessionState.Reconnecting, h.Session.State);
        h.Events.OnAutoReconnected();

        Assert.Equal(SessionState.Connected, h.Session.State);
        Assert.DoesNotContain(SessionState.LoggingOn, h.States.Skip(2));
    });

    [Fact]
    public void LoginComplete_FromLoggingOn_IsConnected_AndAppliesThePaneSizeReportedMeanwhile() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.LogOnScreen();

        // The pane changes while the user types at the logon screen: the ActiveX refuses resizing before login.
        h.Resize(1000, 700);
        Assert.Empty(h.Control.DisplayUpdates);
        h.Events.OnLoginComplete();
        h.Time.Advance(Debounce);
        h.Dispatcher.RunPending();

        Assert.Equal(SessionState.Connected, h.Session.State);
        Assert.Equal(h.Time.GetUtcNow() - Debounce, h.Session.ConnectedAt);
        Assert.Equal(1000u, Assert.Single(h.Control.DisplayUpdates).DesktopWidth);
    });

    [Fact]
    public void LoginComplete_OutsideTheLogonSteps_KeepsTheStateAndIsOnlyLogged() => StaThread.Run(() =>
    {
        using var h = new Harness();

        // Only Connecting, LoggingOn and Reconnecting become Connected. A late event before Connect, while disconnecting,
        // or after the connection ended (normally or with an error) changes nothing.
        h.Events.OnLoginComplete();
        Assert.Equal(SessionState.Idle, h.Session.State);

        h.ConnectAndLogin();
        h.Session.Disconnect();
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        h.Events.OnLoginComplete();
        Assert.Equal(SessionState.Disconnecting, h.Session.State);

        h.Events.OnDisconnected(1);
        h.Events.OnLoginComplete();
        Assert.Equal(SessionState.Disconnected, h.Session.State);

        h.Session.Reconnect();
        h.Events.OnDisconnected(260);
        var changes = h.States.Count;
        h.Events.OnLoginComplete();

        Assert.Equal(SessionState.Error, h.Session.State);
        Assert.Null(h.Session.ConnectedAt);
        Assert.Equal(changes, h.States.Count);
        Assert.Equal(
            [SessionState.Connecting, SessionState.LoggingOn, SessionState.Connected, SessionState.Disconnecting, SessionState.Disconnected, SessionState.Connecting, SessionState.Error],
            h.States);
        Assert.Equal(4, h.Logs.Count("login complete ignored while"));
    });

    [Fact]
    public void CloseAsync_WhileLoggingOn_DisconnectsWithoutWaitingForConfirmation() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.LogOnScreen();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;

        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));

        // Nobody is logged on: OnConfirmClose would never come, so it disconnects at once (RDP-HOSTING-GUIDE §2-5).
        Assert.Equal(["RequestClose", "Disconnect"], h.Control.Calls[^2..]);
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(DisconnectKind.LocalUser, h.Session.LastDisconnect!.Kind);
        Assert.Equal(1, h.Logs.Count("RequestClose returned WaitForEvents while LoggingOn"));
    });

    [Fact]
    public void SendCtrlAltDel_WhileLoggingOn_FocusesAndSendsTheScanCodes() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.LogOnScreen();

        h.Session.SendCtrlAltDel();

        Assert.Equal(["Focus", "SendKeys"], h.Control.Calls[^2..]);
        Assert.Equal(
            [(0x1D, false), (0x38, false), (0x53, false), (0x53, true), (0x38, true), (0x1D, true)],
            h.Control.Keys);
    });

    [Fact]
    public void FocusSession_WhileLoggingOn_FocusesTheControl() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.LogOnScreen();

        h.Session.FocusSession();

        Assert.Equal(1, h.Control.FocusCount);
    });

    [Theory]
    [InlineData(2055, nameof(SessionState.Error), nameof(DisconnectKind.Authentication))] // Logon failed.
    [InlineData(2308, nameof(SessionState.Error), nameof(DisconnectKind.Network))] // The connection dropped.
    [InlineData(2, nameof(SessionState.Disconnected), nameof(DisconnectKind.RemoteUser))] // Ended by the user on the remote side.
    [InlineData(3, nameof(SessionState.Disconnected), nameof(DisconnectKind.Server))] // Ended by the server (a logon time-out, say).
    public void Disconnected_WhileLoggingOn_EndsLikeAnyOtherConnection(int reason, string state, string kind) => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.LogOnScreen();

        h.Events.OnDisconnected(reason);
        h.Dispatcher.RunPending();

        Assert.Equal(state, h.Session.State.ToString());
        Assert.Equal(kind, h.Session.LastDisconnect!.Kind.ToString());
        Assert.Null(h.Session.ConnectedAt);
        Assert.Equal(1, h.Control.Count("Connect")); // Nothing reconnects by itself.
    });

    [Fact]
    public void Disconnect_WhileLoggingOn_EndsAsAUserDisconnect() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.LogOnScreen();

        h.Session.Disconnect();
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        h.Events.OnDisconnected(1);

        Assert.Equal(1, h.Control.Count("Disconnect"));
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(DisconnectKind.LocalUser, h.Session.LastDisconnect!.Kind);
    });

    [Fact]
    public void Reconnect_WhileLoggingOn_DisconnectsFirstThenConnects() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.LogOnScreen();

        h.Session.Reconnect();
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.Equal(SessionState.Connecting, h.Session.State);
        Assert.Equal(2, h.Control.Count("Connect"));
    });

    [Fact]
    public void Connect_WhileLoggingOn_IsIgnored() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.LogOnScreen();

        h.Session.Connect();

        Assert.Equal(["Apply", "Connect"], h.Control.Calls);
        Assert.Equal(SessionState.LoggingOn, h.Session.State);
    });

    [Fact]
    public void SetFullScreen_WhileLoggingOn_DoesNothing() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.LogOnScreen();

        h.Session.SetFullScreen(true);

        Assert.Null(h.Control.FullScreen);
    });

    [Fact]
    public void Dispose_WhileLoggingOn_DisconnectsWithoutWaiting() => StaThread.Run(() =>
    {
        var h = new Harness();
        h.LogOnScreen();

        h.Session.Dispose();

        Assert.Equal(1, h.Control.Count("Disconnect"));
        Assert.True(h.Control.Disposed);
        Assert.Equal(1, h.Logs.Count("disposed while LoggingOn"));
    });
}
