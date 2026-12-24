using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>
/// VP-03 in the app (docs/plans/VPN.md step 2c): the status screen's Tailscale hint. With the Tailscale switch on (and
/// Tailscale installed), the app counts the smoke host <c>rv-smoke.invalid</c> as a Tailscale address (VPN.md §5.7) — so
/// no real <c>ts.net</c> name is ever looked up and only the smoke host is connected to (it fails at once with DNS error
/// 260, a network failure). The hint never holds the connection back ("connecting to" is logged as before). Snapshots:
/// session-tailscale-stopped, session-tailscale-offline — light and dark.
/// </summary>
[Trait("Category", "UI")]
public sealed class TailscaleHintTests
{
    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void QuickConnect_TailscaleStopped_ErrorScreenOffersToOpenIt(ThemeMode theme)
    {
        var name = theme.ToString().ToLowerInvariant();
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, theme);
            using var app = AppSession.Launch(data, new Dictionary<string, string>(StringComparer.Ordinal) { [AppSession.TailscaleVariable] = "stopped" });
            RemoteAccessTests.WaitForSwitches(app);

            app.QuickConnect();
            SessionLayoutTests.WaitForErrorScreen(app);
            app.WaitUntil(() => app.Visible("SessionStatus.TailscaleHint").Count == 1, "the Tailscale hint");
            Assert.Equal("이 PC의 Tailscale이 꺼져 있습니다. Tailscale을 켠 뒤 [다시 연결]을 누르세요.", app.Visible("SessionStatus.TailscaleHint").Single().Name);
            Assert.Single(app.Visible("SessionStatus.OpenTailscale"));
            Assert.Single(app.Visible("SessionStatus.Reconnect"));
            Assert.Empty(app.Visible("SessionStatus.DownloadTailscale"));
            Assert.Empty(app.Visible("SessionStatus.RemoteAccessGuide"));
            Assert.Contains(app.Visible("SessionStatus.Code"), code => code.Name == "오류 코드 260");
            GiveTheFocusBack(app);
            app.WaitForFocus("SessionStatus.OpenTailscale"); // The main button gets the first focus.
            app.Capture($"session-tailscale-stopped-{name}");

            AppSession.Invoke(app.Visible("SessionStatus.OpenTailscale").Single());
            app.WaitUntil(() => app.CountInLog("Test Tailscale: the app would open") == 1, "[Tailscale 열기]");
            Assert.True(app.CountInLog("Tailscale hint \"Stopped\"") >= 1, "The log names the hint's kind."); // The log file quotes the kind.
            Assert.Equal(1, app.CountInLog("connecting to")); // The connection started as before (D8).
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void PeerOffline_ErrorScreenSaysSo_AndOpensTheGuide(ThemeMode theme)
    {
        var name = theme.ToString().ToLowerInvariant();
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, theme);
            using var app = AppSession.Launch(data, new Dictionary<string, string>(StringComparer.Ordinal) { [AppSession.TailscaleVariable] = TailscaleFixture.SmokeHostOffline(data) });
            RemoteAccessTests.WaitForSwitches(app);

            app.QuickConnect();
            SessionLayoutTests.WaitForErrorScreen(app);
            app.WaitUntil(() => app.Visible("SessionStatus.TailscaleHint").Count == 1, "the Tailscale hint");
            Assert.StartsWith("상대 PC(rv-smoke)가 Tailscale에 연결되어 있지 않습니다(마지막 연결 ", app.Visible("SessionStatus.TailscaleHint").Single().Name, StringComparison.Ordinal);
            Assert.Single(app.Visible("SessionStatus.Reconnect"));
            Assert.Single(app.Visible("SessionStatus.RemoteAccessGuide"));
            Assert.Empty(app.Visible("SessionStatus.OpenTailscale"));
            GiveTheFocusBack(app);
            app.WaitForFocus("SessionStatus.Reconnect");
            app.Capture($"session-tailscale-offline-{name}");

            // [외부 접속 준비]: the settings at '외부 접속', over the main window.
            AppSession.Invoke(app.Visible("SessionStatus.RemoteAccessGuide").Single());
            var settings = app.WaitForModal("Modal.Settings");
            var recheck = app.FindIn(settings, "Modal.Settings.RemoteAccess.Recheck");
            app.WaitUntil(() => !recheck.IsOffscreen, "the 외부 접속 section");
            app.CloseModal(settings);

            Assert.True(app.CountInLog("Tailscale hint \"PeerOffline\"") >= 1, "The log names the hint's kind."); // The log file quotes the kind.
            RemoteAccessTests.AssertNoDeviceInTheLog(app);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>
    /// The error screen takes the keyboard focus when the app gives it back to the active session (IFocusRestorer — a
    /// closed modal, a tab switch), not when the session fails or its hint arrives: open and close a modal, like
    /// <c>SessionLayoutTests</c>. The status screen's first button takes it — its main one.
    /// </summary>
    private static void GiveTheFocusBack(AppSession app) =>
        app.CloseModal(app.OpenFromSidebar("Sidebar.QuickConnect", "Modal.QuickConnect"));
}
