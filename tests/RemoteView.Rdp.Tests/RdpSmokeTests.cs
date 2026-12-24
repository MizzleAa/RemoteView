using System.Diagnostics;
using System.Windows.Forms;
using RemoteView.Core.Sessions;
using RemoteView.Rdp.ActiveX;

namespace RemoteView.Rdp.Tests;

/// <summary>
/// Local smoke tests with the real RDP ActiveX (verify.ps1 -Mode Full). They connect only to
/// <c>rv-smoke.invalid</c>, which never resolves (RFC 6761) — never to this PC (localhost, 127.x or its name).
/// Observations are written to the test output and to artifacts/logs/rdp-smoke.log (docs/spikes/M0-results.md).
/// </summary>
[Trait("Category", "UI")]
public sealed class RdpSmokeTests
{
    private static readonly TimeSpan ScenarioTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);
    private static readonly string[] KnownClasses = [.. RdpClientClass.DefaultOrder.Select(c => c.Name)];

    [Fact]
    public void Connect_UnresolvableHost_RaisesDisconnectedThroughTheEventSink()
    {
        var logs = new CapturingLoggerFactory();
        var protector = new FakeCredentialProtector();
        var states = new List<SessionState>();
        DisconnectInfo? info = null;
        string? className = null;
        long connectMilliseconds = 0;

        WinFormsLoop.Run(showForm: true, async form =>
        {
            var session = CreateSession(logs, protector, TestConnections.WithPassword(protector));
            Place(form, session);
            session.StateChanged += (_, _) => states.Add(session.State);

            var watch = Stopwatch.StartNew();
            session.Connect();
            connectMilliseconds = watch.ElapsedMilliseconds;
            className = session.ControlClassName;
            await WinFormsLoop.WhenAsync(session, IsEnded);
            info = session.LastDisconnect;

            await session.CloseAsync(CloseTimeout);
            session.Dispose();
        }, ScenarioTimeout);

        Report(
            nameof(Connect_UnresolvableHost_RaisesDisconnectedThroughTheEventSink),
            $"class={className}",
            $"states={string.Join(" -> ", states)}",
            $"reason={info?.Reason} extended={info?.ExtendedReason} kind={info?.Kind}",
            $"description={info?.Description}",
            $"connectCallMs={connectMilliseconds}");
        Assert.Equal([SessionState.Connecting, SessionState.Error], states);
        Assert.NotNull(info);
        Assert.NotEqual(0, info.Reason);
        Assert.Equal(DisconnectKind.Network, info.Kind);
        Assert.False(string.IsNullOrWhiteSpace(info.Description));
        Assert.Contains(className, KnownClasses);
        Assert.Equal(1, logs.Count("Rdp host handle created"));
        Assert.Equal(1, logs.Count("Rdp host handle destroyed"));
        Assert.DoesNotContain(DummySecrets.Password, logs.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public void Connect_EveryP0SettingChanged_AppliesWithoutWarningsOrDialogs()
    {
        // A modal dialog (for example the April 2026 connection security dialog) would block Connect() until the
        // watchdog fires. Every setting the applier touches must also be accepted by the control.
        var logs = new CapturingLoggerFactory();
        var protector = new FakeCredentialProtector();
        var connection = TestConnections.WithPassword(protector) with
        {
            Display = new Core.Model.DisplaySettings { ColorDepth = Core.Model.ColorDepth.Bpp24, ResizeMode = Core.Model.ResizeMode.SmartSizing },
            Resources = new Core.Model.ResourceSettings
            {
                Clipboard = true,
                Drives = Core.Model.DriveRedirection.All,
                Printers = true,
                SmartCards = true,
                Ports = true,
                Audio = Core.Model.AudioPlayback.Remote,
                Microphone = true,
                Keyboard = Core.Model.KeyboardHook.Remote,
            },
            Experience = new Core.Model.ExperienceSettings { ConnectionType = Core.Model.NetworkConnectionType.Lan, BitmapCaching = false, MaxReconnectAttempts = 5 },
            Security = new Core.Model.SecuritySettings { ServerAuth = Core.Model.ServerAuthentication.DoNotConnect, Nla = true, AdminSession = true },
            Gateway = new Core.Model.GatewaySettings { Usage = Core.Model.GatewayUsage.Detect, Host = "rv-smoke-gateway.invalid" },
        };
        DisconnectInfo? info = null;

        WinFormsLoop.Run(showForm: true, async form =>
        {
            var session = CreateSession(logs, protector, connection);
            Place(form, session);

            session.Connect();
            await WinFormsLoop.WhenAsync(session, IsEnded);
            info = session.LastDisconnect;

            await session.CloseAsync(CloseTimeout);
            session.Dispose();
        }, ScenarioTimeout);

        // The CLSID fallback ("class … unavailable") is expected on this OS; anything else means a setting failed.
        var warnings = logs.Entries
            .Where(e => e.Level >= Microsoft.Extensions.Logging.LogLevel.Warning && !e.Message.Contains("unavailable", StringComparison.Ordinal))
            .Select(e => e.Message)
            .ToArray();
        Report(
            nameof(Connect_EveryP0SettingChanged_AppliesWithoutWarningsOrDialogs),
            [$"reason={info?.Reason} (0x{info?.Reason:X}) extended={info?.ExtendedReason} kind={info?.Kind}", $"description={info?.Description}", .. warnings]);
        Assert.Empty(warnings);
        Assert.NotNull(info);
        Assert.DoesNotContain(DummySecrets.Password, logs.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public void Connect_PanelNeverShown_StillCreatesTheActiveXAndConnects()
    {
        var logs = new CapturingLoggerFactory();
        DisconnectInfo? info = null;
        var visible = true;

        WinFormsLoop.Run(showForm: false, async form =>
        {
            var session = CreateSession(logs);
            Place(form, session);

            session.Connect();
            visible = ((IRdpSessionView)session).HostControl.Visible;
            await WinFormsLoop.WhenAsync(session, IsEnded);
            info = session.LastDisconnect;

            await session.CloseAsync(CloseTimeout);
            session.Dispose();
        }, ScenarioTimeout);

        Report(nameof(Connect_PanelNeverShown_StillCreatesTheActiveXAndConnects), $"reason={info?.Reason} kind={info?.Kind} hostVisible={visible}");
        Assert.False(visible);
        Assert.Equal(DisconnectKind.Network, info?.Kind);
    }

    [Fact]
    public void Connect_PanelWithoutParent_StillConnects()
    {
        // Like a session whose WindowsFormsHost is not loaded yet: WinForms parks the panel in its parking window.
        var logs = new CapturingLoggerFactory();
        DisconnectInfo? info = null;

        WinFormsLoop.Run(showForm: false, async _ =>
        {
            var session = CreateSession(logs);

            session.Connect();
            await WinFormsLoop.WhenAsync(session, IsEnded);
            info = session.LastDisconnect;

            await session.CloseAsync(CloseTimeout);
            session.Dispose();
        }, ScenarioTimeout);

        Report(nameof(Connect_PanelWithoutParent_StillConnects), $"reason={info?.Reason} kind={info?.Kind}");
        Assert.Equal(DisconnectKind.Network, info?.Kind);
    }

    [Fact]
    public void Reconnect_AfterDnsFailure_ConnectsAgainWithTheSameActiveX()
    {
        var logs = new CapturingLoggerFactory();
        var states = new List<SessionState>();
        var generation = 0;

        WinFormsLoop.Run(showForm: true, async form =>
        {
            var session = CreateSession(logs);
            Place(form, session);
            session.StateChanged += (_, _) => states.Add(session.State);

            session.Connect();
            await WinFormsLoop.WhenAsync(session, IsEnded);
            session.Reconnect();
            await WinFormsLoop.WhenAsync(session, IsEnded);
            generation = session.ControlGeneration;

            await session.CloseAsync(CloseTimeout);
            session.Dispose();
        }, ScenarioTimeout);

        Report(nameof(Reconnect_AfterDnsFailure_ConnectsAgainWithTheSameActiveX), $"states={string.Join(" -> ", states)} generation={generation}");
        Assert.Equal([SessionState.Connecting, SessionState.Error, SessionState.Connecting, SessionState.Error], states);
        Assert.Equal(1, generation);
        Assert.Equal(1, logs.Count("RDP ActiveX created from"));
    }

    [Fact]
    public void Reconnect_AfterSimulatedFatalError_CreatesANewActiveXInTheSamePanel()
    {
        var logs = new CapturingLoggerFactory();
        DisconnectInfo? fatal = null;
        DisconnectInfo? after = null;
        var generation = 0;

        WinFormsLoop.Run(showForm: true, async form =>
        {
            var session = CreateSession(logs);
            Place(form, session);

            session.Connect();
            await WinFormsLoop.WhenAsync(session, IsEnded);

            // OnFatalError cannot be provoked locally; raise it the way the event sink does.
            ((IRdpControlEvents)session).OnFatalError(3);
            fatal = session.LastDisconnect;
            session.Reconnect();
            await WinFormsLoop.WhenAsync(session, IsEnded);
            after = session.LastDisconnect;
            generation = session.ControlGeneration;

            await session.CloseAsync(CloseTimeout);
            session.Dispose();
        }, ScenarioTimeout);

        Report(nameof(Reconnect_AfterSimulatedFatalError_CreatesANewActiveXInTheSamePanel), $"generation={generation} after={after?.Reason}/{after?.Kind}");
        Assert.Equal(DisconnectKind.Fatal, fatal?.Kind);
        Assert.Equal(2, generation);
        Assert.Equal(DisconnectKind.Network, after?.Kind);
        Assert.Equal(2, logs.Count("RDP ActiveX created from"));
        Assert.Equal(1, logs.Count("Rdp host handle created"));
    }

    [Fact]
    public void CloseAsync_WhileConnecting_DisconnectsAndReleasesTheActiveX()
    {
        var logs = new CapturingLoggerFactory();
        DisconnectInfo? info = null;
        var state = SessionState.Idle;
        string? classAfterClose = "not closed";

        WinFormsLoop.Run(showForm: true, async form =>
        {
            var session = CreateSession(logs);
            Place(form, session);

            session.Connect();
            await session.CloseAsync(CloseTimeout);
            info = session.LastDisconnect;
            state = session.State;
            classAfterClose = session.ControlClassName;
            session.Dispose();
        }, ScenarioTimeout);

        Report(nameof(CloseAsync_WhileConnecting_DisconnectsAndReleasesTheActiveX), $"state={state} reason={info?.Reason} kind={info?.Kind}");
        Assert.Equal(SessionState.Disconnected, state);
        Assert.Equal(new DisconnectInfo(1, 0, DisconnectKind.LocalUser, string.Empty), info);
        Assert.Null(classAfterClose);
        Assert.Equal(1, logs.Count("RequestClose returned WaitForEvents while Connecting"));
        Assert.Equal(0, logs.Count("before the close timeout"));
    }

    [Fact]
    public void ConnectionStateAndMonitor_ReadFromTheRealControl()
    {
        // The close timeout (review fix R4) relies on IMsTscAx.Connected (0 not connected, 1 connected, 2 connecting);
        // full screen (R6) on the monitor of the host panel.
        var logs = new CapturingLoggerFactory();
        RdpConnectionState? afterConnect = null;
        RdpConnectionState? afterFailure = null;
        SessionDisplay? monitor = null;
        var screen = (Width: 0, Height: 0);
        var panelDpi = 0;

        WinFormsLoop.Run(showForm: true, async form =>
        {
            var session = CreateSession(logs);
            Place(form, session);

            session.Connect();
            var control = session.CurrentControl!;
            afterConnect = control.GetConnectionState();
            monitor = control.GetMonitorDisplay();
            var bounds = Screen.FromControl(form).Bounds;
            screen = (bounds.Width, bounds.Height);
            panelDpi = ((IRdpSessionView)session).HostControl.DeviceDpi;
            await WinFormsLoop.WhenAsync(session, IsEnded);
            afterFailure = session.CurrentControl?.GetConnectionState();

            await session.CloseAsync(CloseTimeout);
            session.Dispose();
        }, ScenarioTimeout);

        Report(
            nameof(ConnectionStateAndMonitor_ReadFromTheRealControl),
            $"Connected after Connect()={afterConnect} ({(int?)afterConnect}), after the DNS failure={afterFailure} ({(int?)afterFailure})",
            $"monitor={monitor} screen={screen.Width}x{screen.Height} panelDpi={panelDpi}");
        Assert.Equal(RdpConnectionState.NotConnected, afterFailure);
        Assert.NotNull(afterConnect);
        Assert.Equal(new SessionDisplay(screen.Width, screen.Height, (int)Math.Round(panelDpi * 100.0 / 96.0, MidpointRounding.AwayFromZero)), monitor);
    }

    [Fact]
    public void CreateControl_FirstClassNotRegistered_FallsBackToTheNextClass()
    {
        var logs = new CapturingLoggerFactory();
        string? className = null;
        RdpClientClass[] classes = [new("RemoteViewMissingClass", "{0B5A2C1E-6D3F-4E8A-9B7C-1D2E3F4A5B6C}"), .. RdpClientClass.DefaultOrder];

        WinFormsLoop.Run(showForm: true, async form =>
        {
            var factory = new RdpSessionFactory(new FakeCredentialProtector(), logs, TimeProvider.System, classes);
            var session = (RdpSession)factory.Create(TestConnections.Default());
            Place(form, session);

            session.Connect();
            className = session.ControlClassName;
            await WinFormsLoop.WhenAsync(session, IsEnded);

            await session.CloseAsync(CloseTimeout);
            session.Dispose();
        }, ScenarioTimeout);

        var skipped = logs.Entries.Where(e => e.Message.Contains("unavailable", StringComparison.Ordinal)).Select(e => e.Message).ToArray();
        Report(nameof(CreateControl_FirstClassNotRegistered_FallsBackToTheNextClass), [$"class={className}", .. skipped]);
        Assert.Contains(className, KnownClasses);
        Assert.Contains(skipped, message => message.Contains("RemoteViewMissingClass", StringComparison.Ordinal) && message.Contains("0x80040154", StringComparison.Ordinal));
    }

    private static RdpSession CreateSession(CapturingLoggerFactory logs, FakeCredentialProtector? protector = null, Core.Model.ResolvedConnection? connection = null)
    {
        var factory = new RdpSessionFactory(protector ?? new FakeCredentialProtector(), logs);
        return (RdpSession)factory.Create(connection ?? TestConnections.Default());
    }

    private static void Place(Form form, IRdpSession session)
    {
        var host = ((IRdpSessionView)session).HostControl;
        host.Dock = DockStyle.Fill;
        form.Controls.Add(host);
    }

    private static bool IsEnded(IRdpSession session) => session.State is SessionState.Error or SessionState.Disconnected;

    private static void Report(string test, params string[] lines)
    {
        var output = TestContext.Current.TestOutputHelper;
        foreach (var line in lines)
        {
            output?.WriteLine(line);
        }

        if (FindLogDirectory() is { } directory)
        {
            var stamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            File.AppendAllLines(Path.Combine(directory, "rdp-smoke.log"), lines.Select(line => $"{stamp} {test}: {line}"));
        }
    }

    /// <summary>artifacts/logs of the repository (not committed), or null when the tests run elsewhere.</summary>
    private static string? FindLogDirectory()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "RemoteView.slnx")))
            {
                return Directory.CreateDirectory(Path.Combine(directory.FullName, "artifacts", "logs")).FullName;
            }
        }

        return null;
    }
}
