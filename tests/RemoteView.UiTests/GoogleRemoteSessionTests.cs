using RemoteView.Core.Model;

namespace RemoteView.UiTests;

/// <summary>
/// GR-02 (the emergency browser window), GR-05, GR-06 in the app (docs/plans/GR.md step 2a and §9). Every Google Remote
/// connection opens in the app (user decision 2026-12-21 "항상 앱 안"): the in-app sessions open about:blank instead of
/// Google (Debug-only test switch REMOTEVIEW_TEST_GOOGLE_START, on by default in <see cref="AppSession.Launch"/>) and the
/// browser window is reached only through the session actions' [브라우저로 열기], where the browser is simulated
/// (REMOTEVIEW_TEST_BROWSER: no browser process starts and no Google page opens). The device links are made up. Each test
/// first waits for the app's warnings that both switches are on; without them (a Release build ignores the switches) it
/// stops before any Google Remote action. Snapshots: quick-connect-google, session-google-external, session-google-error,
/// components-modal and session-google-contested, light and dark.
/// </summary>
[Trait("Category", "UI")]
public sealed class GoogleRemoteSessionTests
{
    /// <summary>A made-up device (the in-app session opens about:blank, the simulated browser opens nothing).</summary>
    private const string DeviceLink = "https://remotedesktop.google.com/access/session/rv-ui-test-device-0000c0de";

    /// <summary>Another made-up device.</summary>
    private const string OtherDeviceLink = "https://remotedesktop.google.com/access/session/rv-ui-test-device-0000d1ff";

    private const string ShortId = "0000c0de";

    private const string OtherShortId = "0000d1ff";

    private const string InAppReady = "WebView2 browser ready";

    /// <summary>
    /// Quick connect with a device link opens in the app (GR-05) → [세션 작업] → [브라우저로 열기] → the placeholder of a
    /// browser window that was found (Microsoft Edge, simulated) in the same tab, no host in it, [앱 안에서 다시 열기] first →
    /// [창으로 이동] → session actions without Ctrl+Alt+Del and full screen, the sidebar's full screen dimmed → [앱 안에서
    /// 다시 열기] closes the window it tracked and opens in the app again → closing the tab closes nothing more. The log never
    /// holds the whole link.
    /// </summary>
    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void BrowserWindow_Placeholder_ComesToTheFront_AndReopensInTheApp(ThemeMode theme)
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, theme);
            using var app = AppSession.Launch(data, Switches("fake"));
            QuickConnectDevice(app, captureAs: $"quick-connect-google-{theme.ToString().ToLowerInvariant()}");
            Assert.Equal(1, app.CountInLog("opens in the app"));
            Assert.Equal(0, app.CountInLog("Test browser: started without a process")); // The quick connect opened no browser.

            OpenInBrowser(app);
            var bringToFront = app.Find("SessionStatus.BringToFront");
            app.WaitUntil(() => !bringToFront.IsOffscreen, "the browser window to be found");
            Assert.Equal(["Google 원격 · " + ShortId], SessionLayoutTests.TabNames(app));
            Assert.Equal("브라우저 창에서 열려 있습니다", app.Visible("SessionStatus.Title").Single().Name);
            Assert.Equal("Microsoft Edge 창에서 쓰고 있습니다. 이 탭을 닫거나 앱 안에서 다시 열면 그 창은 닫힙니다.", app.Visible("SessionStatus.Detail").Single().Name);
            Assert.Equal("Google 원격", app.Visible("SessionStatus.Host").Single().Name);
            Assert.Equal("앱 안에서 다시 열기", app.Visible("SessionStatus.ReopenInApp").Single().Name); // The main button.
            Assert.Null(app.TryFind(app.MainWindowElement(), "Session.Host")); // No RDP host for a browser window.
            Assert.True(app.TryFind(app.MainWindowElement(), "Session.WebHost") is null or { IsOffscreen: true }); // The in-app host is gone.
            Assert.Empty(app.Visible("SessionStatus.Reconnect"));
            app.Capture($"session-google-external-{theme.ToString().ToLowerInvariant()}");

            AppSession.Invoke(bringToFront);
            app.WaitUntil(() => app.CountInLog("Test browser: window brought to the front") == 1, "the window to be brought to the front");

            // D15: no Ctrl+Alt+Del or full screen for Google Remote; "창으로 이동" and "앱 안에서 다시 열기" instead.
            Assert.False(app.Find("Sidebar.FullScreen").IsEnabled);
            var actions = app.OpenFromSidebar("Sidebar.SessionActions", "Modal.SessionActions");
            Assert.Equal("Google 원격", app.FindIn(actions, "Modal.SessionActions.Kind").Name);
            Assert.Equal("…" + ShortId, app.FindIn(actions, "Modal.SessionActions.Device").Name);
            Assert.True(app.FindIn(actions, "Modal.SessionActions.BringToFront").IsEnabled);
            Assert.True(app.FindIn(actions, "Modal.SessionActions.ReopenInApp").IsEnabled);
            Assert.True(app.FindIn(actions, "Modal.SessionActions.Disconnect").IsEnabled); // "창 닫기": the window is tracked.
            Assert.Empty(AppSession.Visible(actions, "Modal.SessionActions.OpenInBrowser"));
            Assert.Empty(AppSession.Visible(actions, "Modal.SessionActions.CtrlAltDel"));
            Assert.Empty(AppSession.Visible(actions, "Modal.SessionActions.FullScreen"));
            app.CloseModal(actions);

            // [앱 안에서 다시 열기]: the tracked window closes (like closing the tab), the same tab opens in the app again.
            AppSession.Invoke(app.Visible("SessionStatus.ReopenInApp").Single());
            app.WaitUntil(() => app.CountInLog(InAppReady) == 2, "the session to open in the app again");
            WaitForWebHost(app);
            Assert.Equal(1, app.CountInLog("reopening in the app"));
            Assert.Equal(1, app.CountInLog("Test browser: window closed"));
            Assert.Equal(["Google 원격 · " + ShortId], SessionLayoutTests.TabNames(app));

            CloseActiveTab(app);
            WaitForFirstRunEmptyState(app);
            Assert.Equal(1, app.CountInLog("Test browser: window closed")); // Nothing more to close.
            Assert.Equal(1, app.CountInLog("Test browser: started without a process"));

            var log = app.ReadLog();
            Assert.Contains("…" + ShortId, log, StringComparison.Ordinal);
            Assert.DoesNotContain("rv-ui-test-device", log, StringComparison.Ordinal);
            Assert.DoesNotContain("/access/session/", log, StringComparison.Ordinal);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>
    /// Neither browser is found (simulated) → [브라우저로 열기] ends on the error screen: one title for both browsers,
    /// [앱 안에서 다시 열기] first, then [구성 요소 확인] and [다시 열기] → the components modal: the WebView2 runtime first
    /// (installed: the in-app session opened), Edge and Chrome optional with their download pages, this PC's CRD host
    /// optional with its setup page, the footer "앱 안에서 열 수 있습니다" → [다시 확인] keeps it open → [닫기] → [앱 안에서
    /// 다시 열기] opens in the app again.
    /// </summary>
    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void MissingBrowser_ErrorScreen_OpensTheComponents_AndReopensInTheApp(ThemeMode theme)
    {
        var name = theme.ToString().ToLowerInvariant();
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, theme);
            var switches = Switches("missing");
            switches["REMOTEVIEW_TEST_COMPONENTS"] = "missing:ChromeRemoteDesktopHost";
            using var app = AppSession.Launch(data, switches);
            QuickConnectDevice(app);
            OpenInBrowser(app);

            var components = app.Find("SessionStatus.Components");
            app.WaitUntil(() => !components.IsOffscreen, "the error screen");
            Assert.Equal("Microsoft Edge나 Google Chrome을 찾지 못했습니다", app.Visible("SessionStatus.Title").Single().Name);
            Assert.Equal("필요한 구성 요소에서 설치 페이지를 열 수 있습니다.", app.Visible("SessionStatus.Detail").Single().Name);
            Assert.Equal("앱 안에서 다시 열기", app.Visible("SessionStatus.ReopenInApp").Single().Name);
            Assert.Equal("다시 열기", app.Visible("SessionStatus.Reconnect").Single().Name); // Review fix n8: try again after installing.
            Assert.Empty(app.Visible("SessionStatus.Code"));
            Assert.Equal(0, app.CountInLog("Test browser: started without a process")); // D16: no browser, nothing started.
            app.Capture($"session-google-error-{name}");

            AppSession.Invoke(components);
            var modal = app.WaitForModal("Modal.Components");
            var rows = new[] { "WebView2Runtime", "Edge", "Chrome", "ChromeRemoteDesktopHost" }
                .Select(component => app.FindIn(modal, "Modal.Components.Row." + component))
                .ToList();
            Assert.True(
                rows.Zip(rows.Skip(1)).All(pair => pair.First.BoundingRectangle.Top < pair.Second.BoundingRectangle.Top),
                "The rows read WebView2, Edge, Chrome, the CRD host — top to bottom.");
            Assert.NotEqual("없음", rows[0].Properties.ItemStatus.Value); // The in-app session opened: the runtime is there.
            Assert.Empty(AppSession.Visible(modal, "Modal.Components.Download.WebView2Runtime"));
            Assert.Equal("없음", rows[1].Properties.ItemStatus.Value);
            Assert.Equal("없음", rows[2].Properties.ItemStatus.Value);
            Assert.False(app.FindIn(modal, "Modal.Components.Download.Edge").IsOffscreen);
            Assert.False(app.FindIn(modal, "Modal.Components.Download.Chrome").IsOffscreen);
            Assert.False(app.FindIn(modal, "Modal.Components.Download.ChromeRemoteDesktopHost").IsOffscreen);
            Assert.Equal("앱 안에서 열 수 있습니다", app.FindIn(modal, "Modal.FooterNote").Name);
            app.Capture($"components-modal-{name}");

            AppSession.Invoke(app.FindIn(modal, "Modal.Secondary")); // [다시 확인]
            app.WaitUntil(() => app.CountInLog("Components checked again") == 1, "the components to be checked again");
            Assert.Equal(1, app.CountInLog("in-app sessions can open: true; a browser window would open with no browser"));
            Assert.NotNull(app.TopLevel("Modal.Components")); // Checked again, and still open.
            AppSession.Invoke(app.FindIn(modal, "Modal.Primary")); // [닫기]
            app.WaitForClosed("Modal.Components");

            AppSession.Invoke(app.Visible("SessionStatus.ReopenInApp").Single());
            app.WaitUntil(() => app.CountInLog(InAppReady) == 2, "the session to open in the app again");
            WaitForWebHost(app);
            Assert.Equal(0, app.CountInLog("Test browser: window closed")); // No window was ever opened.
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>
    /// The browser started but its window was not found within 10 seconds: [앱 안에서 다시 열기] first, [다시 열기] and
    /// [닫기] next to it — and the screen says the untracked window stays open (review fix m2 of 2026-12-21).
    /// </summary>
    [Fact]
    public void WindowNotFound_OffersReopenInAppAndReopen()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, ThemeMode.Light);
            using var app = AppSession.Launch(data, Switches("fake-nowindow"));
            QuickConnectDevice(app);
            OpenInBrowser(app);
            app.WaitUntil(() => app.Visible("SessionStatus.Title").Any(title => title.Name == "브라우저 창에서 열었습니다"), "the placeholder");
            Assert.Single(app.Visible("SessionStatus.ReopenInApp")); // Also while the window is looked for.
            Assert.EndsWith("그 창은 그대로입니다.", app.Visible("SessionStatus.Detail").Single().Name, StringComparison.Ordinal); // Review fix m2: not tracked.

            var reopen = app.Find("SessionStatus.Reconnect");
            Retry(TimeSpan.FromSeconds(20), () => !reopen.IsOffscreen, "the search to give up (10 s)");
            Assert.Equal("다시 열기", reopen.Name);
            Assert.Empty(app.Visible("SessionStatus.BringToFront"));
            Assert.Single(app.Visible("SessionStatus.ReopenInApp"));
            Assert.Equal(1, app.CountInLog("no new browser window within 10 s"));

            AppSession.Invoke(reopen);
            app.WaitUntil(() => app.CountInLog("Test browser: started without a process") == 2, "a second start");

            AppSession.Invoke(app.Visible("SessionStatus.Close").Single());
            WaitForFirstRunEmptyState(app);
            Assert.Equal(0, app.CountInLog("Test browser: window closed")); // Nothing was tracked, nothing is closed.
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>
    /// Re-review fix: two sessions moved to the same browser within 10 seconds cannot tell their windows apart. Both tabs
    /// show the contested placeholder without [다시 열기] (each press would add another window of the same device) — the
    /// first one, which had found its window, lets it go. [앱 안에서 다시 열기] stays the main button. Once no search of
    /// that browser runs, [다시 열기] appears.
    /// </summary>
    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void TwoOpeningsAtOnce_ShowTheContestedPlaceholder_UntilTheSearchesEnd(ThemeMode theme)
    {
        const string Contested = "같은 브라우저로 여러 연결을 한꺼번에 열어 이 탭의 창을 구분할 수 없습니다. 작업 표시줄에서 브라우저 창을 찾으세요. 앱 안에서 다시 열거나 이 탭을 닫아도 그 창은 그대로입니다. 잠시 뒤 [다시 열기]를 쓸 수 있습니다.";
        var name = theme.ToString().ToLowerInvariant();
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, theme);
            using var app = AppSession.Launch(data, Switches("fake"));
            QuickConnectDevice(app);
            QuickConnectDevice(app, OtherDeviceLink);
            Assert.Equal(["Google 원격 · " + ShortId, "Google 원격 · " + OtherShortId], SessionLayoutTests.TabNames(app));

            // The second tab (the active one) moves to the browser and finds its window ...
            OpenInBrowser(app);
            var bringToFront = app.Find("SessionStatus.BringToFront");
            app.WaitUntil(() => !bringToFront.IsOffscreen, "the first browser window to be found");

            // ... then the first one, within 10 seconds of it.
            AppSession.Invoke(app.Visible("SessionTab").Single(tab => tab.Name == "Google 원격 · " + ShortId));
            WaitForWebHost(app);
            OpenInBrowser(app);
            app.WaitUntil(() => app.Visible("SessionStatus.Detail").Any(detail => detail.Name == Contested), "the contested placeholder");
            Assert.Equal("브라우저 창에서 열었습니다", app.Visible("SessionStatus.Title").Single().Name);
            Assert.Empty(app.Visible("SessionStatus.Reconnect"));
            Assert.Empty(app.Visible("SessionStatus.BringToFront"));
            Assert.Single(app.Visible("SessionStatus.ReopenInApp"));
            Assert.Single(app.Visible("SessionStatus.Close"));
            app.Capture($"session-google-contested-{name}");

            // The tab that had found its window let it go (not closed it).
            AppSession.Invoke(app.Visible("SessionTab").Single(tab => tab.Name == "Google 원격 · " + OtherShortId));
            app.WaitUntil(() => app.Visible("SessionStatus.Detail").Any(detail => detail.Name == Contested), "the other tab's contested placeholder");
            Assert.Empty(app.Visible("SessionStatus.BringToFront"));

            // Once no search of the browser runs (10 s after the second start): [다시 열기].
            Retry(TimeSpan.FromSeconds(20), () => app.Visible("SessionStatus.Reconnect").Count == 1, "the contest to end");
            Assert.Equal("다시 열기", app.Visible("SessionStatus.Reconnect").Single().Name);
            Assert.StartsWith("열린 창을 찾지 못했습니다.", app.Visible("SessionStatus.Detail").Single().Name, StringComparison.Ordinal);
            Assert.Single(app.Visible("SessionStatus.ReopenInApp"));
            Assert.Equal(0, app.CountInLog("Test browser: window closed"));
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    private static Dictionary<string, string> Switches(string browser) => new(StringComparer.Ordinal)
    {
        [AppSession.GoogleStartVariable] = AppSession.BlankGoogleStart,
        ["REMOTEVIEW_TEST_BROWSER"] = browser,
    };

    /// <summary>No tab is left and nothing was saved: the first-run empty state ("첫 연결을 추가하세요").</summary>
    private static void WaitForFirstRunEmptyState(AppSession app) =>
        app.WaitUntil(() => app.Visible("EmptyState.FirstRunTitle").Count == 1, "the empty state");

    /// <summary>
    /// Quick connect (GR-05) with the made-up device link — only after the app said that its in-app sessions open
    /// about:blank and that the browser is simulated, so a build that ignores the switches never reaches Google. It opens in
    /// the app: waits for that session's browser. <paramref name="captureAs"/>: the snapshot of the modal with the link (the
    /// globe icon of a device link and the Google hint, review fix 2b n8).
    /// </summary>
    private static void QuickConnectDevice(AppSession app, string? link = null, string? captureAs = null)
    {
        app.WaitUntil(() => app.CountInLog("Test switch " + AppSession.GoogleStartVariable + " is on") == 1, "the about:blank start page (a Debug build of the app)");
        app.WaitUntil(() => app.CountInLog("Test switch REMOTEVIEW_TEST_BROWSER is on") == 1, "the simulated browser (a Debug build of the app)");
        var ready = app.CountInLog(InAppReady);
        var modal = app.OpenFromSidebar("Sidebar.QuickConnect", "Modal.QuickConnect");
        AppSession.SetText(app.FindIn(modal, "Modal.QuickConnect.Address"), link ?? DeviceLink);
        app.WaitUntil(() => AppSession.Visible(modal, "Modal.QuickConnect.AddUserName").Count == 0, "the device link form"); // No user name.
        if (captureAs is not null)
        {
            app.Capture(captureAs);
        }

        AppSession.Invoke(app.FindIn(modal, "Modal.Primary"));
        app.WaitForClosed("Modal.QuickConnect");
        app.WaitUntil(() => app.CountInLog(InAppReady) == ready + 1, "the device to open in the app");
        WaitForWebHost(app);
    }

    /// <summary>[세션 작업] → [브라우저로 열기] on the active in-app tab: the emergency browser window takes the same tab.</summary>
    private static void OpenInBrowser(AppSession app)
    {
        var moved = app.CountInLog("opening in a browser window this time");
        var actions = app.OpenFromSidebar("Sidebar.SessionActions", "Modal.SessionActions");
        Assert.Equal("Google 원격", app.FindIn(actions, "Modal.SessionActions.Kind").Name);
        Assert.Empty(AppSession.Visible(actions, "Modal.SessionActions.ReopenInApp")); // In the app already.
        var openInBrowser = app.FindIn(actions, "Modal.SessionActions.OpenInBrowser");
        app.WaitUntil(() => openInBrowser.IsEnabled, "[브라우저로 열기]");
        AppSession.Invoke(openInBrowser);
        app.WaitForClosed("Modal.SessionActions");
        app.WaitUntil(() => app.CountInLog("opening in a browser window this time") == moved + 1, "the browser window session to take the tab");
    }

    /// <summary>The active tab shows its in-app page (the status screen gone: about:blank is "connected").</summary>
    private static void WaitForWebHost(AppSession app) =>
        app.WaitUntil(() => app.Visible("Session.WebHost").Any(host => host.BoundingRectangle.Width > 100), "the in-app page to show");

    private static void CloseActiveTab(AppSession app)
    {
        var actions = app.OpenFromSidebar("Sidebar.SessionActions", "Modal.SessionActions");
        AppSession.Invoke(app.FindIn(actions, "Modal.SessionActions.CloseTab"));
        app.WaitForClosed("Modal.SessionActions");
    }

    private static void Retry(TimeSpan timeout, Func<bool> condition, string what) =>
        Assert.True(FlaUI.Core.Tools.Retry.WhileFalse(condition, timeout).Result, $"Timed out waiting for {what}.");
}
