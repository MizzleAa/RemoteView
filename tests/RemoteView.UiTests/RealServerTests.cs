using System.Drawing;
using System.Globalization;
using System.Text.RegularExpressions;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>
/// The app against a real RDP server, end to end (docs/TESTING.md §4). Runs only when RV_TEST_RDP_HOST, RV_TEST_RDP_USER
/// and RV_TEST_RDP_PASSWORD are set in the environment of the test process (RV_TEST_RDP_PORT and RV_TEST_RDP_DOMAIN are
/// optional); skipped otherwise. The data folder is a temporary one (REMOTEVIEW_DATA_DIR).
/// <para>
/// A saved connection is made in the connection editor (direct credentials, the password typed into the password box
/// from the environment, server authentication "연결" so no certificate prompt waits), opened from the connection list,
/// and — while it stays connected — taken through the presets Tabs → Columns2 → Grid2x2 → OnePlusTwo → Tabs, a move to
/// the other pane through the session actions (in Columns2: a move needs a second pane), the connection list and
/// settings modals, "새 창으로 분리" → "메인 창으로 합치기" → detach again → closing the detached window, a main window
/// resize (SS-06), and the exit. After every step: the tab says 연결됨, the log has no disconnect, reconnect or Error
/// transition, one "Rdp host handle created" and no "destroyed", and a capture of the remote desktop is neither one
/// solid color nor see-through (artifacts/integration/app-real-*.png, not committed). The exit must end with exit code
/// 0 and the LocalUser disconnect.
/// </para>
/// <para>
/// The password goes from the environment into the password box and nowhere else: test output and assertion messages
/// mask it (and the host and user), log text is never handed to an assertion as a value, and the test fails if any file
/// the app wrote (logs, connections.json) contains it. Only UI Automation drives the app (no real mouse or keyboard
/// input reaches the remote desktop); the screen is captured with the session's window in front.
/// </para>
/// </summary>
[Trait("Category", "Integration")]
public sealed class RealServerTests
{
    private const string ConnectionName = "rv-real-server";
    private const string HostName = "원격 화면: " + ConnectionName;
    private const string Connected = "연결됨";
    private const string HandleCreated = "Rdp host handle created";
    private const string HandleDestroyed = "Rdp host handle destroyed";

    /// <summary>A capture with fewer colors, or with one color over more of it, counts as solid (not drawn, or see-through).</summary>
    private const int MinColors = 12;

    private const double MaxTopColorShare = 0.97;

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan FirstDrawTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Log lines that mean the connection dropped, reconnected or failed. None may appear before the exit.</summary>
    private static readonly string[] DropMarkers =
    [
        " disconnected: reason ",
        "auto-reconnecting",
        "auto-reconnected",
        "-> \"Reconnecting\"",
        "-> \"Disconnecting\"",
        "-> \"Disconnected\"",
        "-> \"Error\"",
        "RDP fatal error",
    ];

    private static readonly Regex RemoteSizeLine = new(@"remote desktop (?<w>\d+)x(?<h>\d+)", RegexOptions.CultureInvariant);

    [Fact]
    public void RealServer_StaysConnectedThroughLayoutsModalsAndDetachedWindows_AndExitsCleanly()
    {
        var host = Environment.GetEnvironmentVariable("RV_TEST_RDP_HOST");
        var user = Environment.GetEnvironmentVariable("RV_TEST_RDP_USER");
        var password = Environment.GetEnvironmentVariable("RV_TEST_RDP_PASSWORD");
        Assert.SkipWhen(
            string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(user) || string.IsNullOrEmpty(password),
            "RV_TEST_RDP_HOST / RV_TEST_RDP_USER / RV_TEST_RDP_PASSWORD are not set.");
        var server = new Server(
            host!.Trim(),
            Environment.GetEnvironmentVariable("RV_TEST_RDP_PORT")?.Trim(),
            user!.Trim(),
            Environment.GetEnvironmentVariable("RV_TEST_RDP_DOMAIN")?.Trim(),
            password!);

        var report = new Report(server);
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, ThemeMode.Light);
            using (var app = AppSession.Launch(data))
            {
                CreateConnection(app, server);
                Connect(app);
                WaitUntilConnected(app, report);
                Check(app, report, "logon", FirstDrawTimeout);

                // Presets: the session stays in the first pane, the pane (and with it the remote resolution) changes size.
                foreach (var (preset, panes) in new[] { ("Columns2", 2), ("Grid2x2", 4), ("OnePlusTwo", 3), ("Tabs", 1) })
                {
                    SessionLayoutTests.ApplyPreset(app, preset, panes);
                    Check(app, report, "preset-" + preset);
                }

                // A move to the other pane through the session actions reparents the RDP window (two panes needed).
                SessionLayoutTests.ApplyPreset(app, "Columns2", panes: 2);
                Check(app, report, "preset-Columns2-for-move");
                var actions = app.OpenFromSidebar("Sidebar.SessionActions", "Modal.SessionActions");
                AppSession.Invoke(app.FindIn(actions, "Modal.SessionActions.MoveTo.1"));
                app.WaitForClosed("Modal.SessionActions");
                app.WaitUntil(() => SessionLayoutTests.TabsPerPane(app).SequenceEqual([0, 1]), "the session in the right pane");
                Check(app, report, "moved-to-other-pane");

                // Modals over the connected session.
                app.CloseModal(app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList"));
                app.CloseModal(app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings"));
                Check(app, report, "modals");

                // LY-07: detach, merge back, detach again, close the detached window.
                var floating = DetachedWindowTests.Detach(app);
                Check(app, report, "detached");
                AppSession.Invoke(app.FindIn(floating, "FloatingWindow.Merge"));
                app.WaitUntil(() => app.FloatingWindows().Count == 0, "the detached window to merge back");
                Check(app, report, "merged");
                floating = DetachedWindowTests.Detach(app);
                Check(app, report, "detached-again");
                floating.Patterns.Window.Pattern.Close();
                app.WaitUntil(() => app.FloatingWindows().Count == 0, "the detached window to close");
                Check(app, report, "detached-window-closed");

                // SS-06: a smaller main window → the remote desktop follows the pane.
                SessionLayoutTests.ApplyPreset(app, "Tabs", panes: 1);
                Check(app, report, "preset-Tabs-before-resize");
                ResizeMainWindow(app, report);
                Check(app, report, "resized");

                // Exit: the question counts the session, the session ends as a local disconnect, exit code 0.
                app.RequestClose();
                var confirm = app.WaitForModal("Modal.Confirm");
                var question = app.FindIn(confirm, "Modal.Message").Name;
                Assert.True(question == "활성 세션 1개를 닫고 종료할까요?", report.Mask($"Unexpected exit question '{question}'."));
                AppSession.Invoke(app.FindIn(confirm, "Modal.Primary"));
                app.WaitUntil(() => app.HasExited, "the app to exit");
                var log = app.ReadLog();
                AssertNoSecret(report, "the app log", log);
                var disconnects = Lines(log, " disconnected: reason ");
                report.Add($"exit: {string.Join(" | ", disconnects.Select(Tail))}");
                Assert.True(disconnects.Count == 1, report.Mask($"Expected one disconnect (the exit), found {disconnects.Count}: {string.Join(" | ", disconnects.Select(Tail))}"));
                Assert.True(disconnects[0].EndsWith("\"LocalUser\"", StringComparison.Ordinal), report.Mask($"The exit should end the session as LocalUser: {Tail(disconnects[0])}"));
                Assert.True(Count(log, HandleCreated) == 1 && Count(log, HandleDestroyed) == 1, $"Hosts at exit: created {Count(log, HandleCreated)}, destroyed {Count(log, HandleDestroyed)} (expected 1 and 1).");
                Assert.True(log.Contains("RemoteView stopped (exit code 0)", StringComparison.Ordinal), "The app did not log 'RemoteView stopped (exit code 0)'.");
                Assert.False(log.Contains("Unhandled exception", StringComparison.Ordinal), "The app logged an unhandled exception.");
            }

            // The password was typed once and must not be anywhere the app wrote (logs, saved connections, settings).
            foreach (var file in Directory.GetFiles(data, "*", SearchOption.AllDirectories))
            {
                AssertNoSecret(report, Path.GetFileName(file), ReadShared(file));
            }

            report.AssertNoSecretWritten();
        }
        finally
        {
            KeepLogs(data);
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>
    /// Copies the app's log files to artifacts/integration before the data folder goes (diagnosis after a failure).
    /// The logs never hold the password (the test asserts it above, and the app masks secrets).
    /// </summary>
    private static void KeepLogs(string data)
    {
        try
        {
            var directory = AppContext.BaseDirectory;
            while (directory is not null && !File.Exists(Path.Combine(directory, "RemoteView.slnx")))
            {
                directory = Path.GetDirectoryName(directory);
            }

            if (directory is null || !Directory.Exists(Path.Combine(data, "logs")))
            {
                return;
            }

            var target = Path.Combine(directory, "artifacts", "integration");
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(Path.Combine(data, "logs"), "*.log"))
            {
                File.WriteAllText(Path.Combine(target, "app-real-" + Path.GetFileName(file)), ReadShared(file));
            }
        }
        catch (IOException)
        {
            // Diagnostics only.
        }
    }

    /// <summary>The connection editor: name, address, direct credentials (password into the password box), server authentication "연결".</summary>
    private static void CreateConnection(AppSession app, Server server)
    {
        var editor = app.OpenFromSidebar("Sidebar.NewConnection", "Modal.ConnectionEditor");
        AppSession.SetText(app.FindIn(editor, "Modal.ConnectionEditor.Name"), ConnectionName);
        AppSession.SetText(app.FindIn(editor, "Modal.ConnectionEditor.Host"), server.Host);
        if (!string.IsNullOrEmpty(server.Port))
        {
            AppSession.SetText(app.FindIn(editor, "Modal.ConnectionEditor.Port"), server.Port);
        }

        AppSession.SelectComboItem(app.FindIn(editor, "Modal.ConnectionEditor.Credentials.Mode"), "Modal.ConnectionEditor.Credentials.Mode.Direct");
        AppSession.SetText(app.FindIn(editor, "Modal.ConnectionEditor.UserName"), server.User);
        if (!string.IsNullOrEmpty(server.Domain))
        {
            AppSession.SetText(app.FindIn(editor, "Modal.ConnectionEditor.Domain"), server.Domain);
        }

        AppSession.SetText(app.FindIn(editor, "Modal.ConnectionEditor.Password"), server.Password);

        // Security: stop inheriting, then "연결" (connect without the certificate warning; the prompt itself is QA-14).
        AppSession.Select(app.FindIn(editor, "Modal.ConnectionEditor.Section.Security"));
        var inherit = app.FindIn(editor, "Modal.ConnectionEditor.Security.Inherit").Patterns.Toggle.Pattern;
        if (inherit.ToggleState.Value == ToggleState.On)
        {
            inherit.Toggle();
        }

        var connect = app.FindIn(editor, "Modal.ConnectionEditor.Security.ServerAuth.Connect");
        app.WaitUntil(() => connect.IsEnabled, "the security options to become editable");
        AppSession.Select(connect);
        app.WaitUntil(() => connect.AsRadioButton().IsChecked == true, "server authentication '연결'");

        AppSession.Invoke(app.FindIn(editor, "Modal.Primary"));
        app.WaitForClosed("Modal.ConnectionEditor");
    }

    /// <summary>Connection list → the saved connection → 연결.</summary>
    private static void Connect(AppSession app)
    {
        var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
        var tree = app.FindIn(list, "Modal.ConnectionList.Tree");
        var item = Retry.WhileNull(
            () => tree.FindFirstDescendant(cf => cf.ByName(ConnectionName).And(cf.ByControlType(ControlType.TreeItem))),
            AppSession.Timeout,
            throwOnTimeout: true,
            timeoutMessage: $"'{ConnectionName}' is not in the connection list.").Result!;
        AppSession.Select(item);
        AppSession.Invoke(app.FindIn(list, "Modal.Primary"));
        app.WaitForClosed("Modal.ConnectionList");
    }

    /// <summary>Waits (at most 90 s) until the tab says 연결됨; an error or disconnected state ends the wait at once.</summary>
    private static void WaitUntilConnected(AppSession app, Report report)
    {
        var started = DateTime.UtcNow;
        string? state = null;
        while (DateTime.UtcNow - started < ConnectTimeout)
        {
            state = SessionTab(app)?.Properties.ItemStatus.ValueOrDefault;
            if (state is Connected or "오류" or "연결 끊김")
            {
                break;
            }

            Thread.Sleep(500);
        }

        var log = app.ReadLog();
        AssertNoSecret(report, "the app log", log);
        var screen = app.Visible("SessionStatus.Title").Select(title => title.Name).FirstOrDefault();
        var code = app.Visible("SessionStatus.Code").Select(element => element.Name).FirstOrDefault();
        report.Add(string.Create(CultureInfo.InvariantCulture, $"connect: '{state}' after {(DateTime.UtcNow - started).TotalSeconds:0.0} s"));
        Assert.True(
            state == Connected,
            report.Mask($"The session did not connect within {ConnectTimeout.TotalSeconds:0} s: tab '{state}', screen '{screen}' {code}. " +
                $"Log: {string.Join(" | ", Lines(log, "Session ").Where(IsSafeSessionLine).TakeLast(8).Select(Tail))}"));
        Assert.True(Lines(log, "-> \"Connected\"").Count > 0, "The log has no transition to Connected.");
    }

    /// <summary>
    /// After a step: the tab still says 연결됨, the log has no drop and the one RDP host (never recreated), and the remote
    /// desktop is drawn (captured with its window in front; the first draw after logon may take longer).
    /// </summary>
    private static void Check(AppSession app, Report report, string step, TimeSpan? drawTimeout = null)
    {
        // Let a resolution change of the step reach the server and the desktop redraw.
        Thread.Sleep(TimeSpan.FromSeconds(2));
        var tab = SessionTab(app);
        Assert.True(tab is not null, $"{step}: the session tab is not on screen.");
        var state = tab!.Properties.ItemStatus.ValueOrDefault;
        Assert.True(state == Connected, $"{step}: the tab says '{state}', not '{Connected}'.");

        var log = app.ReadLog();
        AssertNoSecret(report, "the app log", log);
        var drops = DropMarkers.SelectMany(marker => Lines(log, marker)).Distinct().ToList();
        Assert.True(drops.Count == 0, report.Mask($"{step}: the log shows a drop, reconnect or error: {string.Join(" | ", drops.Select(Tail))}"));
        var created = Count(log, HandleCreated);
        var destroyed = Count(log, HandleDestroyed);
        Assert.True(created == 1 && destroyed == 0, $"{step}: RDP hosts created {created}, destroyed {destroyed} (expected 1 and 0: never recreated).");

        var window = (AutomationElement?)app.FloatingWindows().FirstOrDefault(candidate => AppSession.Visible(candidate, "SessionTab").Any(t => t.Name == ConnectionName))
            ?? app.MainWindowElement();
        var (stats, file) = CaptureRemoteDesktop(app, window, step, drawTimeout ?? StepTimeout);
        var fallbacks = Lines(log, "falling back").Count;
        report.Add($"{step}: {state}, hosts {created}/{destroyed}, remote {LastRemoteSize(log)}, capture {stats} → {Path.GetFileName(file)}" +
            (fallbacks > 0 ? $", resize fallbacks {fallbacks}" : string.Empty));
        Assert.True(stats.IsDrawn, $"{step}: the remote desktop looks solid or see-through: {stats} ({file}).");
    }

    /// <summary>Saves artifacts/integration/app-real-&lt;step&gt;.png; retries until the desktop is drawn or the time is up.</summary>
    private static (CaptureStats Stats, string File) CaptureRemoteDesktop(AppSession app, AutomationElement window, string step, TimeSpan timeout)
    {
        var directory = Path.Combine(AppSession.RepoRoot, "artifacts", "integration");
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, $"app-real-{step}.png");
        var started = DateTime.UtcNow;
        CaptureStats stats;
        do
        {
            var host = AppSession.WaitForName(window, HostName).BoundingRectangle;
            var area = Rectangle.Inflate(host, -2, -2);
            Assert.True(area.Width > 50 && area.Height > 50, $"{step}: unexpected remote desktop bounds {host}.");
            using var picture = app.ReadScreen(window.AsWindow(), area);
            stats = CaptureStats.Of(picture);
            picture.Save(file, System.Drawing.Imaging.ImageFormat.Png);
            if (stats.IsDrawn)
            {
                break;
            }

            Thread.Sleep(1000);
        }
        while (DateTime.UtcNow - started < timeout);

        return (stats, file);
    }

    /// <summary>
    /// Makes the main window 240 × 120 px smaller and waits until the log shows a new remote desktop size that matches
    /// the pane (the remote desktop has the host's physical size; the width is even).
    /// </summary>
    private static void ResizeMainWindow(AppSession app, Report report)
    {
        var before = LastRemoteSize(app.ReadLog());
        var handle = app.Main.Properties.NativeWindowHandle.Value;
        Assert.True(Native.GetWindowRect(handle, out var rect), "The main window rectangle was not read.");
        var width = rect.Right - rect.Left - 240;
        var height = rect.Bottom - rect.Top - 120;
        Assert.True(
            Native.SetWindowPos(handle, IntPtr.Zero, 0, 0, width, height, Native.SwpNoMove | Native.SwpNoZOrder | Native.SwpNoActivate),
            "The main window was not resized.");

        (int Width, int Height)? wanted = null;
        (int Width, int Height)? now = null;
        var matched = Retry.WhileFalse(
            () =>
            {
                var host = AppSession.WaitForName(app.MainWindowElement(), HostName).BoundingRectangle;
                wanted = (host.Width & ~1, host.Height);
                now = LastRemoteSize(app.ReadLog());
                return now is { } size && size != before && Math.Abs(size.Width - wanted.Value.Width) <= 4 && Math.Abs(size.Height - wanted.Value.Height) <= 4;
            },
            StepTimeout,
            TimeSpan.FromMilliseconds(500)).Result;
        report.Add($"resize: window {rect.Right - rect.Left}x{rect.Bottom - rect.Top} → {width}x{height}, remote {Format(before)} → {Format(now)}, pane {Format(wanted)}");
        Assert.True(matched, $"SS-06: the remote desktop did not follow the smaller window: it was {Format(before)}, is {Format(now)}, the pane is {Format(wanted)}.");
    }

    /// <summary>The session's tab in the main window or a detached window.</summary>
    private static AutomationElement? SessionTab(AppSession app) =>
        AppSession.Visible(app.MainWindowElement(), "SessionTab")
            .Concat(app.FloatingWindows().SelectMany(window => AppSession.Visible(window, "SessionTab")))
            .FirstOrDefault(tab => tab.Name == ConnectionName);

    private static (int Width, int Height)? LastRemoteSize(string log) =>
        RemoteSizeLine.Matches(log) is { Count: > 0 } matches
            ? (int.Parse(matches[^1].Groups["w"].Value, CultureInfo.InvariantCulture), int.Parse(matches[^1].Groups["h"].Value, CultureInfo.InvariantCulture))
            : null;

    private static string Format((int Width, int Height)? size) => size is { } s ? $"{s.Width}x{s.Height}" : "-";

    private static List<string> Lines(string log, string text) =>
        [.. log.Split(Environment.NewLine).Where(line => line.Contains(text, StringComparison.Ordinal))];

    private static int Count(string log, string text) => Lines(log, text).Count;

    /// <summary>State, disconnect and reconnect lines carry no connection details (the "connecting to" line does).</summary>
    private static bool IsSafeSessionLine(string line) => !line.Contains("connecting to", StringComparison.Ordinal);

    /// <summary>A log line without its timestamp and source (they make messages long).</summary>
    private static string Tail(string line)
    {
        var index = line.IndexOf(": ", line.IndexOf(']', StringComparison.Ordinal) + 1, StringComparison.Ordinal);
        return index < 0 ? line : line[(index + 2)..];
    }

    /// <summary>Fails without showing the text (it would show the secret).</summary>
    private static void AssertNoSecret(Report report, string what, string text) =>
        Assert.False(report.ContainsSecret(text), $"The password appears in {what}.");

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private sealed record Server(string Host, string? Port, string User, string? Domain, string Password);

    /// <summary>Pixel statistics of a capture on an 8 px grid: how many colors, and the share of the most common one.</summary>
    private readonly record struct CaptureStats(int Width, int Height, int Colors, double TopColorShare, double MeanLuminance)
    {
        public bool IsDrawn => Colors >= MinColors && TopColorShare <= MaxTopColorShare;

        public static CaptureStats Of(Bitmap bitmap)
        {
            var counts = new Dictionary<int, int>();
            var samples = 0;
            var luminance = 0.0;
            for (var y = 4; y < bitmap.Height; y += 8)
            {
                for (var x = 4; x < bitmap.Width; x += 8)
                {
                    var pixel = bitmap.GetPixel(x, y);
                    var key = pixel.ToArgb() & 0xFFFFFF;
                    counts[key] = counts.GetValueOrDefault(key) + 1;
                    luminance += (0.2126 * pixel.R) + (0.7152 * pixel.G) + (0.0722 * pixel.B);
                    samples++;
                }
            }

            return samples == 0
                ? new CaptureStats(bitmap.Width, bitmap.Height, 0, 1, 0)
                : new CaptureStats(bitmap.Width, bitmap.Height, counts.Count, (double)counts.Values.Max() / samples, luminance / samples);
        }

        public override string ToString() => string.Create(
            CultureInfo.InvariantCulture,
            $"{Width}x{Height} colors {Colors}, top color {TopColorShare:P1}, mean luminance {MeanLuminance:0}");
    }

    /// <summary>
    /// The test output: every line and every message built from app or server text is masked first (password, host,
    /// user, domain). A line that held the password is remembered (masked) and fails the test at the end.
    /// </summary>
    private sealed class Report(Server server)
    {
        private bool _secretSeen;

        public bool ContainsSecret(string text) => text.Contains(server.Password, StringComparison.Ordinal);

        public string Mask(string text)
        {
            if (ContainsSecret(text))
            {
                _secretSeen = true;
                text = text.Replace(server.Password, "***", StringComparison.Ordinal);
            }

            foreach (var (value, mask) in new[] { (server.Host, "<host>"), (server.User, "<user>"), (server.Domain, "<domain>") })
            {
                if (!string.IsNullOrEmpty(value) && value.Length >= 3)
                {
                    text = text.Replace(value, mask, StringComparison.OrdinalIgnoreCase);
                }
            }

            return text;
        }

        public void Add(string line) => TestContext.Current.TestOutputHelper?.WriteLine(Mask(line));

        public void AssertNoSecretWritten() => Assert.False(_secretSeen, "A test output line or message held the password (it was masked).");
    }
}
