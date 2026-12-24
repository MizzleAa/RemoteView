using RemoteView.Core.Sessions;
using RemoteView.Rdp.ActiveX;

namespace RemoteView.Rdp.Tests;

/// <summary>
/// How the session raises its .NET events (review fix R3, RDP-HOSTING-GUIDE §4): its own work comes first (close and
/// reconnect follow-ups, the CloseAsync result), each subscriber is isolated, and FocusReleased / MinimizeRequested
/// are raised after the ActiveX callback. A subscriber that throws or calls back must not break closing or reconnecting.
/// </summary>
public sealed partial class RdpSessionTests
{
    [Fact]
    public void ThrowingStateChangedSubscriber_DoesNotStopTheCloseFlow() => StaThread.Run(() =>
    {
        using var h = new Harness();
        var after = 0;
        h.Session.StateChanged += (_, _) => throw new InvalidOperationException("subscriber failure");
        h.Session.StateChanged += (_, _) => after++;
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;

        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.True(h.Events.OnConfirmClose());
        h.Dispatcher.RunPending();
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(0, h.Logs.Count("before the close timeout")); // Finished by the events, not by the timeout.

        // Every state change also reached the subscriber after the throwing one, and each failure was logged.
        Assert.Equal(5, h.States.Count);
        Assert.Equal(h.States.Count, after);
        Assert.Equal(h.States.Count, h.Logs.Count("a StateChanged subscriber failed"));
    });

    [Fact]
    public void ThrowingStateChangedSubscriber_DoesNotStopAReconnect_NorReachTheActiveX() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.StateChanged += (_, _) => throw new InvalidOperationException("subscriber failure");
        h.ConnectAndLogin();

        h.Session.Reconnect();
        var error = Record.Exception(() => h.Events.OnDisconnected(1));
        h.Dispatcher.RunPending();

        Assert.Null(error);
        Assert.Equal(SessionState.Connecting, h.Session.State);
        Assert.Equal(2, h.Control.Count("Connect"));
    });

    [Fact]
    public void ThrowingStateChangedSubscriber_FatalErrorWhileClosing_StillCompletesTheClose() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.StateChanged += (_, _) => throw new InvalidOperationException("subscriber failure");
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;
        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));

        h.Events.OnFatalError(4);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(SessionState.Error, h.Session.State);
    });

    [Fact]
    public void ThrowingStateChangedSubscriber_DuringConnect_DoesNotReachTheCaller() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.StateChanged += (_, _) => throw new InvalidOperationException("subscriber failure");

        var error = Record.Exception(h.Session.Connect);

        Assert.Null(error);
        Assert.Equal(["Apply", "Connect"], h.Control.Calls);
        Assert.Equal(SessionState.Connecting, h.Session.State);
    });

    [Fact]
    public void EndedStateChanged_IsRaisedAfterTheCloseWasQueued() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        var queuedWhenRaised = -1;
        h.Session.StateChanged += (_, _) =>
        {
            if (h.Session.State == SessionState.Disconnected)
            {
                queuedWhenRaised = h.Dispatcher.Pending;
            }
        };
        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, h.Dispatcher.Pending);

        h.Events.OnDisconnected(1);

        // The close follow-up was queued before any subscriber heard about Disconnected.
        Assert.Equal(1, queuedWhenRaised);
        h.Dispatcher.RunPending();
        Assert.True(close.IsCompletedSuccessfully);
    });

    [Fact]
    public void EndedStateChanged_IsRaisedAfterThePendingReconnectWasQueued() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        var queuedWhenRaised = -1;
        h.Session.StateChanged += (_, _) =>
        {
            if (h.Session.State == SessionState.Disconnected)
            {
                queuedWhenRaised = h.Dispatcher.Pending;
            }
        };
        h.Session.Reconnect();

        h.Events.OnDisconnected(1);

        Assert.Equal(1, queuedWhenRaised);
        h.Dispatcher.RunPending();
        Assert.Equal(SessionState.Connecting, h.Session.State);
    });

    [Fact]
    public void CloseTimeout_CompletesTheCloseBeforeAnnouncingDisconnected() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5)); // Disconnecting; no OnDisconnected will come.
        bool? completedWhenRaised = null;
        h.Session.StateChanged += (_, _) =>
        {
            completedWhenRaised ??= close.IsCompleted;
            throw new InvalidOperationException("subscriber failure");
        };

        h.Time.Advance(TimeSpan.FromSeconds(5));
        h.Dispatcher.RunPending();

        Assert.True(completedWhenRaised);
        Assert.True(close.IsCompletedSuccessfully);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
    });

    [Fact]
    public void FocusReleasedAndMinimizeRequested_AreRaisedAfterTheCallback_EachSubscriberOnItsOwn() => StaThread.Run(() =>
    {
        using var h = new Harness();
        var calls = new List<string>();
        h.Session.FocusReleased += (_, _) =>
        {
            calls.Add("focus 1");
            throw new InvalidOperationException("subscriber failure");
        };
        h.Session.FocusReleased += (_, _) => calls.Add("focus 2");
        h.Session.MinimizeRequested += (_, _) =>
        {
            calls.Add("minimize");
            throw new InvalidOperationException("subscriber failure");
        };
        h.ConnectAndLogin();

        var error = Record.Exception(() =>
        {
            h.Events.OnFocusReleased(1);
            h.Events.OnRequestContainerMinimize();
        });

        // Nothing runs inside the ActiveX callbacks: the handlers move the focus or minimize the window.
        Assert.Null(error);
        Assert.Empty(calls);
        h.Dispatcher.RunPending();

        Assert.Equal(["focus 1", "focus 2", "minimize"], calls);
        Assert.Equal(1, h.Logs.Count("a FocusReleased subscriber failed"));
        Assert.Equal(1, h.Logs.Count("a MinimizeRequested subscriber failed"));
    });

    [Fact]
    public void PostedEvents_AreDropped_OnceTheSessionIsDisposed() => StaThread.Run(() =>
    {
        var h = new Harness();
        var raised = 0;
        h.Session.FocusReleased += (_, _) => raised++;
        h.Session.MinimizeRequested += (_, _) => raised++;
        h.ConnectAndLogin();
        h.Events.OnFocusReleased(1);
        h.Events.OnRequestContainerMinimize();

        h.Session.Dispose();
        h.Dispatcher.RunPending();

        Assert.Equal(0, raised);
    });

    [Fact]
    public void SubscriberDisposingTheSessionOnDisconnecting_FindsTheControlAlreadyDisconnected() => StaThread.Run(() =>
    {
        var h = new Harness();
        h.ConnectAndLogin();
        h.Session.StateChanged += (_, _) =>
        {
            if (h.Session.State == SessionState.Disconnecting)
            {
                h.Session.Dispose();
            }
        };

        h.Session.Disconnect();

        // Disconnect() ran before Disconnecting was announced, so the ActiveX is not released while connected.
        Assert.Equal(["Disconnect", "Dispose"], h.Control.Calls[^2..]);
        Assert.True(h.Session.HostControl.IsDisposed);
    });

    [Fact]
    public void SubscriberDisposingTheSessionOnConnecting_StopsTheConnectionCleanly() => StaThread.Run(() =>
    {
        var h = new Harness();
        h.Session.StateChanged += (_, _) => h.Session.Dispose();

        var error = Record.Exception(h.Session.Connect);

        Assert.Null(error);
        Assert.Equal(0, h.Control.Count("Connect"));
        Assert.True(h.Control.Disposed);
    });
}
