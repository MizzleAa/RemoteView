using FlaUI.Core.AutomationElements;
using FlaUI.Core.WindowsAPI;
using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>The sidebar buttons that are enabled without sessions, with the modal each one opens (S, M and L sizes).</summary>
internal static class SidebarModals
{
    public static readonly (string Button, string Modal)[] Enabled =
    [
        ("Sidebar.Connections", "Modal.ConnectionList"), // L
        ("Sidebar.NewConnection", "Modal.ConnectionEditor"), // M
        ("Sidebar.QuickConnect", "Modal.QuickConnect"), // S (height sized to content)
        ("Sidebar.Layout", "Modal.Layout"), // S (height sized to content)
        ("Sidebar.Settings", "Modal.Settings"), // L
    ];
}

/// <summary>
/// SH-01 ("키보드 포커스와 Enter로 실행된다") and SH-02 (a modal opens over the dim layer and Esc closes it): every enabled
/// sidebar button is focused through UI Automation and run with a real Enter key.
/// Real keyboard input: needs an unlocked, idle desktop; keys reach the app only (<see cref="GuardedInput"/>).
/// </summary>
[Trait("Category", "UI")]
public sealed class SidebarKeyboardTests
{
    [Fact]
    public void SidebarButtons_FocusAndEnter_OpenTheirModalOverTheDimLayer_AndEscClosesIt()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, ThemeMode.Light);
            using var app = AppSession.Launch(data);

            foreach (var (button, modal) in SidebarModals.Enabled)
            {
                app.BringToFront(app.Main);
                app.WaitForForeground(app.Main);
                app.Focus(app.Find(button));
                app.WaitForFocus(button);

                app.Press(VirtualKeyShort.RETURN);

                var window = app.WaitForModal(modal);
                Assert.NotNull(app.TopLevel("Scrim"));
                app.WaitForForeground(window);
                app.Press(VirtualKeyShort.ESCAPE);
                app.WaitForClosed(modal);
                app.WaitUntil(() => app.TopLevel("Scrim") is null, $"the dim layer of {modal} to close");
            }

            // Without sessions the two session buttons stay disabled.
            Assert.False(app.Find("Sidebar.SessionActions").IsEnabled);
            Assert.False(app.Find("Sidebar.FullScreen").IsEnabled);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }
}

/// <summary>
/// SH-02 ("소유자 창 중앙에 뜬다"): every modal size (S with a content-sized height, M, L) opens centered on the main window.
/// UI Automation bounds are physical pixels; the tolerance covers rounding only.
/// </summary>
[Trait("Category", "UI")]
public sealed class ModalPlacementTests
{
    /// <summary>Allowed distance between the modal's center and the main window's center (physical pixels).</summary>
    private const int CenterTolerance = 8;

    [Fact]
    public void Modals_OfEverySize_OpenCenteredOnTheMainWindow()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, ThemeMode.Light);
            using var app = AppSession.Launch(data);
            var offsets = new List<string>();

            foreach (var (button, modal) in SidebarModals.Enabled)
            {
                // UI Automation only (no real input): this also runs on a locked desktop.
                var window = app.OpenFromSidebar(button, modal);
                Thread.Sleep(300); // The entrance animation and the content-sized height have settled.
                var main = app.Main.BoundingRectangle;
                var bounds = window.BoundingRectangle;
                var dx = (bounds.Left + (bounds.Width / 2)) - (main.Left + (main.Width / 2));
                var dy = (bounds.Top + (bounds.Height / 2)) - (main.Top + (main.Height / 2));
                if (Math.Abs(dx) > CenterTolerance || Math.Abs(dy) > CenterTolerance)
                {
                    offsets.Add($"{modal} {bounds.Width}x{bounds.Height} in {main.Width}x{main.Height}: center off by ({dx}, {dy}) px");
                }

                app.CloseModal(window);
            }

            Assert.True(offsets.Count == 0, "Modals not centered on the main window: " + string.Join("; ", offsets));
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }
}

/// <summary>
/// SS-01 ("닫기 버튼(마우스를 올리면 표시)"): the selected tab always shows its close button, another tab only while the pointer
/// is over it, and that button closes exactly that tab. Sessions are quick connections to rv-smoke.invalid only.
/// </summary>
[Trait("Category", "UI")]
public sealed class SessionTabTests
{
    [Fact]
    public void TabCloseButton_ShowsOnHoverForAnUnselectedTab_AndClosesThatTab()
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

            AutomationElement Tab(string name) => app.Visible("SessionTab").Single(tab => tab.Name == name);

            // Pointer away from the tab strip: only the selected tab shows its close button.
            app.ParkPointer();
            app.WaitUntil(() => IsShown(CloseButton(Tab("rv-smoke.invalid (2)"))), "the close button of the selected tab");
            app.WaitUntil(() => !IsShown(CloseButton(Tab("rv-smoke.invalid"))), "no close button on the other tab");

            // Hover the other tab: its close button appears; clicking it closes that tab only.
            app.Hover(Tab("rv-smoke.invalid"));
            app.WaitUntil(() => IsShown(CloseButton(Tab("rv-smoke.invalid"))), "the close button on hover");
            var close = CloseButton(Tab("rv-smoke.invalid"))!;
            app.Click(close);

            app.WaitUntil(() => SessionLayoutTests.TabNames(app).SequenceEqual(["rv-smoke.invalid (2)"]), "the hovered tab to close");
            app.WaitUntil(() => app.Main.Title == "RemoteView — rv-smoke.invalid (2)", "the selected tab to stay");
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    private static AutomationElement? CloseButton(AutomationElement tab) =>
        tab.FindFirstDescendant(cf => cf.ByAutomationId("SessionTab.Close"));

    /// <summary>A Hidden WPF element is either left out of the UI Automation tree or reported off screen.</summary>
    private static bool IsShown(AutomationElement? element) => element is { IsOffscreen: false };
}
