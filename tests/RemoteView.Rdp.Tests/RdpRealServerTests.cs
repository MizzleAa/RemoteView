using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Core.Sessions;

namespace RemoteView.Rdp.Tests;

/// <summary>
/// Real-server check (docs/TESTING.md §4). Runs only when RV_TEST_RDP_HOST, RV_TEST_RDP_USER and RV_TEST_RDP_PASSWORD
/// are set in the environment of the test process; the password is read from there only and never written anywhere.
/// Logs on, checks that the remote desktop is drawn, follows a resize, moves the host to another top-level window the
/// way WPF's HwndHost does (Win32 SetParent) and back, and closes. The close must end with the control's OnDisconnected
/// (its reason recorded), not with a reason the session made up (RDP-HOSTING-GUIDE §2-5). Captures go to
/// artifacts/integration (not committed).
/// </summary>
[Trait("Category", "Integration")]
public sealed class RdpRealServerTests
{
    private static readonly TimeSpan ScenarioTimeout = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(20);

    [Fact]
    public void RealServer_LogsOn_Draws_Resizes_SurvivesReparenting_AndClosesCleanly()
    {
        var host = Environment.GetEnvironmentVariable("RV_TEST_RDP_HOST");
        var user = Environment.GetEnvironmentVariable("RV_TEST_RDP_USER");
        var password = Environment.GetEnvironmentVariable("RV_TEST_RDP_PASSWORD");
        Assert.SkipWhen(string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(user) || string.IsNullOrEmpty(password),
            "RV_TEST_RDP_HOST / RV_TEST_RDP_USER / RV_TEST_RDP_PASSWORD are not set.");
        var port = int.TryParse(Environment.GetEnvironmentVariable("RV_TEST_RDP_PORT"), out var p) ? p : 3389;
        var domain = Environment.GetEnvironmentVariable("RV_TEST_RDP_DOMAIN");

        var logs = new CapturingLoggerFactory();
        var protector = new FakeCredentialProtector();
        var baseConnection = InheritanceResolver.ResolveForQuickConnect(SettingsSet.Default, host!, port);
        var connection = baseConnection with
        {
            Name = "real-server",
            Credentials = new CredentialsSettings
            {
                Mode = CredentialMode.Direct,
                UserName = user,
                Domain = string.IsNullOrWhiteSpace(domain) ? null : domain,
                Password = protector.Protect(password!),
            },
            // No certificate prompt in an unattended run (the prompt itself is manual QA-14).
            Security = baseConnection.Security with { ServerAuth = ServerAuthentication.Connect },
        };

        var states = new List<SessionState>();
        var remoteSizes = new List<string>();
        var lines = new List<string>();
        DisconnectInfo? finalInfo = null;
        var closeEvents = -1;
        string[] closeLog = [];

        WinFormsLoop.Run(showForm: true, async form =>
        {
            form.Text = "RemoteView real-server test";
            form.TopMost = true;
            var session = (RdpSession)new RdpSessionFactory(protector, logs).Create(connection);
            var hostControl = ((IRdpSessionView)session).HostControl;

            // A carrier panel plays the role of WindowsFormsHost: it is the child HWND that gets re-parented.
            using var carrier = new Panel { Dock = DockStyle.Fill };
            hostControl.Dock = DockStyle.Fill;
            carrier.Controls.Add(hostControl);
            form.Controls.Add(carrier);
            session.StateChanged += (_, _) => states.Add(session.State);
            session.RemoteSizeChanged += (_, _) => remoteSizes.Add(session.RemoteSize is { } s ? $"{s.Width}x{s.Height}" : "-");

            session.UpdateDisplay(new SessionDisplay(hostControl.ClientSize.Width, hostControl.ClientSize.Height, 100));
            session.Connect();
            await WaitAsync(session, s => s.State is SessionState.Connected or SessionState.Error or SessionState.Disconnected, TimeSpan.FromSeconds(90));
            lines.Add($"after logon: state={session.State} remote={Size(session)} lastDisconnect={Describe(session.LastDisconnect)}");
            Assert.Equal(SessionState.Connected, session.State);

            await Task.Delay(TimeSpan.FromSeconds(5)); // let the desktop draw
            lines.Add("logon capture: " + Capture(hostControl, "logon"));

            // Dynamic resolution: a bigger panel → the remote desktop follows (SS-06).
            form.ClientSize = new Size(1024, 720);
            session.UpdateDisplay(new SessionDisplay(hostControl.ClientSize.Width, hostControl.ClientSize.Height, 100));
            var expected = (hostControl.ClientSize.Width, hostControl.ClientSize.Height);
            await WaitAsync(session, s => s.RemoteSize is { } r && Math.Abs(r.Width - expected.Width) <= 2 && Math.Abs(r.Height - expected.Height) <= 2, StepTimeout);
            lines.Add($"after resize: wanted={expected.Width}x{expected.Height} remote={Size(session)} state={session.State}");

            // Re-parent the carrier HWND to another top-level window and back (what detaching a tab does).
            using var other = new Form
            {
                Text = "RemoteView real-server test (other window)",
                StartPosition = FormStartPosition.Manual,
                Location = new Point(form.Left + 60, form.Top + 60),
                ClientSize = form.ClientSize,
                ShowInTaskbar = false,
                TopMost = true,
            };
            other.Show();
            MoveCarrier(carrier, other);
            await Task.Delay(TimeSpan.FromSeconds(4));
            lines.Add($"in other window: state={session.State} capture: " + Capture(hostControl, "other-window"));
            Assert.Equal(SessionState.Connected, session.State);

            MoveCarrier(carrier, form);
            await Task.Delay(TimeSpan.FromSeconds(4));
            lines.Add($"back in first window: state={session.State} capture: " + Capture(hostControl, "back"));
            Assert.Equal(SessionState.Connected, session.State);
            other.Close();
            lines.Add($"handles before close: created={logs.Count("Rdp host handle created")} destroyed={logs.Count("Rdp host handle destroyed")}");

            // IMsTscAx.Connected while logged on (RDP-HOSTING-GUIDE §2-5 asks for the real value).
            lines.Add($"control Connected while logged on: {ConnectionState(session)}");
            var closeLogStart = logs.Entries.Count;
            var eventsBeforeClose = logs.Count(" disconnected: reason ");
            await session.CloseAsync(TimeSpan.FromSeconds(10));
            finalInfo = session.LastDisconnect;
            closeEvents = logs.Count(" disconnected: reason ") - eventsBeforeClose;
            closeLog = [.. logs.Entries.Skip(closeLogStart).Select(entry => $"[{entry.Level}] {entry.Message}")];
            lines.Add($"after close: state={session.State} lastDisconnect={Describe(finalInfo)} OnDisconnected during the close={closeEvents}");
            session.Dispose();
        }, ScenarioTimeout);

        // The close as logged (RequestClose result, OnConfirmClose, Connected values, OnDisconnected). These lines hold no
        // connection details; lines naming the host are dropped anyway.
        lines.AddRange(closeLog.Where(line => !line.Contains(host!, StringComparison.OrdinalIgnoreCase)).Select(line => "close log: " + line));
        lines.Add($"states: {string.Join(" -> ", states)}");
        lines.Add($"remote sizes: {string.Join(", ", remoteSizes)}");
        Report(lines);

        Assert.Contains(SessionState.Connected, states);
        Assert.DoesNotContain(SessionState.Reconnecting, states);
        Assert.Equal(SessionState.Disconnected, states[^1]);
        Assert.Equal(DisconnectKind.LocalUser, finalInfo?.Kind);

        // The close ended with the control's OnDisconnected, not with a reason made up after a failed Disconnect().
        Assert.Equal(1, closeEvents);
        Assert.Equal(1, logs.Count("Rdp host handle created"));
        Assert.DoesNotContain(password!, logs.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain(lines, line => line.Contains(password!, StringComparison.Ordinal));
    }

    private static async Task WaitAsync(IRdpSession session, Func<IRdpSession, bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition(session) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(200);
        }
    }

    private static void MoveCarrier(Control carrier, Form target)
    {
        SetParent(carrier.Handle, target.Handle);
        MoveWindow(carrier.Handle, 0, 0, target.ClientSize.Width, target.ClientSize.Height, true);
    }

    /// <summary>Screen capture of the host (DrawToBitmap cannot see ActiveX content); saved and summarized.</summary>
    private static string Capture(Control hostControl, string name)
    {
        var bounds = hostControl.RectangleToScreen(hostControl.ClientRectangle);
        using var bitmap = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
        }

        var colors = new HashSet<int>();
        var nonBlack = 0;
        var samples = 0;
        for (var y = 0; y < bitmap.Height; y += 8)
        {
            for (var x = 0; x < bitmap.Width; x += 8)
            {
                var c = bitmap.GetPixel(x, y);
                colors.Add(c.ToArgb());
                samples++;
                if (c.R + c.G + c.B > 30)
                {
                    nonBlack++;
                }
            }
        }

        var file = SaveCapture(bitmap, name);
        return string.Create(CultureInfo.InvariantCulture,
            $"{bounds.Width}x{bounds.Height} distinctColors={colors.Count} nonBlack={100.0 * nonBlack / Math.Max(1, samples):0.0}% file={file}");
    }

    private static string SaveCapture(Bitmap bitmap, string name)
    {
        var directory = AppContext.BaseDirectory;
        while (directory is not null && !File.Exists(Path.Combine(directory, "RemoteView.slnx")))
        {
            directory = Path.GetDirectoryName(directory);
        }

        if (directory is null)
        {
            return "(not saved)";
        }

        var target = Path.Combine(directory, "artifacts", "integration");
        Directory.CreateDirectory(target);
        var path = Path.Combine(target, $"rdp-real-{name}.png");
        bitmap.Save(path, ImageFormat.Png);
        return path;
    }

    private static string Size(IRdpSession session) => session.RemoteSize is { } s ? $"{s.Width}x{s.Height}" : "-";

    /// <summary>IMsTscAx.Connected of the session's control (UI thread), or why it could not be read.</summary>
    private static string ConnectionState(RdpSession session)
    {
        try
        {
            return session.CurrentControl?.GetConnectionState() is { } state ? $"{state} ({(int)state})" : "-";
        }
        catch (Exception ex) when (ex is COMException or InvalidComObjectException)
        {
            return $"unreadable ({ex.GetType().Name} HRESULT 0x{ex.HResult:X8})";
        }
    }

    private static string Describe(DisconnectInfo? info) =>
        info is null ? "-" : $"{info.Kind} reason={info.Reason} ext={info.ExtendedReason} \"{info.Description}\"";

    private static void Report(IEnumerable<string> lines)
    {
        var output = TestContext.Current.TestOutputHelper;
        foreach (var line in lines)
        {
            output?.WriteLine(line);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr child, IntPtr newParent);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MoveWindow(IntPtr window, int x, int y, int width, int height, [MarshalAs(UnmanagedType.Bool)] bool repaint);
}
