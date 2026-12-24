using FlaUI.Core.AutomationElements;
using FlaUI.Core.WindowsAPI;
using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>
/// M3 sessions and layout, with the smoke host only (rv-smoke.invalid: DNS fails at once; this PC is never contacted).
/// Two quick connections give two tabs with the Korean error summary; presets, a move through the session actions modal
/// and other modals never recreate the RDP hosts (the log has one "Rdp host handle created" per session and no
/// "destroyed" — M0 V3/V4/V6 in the real app); the keyboard (number keys, Ctrl+Tab) and the mouse (dragging a tab,
/// middle click) work; exiting asks first and ends normally (SS-11). Real input reaches the app only (<see cref="GuardedInput"/>).
/// </summary>
[Trait("Category", "UI")]
public sealed class SessionLayoutTests
{
    public const string NetworkError = "원격 컴퓨터에 연결할 수 없습니다";
    private const string HandleCreated = "Rdp host handle created";
    private const string HandleDestroyed = "Rdp host handle destroyed";

    [Fact]
    public void Sessions_LayoutsMovesAndModals_KeepTheRdpHosts_AndExitClosesThem()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, ThemeMode.Light);
            using var app = AppSession.Launch(data);

            // Two quick connections: two tabs (the second one numbered), both on the network error screen.
            app.QuickConnect();
            WaitForErrorScreen(app);
            app.QuickConnect();
            app.WaitUntil(() => TabNames(app).SequenceEqual(["rv-smoke.invalid", "rv-smoke.invalid (2)"]), "two tabs");
            WaitForErrorScreen(app);
            Assert.Equal("RemoteView — rv-smoke.invalid (2)", app.Main.Title);
            Assert.Empty(app.Visible("EmptyState.Title"));
            Assert.Contains(app.Visible("SessionStatus.Code"), code => code.Name == "오류 코드 260");
            Assert.Equal(2, app.CountInLog(HandleCreated));

            // Presets: Tabs → Columns2 → Grid2x2 → OnePlusTwo (number key 4) → Tabs.
            ApplyPreset(app, "Columns2", panes: 2);
            ApplyPreset(app, "Grid2x2", panes: 4);
            ApplyPresetWithKey(app, VirtualKeyShort.KEY_4, current: "Grid2x2", panes: 3);
            ApplyPreset(app, "Tabs", panes: 1);
            Assert.Equal(["rv-smoke.invalid (2)", "rv-smoke.invalid"], TabNames(app));

            // Ctrl+Tab / Ctrl+Shift+Tab switch tabs while the focus is outside the remote desktop.
            app.Press(VirtualKeyShort.CONTROL, VirtualKeyShort.TAB);
            app.WaitUntil(() => app.Main.Title == "RemoteView — rv-smoke.invalid", "Ctrl+Tab to show the first tab");
            app.Press(VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT, VirtualKeyShort.TAB);
            app.WaitUntil(() => app.Main.Title == "RemoteView — rv-smoke.invalid (2)", "Ctrl+Shift+Tab to go back");

            // LY-03: move the active session to the other pane through the session actions modal.
            ApplyPreset(app, "Columns2", panes: 2);
            Assert.Equal([1, 1], TabsPerPane(app));
            var actions = app.OpenFromSidebar("Sidebar.SessionActions", "Modal.SessionActions");
            Assert.Equal("rv-smoke.invalid (2)", app.FindIn(actions, "Modal.SessionActions.Name").Name);
            Assert.False(app.FindIn(actions, "Modal.SessionActions.CtrlAltDel").IsEnabled); // Not connected.
            AppSession.Invoke(app.FindIn(actions, "Modal.SessionActions.MoveTo.1"));
            app.WaitForClosed("Modal.SessionActions");
            app.WaitUntil(() => TabsPerPane(app).SequenceEqual([0, 2]), "both sessions in the right pane");
            Assert.Single(app.Visible("Pane.EmptyHint"));

            // LY-03 by mouse: drag a tab onto the empty pane.
            var dragged = AppSession.Visible(app.Visible("Pane")[1], "SessionTab")[^1];
            var emptyPane = app.Visible("Pane.EmptyHint").Single().BoundingRectangle;
            app.Drag(app.Main, dragged, new System.Drawing.Point(emptyPane.X + (emptyPane.Width / 2), emptyPane.Y + (emptyPane.Height / 2)));
            app.WaitUntil(() => TabsPerPane(app).SequenceEqual([1, 1]), "the dragged tab in the left pane");
            Assert.Equal("RemoteView — rv-smoke.invalid (2)", app.Main.Title);

            // A click into the other pane's session area makes that pane (and its session) the active one.
            var otherTitle = AppSession.Visible(app.Visible("Pane")[1], "SessionStatus.Title").Single();
            app.Click(otherTitle);
            app.WaitUntil(() => app.Main.Title == "RemoteView — rv-smoke.invalid", "the clicked pane to become active");

            // Other modals open and close over the sessions without touching them.
            app.CloseModal(app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList"));
            app.CloseModal(app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings"));
            Assert.Equal(2, TabNames(app).Count);

            // The hosts are still the two created at the start: none destroyed or recreated.
            Assert.Equal(2, app.CountInLog(HandleCreated));
            Assert.Equal(0, app.CountInLog(HandleDestroyed));

            // A third tab closed with a middle click: its host is destroyed, the other two stay.
            app.QuickConnect();
            app.WaitUntil(() => TabNames(app).Count == 3, "a third tab");
            var third = app.Visible("SessionTab").Single(tab => tab.Name == "rv-smoke.invalid (3)");
            app.Click(third, button: PointerButton.Middle);
            app.WaitUntil(() => TabNames(app).Count == 2, "the middle-clicked tab to close");
            Assert.Equal(3, app.CountInLog(HandleCreated));
            Assert.Equal(1, app.CountInLog(HandleDestroyed));

            // SS-11: closing asks with the session count, closes both sessions and ends normally.
            app.RequestClose();
            var confirm = app.WaitForModal("Modal.Confirm");
            Assert.Equal("활성 세션 2개를 닫고 종료할까요?", app.FindIn(confirm, "Modal.Message").Name);
            AppSession.Invoke(app.FindIn(confirm, "Modal.Primary"));
            app.WaitUntil(() => app.HasExited, "the app to exit");
            Assert.Equal(3, app.CountInLog(HandleDestroyed));
            var log = app.ReadLog();

            // FlaUI cannot read the exit code of the process it launched; the app logs it on the way out.
            Assert.Contains("RemoteView stopped (exit code 0)", log, StringComparison.Ordinal);
            Assert.DoesNotContain("Unhandled exception", log, StringComparison.Ordinal);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>Waits until a visible session shows the DNS failure summary (the connection to the smoke host failed).</summary>
    internal static void WaitForErrorScreen(AppSession app) =>
        app.WaitUntil(() => app.Visible("SessionStatus.Title").Any(title => title.Name == NetworkError), "the network error screen");

    internal static IReadOnlyList<string> TabNames(AppSession app) => [.. app.Visible("SessionTab").Select(tab => tab.Name)];

    internal static int[] TabsPerPane(AppSession app) =>
        [.. app.Visible("Pane").Select(pane => AppSession.Visible(pane, "SessionTab").Count)];

    /// <summary>Picks a preset tile in the layout modal and waits for the panes.</summary>
    internal static void ApplyPreset(AppSession app, string preset, int panes)
    {
        var layout = app.OpenFromSidebar("Sidebar.Layout", "Modal.Layout");
        AppSession.Invoke(app.FindIn(layout, "Modal.Layout.Preset." + preset));
        app.WaitForClosed("Modal.Layout");
        app.WaitUntil(() => app.Visible("Pane").Count == panes, $"{panes} panes");
    }

    /// <summary>
    /// Opens the layout modal (the current preset has the focus) and presses a number key. Closing the modal gives the
    /// focus back to the active session: its error screen's [다시 연결] (IFocusRestorer).
    /// </summary>
    private static void ApplyPresetWithKey(AppSession app, VirtualKeyShort key, string current, int panes)
    {
        var layout = app.OpenFromSidebar("Sidebar.Layout", "Modal.Layout");
        app.WaitForForeground(layout);
        app.WaitForFocus("Modal.Layout.Preset." + current);
        app.Press(key);
        app.WaitForClosed("Modal.Layout");
        app.WaitUntil(() => app.Visible("Pane").Count == panes, $"{panes} panes");
        app.WaitForFocus("SessionStatus.Reconnect");
    }
}
