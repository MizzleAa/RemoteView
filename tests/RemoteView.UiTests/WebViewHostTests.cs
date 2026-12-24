using System.Drawing;
using System.Globalization;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using RemoteView.Core.Model;
using RemoteView.Infrastructure.Storage;

namespace RemoteView.UiTests;

/// <summary>
/// GR-03 in the app (docs/plans/GR.md step 3 and §9): the in-app Google Remote session — the way every Google Remote
/// connection opens since the user decision of 2026-12-21 ("항상 앱 안") — hosts one WebView2 control. The seeded connection
/// was stored as 'browser' by an older build and opens in the app all the same. The app opens about:blank instead of
/// Google (Debug-only test switch REMOTEVIEW_TEST_GOOGLE_START — nothing reaches Google, no Google page is ever loaded) and
/// its emergency browser windows are simulated (REMOTEVIEW_TEST_BROWSER). Every test first waits for the app's warnings
/// that the switches are on; a Release build ignores them and the test stops there.
/// <list type="bullet">
/// <item>The control is made once and never recreated while the tab is switched, the preset changes, the session moves to
/// another pane, is detached and merged back (log: "WebView2 control created" 1, "Web host handle created" 1, "destroyed"
/// 0); the host area is opaque in the main and the detached window: flat, and none of the app's layers behind it shows
/// through (about:blank is painted by the browser — dark or white as Windows' color scheme says — over the theme's
/// surface color, the control's default background).</item>
/// <item>Light (D14): starting the app and RDP sessions load no Microsoft.Web.WebView2.* assembly; the in-app session
/// does (REMOTEVIEW_TEST_ASSEMBLY_LOG logs every assembly load by name).</item>
/// <item>A status screen hides the host (the refused sign-in, simulated) and offers [다시 연결] first (user decision
/// 2026-12-21) and no [브라우저로 열기] (review fix n4 of 2026-12-21); the session actions' "브라우저로 열기" opens the
/// emergency browser window in the same tab, whose main button is [앱 안에서 다시 열기]; the settings dim "로그인 정보
/// 지우기" while the in-app session is open, and clear it once it closed.</item>
/// <item>No WebView2 runtime: its error screen ([다시 연결] looks again, no [브라우저로 열기]) and the components modal with
/// the WebView2 row.</item>
/// <item>Review fixes: the page's keys stay the page's — Ctrl+W/Tab/K run no app shortcut (B1); a session made anew in a
/// detached window survives that window closing (M1); a page's window.close() closes nothing (M2).</item>
/// </list>
/// Snapshots (light/dark): session-google-signin-blocked, settings-google-signin-busy, settings-google-signin,
/// session-google-inapp-error, components-modal-webview2; light only: session-google-connecting. Measurements:
/// artifacts/logs/webview-host-&lt;theme&gt;.txt.
/// </summary>
[Trait("Category", "UI")]
public sealed class WebViewHostTests
{
    private const string ControlCreated = "WebView2 control created";
    private const string ControlDisposed = "WebView2 control disposed";
    private const string HandleCreated = "Web host handle created";
    private const string HandleDestroyed = "Web host handle destroyed";
    private const string WebView2Loaded = "Assembly loaded: Microsoft.Web.WebView2";

    /// <summary>The seeded in-app connection's made-up device (never opened: the switch opens about:blank).</summary>
    private const string InAppLink = "https://remotedesktop.google.com/access/session/rv-ui-inapp-device-0000a11b";

    /// <summary>Another made-up device the in-app connection is edited to (never opened: the switch opens about:blank).</summary>
    private const string OtherInAppLink = "https://remotedesktop.google.com/access/session/rv-ui-inapp-device-0000c33d";

    private const string InAppName = "앱 안 PC";

    /// <summary>
    /// How far (per channel) the host area may vary to count as flat, and how far it must stay from the app's own layers
    /// behind it (window background, session area) to count as drawn by the web host.
    /// </summary>
    private const int ColorTolerance = 3;

    private static readonly Guid InAppPc = new("0f6b1c2a-0000-4000-8000-0000000000c1");

    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void InAppSession_IsMadeOnce_MovesWithoutBeingRecreated_AndIsOpaque(ThemeMode theme)
    {
        var name = theme.ToString().ToLowerInvariant();
        var data = AppSession.NewDataDirectory();
        try
        {
            Seed(data, theme);
            using var app = AppSession.Launch(data, Switches("about:blank"));
            WaitForSwitches(app);

            // D14: the app and RDP sessions never load WebView2. Two RDP tabs, so the in-app tab shares its pane with one
            // of them side by side (B1 below: Ctrl+Tab in the page would switch to it).
            app.QuickConnect();
            SessionLayoutTests.WaitForErrorScreen(app);
            app.QuickConnect();
            app.WaitUntil(() => SessionLayoutTests.TabNames(app).SequenceEqual([AppSession.SmokeHost, AppSession.SmokeHost + " (2)"]), "two RDP tabs");
            SessionLayoutTests.WaitForErrorScreen(app);
            Assert.Equal(1, app.CountInLog("WebView2 assemblies loaded before the app started: 0"));
            Assert.Equal(0, app.CountInLog(WebView2Loaded));
            Assert.Equal(0, app.CountInLog(ControlCreated));

            // The in-app session: one control, its host shown (about:blank stands for the web client).
            var host = OpenInApp(app);
            Assert.Equal("원격 화면: " + InAppName, host.Name);
            Assert.True(app.CountInLog(WebView2Loaded + ".Core") >= 1, "The in-app session loads WebView2.Core.");
            Assert.True(app.CountInLog(WebView2Loaded + ".Wpf") >= 1, "The in-app session loads WebView2.Wpf.");
            Assert.Equal(1, app.CountInLog("opening the test page (about:blank) instead of Google"));

            // Review fix M1·M2: the browser started in the app's (cloaked) start window, not in this one. Review fix m5: the
            // data folder carries the app's marker ("로그인 정보 지우기" deletes only such a folder).
            var startWindow = app.ReadLog().Split(Environment.NewLine).Where(line => line.Contains("start window is ready", StringComparison.Ordinal)).ToList();
            Assert.True(startWindow is [var ready] && ready.Contains("(cloaked: true)", StringComparison.Ordinal), "Start window: " + string.Join(" | ", startWindow));
            Assert.Equal(1, app.CountInLog("start window is over the MainWindow")); // Re-review m3: the browser starts on the tab's monitor.
            Assert.True(File.Exists(Path.Combine(data, "WebView2", "remoteview.owner")), "The app marks its WebView2 data folder.");
            Assert.Equal(InAppName, app.Main.Title.Replace("RemoteView — ", string.Empty, StringComparison.Ordinal));
            var mainColor = AssertOpaque(app, app.Main, host, theme, "main window");
            AssertKept(app, "after opening");

            // Tab switches: the host is hidden with its tab, then shown again — the same control.
            AppSession.Invoke(app.Visible("SessionTab").Single(tab => tab.Name == AppSession.SmokeHost));
            app.WaitUntil(() => app.TryFind(app.MainWindowElement(), "Session.WebHost") is null or { IsOffscreen: true }, "the web host to hide with its tab");
            AppSession.Invoke(app.Visible("SessionTab").Single(tab => tab.Name == InAppName));
            host = WaitForHost(app, app.MainWindowElement());
            AssertKept(app, "after switching tabs");

            // Presets and a move to the other pane (LY-03), then back to tabs.
            SessionLayoutTests.ApplyPreset(app, "Columns2", panes: 2);
            host = WaitForHost(app, app.MainWindowElement());

            // Side by side: a click into the page (real mouse) makes its pane the active one — the page's own window may
            // not report WM_PARENTNOTIFY, its GotFocus does (GR.md §5.7) — and Ctrl+Alt+← in the page gives the keyboard
            // back to the app: the first sidebar button (the page never gets the key).
            var other = app.Visible("SessionStatus.Title").First(); // The other pane's tab (the in-app pane shows its page).
            app.Click(other);
            app.WaitUntil(() => app.Main.Title != "RemoteView — " + InAppName, "the other pane to become active");
            var page = host.BoundingRectangle;
            app.ClickAt(new Point(page.Left + (page.Width / 2), page.Top + (page.Height / 2)));
            app.WaitUntil(() => app.Main.Title == "RemoteView — " + InAppName, "a click into the page to make its pane active");

            // Review fix B1: with the page focused, the app's shortcuts are the page's keys (like an RDP session) — Ctrl+W
            // would close this tab and its remote session, Ctrl+Tab switch to the RDP tab of this pane, Ctrl+K open the
            // connection list. Ctrl+Alt+← still gives the keyboard back; it comes last, so the keys before it were handled.
            var tabsBefore = SessionLayoutTests.TabNames(app);
            app.Press(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_W);
            app.Press(VirtualKeyShort.CONTROL, VirtualKeyShort.TAB);
            app.Press(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_K);
            app.Press(VirtualKeyShort.CONTROL, VirtualKeyShort.ALT, VirtualKeyShort.LEFT);
            app.WaitForFocus("Sidebar.Connections");
            Assert.Equal(tabsBefore, SessionLayoutTests.TabNames(app));
            Assert.Equal("RemoteView — " + InAppName, app.Main.Title);
            Assert.Null(app.TopLevel("Modal.ConnectionList"));
            Assert.Equal(0, app.CountInLog("Unhandled exception"));

            SessionLayoutTests.ApplyPreset(app, "Grid2x2", panes: 4);
            SessionLayoutTests.ApplyPreset(app, "Columns2", panes: 2);
            var actions = app.OpenFromSidebar("Sidebar.SessionActions", "Modal.SessionActions");
            Assert.Equal(InAppName, app.FindIn(actions, "Modal.SessionActions.Name").Name);
            Assert.Equal("Google 원격", app.FindIn(actions, "Modal.SessionActions.Kind").Name);
            Assert.True(app.FindIn(actions, "Modal.SessionActions.OpenInBrowser").IsEnabled);
            Assert.Empty(AppSession.Visible(actions, "Modal.SessionActions.ReopenInApp")); // In the app already.
            var paneOfSession = PaneOf(app, InAppName);
            AppSession.Invoke(app.FindIn(actions, "Modal.SessionActions.MoveTo." + (paneOfSession == 0 ? 1 : 0)));
            app.WaitForClosed("Modal.SessionActions");
            app.WaitUntil(() => PaneOf(app, InAppName) != paneOfSession, "the in-app session in the other pane");
            WaitForHost(app, app.MainWindowElement());
            SessionLayoutTests.ApplyPreset(app, "Tabs", panes: 1);
            WaitForHost(app, app.MainWindowElement());
            AssertKept(app, "after the presets and the move");

            // LY-07: detached into its own window (opaque there too), then merged back.
            var floating = DetachedWindowTests.Detach(app);
            Assert.Equal([InAppName], DetachedWindowTests.TabNames(floating));
            var floatingHost = WaitForHost(app, floating);
            var floatingColor = AssertOpaque(app, floating, floatingHost, theme, "detached window");
            app.CaptureWindow(floating, $"session-google-inapp-floating-{name}");
            AppSession.Invoke(app.FindIn(floating, "FloatingWindow.Merge"));
            app.WaitUntil(() => app.FloatingWindows().Count == 0, "the detached window to merge back");
            AppSession.Invoke(app.Visible("SessionTab").Single(tab => tab.Name == InAppName));
            WaitForHost(app, app.MainWindowElement());
            AssertKept(app, "after detaching and merging");

            // The merged window that closed was not the one the browser started in: the session keeps going.
            Assert.Equal(0, app.CountInLog("was shut down with the window it started in"));
            Assert.Equal(0, app.CountInLog("the in-app browser failed"));
            Assert.Equal("연결됨", app.Visible("SessionTab").Single(tab => tab.Name == InAppName).Properties.ItemStatus.Value);

            var logs = Path.Combine(AppSession.RepoRoot, "artifacts", "logs");
            Directory.CreateDirectory(logs);
            File.WriteAllText(
                Path.Combine(logs, $"webview-host-{name}.txt"),
                string.Join(
                    Environment.NewLine,
                    $"theme: {name}",
                    $"main window host: {mainColor}",
                    $"detached window host: {floatingColor}",
                    $"layers that must not show through: {string.Join(", ", Behind(theme))}",
                    "verdict: opaque (flat, drawn by the web host)"));

            // Light: the tab is closed first. Dark: the app exits with the in-app session open. Either way about:blank, then
            // the control is disposed (its host destroyed) — once.
            if (theme == ThemeMode.Light)
            {
                AppSession.Invoke(app.Visible("SessionTab").Single(tab => tab.Name == InAppName));
                var close = app.OpenFromSidebar("Sidebar.SessionActions", "Modal.SessionActions");
                AppSession.Invoke(app.FindIn(close, "Modal.SessionActions.CloseTab"));
                app.WaitForClosed("Modal.SessionActions");
                app.WaitUntil(() => app.CountInLog(ControlDisposed) == 1, "the in-app control to be disposed");
                app.WaitUntil(() => app.CountInLog(HandleDestroyed) == 1, "the web host to be destroyed");
                Assert.Equal(1, app.CountInLog("closed (in-app browser disposed)"));
            }

            app.RequestClose();
            AnswerExit(app);
            Assert.Equal(1, app.CountInLog(ControlDisposed));
            Assert.Equal(1, app.CountInLog(HandleCreated));
            Assert.Equal(1, app.CountInLog(HandleDestroyed));
            Assert.Equal(1, app.CountInLog("closed (in-app browser disposed)"));
            var log = app.ReadLog();
            Assert.Contains("RemoteView stopped (exit code 0)", log, StringComparison.Ordinal);
            Assert.DoesNotContain("Unhandled exception", log, StringComparison.Ordinal);
            Assert.DoesNotContain("rv-ui-inapp-device", log, StringComparison.Ordinal);
            Assert.DoesNotContain("/access/session/", log, StringComparison.Ordinal);
        }
        finally
        {
            DeleteData(data);
        }
    }

    /// <summary>
    /// D7: Google refused the sign-in (simulated after about:blank — no page is loaded): the status screen takes the tab and
    /// the host is hidden. [다시 연결] is offered as the main button (user decision 2026-12-21: an in-app session tries
    /// again in the app) and the screen offers no browser (review fix n4 of 2026-12-21); the session actions'
    /// "브라우저로 열기" — the emergency way — opens the browser window in the same tab. Meanwhile the settings dim
    /// "로그인 정보 지우기"; once the in-app session is gone they clear it.
    /// </summary>
    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void SignInBlocked_HidesTheHost_AndTheSignInIsClearedOnceTheSessionIsGone(ThemeMode theme)
    {
        var name = theme.ToString().ToLowerInvariant();
        var data = AppSession.NewDataDirectory();
        try
        {
            Seed(data, theme);
            using var app = AppSession.Launch(data, Switches("signin-blocked"));
            WaitForSwitches(app);
            OpenFromList(app);

            app.WaitUntil(() => app.Visible("SessionStatus.Title").Any(title => title.Name == "Google이 앱 안 로그인을 허용하지 않았습니다"), "the refused sign-in screen");
            app.WaitUntil(() => app.TryFind(app.MainWindowElement(), "Session.WebHost") is null or { IsOffscreen: true }, "the web host to hide");
            Assert.Equal(
                "Google 보안 정책 때문에 앱 안에서 이 계정으로 로그인하지 못했습니다. [다시 연결]을 누르면 앱 안에서 다시 엽니다.",
                app.Visible("SessionStatus.Detail").Single().Name);
            Assert.Equal("다시 연결", app.Visible("SessionStatus.Reconnect").Single().Name); // The main button (user decision 2026-12-21).
            Assert.Null(app.TryFind(app.MainWindowElement(), "SessionStatus.OpenInBrowser")); // Review fix n4: no browser on the screen.
            Assert.Equal("연결 편집", app.Visible("SessionStatus.Edit").Single().Name); // A saved connection.
            Assert.Empty(app.Visible("SessionStatus.Code"));
            Assert.Equal(1, app.CountInLog("Google refused the sign-in in the app (accounts.google.com)"));
            Assert.Equal(1, app.CountInLog(HandleCreated));
            app.Capture($"session-google-signin-blocked-{name}");

            // The settings: the in-app session holds the sign-in, so it cannot be cleared now.
            var settings = OpenGoogleSettings(app);
            var clear = app.FindIn(settings, "Modal.Settings.GoogleRemote.ClearSignIn");
            Assert.False(clear.IsEnabled);
            Assert.Equal("앱 안 세션을 모두 닫은 뒤 지울 수 있습니다.", app.FindIn(settings, "Modal.Settings.GoogleRemote.ClearSignInBusy").Name);
            Assert.Null(app.TryFind(settings, "Modal.Settings.GoogleRemote.Launch.InApp")); // No way of opening to choose (GR.md §9).
            app.Capture($"settings-google-signin-busy-{name}");
            app.CloseModal(settings);

            // The session actions' "브라우저로 열기" (the emergency way, the only one): this time in a browser window, in the
            // same tab (the in-app control is disposed).
            var actions = app.OpenFromSidebar("Sidebar.SessionActions", "Modal.SessionActions");
            var openInBrowser = app.FindIn(actions, "Modal.SessionActions.OpenInBrowser");
            app.WaitUntil(() => openInBrowser.IsEnabled, "[브라우저로 열기]");
            AppSession.Invoke(openInBrowser);
            app.WaitForClosed("Modal.SessionActions");
            app.WaitUntil(() => app.CountInLog("Test browser: started without a process") == 1, "the browser window to open");
            app.WaitUntil(() => app.CountInLog(ControlDisposed) == 1, "the in-app control to be disposed");
            app.WaitUntil(() => app.Visible("SessionStatus.BringToFront").Count == 1, "the browser window placeholder");
            Assert.Equal([InAppName], SessionLayoutTests.TabNames(app));
            Assert.Equal("앱 안에서 다시 열기", app.Visible("SessionStatus.ReopenInApp").Single().Name); // Its main button.

            // No in-app session now: "로그인 정보 지우기" asks first, then deletes the in-app browser's data (or, while the
            // browser process still lets go of it, at the next start) and says so in the footer.
            settings = OpenGoogleSettings(app);
            clear = app.FindIn(settings, "Modal.Settings.GoogleRemote.ClearSignIn");
            app.WaitUntil(() => clear.IsEnabled, "로그인 정보 지우기 to be enabled");
            Assert.Empty(AppSession.Visible(settings, "Modal.Settings.GoogleRemote.ClearSignInBusy"));
            AppSession.Invoke(clear);
            var confirm = app.WaitForModal("Modal.Confirm");
            Assert.Equal("앱 안 로그인 정보를 지울까요?", app.FindIn(confirm, "Modal.Title").Name);
            AppSession.Invoke(app.FindIn(confirm, "Modal.Primary"));
            app.WaitForClosed("Modal.Confirm");
            string[] results = ["앱 안 로그인 정보를 지웠습니다", "앱 안 브라우저가 아직 파일을 쓰고 있어 다음에 시작할 때 지웁니다"];
            app.WaitUntil(() => app.TryFind(settings, "Modal.FooterNote") is { } note && results.Contains(note.Name), "the clearing's result in the footer");
            var webViewData = Path.Combine(data, "WebView2");
            if (app.FindIn(settings, "Modal.FooterNote").Name == results[0])
            {
                Assert.False(Directory.Exists(webViewData));
            }
            else
            {
                Assert.True(File.Exists(webViewData + ".delete-pending"));
            }

            app.Capture($"settings-google-signin-{name}");
            app.CloseModal(settings);
        }
        finally
        {
            DeleteData(data);
        }
    }

    /// <summary>
    /// Review fix M1 (the old 'Lost' path): an in-app session detached into its own window, edited there (a new link) and
    /// reconnected — the workspace makes a new session in that window — keeps going when that window closes (merged). Its
    /// browser started in the app's start window, not in the detached one, so closing that window takes nothing with it.
    /// </summary>
    [Fact]
    public void SessionRecreatedInADetachedWindow_SurvivesThatWindowClosing()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            Seed(data, ThemeMode.Light);
            using var app = AppSession.Launch(data, Switches("about:blank"));
            WaitForSwitches(app);
            app.WaitForOwnClipboard(); // The editor reads the clipboard: the app's own, never the system's.
            OpenInApp(app);

            // Detached, then "연결 편집" there: a new device link (made up) — the open session gets new settings.
            var floating = DetachedWindowTests.Detach(app);
            WaitForHost(app, floating);
            var actions = OpenActionsIn(app, floating);
            AppSession.Invoke(app.FindIn(actions, "Modal.SessionActions.Edit"));
            app.WaitForClosed("Modal.SessionActions");
            var editor = app.WaitForModal("Modal.ConnectionEditor");
            AppSession.SetText(app.FindIn(editor, "Modal.ConnectionEditor.DeviceUrl"), OtherInAppLink);
            AppSession.Invoke(app.FindIn(editor, "Modal.Primary"));
            app.WaitForClosed("Modal.ConnectionEditor");

            // [연결 끊기], then [다시 연결] on the detached window's status screen: a new session takes the tab there.
            actions = OpenActionsIn(app, floating);
            AppSession.Invoke(app.FindIn(actions, "Modal.SessionActions.Disconnect"));
            app.WaitForClosed("Modal.SessionActions");
            app.WaitUntil(() => AppSession.Visible(floating, "SessionStatus.Reconnect").Count == 1, "[다시 연결] in the detached window");
            AppSession.Invoke(AppSession.Visible(floating, "SessionStatus.Reconnect").Single());
            app.WaitUntil(() => app.CountInLog("starting a new session in its place") == 1, "the session to be made anew");
            app.WaitUntil(() => app.CountInLog("WebView2 browser ready") == 2, "the new session's browser");
            WaitForHost(app, floating);
            Assert.Equal([InAppName], DetachedWindowTests.TabNames(floating));
            Assert.Equal(1, app.CountInLog("The in-app browsers' start window is ready")); // One start window for both.

            // Re-review m3: each browser started over the window its tab is in — the first in the main window, the new one
            // in the detached window (so on that window's monitor, at its scale).
            Assert.Equal(1, app.CountInLog("start window is over the MainWindow"));
            Assert.Equal(1, app.CountInLog("start window is over the FloatingSessionWindow"));

            // The detached window closes (merged): the new session goes on in the main window.
            AppSession.Invoke(app.FindIn(floating, "FloatingWindow.Merge"));
            app.WaitUntil(() => app.FloatingWindows().Count == 0, "the detached window to merge back");
            WaitForHost(app, app.MainWindowElement());
            Thread.Sleep(1000); // Anything the closed window would take down goes within this time.
            Assert.Equal(0, app.CountInLog("was shut down with the window it started in"));
            Assert.Equal(0, app.CountInLog("WPF shut the browser down"));
            Assert.Equal(0, app.CountInLog("the in-app browser failed"));
            Assert.Equal("연결됨", app.Visible("SessionTab").Single(tab => tab.Name == InAppName).Properties.ItemStatus.Value);
            Assert.Equal(2, app.CountInLog(HandleCreated));
            Assert.Equal(1, app.CountInLog(HandleDestroyed)); // The first session's only (it was replaced).

            app.RequestClose();
            AnswerExit(app);
            var log = app.ReadLog();
            Assert.Contains("RemoteView stopped (exit code 0)", log, StringComparison.Ordinal);
            Assert.DoesNotContain("Unhandled exception", log, StringComparison.Ordinal);
            Assert.DoesNotContain("rv-ui-inapp-device", log, StringComparison.Ordinal);
        }
        finally
        {
            DeleteData(data);
        }
    }

    /// <summary>
    /// Review fix M2: the page calls window.close() (a script of the about:blank test page — nothing reaches Google). The
    /// WPF WebView2 closes the window its browser started in: the app's start window, which refuses — the main window does
    /// not close, no exit question appears, the session goes on.
    /// </summary>
    [Fact]
    public void PageCallsWindowClose_NothingCloses()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            Seed(data, ThemeMode.Light);
            using var app = AppSession.Launch(data, Switches("window-close"));
            WaitForSwitches(app);
            OpenInApp(app);

            app.WaitUntil(() => app.CountInLog("the page asked to close its window; nothing closes") == 1, "the page's window.close()");
            app.WaitUntil(() => app.CountInLog("start window was asked to close; it stays open") == 1, "the start window to refuse");
            Thread.Sleep(500);
            Assert.False(app.HasExited);
            Assert.Null(app.TopLevel("Modal.Confirm")); // No exit question.
            Assert.Equal([InAppName], SessionLayoutTests.TabNames(app));
            WaitForHost(app, app.MainWindowElement());
            Assert.Equal("연결됨", app.Visible("SessionTab").Single(tab => tab.Name == InAppName).Properties.ItemStatus.Value);

            app.RequestClose();
            AnswerExit(app);
            var log = app.ReadLog();
            Assert.Contains("RemoteView stopped (exit code 0)", log, StringComparison.Ordinal);
            Assert.DoesNotContain("Unhandled exception", log, StringComparison.Ordinal);

            // Re-review nit: the app's exit closes the start window without saying it "stays open".
            Assert.Equal(1, app.CountInLog("start window was asked to close; it stays open"));
        }
        finally
        {
            DeleteData(data);
        }
    }

    /// <summary>
    /// Review fix m7: a frame of the page asks to open another app (the about:blank test page navigates a frame of its own
    /// to a made-up <c>mailto:</c> address — a frame, because the session already stops a top-level navigation that leaves
    /// the allowed hosts). The control refuses it without a prompt and logs the scheme only; the session goes on.
    /// </summary>
    [Fact]
    public void AFrameAsksToOpenAnotherApp_ItIsRefused()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            Seed(data, ThemeMode.Light);
            using var app = AppSession.Launch(data, Switches("external-scheme"));
            WaitForSwitches(app);
            OpenInApp(app);

            app.WaitUntil(() => app.CountInLog("a frame of the about:blank page asks to open another app") == 1, "the test page's frame");
            app.WaitUntil(() => app.CountInLog("a page asked to open another app (mailto:); refused") == 1, "the other app to be refused");
            Thread.Sleep(500); // Nothing else follows.
            Assert.Equal(1, app.CountInLog("asked to open another app (mailto:)"));
            Assert.Equal(0, app.CountInLog("cannot refuse external app launches"));
            Assert.Equal(0, app.CountInLog("could not be refused"));
            Assert.Equal([InAppName], SessionLayoutTests.TabNames(app));
            WaitForHost(app, app.MainWindowElement());
            Assert.Equal("연결됨", app.Visible("SessionTab").Single(tab => tab.Name == InAppName).Properties.ItemStatus.Value);

            app.RequestClose();
            AnswerExit(app);
            var log = app.ReadLog();
            Assert.Contains("RemoteView stopped (exit code 0)", log, StringComparison.Ordinal);
            Assert.DoesNotContain("Unhandled exception", log, StringComparison.Ordinal);
            Assert.DoesNotContain("rv-test@example.invalid", log, StringComparison.Ordinal); // The scheme only, never the address.
        }
        finally
        {
            DeleteData(data);
        }
    }

    /// <summary>
    /// Review fix m3: the in-app tab closes right after it opened, while its browser is still starting
    /// (REMOTEVIEW_TEST_WEBVIEW_HOLD holds the start until the test releases it — WebView2's own creation cannot be paused,
    /// so the hold comes right after it, while the control still counts as starting). The control is disposed only once
    /// the start finished, its browser process then ends (nothing is left holding the sign-in data), and "로그인 정보
    /// 지우기" is on again and clears it.
    /// </summary>
    [Fact]
    public void ClosedWhileItsBrowserStarts_LeavesNoBrowser_AndTheSignInCanBeCleared()
    {
        var data = AppSession.NewDataDirectory();
        var release = Path.Combine(data, "rv-ui-release-webview-start");
        try
        {
            Seed(data, ThemeMode.Light);
            var switches = Switches("about:blank");
            switches["REMOTEVIEW_TEST_WEBVIEW_HOLD"] = release;
            using var app = AppSession.Launch(data, switches);
            WaitForSwitches(app);
            app.WaitUntil(() => app.CountInLog("Test switch REMOTEVIEW_TEST_WEBVIEW_HOLD is on") == 1, "the start hold (a Debug build of the app)");
            OpenFromList(app);
            app.WaitUntil(() => app.CountInLog("in-app browser holds until it is released") == 1, "the in-app browser to be made (its start held)");

            // Meanwhile the connecting screen. Without a hint [취소] is the only button of its row, centered under the text as
            // before the row got the Tailscale buttons (M8 review n10; the RDP screen is the same view).
            var cancel = app.Visible("SessionStatus.Cancel").Single();
            foreach (var other in new[] { "OpenTailscale", "DownloadTailscale", "Reconnect", "RemoteAccessGuide", "Edit", "Close" })
            {
                Assert.Empty(app.Visible("SessionStatus." + other));
            }

            var title = app.Visible("SessionStatus.Title").Single().BoundingRectangle;
            var row = cancel.BoundingRectangle;
            Assert.True(row.Top >= title.Bottom, $"[취소] at {row} should be below the text at {title}.");
            Assert.InRange((row.Left + (row.Width / 2)) - (title.Left + (title.Width / 2)), -2, 2);
            app.Capture("session-google-connecting-light");

            // The tab closes while its browser starts.
            var actions = app.OpenFromSidebar("Sidebar.SessionActions", "Modal.SessionActions");
            AppSession.Invoke(app.FindIn(actions, "Modal.SessionActions.CloseTab"));
            app.WaitForClosed("Modal.SessionActions");
            app.WaitUntil(() => app.CountInLog("is still starting; its control is disposed once it started") == 1, "the dispose to wait for the start");
            app.WaitUntil(() => !SessionLayoutTests.TabNames(app).Contains(InAppName), "the tab to close");
            Assert.Equal(0, app.CountInLog(ControlDisposed)); // Not yet: the browser is still being made.

            // The start finishes: the control is disposed then, and the browser process ends.
            File.WriteAllText(release, string.Empty);
            app.WaitUntil(() => app.CountInLog(ControlDisposed) == 1, "the control to be disposed once its start finished");
            app.WaitUntil(() => app.CountInLog("The in-app browser process exited") == 1, "the browser process to end");
            Assert.Equal(0, app.CountInLog("WebView2 browser ready")); // It never went on to the tab.

            // "로그인 정보 지우기" is on again and deletes the data (or, while a helper process lets go of a file, at the next start).
            var settings = OpenGoogleSettings(app);
            var clear = app.FindIn(settings, "Modal.Settings.GoogleRemote.ClearSignIn");
            app.WaitUntil(() => clear.IsEnabled, "로그인 정보 지우기 to be enabled");
            AppSession.Invoke(clear);
            var confirm = app.WaitForModal("Modal.Confirm");
            AppSession.Invoke(app.FindIn(confirm, "Modal.Primary"));
            app.WaitForClosed("Modal.Confirm");
            string[] results = ["앱 안 로그인 정보를 지웠습니다", "앱 안 브라우저가 아직 파일을 쓰고 있어 다음에 시작할 때 지웁니다"];
            app.WaitUntil(() => app.TryFind(settings, "Modal.FooterNote") is { } note && results.Contains(note.Name), "the clearing's result in the footer");
            var webViewData = Path.Combine(data, "WebView2");
            if (app.FindIn(settings, "Modal.FooterNote").Name == results[0])
            {
                Assert.False(Directory.Exists(webViewData));
            }
            else
            {
                Assert.True(File.Exists(webViewData + ".delete-pending"));
            }

            app.CloseModal(settings);
            app.RequestClose();
            app.WaitUntil(() => app.HasExited, "the app to exit");
            var log = app.ReadLog();
            Assert.Contains("RemoteView stopped (exit code 0)", log, StringComparison.Ordinal);
            Assert.DoesNotContain("Unhandled exception", log, StringComparison.Ordinal);
            Assert.DoesNotContain("Unobserved task exception", log, StringComparison.Ordinal);
        }
        finally
        {
            DeleteData(data);
        }
    }

    /// <summary>No WebView2 runtime (REMOTEVIEW_TEST_COMPONENTS reports it missing): its error screen and the components modal.</summary>
    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void RuntimeMissing_ShowsItsErrorScreen_AndTheComponents(ThemeMode theme)
    {
        var name = theme.ToString().ToLowerInvariant();
        var data = AppSession.NewDataDirectory();
        try
        {
            Seed(data, theme);
            var switches = Switches("about:blank");
            switches["REMOTEVIEW_TEST_COMPONENTS"] = "missing:WebView2Runtime";
            using var app = AppSession.Launch(data, switches);
            WaitForSwitches(app);
            OpenFromList(app);

            app.WaitUntil(() => app.Visible("SessionStatus.Title").Any(title => title.Name == "앱 안에서 열려면 WebView2 런타임이 필요합니다"), "the missing runtime screen");
            Assert.Equal(
                "필요한 구성 요소에서 설치 페이지를 열 수 있습니다. 설치한 뒤 [다시 연결]을 누르면 앱 안에서 엽니다.",
                app.Visible("SessionStatus.Detail").Single().Name);
            Assert.Single(app.Visible("SessionStatus.Components"));
            Assert.Null(app.TryFind(app.MainWindowElement(), "SessionStatus.OpenInBrowser")); // Review fix n4 of 2026-12-21.
            Assert.Equal("다시 연결", app.Visible("SessionStatus.Reconnect").Single().Name); // Review fix n7: after installing it.
            Assert.Equal(0, app.CountInLog("WebView2 browser ready"));
            app.Capture($"session-google-inapp-error-{name}");

            // [다시 연결] looks for the runtime again (still missing here): the same screen, nothing started.
            AppSession.Invoke(app.Visible("SessionStatus.Reconnect").Single());
            app.WaitUntil(() => app.CountInLog("no WebView2 runtime; it cannot open in the app") == 2, "the runtime to be looked for again");
            app.WaitUntil(() => app.Visible("SessionStatus.Title").Any(title => title.Name == "앱 안에서 열려면 WebView2 런타임이 필요합니다"), "the missing runtime screen again");
            Assert.Equal(0, app.CountInLog("WebView2 browser ready"));

            AppSession.Invoke(app.Visible("SessionStatus.Components").Single());
            var modal = app.WaitForModal("Modal.Components");
            Assert.Equal("없음", app.FindIn(modal, "Modal.Components.Row.WebView2Runtime").Properties.ItemStatus.Value);
            Assert.False(app.FindIn(modal, "Modal.Components.Download.WebView2Runtime").IsOffscreen);
            Assert.Equal("앱 안에서 열 수 없습니다", app.FindIn(modal, "Modal.FooterNote").Name);
            app.Capture($"components-modal-webview2-{name}");
            AppSession.Invoke(app.FindIn(modal, "Modal.Primary"));
            app.WaitForClosed("Modal.Components");
        }
        finally
        {
            DeleteData(data);
        }
    }

    private static Dictionary<string, string> Switches(string googleStart) => new(StringComparer.Ordinal)
    {
        ["REMOTEVIEW_TEST_GOOGLE_START"] = googleStart,
        ["REMOTEVIEW_TEST_BROWSER"] = "fake",
        ["REMOTEVIEW_TEST_ASSEMBLY_LOG"] = "1",
    };

    /// <summary>Only a Debug build that took the switches goes on (a Release build would open Google).</summary>
    private static void WaitForSwitches(AppSession app)
    {
        app.WaitUntil(() => app.CountInLog("Test switch REMOTEVIEW_TEST_GOOGLE_START is on") == 1, "the about:blank start page (a Debug build of the app)");
        app.WaitUntil(() => app.CountInLog("Test switch REMOTEVIEW_TEST_BROWSER is on") == 1, "the simulated browser");
    }

    /// <summary>
    /// One Google Remote connection with a made-up device link, stored as 'browser' like an older build that offered the
    /// choice did (QA-41 step 0): it opens in the app all the same (GR.md §9, no migration). The chosen theme.
    /// </summary>
    private static void Seed(string data, ThemeMode theme)
    {
        new JsonConnectionStore(Path.Combine(data, "connections.json")).Save(new ConnectionDocument
        {
            Nodes =
            [
                new ConnectionNode
                {
                    Id = InAppPc,
                    Name = InAppName,
                    Host = string.Empty,
                    Order = 0,
                    Protocol = ConnectionProtocol.GoogleRemote,
                    GoogleRemote = new GoogleRemoteSettings { DeviceUrl = InAppLink, Launch = GoogleRemoteLaunch.Browser },
                },
            ],
        });
        new JsonAppSettingsStore(Path.Combine(data, "settings.json")).Save(new AppSettings { Theme = theme });
    }

    /// <summary>Opens the seeded in-app connection from the connection list.</summary>
    private static void OpenFromList(AppSession app)
    {
        var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
        var tree = app.FindIn(list, "Modal.ConnectionList.Tree");
        var item = Retry.WhileNull(
            () => tree.FindFirstDescendant(cf => cf.ByName(InAppName).And(cf.ByControlType(ControlType.TreeItem))),
            AppSession.Timeout,
            throwOnTimeout: true,
            timeoutMessage: $"Tree item '{InAppName}' was not found.").Result!;
        AppSession.Select(item);
        var connect = app.FindIn(list, "Modal.Primary");
        app.WaitUntil(() => connect.IsEnabled, "the connect button");
        AppSession.Invoke(connect);
        app.WaitForClosed("Modal.ConnectionList");
        app.WaitUntil(() => SessionLayoutTests.TabNames(app).Contains(InAppName), "the in-app tab");
    }

    private static AutomationElement OpenInApp(AppSession app)
    {
        OpenFromList(app);
        app.WaitUntil(() => app.CountInLog(ControlCreated) == 1, "the in-app control");
        app.WaitUntil(() => app.CountInLog("WebView2 browser ready") == 1, "the in-app browser to start");
        return WaitForHost(app, app.MainWindowElement());
    }

    /// <summary>The visible web host in <paramref name="window"/> (the status screen gone: about:blank is "connected").</summary>
    private static AutomationElement WaitForHost(AppSession app, AutomationElement window)
    {
        AutomationElement? host = null;
        app.WaitUntil(
            () => (host = app.TryFind(window, "Session.WebHost")) is { IsOffscreen: false } shown && shown.BoundingRectangle.Width > 100,
            "the web host to show");
        return host!;
    }

    /// <summary>The session actions of a detached window (its ⋯ in the title bar).</summary>
    private static Window OpenActionsIn(AppSession app, Window floating)
    {
        app.BringToFront(floating);
        AppSession.Invoke(app.FindIn(floating, "FloatingWindow.SessionActions"));
        return app.WaitForModal("Modal.SessionActions");
    }

    private static int PaneOf(AppSession app, string tabName)
    {
        var panes = app.Visible("Pane");
        for (var index = 0; index < panes.Count; index++)
        {
            if (AppSession.Visible(panes[index], "SessionTab").Any(tab => tab.Name == tabName))
            {
                return index;
            }
        }

        return -1;
    }

    private static Window OpenGoogleSettings(AppSession app)
    {
        var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
        AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.GoogleRemote"));
        var clear = app.FindIn(settings, "Modal.Settings.GoogleRemote.ClearSignIn");
        app.WaitUntil(() => !clear.IsOffscreen, "the Google 원격 section");
        return settings;
    }

    /// <summary>The in-app control and its host window were made once and never destroyed or recreated.</summary>
    private static void AssertKept(AppSession app, string when)
    {
        Assert.True(app.CountInLog(ControlCreated) == 1, $"{when}: {app.CountInLog(ControlCreated)} controls created (expected 1).");
        Assert.True(app.CountInLog(HandleCreated) == 1, $"{when}: {app.CountInLog(HandleCreated)} web host handles created (expected 1).");
        Assert.True(app.CountInLog(HandleDestroyed) == 0, $"{when}: {app.CountInLog(HandleDestroyed)} web host handles destroyed (expected 0).");
        Assert.True(app.CountInLog(ControlDisposed) == 0, $"{when}: the control was disposed.");
    }

    /// <summary>
    /// The host area (in front, the pointer parked away) is drawn by the web host: one flat color (about:blank), and none
    /// of the app's layers behind the host — the window background, the session area — shows through.
    /// </summary>
    private static ColorStats AssertOpaque(AppSession app, Window window, AutomationElement host, ThemeMode theme, string where)
    {
        app.BringToFront(window);
        app.ParkPointer(window); // On the title bar: no hover over the host.
        Thread.Sleep(450);
        var area = Rectangle.Inflate(host.BoundingRectangle, -8, -8);
        var color = Sample(app, window, area);
        Assert.True(color.Max - color.Min <= ColorTolerance * 2, $"The web host in the {where} should be one flat color, not {color}.");
        foreach (var layer in Behind(theme))
        {
            var showsThrough = Math.Abs(color.MeanR - layer.R) <= ColorTolerance && Math.Abs(color.MeanG - layer.G) <= ColorTolerance
                && Math.Abs(color.MeanB - layer.B) <= ColorTolerance;
            Assert.False(showsThrough, $"The web host in the {where} shows the app's layer {layer} through: {color}.");
        }

        return color;
    }

    /// <summary>The app's own layers behind a session (DESIGN-SYSTEM §4.1): RV.Color.Background and RV.Color.SurfaceSubtle.</summary>
    private static Color[] Behind(ThemeMode theme) => theme == ThemeMode.Dark
        ? [Color.FromArgb(0x20, 0x20, 0x20), Color.FromArgb(0x25, 0x25, 0x25)]
        : [Color.FromArgb(0xF3, 0xF3, 0xF3), Color.FromArgb(0xF9, 0xF9, 0xF9)];

    private static ColorStats Sample(AppSession app, Window window, Rectangle area)
    {
        using var bitmap = app.ReadScreen(window, area);
        var (count, sumR, sumG, sumB) = (0, 0L, 0L, 0L);
        var (min, max) = (255, 0);
        for (var x = 0; x < bitmap.Width; x += Math.Max(1, bitmap.Width / 32))
        {
            for (var y = 0; y < bitmap.Height; y += Math.Max(1, bitmap.Height / 32))
            {
                var pixel = bitmap.GetPixel(x, y);
                (sumR, sumG, sumB) = (sumR + pixel.R, sumG + pixel.G, sumB + pixel.B);
                min = Math.Min(min, Math.Min(pixel.R, Math.Min(pixel.G, pixel.B)));
                max = Math.Max(max, Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)));
                count++;
            }
        }

        return new ColorStats(count, (int)(sumR / count), (int)(sumG / count), (int)(sumB / count), min, max);
    }

    /// <summary>The exit question (sessions open): yes, then the app ends.</summary>
    private static void AnswerExit(AppSession app)
    {
        var confirm = app.WaitForModal("Modal.Confirm");
        AppSession.Invoke(app.FindIn(confirm, "Modal.Primary"));
        app.WaitUntil(() => app.HasExited, "the app to exit");
    }

    /// <summary>
    /// The app's WebView2 browser processes let go of the data folder a moment after the app ended: retry for a while
    /// (they were started by the app and end on their own; nothing is killed).
    /// </summary>
    private static void DeleteData(string data)
    {
        for (var attempt = 0; attempt < 40 && Directory.Exists(data); attempt++)
        {
            try
            {
                Directory.Delete(data, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(250);
            }
        }
    }

    private readonly record struct ColorStats(int Samples, int MeanR, int MeanG, int MeanB, int Min, int Max)
    {
        public override string ToString() =>
            string.Create(CultureInfo.InvariantCulture, $"mean RGB({MeanR}, {MeanG}, {MeanB}), channel min {Min}, max {Max}, {Samples} samples");
    }
}
