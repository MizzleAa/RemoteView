using System.Windows.Forms;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;
using RemoteView.Rdp.ActiveX;
using RemoteView.Rdp.Settings;

namespace RemoteView.Rdp.Tests;

/// <summary>
/// RdpSession's state machine, commands and events over a fake ActiveX (no COM). Each test runs on an STA thread
/// because the session owns a WinForms host control; posted work and timers are driven by hand.
/// </summary>
public sealed partial class RdpSessionTests
{
    private static readonly TimeSpan Debounce = RdpSession.DisplayDebounce;

    [Fact]
    public void Connect_FromIdle_AppliesThePlanAndConnects() => StaThread.Run(() =>
    {
        using var h = new Harness();

        h.Session.Connect();

        Assert.Equal(SessionState.Connecting, h.Session.State);
        Assert.Equal(["Apply", "Connect"], h.Control.Calls);
        Assert.Equal(TestConnections.SmokeHost, h.Control.LastPlan!.Server);
        Assert.Equal(1, h.Session.ControlGeneration);
        Assert.Equal("FakeRdpClient", h.Session.ControlClassName);
        Assert.Null(h.Session.LastDisconnect);
    });

    [Fact]
    public void TransportConnected_IsLoggingOn_ThenLoginCompleteIsConnected_AndRecordsTheTime() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.Connect();

        h.Events.OnConnecting();
        h.Events.OnConnected();

        // The remote logon screen can show now (no NLA, a logon banner, a password change): not "connecting" anymore.
        Assert.Equal(SessionState.LoggingOn, h.Session.State);
        Assert.Null(h.Session.ConnectedAt);
        h.Time.Advance(TimeSpan.FromSeconds(20)); // The user types at the remote logon screen.
        h.Events.OnLoginComplete();

        Assert.Equal(SessionState.Connected, h.Session.State);
        Assert.Equal(h.Time.GetUtcNow(), h.Session.ConnectedAt);
        Assert.Equal([SessionState.Connecting, SessionState.LoggingOn, SessionState.Connected], h.States);
    });

    [Fact]
    public void Disconnect_ByUser_EndsNormally_WithoutTheGenericWindowsText() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.Description = (_, _) => FakeRdpControl.GenericDescription;

        h.Session.Disconnect();
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        h.Events.OnDisconnected(1);

        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(new DisconnectInfo(1, 0, DisconnectKind.LocalUser, string.Empty), h.Session.LastDisconnect);
        Assert.Null(h.Session.ConnectedAt);
        Assert.Equal(
            [SessionState.Connecting, SessionState.LoggingOn, SessionState.Connected, SessionState.Disconnecting, SessionState.Disconnected],
            h.States);
    });

    [Fact]
    public void Disconnected_WithErrorReason_IsError_WithWindowsDescription() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.Connect();

        h.Events.OnConnecting();
        h.Events.OnDisconnected(260);

        Assert.Equal(SessionState.Error, h.Session.State);
        Assert.Equal(new DisconnectInfo(260, 0, DisconnectKind.Network, "description 260/0"), h.Session.LastDisconnect);
        Assert.Equal([SessionState.Connecting, SessionState.Error], h.States);
    });

    [Fact]
    public void Disconnected_ByServer_UsesTheExtendedReason() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.ExtendedReason = 3;

        h.Events.OnDisconnected(3);

        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(new DisconnectInfo(3, 3, DisconnectKind.Server, "description 3/3"), h.Session.LastDisconnect);
    });

    [Fact]
    public void FatalError_IsError_AndTheNextConnectionUsesANewControl() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();

        h.Events.OnFatalError(3);
        h.Events.OnDisconnected(1);

        Assert.Equal(SessionState.Error, h.Session.State);
        Assert.Equal(new DisconnectInfo(3, 0, DisconnectKind.Fatal, string.Empty), h.Session.LastDisconnect);

        h.Session.Reconnect();

        Assert.Equal(2, h.Controls.Count);
        Assert.True(h.Controls[0].Disposed);
        Assert.Equal(2, h.Session.ControlGeneration);
        Assert.Equal(SessionState.Connecting, h.Session.State);
        Assert.Null(h.Session.LastDisconnect);
    });

    [Fact]
    public void Reconnect_AfterError_ReusesTheControl() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.Connect();
        h.Events.OnDisconnected(260);

        h.Session.Reconnect();

        Assert.Single(h.Controls);
        Assert.Equal(["Apply", "Connect", "Apply", "Connect"], h.Control.Calls);
        Assert.Equal(SessionState.Connecting, h.Session.State);
    });

    [Fact]
    public void Reconnect_WhileConnected_DisconnectsFirstThenConnects() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();

        h.Session.Reconnect();
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        h.Events.OnDisconnected(1);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        h.Dispatcher.RunPending();

        Assert.Equal(SessionState.Connecting, h.Session.State);
        Assert.Equal(2, h.Control.Count("Connect"));
    });

    [Fact]
    public void Reconnect_ReusedControlRefuses_RetriesOnceWithANewControl() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.Connect();
        h.Events.OnDisconnected(260);
        h.Control.ConnectException = FakeRdpControl.Failure;

        h.Session.Reconnect();

        Assert.Equal(2, h.Controls.Count);
        Assert.True(h.Controls[0].Disposed);
        Assert.Equal(SessionState.Connecting, h.Session.State);
        Assert.Contains("HRESULT 0x80004005", h.Logs.AllText, StringComparison.Ordinal);
    });

    [Fact]
    public void Connect_RequiredSettingFails_IsError_WithoutConnecting() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.NextControl = () => new FakeRdpControl { ApplyResult = false };

        h.Session.Connect();

        Assert.Equal(SessionState.Error, h.Session.State);
        Assert.Equal(DisconnectKind.Unknown, h.Session.LastDisconnect!.Kind);
        Assert.Equal(0, h.Control.Count("Connect"));
    });

    [Fact]
    public void Connect_NoActiveXClassAvailable_IsFatalError() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.NextControl = () => null;

        h.Session.Connect();

        Assert.Equal(SessionState.Error, h.Session.State);
        Assert.Equal(DisconnectKind.Fatal, h.Session.LastDisconnect!.Kind);
        Assert.Equal(0, h.Session.ControlGeneration);
    });

    [Fact]
    public void Connect_StoredPassword_ReachesTheControl_ButNeverTheLog() => StaThread.Run(() =>
    {
        using var h = new Harness(TestConnections.WithPassword(new FakeCredentialProtector()));

        h.Session.Connect();
        h.Events.OnDisconnected(2055);

        Assert.Equal(DummySecrets.Password, h.Control.AppliedPassword);
        Assert.Equal(RdpPasswordSource.Stored, h.Control.LastPlan!.PasswordSource);
        Assert.DoesNotContain(DummySecrets.Password, h.Logs.AllText, StringComparison.Ordinal);
    });

    [Fact]
    public void Connect_PasswordFromAnotherUser_LogsAWarningAndLetsWindowsAsk() => StaThread.Run(() =>
    {
        var connection = TestConnections.Default() with
        {
            Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "admin", Password = FakeCredentialProtector.Undecryptable },
        };
        using var h = new Harness(connection);

        h.Session.Connect();

        Assert.Null(h.Control.AppliedPassword);
        Assert.True(h.Control.LastPlan!.AllowPromptingForCredentials);
        Assert.Equal(1, h.Logs.Count("could not be decrypted"));
        Assert.Equal(SessionState.Connecting, h.Session.State);
    });

    [Theory]
    [InlineData(nameof(RdpPasswordSource.Stored))]
    [InlineData(nameof(RdpPasswordSource.None))]
    [InlineData(nameof(RdpPasswordSource.DecryptionFailed))]
    public void Connect_LogsWhereThePasswordCameFrom_UnderANameTheLogMaskerKeeps(string source) => StaThread.Run(() =>
    {
        var connection = source switch
        {
            nameof(RdpPasswordSource.Stored) => TestConnections.WithPassword(new FakeCredentialProtector()),
            nameof(RdpPasswordSource.DecryptionFailed) => TestConnections.Default() with
            {
                Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "admin", Password = FakeCredentialProtector.Undecryptable },
            },
            _ => TestConnections.Default(),
        };
        using var h = new Harness(connection);

        h.Session.Connect();

        // The diagnostic value (where the password came from) must reach the log file: the Infrastructure masker
        // replaces every property whose name contains "password", so the property is CredentialSource.
        var entry = Assert.Single(h.Logs.Entries, e => e.Message.Contains("connecting to", StringComparison.Ordinal));
        Assert.Equal(source, entry.Property("CredentialSource")?.ToString());
        Assert.Contains($"(password {source})", entry.Message, StringComparison.Ordinal);
        var masked = h.Logs.Entries
            .SelectMany(e => e.Properties)
            .Select(p => p.Key)
            .Where(name => CapturingLoggerFactory.MaskedPropertyMarkers.Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase)));
        Assert.Empty(masked);
        Assert.DoesNotContain(DummySecrets.Password, h.Logs.AllText, StringComparison.Ordinal);
    });

    [Fact]
    public void UpdateDisplay_WhileConnected_IsDebouncedAndSendsTheLastSize() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();

        h.Session.UpdateDisplay(new SessionDisplay(1000, 700, 100));
        h.Time.Advance(TimeSpan.FromMilliseconds(100));
        h.Session.UpdateDisplay(new SessionDisplay(1201, 800, 100));
        h.Time.Advance(Debounce - TimeSpan.FromMilliseconds(1));
        h.Dispatcher.RunPending();
        Assert.Empty(h.Control.DisplayUpdates);

        h.Time.Advance(TimeSpan.FromMilliseconds(1));
        h.Dispatcher.RunPending();

        var update = Assert.Single(h.Control.DisplayUpdates);
        Assert.Equal(new RdpDisplayUpdate(1200, 800, 318, 212, 100, 100), update);

        h.Session.UpdateDisplay(new SessionDisplay(1201, 800, 100));
        h.Time.Advance(Debounce);
        h.Dispatcher.RunPending();
        Assert.Single(h.Control.DisplayUpdates);
    });

    [Fact]
    public void UpdateDisplay_ResizeFails_FallsBackToReconnect_ThenToSmartSizing() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.UpdateDisplayException = FakeRdpControl.Failure;

        h.Resize(1200, 800);
        Assert.Equal(["UpdateSessionDisplaySettings", "Reconnect"], h.Control.Calls[^2..]);
        Assert.Equal((1200u, 800u), Assert.Single(h.Control.Reconnects));

        // While the resize reconnect runs, new sizes wait; the next one goes straight to Reconnect(w, h).
        h.Resize(1300, 800);
        Assert.Single(h.Control.Reconnects);
        h.Events.OnLoginComplete();
        h.Time.Advance(Debounce);
        h.Dispatcher.RunPending();
        Assert.Equal(2, h.Control.Reconnects.Count);
        Assert.Equal(1, h.Control.Count("UpdateSessionDisplaySettings"));

        h.Events.OnLoginComplete();
        h.Control.ReconnectResult = false;
        h.Resize(1400, 800);
        Assert.True(h.Control.SmartSizing);

        var calls = h.Control.Calls.Count;
        h.Resize(1500, 900);
        Assert.Equal(calls, h.Control.Calls.Count);
    });

    [Fact]
    public void UpdateDisplay_ResizeReconnect_EndsWhenTheRemoteSizeChanges() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.UpdateDisplayException = FakeRdpControl.Failure;
        h.Resize(1200, 800);
        h.Resize(1300, 800);
        Assert.Single(h.Control.Reconnects);

        h.Events.OnRemoteDesktopSizeChange(1200, 800);
        h.Time.Advance(Debounce);
        h.Dispatcher.RunPending();

        Assert.Equal([(1200u, 800u), (1300u, 800u)], h.Control.Reconnects);
    });

    [Fact]
    public void UpdateDisplay_DuringAutoReconnect_IsAppliedOnceReconnected() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Events.OnAutoReconnecting(2308, true, 1, 20);

        h.Resize(1000, 700);
        Assert.Empty(h.Control.DisplayUpdates);
        h.Events.OnAutoReconnected();
        h.Time.Advance(Debounce);
        h.Dispatcher.RunPending();

        Assert.Equal(1000u, Assert.Single(h.Control.DisplayUpdates).DesktopWidth);
    });

    [Fact]
    public void UpdateDisplay_BeforeConnect_SetsTheInitialDesktopSize() => StaThread.Run(() =>
    {
        using var h = new Harness();

        h.Session.UpdateDisplay(new SessionDisplay(1601, 901, 125));
        h.ConnectAndLogin();
        h.Time.Advance(Debounce);
        h.Dispatcher.RunPending();

        var plan = h.Control.LastPlan!;
        Assert.Equal((1600, 901), (plan.DesktopWidth, plan.DesktopHeight));
        Assert.Equal(125u, plan.DesktopScaleFactor);
        Assert.Empty(h.Control.DisplayUpdates);
    });

    [Fact]
    public void UpdateDisplay_WhileConnecting_IsAppliedAfterLogin() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.Connect();

        h.Session.UpdateDisplay(new SessionDisplay(1000, 700, 100));
        h.Time.Advance(Debounce);
        h.Dispatcher.RunPending();
        Assert.Empty(h.Control.DisplayUpdates);

        h.Events.OnLoginComplete();
        h.Time.Advance(Debounce);
        h.Dispatcher.RunPending();

        Assert.Equal(1000u, Assert.Single(h.Control.DisplayUpdates).DesktopWidth);
    });

    [Fact]
    public void UpdateDisplay_ZeroSize_IsIgnored() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();

        h.Session.UpdateDisplay(new SessionDisplay(0, 700, 100));
        h.Time.Advance(Debounce);
        h.Dispatcher.RunPending();

        Assert.Empty(h.Control.DisplayUpdates);
    });

    [Theory]
    [InlineData(ResizeMode.None)]
    [InlineData(ResizeMode.SmartSizing)]
    public void UpdateDisplay_WithoutDynamicResolution_NeverResizes(ResizeMode mode) => StaThread.Run(() =>
    {
        using var h = new Harness(TestConnections.Default() with { Display = DisplaySettings.Default with { ResizeMode = mode } });
        h.ConnectAndLogin();

        h.Resize(1000, 700);

        Assert.Empty(h.Control.DisplayUpdates);
        Assert.Empty(h.Control.Reconnects);
    });

    [Fact]
    public void CloseAsync_LoggedOn_WaitsForConfirmClose_ThenForTheControlToDisconnect_AndReleases() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;

        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, h.Control.Count("RequestClose"));
        Assert.Equal(0, h.Control.Count("Disconnect"));

        // Allowed: the control drops the connection by itself, so the session does not call Disconnect() (a real server
        // answered that with E_FAIL, 2026-12-19) and waits for OnDisconnected (RDP-HOSTING-GUIDE §2-5).
        Assert.True(h.Events.OnConfirmClose());
        h.Dispatcher.RunPending();
        Assert.Equal(SessionState.Disconnecting, h.Session.State);
        Assert.Equal(0, h.Control.Count("Disconnect"));
        Assert.False(close.IsCompleted);

        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(["Apply", "Connect", "RequestClose", "Dispose"], h.Control.Calls);
        Assert.Throws<InvalidOperationException>(h.Session.Connect);
    });

    [Fact]
    public void CloseAsync_CanProceed_DisconnectsRightAway() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();

        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(["RequestClose", "Disconnect"], h.Control.Calls[^2..]);
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
    });

    [Fact]
    public void CloseAsync_WhileConnecting_DisconnectsWithoutWaitingForConfirmation() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.Connect();
        h.Control.CloseStatus = RdpCloseStatus.WaitForEvents;

        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1, h.Control.Count("Disconnect"));
        h.Events.OnDisconnected(1);
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.Equal(DisconnectKind.LocalUser, h.Session.LastDisconnect!.Kind);
    });

    [Fact]
    public void CloseAsync_NoDisconnectEvent_ReleasesTheControlAfterTheTimeout() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();

        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));
        h.Time.Advance(TimeSpan.FromSeconds(4));
        h.Dispatcher.RunPending();
        Assert.False(close.IsCompleted);
        h.Time.Advance(TimeSpan.FromSeconds(1));
        h.Dispatcher.RunPending();

        Assert.True(close.IsCompletedSuccessfully);
        Assert.True(h.Control.Disposed);
        Assert.Equal(SessionState.Disconnected, h.Session.State);
        Assert.Equal(1, h.Logs.Count("before the close timeout"));

        // Disconnect() was called when the close began and the control no longer reports a connection: no second one.
        Assert.Equal(1, h.Control.Count("Disconnect"));
    });

    [Fact]
    public void CloseAsync_NeverConnected_CompletesImmediately() => StaThread.Run(() =>
    {
        using var h = new Harness();

        var close = h.Session.CloseAsync(TimeSpan.FromSeconds(5));

        Assert.True(close.IsCompletedSuccessfully);
        Assert.Same(close, h.Session.CloseAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(SessionState.Idle, h.Session.State);
    });

    [Fact]
    public void Commands_FromHandlersInsideActiveXEvents_RunAfterTheEvent() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.StateChanged += (_, _) =>
        {
            if (h.Session.State == SessionState.Error && h.Control.Count("Connect") == 1)
            {
                h.Session.Reconnect();
            }
        };
        h.Session.Connect();

        h.Events.OnDisconnected(260);
        Assert.Equal(1, h.Control.Count("Connect"));
        h.Dispatcher.RunPending();

        Assert.Equal(2, h.Control.Count("Connect"));
        Assert.Equal(SessionState.Connecting, h.Session.State);
    });

    [Fact]
    public void Members_CalledFromAnotherThread_Throw() => StaThread.Run(() =>
    {
        using var h = new Harness();
        Exception? error = null;
        var other = new Thread(() => error = Record.Exception(h.Session.Connect));
        other.Start();
        other.Join();

        Assert.IsType<InvalidOperationException>(error);
        Assert.Empty(h.Controls);
    });

    [Fact]
    public void AutoReconnect_GoesReconnectingAndBack_KeepingTheConnectionTime() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.ConnectAndLogin();
        var connectedAt = h.Session.ConnectedAt;
        h.Time.Advance(TimeSpan.FromSeconds(30));

        h.Events.OnAutoReconnecting(2308, true, 1, 20);
        Assert.Equal(SessionState.Reconnecting, h.Session.State);
        h.Events.OnAutoReconnected();

        Assert.Equal(SessionState.Connected, h.Session.State);
        Assert.Equal(connectedAt, h.Session.ConnectedAt);
    });

    [Fact]
    public void FullScreen_FollowsTheControlEvents_AndRefocusesOnLeave() => StaThread.Run(() =>
    {
        using var h = new Harness();
        var changes = 0;
        h.Session.FullScreenChanged += (_, _) => changes++;
        h.ConnectAndLogin();

        h.Session.SetFullScreen(true);
        Assert.True(h.Control.FullScreen);
        Assert.False(h.Session.IsFullScreen);
        h.Events.OnEnterFullScreenMode();
        Assert.True(h.Session.IsFullScreen);
        h.Events.OnLeaveFullScreenMode();
        h.Dispatcher.RunPending();

        Assert.False(h.Session.IsFullScreen);
        Assert.Equal(2, changes);
        Assert.Equal(1, h.Control.FocusCount);
    });

    [Fact]
    public void SetFullScreen_NotConnected_DoesNothing() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.Connect();

        h.Session.SetFullScreen(true);

        Assert.Null(h.Control.FullScreen);
    });

    [Fact]
    public void ControlEvents_RaiseTheSessionEvents() => StaThread.Run(() =>
    {
        using var h = new Harness();
        var focusReleased = 0;
        var minimize = 0;
        var sizeChanges = 0;
        h.Session.FocusReleased += (_, _) => focusReleased++;
        h.Session.MinimizeRequested += (_, _) => minimize++;
        h.Session.RemoteSizeChanged += (_, _) => sizeChanges++;
        h.ConnectAndLogin();

        h.Events.OnFocusReleased(1);
        h.Events.OnRequestContainerMinimize();

        // Raised once the ActiveX callback has returned (the handlers move the focus or minimize the window).
        Assert.Equal((0, 0), (focusReleased, minimize));
        h.Dispatcher.RunPending();
        Assert.Equal((1, 1), (focusReleased, minimize));

        h.Events.OnRemoteDesktopSizeChange(1280, 720);
        h.Events.OnRemoteDesktopSizeChange(1280, 720);
        Assert.Equal((1280, 720), h.Session.RemoteSize);
        h.Events.OnDisconnected(3);

        Assert.Equal(2, sizeChanges);
        Assert.Null(h.Session.RemoteSize);
    });

    [Fact]
    public void SendCtrlAltDel_Connected_FocusesAndSendsTheScanCodes() => StaThread.Run(() =>
    {
        using var h = new Harness();
        h.Session.Connect();
        h.Session.SendCtrlAltDel();
        Assert.Empty(h.Control.Keys);
        h.Events.OnLoginComplete();

        h.Session.SendCtrlAltDel();

        Assert.Equal(["Focus", "SendKeys"], h.Control.Calls[^2..]);
        Assert.Equal(
            [(0x1D, false), (0x38, false), (0x53, false), (0x53, true), (0x38, true), (0x1D, true)],
            h.Control.Keys);
    });

    [Fact]
    public void Dispose_WhileConnected_DisconnectsAndReleasesEverything() => StaThread.Run(() =>
    {
        var h = new Harness();
        h.ConnectAndLogin();
        var host = h.Session.HostControl;

        h.Session.Dispose();

        Assert.Equal(1, h.Control.Count("Disconnect"));
        Assert.True(h.Control.Disposed);
        Assert.True(host.IsDisposed);
        Assert.Equal(1, h.Logs.Count("call CloseAsync first"));
        Assert.Throws<ObjectDisposedException>(h.Session.Connect);
    });

    private sealed class Harness : IDisposable
    {
        public Harness(ResolvedConnection? connection = null)
        {
            Session = new RdpSession(
                Guid.NewGuid(),
                connection ?? TestConnections.Default(),
                new Control(),
                Dispatcher,
                _ => CreateControl(),
                Protector,
                Time,
                Logs.CreateLogger(nameof(RdpSessionTests)));
            Session.StateChanged += (_, _) => States.Add(Session.State);
        }

        public ManualDispatcher Dispatcher { get; } = new();

        public ManualTimeProvider Time { get; } = new();

        public CapturingLoggerFactory Logs { get; } = new();

        public FakeCredentialProtector Protector { get; } = new();

        public List<FakeRdpControl> Controls { get; } = [];

        public List<SessionState> States { get; } = [];

        public Func<FakeRdpControl?> NextControl { get; set; } = () => new FakeRdpControl();

        public RdpSession Session { get; }

        public IRdpControlEvents Events => Session;

        public FakeRdpControl Control => Controls[^1];

        public void ConnectAndLogin()
        {
            LogOnScreen();
            Events.OnLoginComplete();
        }

        /// <summary>Connects up to the remote logon screen: transport connected, nobody logged on (LoggingOn).</summary>
        public void LogOnScreen()
        {
            Session.Connect();
            Events.OnConnecting();
            Events.OnConnected();
        }

        /// <summary>A pane resize followed by the debounce delay.</summary>
        public void Resize(int width, int height)
        {
            Session.UpdateDisplay(new SessionDisplay(width, height, 100));
            Time.Advance(Debounce);
            Dispatcher.RunPending();
        }

        public void Dispose() => Session.Dispose();

        private FakeRdpControl? CreateControl()
        {
            var control = NextControl();
            if (control is not null)
            {
                Controls.Add(control);
            }

            return control;
        }
    }
}
