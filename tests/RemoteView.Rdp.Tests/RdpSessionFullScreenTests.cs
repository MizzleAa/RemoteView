using RemoteView.Core.Model;
using RemoteView.Core.Sessions;
using RemoteView.Rdp.ActiveX;

namespace RemoteView.Rdp.Tests;

/// <summary>
/// Full screen with dynamic resolution (review fix R6, SS-08, RDP-HOSTING-GUIDE §6): entering full screen fits the
/// remote desktop to the monitor's physical size and scale, leaving it fits the pane again. The monitor comes from the
/// fake control; the real values (Screen.FromControl, DeviceDpi) are left to QA-08.
/// </summary>
public sealed partial class RdpSessionTests
{
    [Fact]
    public void EnterFullScreen_DynamicResolution_FitsTheRemoteDesktopToTheMonitor_AfterTheCallback() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Resize(1200, 800);
        h.Control.MonitorDisplay = new SessionDisplay(2560, 1440, 150);

        h.Session.SetFullScreen(true);
        h.Events.OnEnterFullScreenMode();
        Assert.Single(h.Control.DisplayUpdates); // Nothing inside the ActiveX callback.
        h.Dispatcher.RunPending();

        // The monitor's size and scale: 2560 x 1440 at 150 % is 452 x 254 mm (25.4 mm per 144 pixels).
        Assert.True(h.Session.IsFullScreen);
        Assert.Equal(new RdpDisplayUpdate(2560, 1440, 452, 254, 150, 140), h.Control.DisplayUpdates[^1]);
        Assert.Equal(1, h.Logs.Count("full screen on a 2560x1440 monitor at 150%"));
    });

    [Fact]
    public void PaneResizedWhileFullScreen_KeepsTheMonitorSize_AndLeavingFitsTheLatestPaneSize() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Resize(1200, 800);
        h.Session.SetFullScreen(true);
        h.Events.OnEnterFullScreenMode();
        h.Dispatcher.RunPending();
        Assert.Equal((1920u, 1080u), (h.Control.DisplayUpdates[^1].DesktopWidth, h.Control.DisplayUpdates[^1].DesktopHeight));

        // The window behind the full-screen session changed (layout preset, another tab size, a DPI change).
        h.Resize(1000, 700);
        Assert.Equal(2, h.Control.DisplayUpdates.Count);

        h.Events.OnLeaveFullScreenMode();
        h.Dispatcher.RunPending();

        Assert.False(h.Session.IsFullScreen);
        Assert.Equal(3, h.Control.DisplayUpdates.Count);
        Assert.Equal((1000u, 700u), (h.Control.DisplayUpdates[^1].DesktopWidth, h.Control.DisplayUpdates[^1].DesktopHeight));
        Assert.Equal(1, h.Control.FocusCount);
    });

    [Theory]
    [InlineData(ResizeMode.None)]
    [InlineData(ResizeMode.SmartSizing)]
    public void EnterFullScreen_WithoutDynamicResolution_KeepsTheRemoteSize(ResizeMode mode) => StaThread.Run(() =>
    {
        using var h = new Harness(TestConnections.Default() with { Display = DisplaySettings.Default with { ResizeMode = mode } });
        h.ConnectAndLogin();

        h.Session.SetFullScreen(true);
        h.Events.OnEnterFullScreenMode();
        h.Dispatcher.RunPending();

        Assert.True(h.Session.IsFullScreen);
        Assert.Empty(h.Control.DisplayUpdates);
        Assert.Empty(h.Control.Reconnects);
    });

    [Fact]
    public void EnterFullScreen_MonitorUnknown_KeepsTheRemoteSize() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Resize(1200, 800);
        h.Control.MonitorDisplayException = FakeRdpControl.Failure;

        h.Session.SetFullScreen(true);
        h.Events.OnEnterFullScreenMode();
        h.Dispatcher.RunPending();

        Assert.Single(h.Control.DisplayUpdates);
        Assert.Equal(1, h.Logs.Count("the monitor is unknown"));
    });

    [Fact]
    public void EnterFullScreen_BeforeLogin_TakesTheMonitorSizeOnceLoggedOn() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.LogOnScreen();
        h.Control.MonitorDisplay = new SessionDisplay(2560, 1440, 100);

        // Ctrl+Alt+Break at the remote logon screen: the ActiveX refuses resizing before login.
        h.Events.OnEnterFullScreenMode();
        h.Dispatcher.RunPending();
        Assert.Empty(h.Control.DisplayUpdates);

        h.Events.OnLoginComplete();
        h.Time.Advance(Debounce);
        h.Dispatcher.RunPending();

        Assert.Equal((2560u, 1440u), (h.Control.DisplayUpdates[^1].DesktopWidth, h.Control.DisplayUpdates[^1].DesktopHeight));
    });

    [Fact]
    public void EnterFullScreen_ResizeFallsBackToReconnect_WithTheMonitorSize() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.UpdateDisplayException = FakeRdpControl.Failure;

        h.Session.SetFullScreen(true);
        h.Events.OnEnterFullScreenMode();
        h.Dispatcher.RunPending();

        Assert.Equal((1920u, 1080u), Assert.Single(h.Control.Reconnects));
    });

    [Fact]
    public void Disconnected_WhileFullScreen_TheNextConnectionFitsThePane() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Session.SetFullScreen(true);
        h.Events.OnEnterFullScreenMode();
        h.Dispatcher.RunPending();
        Assert.Single(h.Control.DisplayUpdates);

        h.Events.OnDisconnected(2308);
        Assert.False(h.Session.IsFullScreen);
        h.Session.Reconnect();
        h.Events.OnConnected();
        h.Events.OnLoginComplete();
        h.Resize(1000, 700);

        // A new connection starts in the pane: the pane size counts again.
        Assert.Equal(2, h.Control.DisplayUpdates.Count);
        Assert.Equal((1000u, 700u), (h.Control.DisplayUpdates[^1].DesktopWidth, h.Control.DisplayUpdates[^1].DesktopHeight));
    });
}
