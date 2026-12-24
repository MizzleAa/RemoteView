using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>
/// VP-01, VP-04 in the app (docs/plans/VPN.md step 2a): Settings → 외부 접속. This PC's Tailscale is described by the app's
/// test switch (REMOTEVIEW_TEST_TAILSCALE — no Tailscale process starts, the PC's own Tailscale is never read) and its
/// Remote Desktop check gives a fixed answer (REMOTEVIEW_TEST_RDP_HOST); every test first waits for the app's warnings
/// that the switches are on (a Release build ignores them and would read the PC). Nothing is checked at startup — one
/// check when the section opens. Links are never pressed: they would open a browser or the Windows Settings app; only
/// [Tailscale 열기] is (the switch only logs it). Snapshots: settings-remote-access, settings-remote-access-guide (the same
/// section scrolled to its end), settings-remote-access-stopped, settings-remote-access-missing — light and dark.
/// </summary>
[Trait("Category", "UI")]
public sealed class RemoteAccessTests
{
    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void Settings_ShowsThisPcAndTheGuide(ThemeMode theme)
    {
        var name = theme.ToString().ToLowerInvariant();
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, theme);
            var status = TailscaleFixture.Running(data);
            using var app = AppSession.Launch(data, new Dictionary<string, string>(StringComparer.Ordinal) { [AppSession.TailscaleVariable] = status });
            WaitForSwitches(app);

            // VP-01: nothing is checked at startup, nor when the settings open — once when the section opens.
            Assert.Equal(0, app.CountInLog("Tailscale checked"));
            var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
            Assert.Equal(0, app.CountInLog("Tailscale checked"));
            OpenSection(app, settings);
            var row = app.FindIn(settings, "Modal.Settings.RemoteAccess.Tailscale");
            app.WaitUntil(() => row.Properties.ItemStatus.ValueOrDefault?.StartsWith("연결됨", StringComparison.Ordinal) == true, "the Tailscale row");
            Assert.Equal(1, app.CountInLog("Tailscale checked"));
            Assert.Equal("연결됨 · 이 PC의 Tailscale 이름: " + TailscaleFixture.SelfName, row.Properties.ItemStatus.Value);
            Assert.Equal("1.0.0.0", app.FindIn(settings, "Modal.Settings.RemoteAccess.Tailscale.Version").Name);
            Assert.Equal("같은 계정의 기기 3대(온라인 2대)", app.FindIn(settings, "Modal.Settings.RemoteAccess.Tailscale.Devices").Name);
            Assert.Single(AppSession.Visible(settings, "Modal.Settings.RemoteAccess.Tailscale.Open"));
            Assert.Empty(AppSession.Visible(settings, "Modal.Settings.RemoteAccess.Tailscale.Download"));
            Assert.Equal("켜짐 · 다른 PC가 이 PC에 RDP로 접속할 수 있습니다(포트 3389).", app.FindIn(settings, "Modal.Settings.RemoteAccess.RdpHost").Properties.ItemStatus.Value);
            Assert.Equal("Windows 11 Pro", app.FindIn(settings, "Modal.Settings.RemoteAccess.RdpHost.Windows").Name);
            Assert.Empty(AppSession.Visible(settings, "Modal.Settings.RemoteAccess.RdpHost.OpenSettings"));

            // '준비 순서' with its fixed links, and the security tips (user decision 2026-12-21) with the official guide.
            foreach (var link in new[] { "Guide.Download", "Guide.RdpSettings", "Guide.PowerSettings", "Guide.TailscaleKb" })
            {
                Assert.NotNull(app.FindIn(settings, "Modal.Settings.RemoteAccess." + link));
            }

            var security = app.FindIn(settings, "Modal.Settings.RemoteAccess.Security");
            foreach (var tip in new[] { "2단계 인증", "길고 추측하기 어려운 암호", "공식 사이트(tailscale.com)에서만", "관리 페이지에서 지웁니다" })
            {
                Assert.Contains(security.FindAllDescendants(), element => element.Name.Contains(tip, StringComparison.Ordinal));
            }

            app.Capture($"settings-remote-access-{name}");

            // The rest of the section is below the fold: the last steps, the security tips and the official guide.
            var scrolled = app.FindIn(settings, "Modal.Settings.RemoteAccess.Scroll");
            var scroll = scrolled.Patterns.Scroll.Pattern;
            scroll.SetScrollPercent(-1, 100); // -1: that direction stays as it is.
            app.WaitUntil(() => scroll.VerticalScrollPercent.Value >= 99.5, "the end of the section");

            // Scrolled text ends below the head, not right under its hint (12 at 100%).
            var hint = settings.FindAllDescendants()
                .Single(element => element.Properties.Name.ValueOrDefault?.StartsWith("다른 집의 PC에 VPN(Tailscale)으로", StringComparison.Ordinal) == true);
            Assert.InRange(scrolled.BoundingRectangle.Top - hint.BoundingRectangle.Bottom, 8, 32);
            app.Capture($"settings-remote-access-guide-{name}");

            // [Tailscale 열기]: the switch only logs it. [다시 확인]: a fresh check.
            AppSession.Invoke(app.FindIn(settings, "Modal.Settings.RemoteAccess.Tailscale.Open"));
            app.WaitUntil(() => app.CountInLog("Test Tailscale: the app would open") == 1, "[Tailscale 열기]");
            AppSession.Invoke(app.FindIn(settings, "Modal.Settings.RemoteAccess.Recheck"));
            app.WaitUntil(() => app.CountInLog("Tailscale checked") == 2, "the second check");
            app.CloseModal(settings);

            AssertNoDeviceInTheLog(app);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void Settings_TailscaleStopped_OffersToOpenIt(ThemeMode theme)
    {
        var name = theme.ToString().ToLowerInvariant();
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, theme);
            using var app = AppSession.Launch(data, new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [AppSession.TailscaleVariable] = "stopped",
                [AppSession.RdpHostVariable] = "off",
            });
            WaitForSwitches(app);
            var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
            OpenSection(app, settings);
            var row = app.FindIn(settings, "Modal.Settings.RemoteAccess.Tailscale");
            app.WaitUntil(() => row.Properties.ItemStatus.ValueOrDefault == "꺼져 있음 · Tailscale 앱에서 켜세요.", "the stopped Tailscale row");

            Assert.Single(AppSession.Visible(settings, "Modal.Settings.RemoteAccess.Tailscale.Open"));
            Assert.Empty(AppSession.Visible(settings, "Modal.Settings.RemoteAccess.Tailscale.Download"));
            Assert.Equal("꺼짐 · 이 PC에 접속하게 하려면 켜세요. 접속하기만 할 PC면 필요 없습니다.", app.FindIn(settings, "Modal.Settings.RemoteAccess.RdpHost").Properties.ItemStatus.Value);
            Assert.Single(AppSession.Visible(settings, "Modal.Settings.RemoteAccess.RdpHost.OpenSettings")); // Not pressed: Windows Settings would open.
            app.Capture($"settings-remote-access-stopped-{name}");
            app.CloseModal(settings);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>
    /// No Tailscale on a Home PC: the official download page is offered (user decision 2026-12-21 — not pressed here), the
    /// Remote Desktop row says this PC cannot be reached by RDP. The editor and quick connect still offer [Tailscale 기기]
    /// (review fix m4, QA-52 5): its modal says Tailscale is missing, with [다운로드 페이지] (not pressed: a browser would
    /// open) and [외부 접속 준비], which opens the settings at '외부 접속' over it (QA-52 6). Snapshots:
    /// settings-remote-access-missing, tailscale-devices-missing.
    /// </summary>
    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void Settings_NoTailscale_HomeEdition(ThemeMode theme)
    {
        var name = theme.ToString().ToLowerInvariant();
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, theme);
            using var app = AppSession.Launch(data, new Dictionary<string, string>(StringComparer.Ordinal) { [AppSession.RdpHostVariable] = "home" });
            WaitForSwitches(app);
            var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
            OpenSection(app, settings);
            var row = app.FindIn(settings, "Modal.Settings.RemoteAccess.Tailscale");
            app.WaitUntil(() => row.Properties.ItemStatus.ValueOrDefault == "없음 · 두 PC 모두에 필요합니다.", "the missing Tailscale row");
            app.WaitUntil(() => app.CountInLog("Tailscale checked") == 1, "the check");

            Assert.Equal("없음", app.FindIn(settings, "Modal.Settings.RemoteAccess.Tailscale.Version").Name);
            Assert.Single(AppSession.Visible(settings, "Modal.Settings.RemoteAccess.Tailscale.Download"));
            Assert.Empty(AppSession.Visible(settings, "Modal.Settings.RemoteAccess.Tailscale.Open"));
            Assert.StartsWith("Home 에디션 · 이 PC는 RDP로 접속받을 수 없습니다", app.FindIn(settings, "Modal.Settings.RemoteAccess.RdpHost").Properties.ItemStatus.Value, StringComparison.Ordinal);
            Assert.Equal("Windows 11 Home", app.FindIn(settings, "Modal.Settings.RemoteAccess.RdpHost.Windows").Name);
            app.Capture($"settings-remote-access-missing-{name}");
            app.CloseModal(settings);

            // Review fix m4: [Tailscale 기기] whether Tailscale is installed or not.
            var editor = app.OpenFromSidebar("Sidebar.NewConnection", "Modal.ConnectionEditor");
            Assert.Single(AppSession.Visible(editor, "Modal.ConnectionEditor.PickTailscaleDevice"));
            app.CloseModal(editor);

            var quick = app.OpenFromSidebar("Sidebar.QuickConnect", "Modal.QuickConnect");
            AppSession.Invoke(app.FindIn(quick, "Modal.QuickConnect.PickTailscaleDevice"));
            var devices = app.WaitForModal("Modal.TailscaleDevices");
            var problem = app.FindIn(devices, "Modal.TailscaleDevices.Problem");
            app.WaitUntil(() => problem.Name == "이 PC에 Tailscale이 없습니다", "the missing Tailscale");
            Assert.Single(AppSession.Visible(devices, "Modal.TailscaleDevices.Download"));
            Assert.Single(AppSession.Visible(devices, "Modal.TailscaleDevices.Guide"));
            Assert.Empty(AppSession.Visible(devices, "Modal.TailscaleDevices.Recheck"));
            Assert.Empty(AppSession.Visible(devices, "Modal.TailscaleDevices.List"));
            Assert.False(app.FindIn(devices, "Modal.Primary").IsEnabled);
            app.Capture($"tailscale-devices-missing-{name}");

            // [외부 접속 준비]: the settings at '외부 접속', over the device modal (three modals); closing them in turn.
            AppSession.Invoke(app.FindIn(devices, "Modal.TailscaleDevices.Guide"));
            var guide = app.WaitForModal("Modal.Settings");
            var recheck = app.FindIn(guide, "Modal.Settings.RemoteAccess.Recheck");
            app.WaitUntil(() => !recheck.IsOffscreen, "the 외부 접속 section");
            app.CloseModal(guide);
            app.CloseModal(devices);
            app.CloseModal(quick);
            Assert.Equal(0, app.CountInLog("connecting to"));
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>A build that ignores the switches (Release) would read the PC's Tailscale and registry: stop before.</summary>
    internal static void WaitForSwitches(AppSession app)
    {
        app.WaitUntil(() => app.CountInLog("Test switch " + AppSession.TailscaleVariable + " is on") == 1, "the simulated Tailscale (a Debug build of the app)");
        app.WaitUntil(() => app.CountInLog("Test switch " + AppSession.RdpHostVariable + " is on") == 1, "the fixed Remote Desktop check (a Debug build of the app)");
    }

    /// <summary>VPN.md §5.6, VP-02 ("기기 목록은 … 로그에 남기지도 않는다"): no device name, address or tailnet of the fixture in the log.</summary>
    internal static void AssertNoDeviceInTheLog(AppSession app)
    {
        var log = app.ReadLog();
        foreach (var secret in new[] { "rv-test-home", "rv-test-office", "rv-test-phone", "rv-test-self", "100.64.0", "tailnet-test" })
        {
            Assert.DoesNotContain(secret, log, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Selects '외부 접속' and waits until its head shows.</summary>
    internal static FlaUI.Core.AutomationElements.AutomationElement OpenSection(AppSession app, FlaUI.Core.AutomationElements.Window settings)
    {
        AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.RemoteAccess"));
        var recheck = app.FindIn(settings, "Modal.Settings.RemoteAccess.Recheck");
        app.WaitUntil(() => !recheck.IsOffscreen, "the 외부 접속 section");
        return recheck;
    }
}
