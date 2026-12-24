using System.Drawing;
using FlaUI.Core.AutomationElements;
using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>
/// LY-07 in the real app, with the smoke host only (rv-smoke.invalid: DNS fails at once; this PC is never contacted). Two
/// quick connections, then: "새 창으로 분리" from the session actions opens a detached window with the tab; its title bar's
/// "메인 창으로 합치기" (a real click: the title bar must let it through) brings it back; detaching again and closing the
/// window brings it back too; a tab dragged out of the main window (not the shown one: the drag takes the tab under the
/// pointer) opens a detached window at the drop point and dragging it onto the main tab strip brings it back; a theme
/// change reaches an open detached window; and the app exits normally with a detached window open. After every step
/// the log has one "Rdp host handle created" per session and no "destroyed": moving a session between top-level windows
/// reparents its RDP window, it never recreates it.
/// <para>
/// Real mouse input (<see cref="GuardedInput"/>): the press goes exactly to the element, after checking that nothing covers
/// it. A run on 2026-12-19 detached the neighboring tab while someone was using the mouse on the same monitor: FlaUI presses
/// about 100 ms after it placed the pointer, and the app (rightly) drags the tab that gets the press. What is beside the app
/// while a tab is dragged there is a window of this test (<see cref="DropCatcher"/>), never one of the person at the PC.
/// </para>
/// </summary>
[Trait("Category", "UI")]
public sealed class DetachedWindowTests
{
    private const string HandleCreated = "Rdp host handle created";
    private const string HandleDestroyed = "Rdp host handle destroyed";

    [Fact]
    public void DetachMergeCloseDragAndExit_KeepTheRdpHosts()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, ThemeMode.Light);
            using var app = AppSession.Launch(data);
            app.QuickConnect();
            SessionLayoutTests.WaitForErrorScreen(app);
            app.QuickConnect();
            app.WaitUntil(() => SessionLayoutTests.TabNames(app).SequenceEqual(["rv-smoke.invalid", "rv-smoke.invalid (2)"]), "two tabs");
            SessionLayoutTests.WaitForErrorScreen(app);
            AssertHostsKept(app, "after connecting");

            // 1. Session actions → 새 창으로 분리: the active tab opens in its own window, with its error screen.
            var floating = Detach(app);
            Assert.Equal(["rv-smoke.invalid (2)"], TabNames(floating));
            Assert.Equal("rv-smoke.invalid (2) — RemoteView", floating.Name);
            WaitForErrorScreen(app, floating);
            Assert.Equal(["rv-smoke.invalid"], SessionLayoutTests.TabNames(app));
            app.WaitUntil(() => app.Main.Title == "RemoteView — rv-smoke.invalid", "the main window to title its own session");
            AssertHostsKept(app, "after detaching");

            // 2. 메인 창으로 합치기, clicked with the mouse in the title bar.
            var merge = app.FindIn(floating, "FloatingWindow.Merge");
            app.Click(merge, window: floating);
            app.WaitUntil(() => app.FloatingWindows().Count == 0, "the detached window to merge back");
            app.WaitUntil(() => SessionLayoutTests.TabNames(app).Count == 2, "both tabs in the main window");
            app.WaitUntil(() => app.Main.Title == "RemoteView — rv-smoke.invalid (2)", "the merged session to be shown");
            AssertHostsKept(app, "after merging");

            // 3. Detach again and close the window (✕): the session goes back to the end of the main window's tabs, shown.
            floating = Detach(app);
            Assert.Equal(["rv-smoke.invalid (2)"], TabNames(floating));
            floating.Patterns.Window.Pattern.Close();
            app.WaitUntil(() => app.FloatingWindows().Count == 0, "the detached window to close");
            app.WaitUntil(() => SessionLayoutTests.TabNames(app).SequenceEqual(["rv-smoke.invalid", "rv-smoke.invalid (2)"]), "the session back at the end of the main tabs");
            AssertHostsKept(app, "after closing the detached window");

            // 4. Drag a tab out of the main window — the one that is not shown, so the drag must take the tab under the
            // pointer, not the selected one: a detached window opens with it where it was dropped …
            Assert.Equal("RemoteView — rv-smoke.invalid (2)", app.Main.Title);
            var (beside, drop) = OutsideMainWindow(app);
            app.BringToFront(app.Main);
            using (var other = new DropCatcher(app.Main.Properties.NativeWindowHandle.Value, beside))
            {
                var tab = app.Visible("SessionTab").Single(candidate => candidate.Name == "rv-smoke.invalid");
                app.Drag(app.Main, tab, drop);
                app.WaitUntil(() => other.Drops == 1, "the window beside the app to take the drop, like an editor or a browser does");
                floating = app.WaitForFloatingWindow();
                var detached = TabNames(floating);
                Assert.True(
                    detached.SequenceEqual(["rv-smoke.invalid"]),
                    $"The dragged tab 'rv-smoke.invalid' should be in the new window, not [{string.Join(", ", detached)}]. Layout log:{Environment.NewLine}{LayoutLog(app)}");
                Assert.True(floating.BoundingRectangle.Contains(drop), $"The detached window {floating.BoundingRectangle} should open at the drop point {drop}.");
                Assert.True(AppSession.WorkAreaOf(floating).Contains(floating.BoundingRectangle), $"The detached window {floating.BoundingRectangle} should be inside the work area.");
                AssertHostsKept(app, "after dragging a tab out");

                // … and dragging its tab onto the main tab strip brings it back (the window closes with its last tab). The main
                // window goes to the front first, so the strip is what the pointer meets beside the detached window — Drag then
                // brings the detached window above both.
                app.BringToFront(app.Main);
                var mainTab = app.Visible("SessionTab").Single();
                var strip = new System.Drawing.Point(mainTab.BoundingRectangle.Right + 40, mainTab.BoundingRectangle.Top + (mainTab.BoundingRectangle.Height / 2));
                var floatingTab = AppSession.Visible(floating, "SessionTab").Single();
                app.Drag(floating, floatingTab, strip);
                app.WaitUntil(() => app.FloatingWindows().Count == 0, "the dragged tab to leave its window");
                app.WaitUntil(() => SessionLayoutTests.TabNames(app).SequenceEqual(["rv-smoke.invalid (2)", "rv-smoke.invalid"]), "the dragged tab at the end of the main tab strip");
                AssertHostsKept(app, "after dragging the tab back");
            }

            // 5. A theme change reaches an open detached window too (solid background, dark tab strip).
            floating = Detach(app);
            Assert.True(StripColor(app, floating) > 200, "The detached window's tab strip should be light first.");
            var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
            AppSession.Select(app.FindIn(settings, "Modal.Settings.Theme.Dark"));
            app.WaitUntil(() => app.FindIn(settings, "Modal.Settings.Theme.Dark").AsRadioButton().IsChecked == true, "the dark theme");
            app.CloseModal(settings);
            app.WaitUntil(() => StripColor(app, floating) < 80, "the detached window to turn dark");

            // 6. Exit with the detached window open: the question counts both sessions, everything closes, exit code 0.
            app.RequestClose();
            var confirm = app.WaitForModal("Modal.Confirm");
            Assert.Equal("활성 세션 2개를 닫고 종료할까요?", app.FindIn(confirm, "Modal.Message").Name);
            AppSession.Invoke(app.FindIn(confirm, "Modal.Primary"));
            app.WaitUntil(() => app.HasExited, "the app to exit");
            var log = app.ReadLog();
            Assert.Equal(2, app.CountInLog(HandleCreated));
            Assert.Equal(2, app.CountInLog(HandleDestroyed));
            Assert.Contains("RemoteView stopped (exit code 0)", log, StringComparison.Ordinal);
            Assert.DoesNotContain("Unhandled exception", log, StringComparison.Ordinal);
            Assert.DoesNotContain("subscriber failed", log, StringComparison.Ordinal);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>Session actions of the active session → "새 창으로 분리"; returns the detached window.</summary>
    internal static Window Detach(AppSession app)
    {
        app.BringToFront(app.Main);
        var actions = app.OpenFromSidebar("Sidebar.SessionActions", "Modal.SessionActions");
        AppSession.Invoke(app.FindIn(actions, "Modal.SessionActions.Detach"));
        app.WaitForClosed("Modal.SessionActions");
        return app.WaitForFloatingWindow();
    }

    internal static IReadOnlyList<string> TabNames(AutomationElement window) =>
        [.. AppSession.Visible(window, "SessionTab").Select(tab => tab.Name)];

    internal static void WaitForErrorScreen(AppSession app, AutomationElement window) =>
        app.WaitUntil(
            () => AppSession.Visible(window, "SessionStatus.Title").Any(title => title.Name == SessionLayoutTests.NetworkError),
            "the network error screen in the detached window");

    /// <summary>Both sessions still have the RDP host they got when they opened (none destroyed or recreated).</summary>
    private static void AssertHostsKept(AppSession app, string when)
    {
        Assert.True(app.CountInLog(HandleCreated) == 2, $"{when}: {app.CountInLog(HandleCreated)} hosts created (expected 2).");
        Assert.True(app.CountInLog(HandleDestroyed) == 0, $"{when}: {app.CountInLog(HandleDestroyed)} hosts destroyed (expected 0).");
    }

    /// <summary>The brightest channel of the detached window's tab strip, in its empty right end (the window in front).</summary>
    private static int StripColor(AppSession app, Window window)
    {
        app.BringToFront(window);
        var bounds = window.BoundingRectangle;
        var tab = AppSession.Visible(window, "SessionTab")[0].BoundingRectangle; // The strip itself has no automation peer.
        using var picture = app.ReadScreen(window, new Rectangle(bounds.Right - 40, tab.Top + (tab.Height / 2) - 2, 8, 4));
        var pixel = picture.GetPixel(4, 2);
        return Math.Max(pixel.R, Math.Max(pixel.G, pixel.B));
    }

    /// <summary>
    /// The free part of the main window's monitor beside it (left or right, wherever there is more room; a little of it
    /// under the window's edge, so there is no gap), and the point in it where a tab is dropped.
    /// </summary>
    private static (Rectangle Area, Point Drop) OutsideMainWindow(AppSession app)
    {
        var main = app.Main.BoundingRectangle;
        var work = AppSession.WorkAreaOf(app.Main);
        var left = main.Left - work.Left;
        var right = work.Right - main.Right;
        Assert.True(Math.Max(left, right) >= 120, $"No room beside the main window {main} in the work area {work} to drop a tab.");
        const int Edge = 16;
        return right >= left
            ? (Rectangle.FromLTRB(main.Right - Edge, main.Top, work.Right, main.Bottom), new Point(main.Right + (right / 2), main.Top + 160))
            : (Rectangle.FromLTRB(work.Left, main.Top, main.Left + Edge, main.Bottom), new Point(work.Left + (left / 2), main.Top + 160));
    }

    /// <summary>What the app logged about sessions and windows (which session it detached or merged), for a failure message.</summary>
    private static string LayoutLog(AppSession app) =>
        string.Join(
            Environment.NewLine,
            app.ReadLog().Split(Environment.NewLine).Where(line =>
                line.Contains(" opened for ", StringComparison.Ordinal) || line.Contains(" detached to window ", StringComparison.Ordinal)
                || line.Contains(" merged into the main window", StringComparison.Ordinal) || line.Contains("Detached window ", StringComparison.Ordinal)));
}
