using RemoteView.App.GoogleRemote;
using RemoteView.App.Resources;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// GR-02/03, DESIGN-SYSTEM §2.6: a Google Remote session in the tab — in the app (every connection, GR.md §9) or the
/// placeholder of the emergency browser window (A, "브라우저로 열기"), the status screens per problem (title, detail, which
/// buttons, which one is the accent: an in-app session tries again in the app first, a browser window goes back into the
/// app first — user decisions 2026-12-21), state texts, tooltip, and that a browser window never takes the keyboard focus.
/// </summary>
public sealed class SessionViewModelGoogleRemoteTests
{
    [Fact]
    public void External_ShowsThePlaceholderScreen()
    {
        var (app, session, google) = OpenBrowserWindow();
        session.Start();
        Assert.Equal(SessionScreen.Progress, session.Screen);
        Assert.Equal(Strings.Session_Google_OpeningBrowser, session.StatusTitle);
        Assert.Equal("여는 중", session.StateText);
        Assert.False(session.ShowsReopenInApp); // Not while the browser starts (a moment).

        google.Opened(app.Time.Now);

        // Started, its window not found yet.
        Assert.Equal(SessionScreen.External, session.Screen);
        Assert.False(session.ShowsRemote);
        Assert.True(session.ShowsStatusActions);
        Assert.Equal("브라우저 창에서 열었습니다", session.StatusTitle);
        Assert.Equal("열린 Microsoft Edge 창을 찾고 있습니다. 지금 앱 안에서 다시 열거나 이 탭을 닫으면 그 창은 그대로입니다.", session.StatusDetail);
        Assert.True(session.ShowsReopenInApp);
        Assert.False(session.ShowsBringToFront);
        Assert.False(session.ShowsReconnect);
        Assert.Equal("브라우저 창에서 실행 중", session.StateText);

        google.WindowFound();

        Assert.Equal(SessionScreen.External, session.Screen);
        Assert.Equal("브라우저 창에서 열려 있습니다", session.StatusTitle);
        Assert.Equal("Microsoft Edge 창에서 쓰고 있습니다. 이 탭을 닫거나 앱 안에서 다시 열면 그 창은 닫힙니다.", session.StatusDetail);
        Assert.True(session.ShowsReopenInApp);
        Assert.True(session.ShowsBringToFront);
        Assert.False(session.ShowsReconnect);
        Assert.False(session.ShowsComponents);
        Assert.False(session.ShowsEdit);
        Assert.Null(session.StatusCode);
        Assert.Equal("Google 원격", session.Address);
        Assert.Null(session.UserName);
        Assert.True(session.IsExternal);
        Assert.True(session.IsGoogleRemote);
        Assert.Equal(ConnectionProtocol.GoogleRemote, session.Protocol);
        Assert.Null(session.Rdp);
        Assert.Same(google, session.GoogleRemote);
    }

    [Fact]
    public void External_WindowNotFound_OffersReopenBesideClose()
    {
        var (app, session, google) = OpenBrowserWindow();
        google.Opened(app.Time.Now);

        google.WindowNotFound();

        Assert.Equal("브라우저 창에서 열었습니다", session.StatusTitle);
        Assert.Equal(
            "열린 창을 찾지 못했습니다. 작업 표시줄에서 브라우저 창을 찾으세요. 앱 안에서 다시 열거나 이 탭을 닫아도 그 창은 그대로입니다.",
            session.StatusDetail);
        Assert.True(session.ShowsReopenInApp); // The main button.
        Assert.True(session.ShowsReconnect);
        Assert.False(session.IsReconnectPrimary); // [다시 열기] is a secondary choice.
        Assert.Equal("다시 열기", session.ReconnectText);
        Assert.False(session.ShowsBringToFront);
    }

    /// <summary>
    /// Re-review fix: a contested search (another start of the same browser overlapped) says so and offers no [다시 열기]
    /// while it lasts — each press would add another window of the same device; afterwards it is the untracked placeholder.
    /// Going back into the app stays possible all along.
    /// </summary>
    [Fact]
    public void External_SearchContested_HoldsBackReopen_UntilItIsOver()
    {
        var (app, session, google) = OpenBrowserWindow();
        google.Opened(app.Time.Now);

        google.SearchContested();

        Assert.Equal(SessionScreen.External, session.Screen);
        Assert.Equal("브라우저 창에서 열었습니다", session.StatusTitle);
        Assert.Equal(
            "같은 브라우저로 여러 연결을 한꺼번에 열어 이 탭의 창을 구분할 수 없습니다. 작업 표시줄에서 브라우저 창을 찾으세요. 앱 안에서 다시 열거나 이 탭을 닫아도 그 창은 그대로입니다. 잠시 뒤 [다시 열기]를 쓸 수 있습니다.",
            session.StatusDetail);
        Assert.True(session.IsWindowSearchContested);
        Assert.False(session.ShowsReconnect);
        Assert.False(session.ShowsBringToFront);
        Assert.True(session.ShowsReopenInApp);
        Assert.True(session.ShowsStatusActions); // [앱 안에서 다시 열기] [닫기].

        google.WindowNotFound(); // The contest is over.
        Assert.False(session.IsWindowSearchContested);
        Assert.True(session.ShowsReconnect);
        Assert.StartsWith("열린 창을 찾지 못했습니다.", session.StatusDetail, StringComparison.Ordinal);
    }

    [Fact]
    public void WindowClosed_OffersReopenInAppFirst()
    {
        var (app, session, google) = OpenBrowserWindow();
        google.Opened(app.Time.Now);
        google.WindowFound();

        google.WindowClosed();

        Assert.Equal(SessionScreen.Disconnected, session.Screen);
        Assert.Equal("브라우저 창이 닫혔습니다", session.StatusTitle);
        Assert.Null(session.StatusDetail);
        Assert.True(session.ShowsReopenInApp);
        Assert.True(session.ShowsReconnect);
        Assert.False(session.IsReconnectPrimary); // [다시 열기] — another browser window — is secondary (2026-12-21).
        Assert.Equal("다시 열기", session.ReconnectText);
        Assert.Equal("닫힘", session.StateText);
        Assert.Null(session.StatusCode);
    }

    /// <summary>
    /// GR.md §9, DESIGN-SYSTEM §2.6 '항상 앱 안': every screen of a browser window session — the placeholder (looking for
    /// its window, found, not found, contested), its closed window (by the user or by the app), a missing browser and a
    /// failed start — has [앱 안에서 다시 열기] as its one main button: no other button is the accent there. The screen while
    /// the browser starts has none.
    /// </summary>
    [Fact]
    public void External_ReopenInApp_IsTheMainButtonOfEveryBrowserWindowScreen()
    {
        var screens = new List<string>();

        void Check(SessionViewModel session, string screen)
        {
            screens.Add(screen);
            Assert.True(session.ShowsStatusActions, screen);
            Assert.True(session.ShowsReopenInApp, screen);
            Assert.False(session.IsReconnectPrimary, screen);
            Assert.False(session.IsComponentsPrimary, screen);
        }

        var (app, session, google) = OpenBrowserWindow();
        google.Opened(app.Time.Now);
        Assert.StartsWith("열린 Microsoft Edge 창을 찾고", session.StatusDetail, StringComparison.Ordinal);
        Check(session, "finding");
        google.SearchContested();
        Assert.True(session.IsWindowSearchContested);
        Check(session, "contested");
        google.WindowNotFound();
        Assert.StartsWith("열린 창을 찾지 못했습니다.", session.StatusDetail, StringComparison.Ordinal);
        Check(session, "not found");
        google.WindowFound();
        Assert.Equal("브라우저 창에서 열려 있습니다", session.StatusTitle);
        Check(session, "found");
        google.Enter(SessionState.Disconnected); // [연결 끊기] ("창 닫기") ended it: no problem.
        Assert.Equal("브라우저 창을 닫았습니다", session.StatusTitle);
        Check(session, "closed by the app");
        google.WindowClosed();
        Assert.Equal("브라우저 창이 닫혔습니다", session.StatusTitle);
        Check(session, "closed by the user");
        google.Fail(GoogleRemoteProblem.BrowserMissing);
        Assert.Equal("Microsoft Edge나 Google Chrome을 찾지 못했습니다", session.StatusTitle);
        Check(session, "browser missing");
        google.Fail(GoogleRemoteProblem.LaunchFailed);
        Assert.Equal("브라우저를 열지 못했습니다", session.StatusTitle);
        Check(session, "launch failed");
        Assert.Equal(8, screens.Count);

        google.Enter(SessionState.Connecting);
        Assert.Equal(SessionScreen.Progress, session.Screen);
        Assert.False(session.ShowsReopenInApp);
    }

    /// <summary>
    /// Review fix m2 of 2026-12-21: where the browser window is not tracked — while it is looked for, when it was not found,
    /// while the search is contested — [앱 안에서 다시 열기] (the main button) and closing the tab leave that window open, and
    /// the screen says so; once it is tracked, the screen says they close it.
    /// </summary>
    [Fact]
    public void External_UntrackedWindow_SaysReopeningInTheAppLeavesItOpen()
    {
        const string Stays = "앱 안에서 다시 열거나 이 탭을 닫아도 그 창은 그대로입니다.";
        var (app, session, google) = OpenBrowserWindow();
        google.Opened(app.Time.Now);

        Assert.Contains("지금 앱 안에서 다시 열거나 이 탭을 닫으면 그 창은 그대로입니다.", session.StatusDetail, StringComparison.Ordinal); // Looking for it.
        google.SearchContested();
        Assert.Contains(Stays, session.StatusDetail, StringComparison.Ordinal);
        google.WindowNotFound();
        Assert.Contains(Stays, session.StatusDetail, StringComparison.Ordinal);
        Assert.True(session.ShowsReopenInApp);

        google.WindowFound(); // Tracked: closing the tab or reopening in the app closes it.
        Assert.EndsWith("그 창은 닫힙니다.", session.StatusDetail, StringComparison.Ordinal);
        Assert.DoesNotContain("그대로", session.StatusDetail, StringComparison.Ordinal);
    }

    /// <summary>An in-app session never offers [앱 안에서 다시 열기] (it is in the app), whatever its screen.</summary>
    [Theory]
    [InlineData(GoogleRemoteProblem.WebViewRuntimeMissing)]
    [InlineData(GoogleRemoteProblem.SignInBlocked)]
    [InlineData(GoogleRemoteProblem.UnsupportedPage)]
    [InlineData(GoogleRemoteProblem.NavigationFailed)]
    [InlineData(GoogleRemoteProblem.WebViewFailed)]
    public void InApp_NeverOffersReopenInApp(GoogleRemoteProblem problem)
    {
        var (app, session, google) = OpenInApp();
        google.Enter(SessionState.Connected, app.Time.Now);
        Assert.False(session.ShowsReopenInApp);

        google.Fail(problem);

        Assert.False(session.ShowsReopenInApp);
    }

    /// <summary>
    /// DESIGN-SYSTEM §2.6: every in-app problem has its title, its secondary text, and the buttons that can help — which
    /// ones show and which one is the main (accent) button. Every problem offers to try again. An in-app session's main
    /// button tries again in the app ([다시 연결]) — also after a refused sign-in or a page outside the app's list — except
    /// a missing runtime, where [구성 요소 확인] helps first (user decision 2026-12-21). No in-app error screen offers the
    /// browser, nor names it in its title (review fix n4 of 2026-12-21: the emergency browser window is the session actions'
    /// only — the view has no such button, <see cref="SessionStatusButtonTests"/>).
    /// </summary>
    [Theory]
    [InlineData(GoogleRemoteProblem.WebViewRuntimeMissing, "앱 안에서 열려면 WebView2 런타임이 필요합니다", true, false)] // [다시 연결] beside: review fix n7.
    [InlineData(GoogleRemoteProblem.SignInBlocked, "Google이 앱 안 로그인을 허용하지 않았습니다", false, true)]
    [InlineData(GoogleRemoteProblem.UnsupportedPage, "앱 안에서 이 페이지로 이동하지 않았습니다", false, true)]
    [InlineData(GoogleRemoteProblem.NavigationFailed, "페이지를 열지 못했습니다", false, true)]
    [InlineData(GoogleRemoteProblem.WebViewFailed, "앱 안 화면에 문제가 생겼습니다", false, true)]
    public void Problem_SelectsTitleDetailAndButtons(
        GoogleRemoteProblem problem,
        string title,
        bool components,
        bool reconnectPrimary)
    {
        var (_, session, google) = OpenInApp();

        google.Fail(problem);

        Assert.Equal(SessionScreen.Error, session.Screen);
        Assert.Equal(title, session.StatusTitle);
        Assert.Null(session.StatusCode); // No error code line for Google Remote.
        Assert.Equal(components, session.ShowsComponents);
        Assert.Equal(components, session.IsComponentsPrimary);
        Assert.True(session.ShowsReconnect); // Every problem offers to try again (in the app).
        Assert.Equal(reconnectPrimary, session.IsReconnectPrimary);
        Assert.False(session.ShowsReopenInApp);
        Assert.Equal(1, new[] { session.IsComponentsPrimary, session.IsReconnectPrimary, session.ShowsReopenInApp }.Count(primary => primary)); // Exactly one main button.
        Assert.DoesNotContain("브라우저", session.StatusTitle, StringComparison.Ordinal);
        Assert.True(session.ShowsStatusActions);
        Assert.False(session.ShowsBringToFront);
        Assert.False(session.ShowsEdit); // A quick connection has nothing to edit.
        Assert.Equal("오류", session.StateText);
        Assert.Equal("다시 연결", session.ReconnectText);
    }

    /// <summary>DESIGN-SYSTEM §2.6 '페이지를 열지 못함': the secondary text says what kept the page from opening (GR step 3).</summary>
    [Theory]
    [InlineData(nameof(WebPageFailure.Offline), "네트워크 연결이 끊어졌습니다.")]
    [InlineData(nameof(WebPageFailure.NameNotResolved), "서버 이름을 찾을 수 없습니다. 인터넷 연결을 확인하세요.")]
    [InlineData(nameof(WebPageFailure.CannotConnect), "서버에 연결할 수 없습니다.")]
    [InlineData(nameof(WebPageFailure.Timeout), "서버가 제때 응답하지 않았습니다.")]
    [InlineData(nameof(WebPageFailure.ConnectionLost), "페이지를 받는 중에 연결이 끊어졌습니다.")]
    [InlineData(nameof(WebPageFailure.Certificate), "서버의 보안 인증서에 문제가 있습니다.")]
    [InlineData(nameof(WebPageFailure.Authentication), "프록시나 네트워크 인증이 필요합니다.")]
    [InlineData(nameof(WebPageFailure.Other), "페이지를 불러오는 중에 문제가 생겼습니다.")]
    public void NavigationFailed_SaysWhatKeptThePageFromOpening(string failure, string detail)
    {
        var (_, session, google) = OpenInApp();

        google.FailPage(Enum.Parse<WebPageFailure>(failure));

        Assert.Equal("페이지를 열지 못했습니다", session.StatusTitle);
        Assert.Equal(detail, session.StatusDetail);
        Assert.True(session.ShowsReconnect);
        Assert.True(session.IsReconnectPrimary);
    }

    /// <summary>
    /// The secondary text of the in-app problems says what happened and that [다시 연결] opens the session again in the
    /// app (a missing runtime: install it from the components first) — none of them, title or text, sends the user to a
    /// browser or names one (user decision 2026-12-21, review fix n4). A refused page whose host is unknown says what the app
    /// opens instead.
    /// </summary>
    [Theory]
    [InlineData(GoogleRemoteProblem.WebViewRuntimeMissing, "필요한 구성 요소에서 설치 페이지를 열 수 있습니다. 설치한 뒤 [다시 연결]을 누르면 앱 안에서 엽니다.")]
    [InlineData(GoogleRemoteProblem.SignInBlocked, "Google 보안 정책 때문에 앱 안에서 이 계정으로 로그인하지 못했습니다. [다시 연결]을 누르면 앱 안에서 다시 엽니다.")]
    [InlineData(GoogleRemoteProblem.UnsupportedPage, "앱 안에서는 Google 페이지만 엽니다. [다시 연결]을 누르면 앱 안에서 다시 엽니다.")]
    [InlineData(GoogleRemoteProblem.WebViewFailed, null)]
    public void InAppProblems_HaveTheirSecondaryText(GoogleRemoteProblem problem, string? detail)
    {
        var (_, session, google) = OpenInApp();

        google.Fail(problem);

        Assert.Equal(detail, session.StatusDetail);
        Assert.DoesNotContain("브라우저", session.StatusDetail ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("브라우저", session.StatusTitle, StringComparison.Ordinal);
    }

    /// <summary>
    /// User decision 2026-12-21: the page the in-app session did not open is named by its host — over the real session,
    /// which hands over the host only: never the scheme, the user name, the port, the path, the query or the fragment — and
    /// [다시 연결] (the main button) opens the session again in the app. A later refusal without a host (a page that went
    /// to about:blank by itself) shows no stale name.
    /// </summary>
    [Fact]
    public void UnsupportedPage_NamesTheRefusedHostOnly()
    {
        var app = new TestApp();
        var control = new FakeWebViewControl();
        var connection = app.GoogleQuick();
        var web = new WebViewSession(
            connection, _ => control, () => "159.0.4402.55", new FakeSystemLauncher(), null, false, app.Time, null, new TestLogger<WebViewSession>());
        var session = new SessionViewModel(web, connection, "집 PC", app.Sessions, app.Time);
        web.Connect();
        control.Start("https://accounts.google.com/v3/signin/identifier?continue=rv-query-secret");

        Assert.True(control.Start("https://rv-user:rv-secret@accounts.youtube.com.example.test:8443/accounts/SetSID/rv-path-secret?rv-query-secret=1#rv-fragment").Cancelled);

        Assert.Equal(SessionScreen.Error, session.Screen);
        Assert.Equal("앱 안에서 이 페이지로 이동하지 않았습니다", session.StatusTitle);
        Assert.Equal(
            "accounts.youtube.com.example.test 페이지는 앱 안에서 열지 않습니다. [다시 연결]을 누르면 앱 안에서 다시 엽니다.",
            session.StatusDetail);
        foreach (var hidden in new[] { "https", "rv-user", "rv-secret", "8443", "SetSID", "rv-path-secret", "rv-query-secret", "rv-fragment" })
        {
            Assert.DoesNotContain(hidden, session.StatusDetail!, StringComparison.Ordinal);
        }

        Assert.True(session.ShowsReconnect);
        Assert.True(session.IsReconnectPrimary);
        Assert.Equal("다시 연결", session.ReconnectText);

        // Review fix n6: the app's own host refused only for its port or user name is not named (it would read as a host
        // the app does not open) — the general text instead.
        web.Reconnect();
        Assert.True(control.Start("https://remotedesktop.google.com:8443/access/session/rv-test-device-0001abcd").Cancelled);
        Assert.Equal(SessionScreen.Error, session.Screen);
        Assert.Equal("앱 안에서는 Google 페이지만 엽니다. [다시 연결]을 누르면 앱 안에서 다시 엽니다.", session.StatusDetail);

        // [다시 연결]: the same in-app session opens again; a page that then goes to about:blank by itself has no host.
        web.Reconnect();
        Assert.Equal(SessionScreen.Progress, session.Screen);
        Assert.True(control.Start("about:blank").Cancelled);
        Assert.Equal("앱 안에서는 Google 페이지만 엽니다. [다시 연결]을 누르면 앱 안에서 다시 엽니다.", session.StatusDetail);
    }

    /// <summary>
    /// User decision 2026-12-21: [다시 연결] on an in-app error opens the connection again in the app — the same tab and the
    /// same in-app session (it reconnects in place); no browser window session is made.
    /// </summary>
    [Theory]
    [InlineData(GoogleRemoteProblem.SignInBlocked)]
    [InlineData(GoogleRemoteProblem.UnsupportedPage)]
    [InlineData(GoogleRemoteProblem.WebViewFailed)]
    public void InAppProblem_Reconnect_OpensAgainInTheApp(GoogleRemoteProblem problem)
    {
        var (app, session, google) = OpenInApp();
        google.Fail(problem);

        session.ReconnectCommand.Execute(null);

        Assert.Contains("Reconnect", google.Calls);
        Assert.Same(session, Assert.Single(app.Sessions.Sessions));
        Assert.Same(google, Assert.Single(app.GoogleFactory.Created)); // No browser window session was made.
        Assert.False(session.IsExternal);
        Assert.Equal(SessionScreen.Progress, session.Screen);
    }

    /// <summary>
    /// D16 since GR.md §9: the emergency browser window always picks the browser itself, so a missing browser has one
    /// title (whatever the session reports). [앱 안에서 다시 열기] is the main button; [구성 요소 확인] and [다시 열기] —
    /// right after installing a browser the tab tries again (review fix n8) — sit next to it as secondary ones.
    /// </summary>
    [Theory]
    [InlineData(BrowserKind.Edge)]
    [InlineData(BrowserKind.Chrome)]
    [InlineData(null)]
    public void BrowserMissing_HasOneTitle_AndReopenInAppIsTheMainButton(BrowserKind? browser)
    {
        var (_, session, google) = OpenBrowserWindow();
        google.Browser = browser;

        google.Fail(GoogleRemoteProblem.BrowserMissing);

        Assert.Equal("Microsoft Edge나 Google Chrome을 찾지 못했습니다", session.StatusTitle);
        Assert.Equal("필요한 구성 요소에서 설치 페이지를 열 수 있습니다.", session.StatusDetail);
        Assert.True(session.ShowsReopenInApp);
        Assert.True(session.ShowsComponents);
        Assert.False(session.IsComponentsPrimary);
        Assert.True(session.ShowsReconnect);
        Assert.False(session.IsReconnectPrimary);
        Assert.Equal("다시 열기", session.ReconnectText);
    }

    /// <summary>Review fix n8: [다시 열기] after installing the browser starts the session again (the browser is looked for again).</summary>
    [Fact]
    public void BrowserMissing_Reopen_TriesAgain()
    {
        var (_, session, google) = OpenBrowserWindow();
        google.Fail(GoogleRemoteProblem.BrowserMissing);

        session.ReconnectCommand.Execute(null);

        Assert.Contains("Reconnect", google.Calls);
    }

    /// <summary>
    /// [연결 편집] only where it helps (the refused in-app sign-in of a saved connection), never for other problems — and
    /// never instead of trying again: [다시 연결] stays the main button (user decision 2026-12-21).
    /// </summary>
    [Theory]
    [InlineData(GoogleRemoteProblem.SignInBlocked, true)]
    [InlineData(GoogleRemoteProblem.UnsupportedPage, false)]
    [InlineData(GoogleRemoteProblem.WebViewFailed, false)]
    [InlineData(GoogleRemoteProblem.NavigationFailed, false)]
    public void SavedConnection_EditOnlyForARefusedSignIn(GoogleRemoteProblem problem, bool edit)
    {
        var app = new TestApp();
        var node = app.AddGoogle("집 PC");
        app.Sessions.Open(app.Catalog.Resolve(node.Id));
        var session = app.Sessions.Sessions[0];

        app.Google(session).Fail(problem);

        Assert.Equal(edit, session.ShowsEdit);
        Assert.Equal("연결 편집", session.EditText);
        Assert.True(session.ShowsReconnect);
        Assert.True(session.IsReconnectPrimary);
    }

    [Fact]
    public void InApp_SignInAndConnected_ShowTheRemoteScreenAndAreReady()
    {
        var (app, session, google) = OpenInApp();
        var ready = new List<bool>();
        session.Ready += (_, e) => ready.Add(e.RemoteWasShown);
        session.Start();
        Assert.Equal(Strings.Session_Google_OpeningInApp, session.StatusTitle);

        google.Enter(SessionState.LoggingOn);

        Assert.Equal(SessionScreen.Remote, session.Screen);
        Assert.True(session.ShowsRemote);
        Assert.Equal("Google에 로그인하는 중", session.StateText);

        google.Enter(SessionState.Connected, app.Time.Now);

        Assert.Equal("연결됨", session.StateText);
        Assert.Equal([false, true], ready);
        session.Focus();
        Assert.Contains("FocusSession", google.Calls);
    }

    /// <summary>A browser window keeps its own focus (ARCHITECTURE §6.3): no Ready, no FocusSession.</summary>
    [Fact]
    public void External_NeverAsksForTheFocus()
    {
        var (app, session, google) = OpenBrowserWindow();
        var ready = 0;
        session.Ready += (_, _) => ready++;

        google.Opened(app.Time.Now);
        google.WindowFound();
        session.Focus();

        Assert.Equal(0, ready);
        Assert.DoesNotContain("FocusSession", google.Calls);
    }

    /// <summary>The tooltip names the kind only — "Google 원격", no way of opening (GR.md §9); the state tells a browser window.</summary>
    [Fact]
    public void ToolTip_ShowsKindDeviceStateAndTime()
    {
        var (app, session, google) = OpenBrowserWindow();
        google.Opened(app.Time.Now);
        app.Time.Now += TimeSpan.FromMinutes(3);
        session.RefreshTimes();

        Assert.Equal(
            string.Join(Environment.NewLine, "Google 원격 · 0001abcd", "Google 원격", "장치: …0001abcd", "상태: 브라우저 창에서 실행 중", "연결 시간: 3분"),
            session.ToolTip);
        Assert.Equal("Google 원격", session.KindText);
        Assert.Equal("…0001abcd", session.DeviceText);
    }

    [Fact]
    public void DeviceList_IsNamedSo_AndAnInAppSessionFollowsTheDeviceItShows()
    {
        var (_, session, google) = OpenInApp(deviceId: null);
        Assert.Equal("장치 목록", session.DeviceText);
        Assert.Equal("Google 원격", session.KindText); // No "(실험)" and no way of opening any more (GR.md §9).
        var changes = new List<string?>();
        session.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        google.ShowDevice(TestApp.DeviceLink("rv-test-device-9999wxyz"));

        Assert.Equal("…9999wxyz", session.DeviceText);
        Assert.Contains(nameof(SessionViewModel.DeviceText), changes);
        Assert.Contains(nameof(SessionViewModel.ToolTip), changes);
    }

    /// <summary>Every state has a Google Remote text (a state added later must get one too).</summary>
    [Fact]
    public void StateText_EveryState_IsNamed()
    {
        var (_, session, google) = OpenBrowserWindow();
        foreach (var state in Enum.GetValues<SessionState>())
        {
            google.Enter(state);

            Assert.False(string.IsNullOrWhiteSpace(session.StateText));
            Assert.NotEqual(state.ToString(), session.StateText);
        }
    }

    [Fact]
    public void Constructor_SessionOfTheOtherProtocol_Throws()
    {
        var app = new TestApp();
        var actions = app.Sessions;
        var google = app.GoogleQuick();
        var rdp = app.Quick();

        Assert.Throws<ArgumentException>(() => new SessionViewModel(new FakeRdpSession(google), google, "x", actions, app.Time));
        Assert.Throws<ArgumentException>(() => new SessionViewModel(new FakeGoogleRemoteSession(google), rdp, "x", actions, app.Time));
    }

    [Fact]
    public void BringToFrontCommand_BringsTheTrackedWindowToTheFront()
    {
        var (app, session, google) = OpenBrowserWindow();
        google.Opened(app.Time.Now);
        google.WindowFound();

        session.BringToFrontCommand.Execute(null);

        Assert.Contains("BringToFront", google.Calls);
    }

    [Fact]
    public async Task ShowComponentsCommand_OpensTheComponentsModal()
    {
        var (app, session, google) = OpenBrowserWindow();
        google.Fail(GoogleRemoteProblem.BrowserMissing);

        await session.ShowComponentsCommand.ExecuteAsync(null);

        Assert.Equal(typeof(ComponentsViewModel), Assert.Single(app.Dialogs.Requested));
    }

    /// <summary>A Google Remote quick connection in the app, as every Google Remote connection opens (GR.md §9).</summary>
    private static (TestApp App, SessionViewModel Session, FakeGoogleRemoteSession Google) OpenInApp(string? deviceId = "rv-test-device-0001abcd")
    {
        var app = new TestApp();
        app.Sessions.Open(app.GoogleQuick(deviceId));
        var session = app.Sessions.Sessions[0];
        Assert.False(session.IsExternal);
        return (app, session, app.Google(session));
    }

    /// <summary>A Google Remote quick connection moved into the emergency browser window ('브라우저로 열기').</summary>
    private static (TestApp App, SessionViewModel Session, FakeGoogleRemoteSession Google) OpenBrowserWindow()
    {
        var app = new TestApp();
        var session = app.OpenBrowserWindow(app.GoogleQuick());
        return (app, session, app.Google(session));
    }
}

/// <summary>Session actions of a Google Remote session (SS-07, D15, DESIGN-SYSTEM §3.2): its info card and actions.</summary>
public sealed class SessionActionsGoogleRemoteTests
{
    [Fact]
    public void Info_ShowsKindDeviceStateAndTime()
    {
        var app = new TestApp();
        var session = app.OpenBrowserWindow(app.GoogleQuick());
        app.Google(session).Opened(app.Time.Now);
        app.Time.Now += TimeSpan.FromMinutes(7);

        var actions = Actions(app, session);

        Assert.True(actions.IsGoogleRemote);
        Assert.True(actions.IsBrowserWindow);
        Assert.False(actions.IsInApp);
        Assert.Equal("Google 원격", actions.KindText);
        Assert.Equal("…0001abcd", actions.DeviceText);
        Assert.Equal("7분", actions.ConnectedText);
        Assert.Equal("다시 열기", actions.ReconnectText);
        Assert.Equal("창 닫기", actions.DisconnectText);
    }

    /// <summary>D15: no Ctrl+Alt+Del or full screen; "창으로 이동" and "창 닫기" need the tracked window.</summary>
    [Fact]
    public void BrowserWindow_ActionsFollowItsWindow()
    {
        var app = new TestApp();
        var session = app.OpenBrowserWindow(app.GoogleQuick());
        var google = app.Google(session);
        google.Opened(app.Time.Now);
        var actions = Actions(app, session);

        Assert.False(actions.SendCtrlAltDelCommand.CanExecute(null));
        Assert.False(actions.FullScreenCommand.CanExecute(null));
        Assert.False(actions.BringToFrontCommand.CanExecute(null));
        Assert.False(actions.DisconnectCommand.CanExecute(null)); // No tracked window to close yet.
        Assert.False(actions.OpenInBrowserCommand.CanExecute(null));
        Assert.True(actions.ReopenInAppCommand.CanExecute(null));
        Assert.True(actions.ReconnectCommand.CanExecute(null));
        Assert.True(actions.SaveCommand.CanExecute(null));
        Assert.True(actions.DetachCommand.CanExecute(null));
        Assert.True(actions.CloseTabCommand.CanExecute(null));

        google.WindowFound();

        Assert.True(actions.BringToFrontCommand.CanExecute(null));
        Assert.True(actions.DisconnectCommand.CanExecute(null));
        Assert.False(actions.FullScreenCommand.CanExecute(null));

        actions.BringToFrontCommand.Execute(null);
        Assert.Equal(SessionAction.BringToFront, actions.Chosen);
    }

    /// <summary>
    /// GR.md §9 (sidebar → modal, rule 8): a browser window session offers "앱 안에서 다시 열기" at any time — while its window
    /// is looked for, found, contested, closed, or the browser is missing; choosing it records the action for the workspace.
    /// </summary>
    [Fact]
    public void BrowserWindow_OffersReopenInApp()
    {
        var app = new TestApp();
        var session = app.OpenBrowserWindow(app.GoogleQuick());
        var google = app.Google(session);
        var actions = Actions(app, session);

        Assert.True(actions.ReopenInAppCommand.CanExecute(null));
        google.Opened(app.Time.Now);
        Assert.True(actions.ReopenInAppCommand.CanExecute(null));
        google.SearchContested();
        Assert.True(actions.ReopenInAppCommand.CanExecute(null));
        google.WindowClosed();
        Assert.True(actions.ReopenInAppCommand.CanExecute(null));
        google.Fail(GoogleRemoteProblem.BrowserMissing);
        Assert.True(actions.ReopenInAppCommand.CanExecute(null));

        actions.ReopenInAppCommand.Execute(null);

        Assert.Equal(SessionAction.ReopenInApp, actions.Chosen);
        Assert.True(actions.Result);
    }

    /// <summary>Re-review fix: while its window search is contested, "다시 열기" is dimmed here too (it would only add a window).</summary>
    [Fact]
    public void BrowserWindow_Contested_HoldsBackReopen()
    {
        var app = new TestApp();
        var session = app.OpenBrowserWindow(app.GoogleQuick());
        var google = app.Google(session);
        google.Opened(app.Time.Now);
        var actions = Actions(app, session);

        google.SearchContested();
        Assert.False(actions.ReconnectCommand.CanExecute(null));

        google.WindowNotFound(); // The contest is over.
        Assert.True(actions.ReconnectCommand.CanExecute(null));
    }

    [Fact]
    public void InApp_OffersOpenInBrowser()
    {
        var app = new TestApp();
        app.Sessions.Open(app.GoogleQuick());
        var session = app.Sessions.Sessions[0];
        app.Google(session).Enter(SessionState.Connected, app.Time.Now);

        var actions = Actions(app, session);

        Assert.True(actions.IsInApp);
        Assert.False(actions.IsBrowserWindow);
        Assert.Equal("Google 원격", actions.KindText);
        Assert.Equal("다시 연결", actions.ReconnectText);
        Assert.Equal("연결 끊기", actions.DisconnectText);
        Assert.True(actions.OpenInBrowserCommand.CanExecute(null));
        Assert.False(actions.ReopenInAppCommand.CanExecute(null));
        Assert.True(actions.DisconnectCommand.CanExecute(null));
        Assert.False(actions.BringToFrontCommand.CanExecute(null));
        Assert.False(actions.SendCtrlAltDelCommand.CanExecute(null));
        Assert.False(actions.FullScreenCommand.CanExecute(null));
    }

    [Fact]
    public void Rdp_KeepsItsRowsAndHasNoGoogleActions()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick());
        var session = app.Sessions.Sessions[0];
        app.Rdp(session).BecomeConnected(app.Time.Now);

        var actions = Actions(app, session);

        Assert.False(actions.IsGoogleRemote);
        Assert.Equal("다시 연결", actions.ReconnectText);
        Assert.Equal("연결 끊기", actions.DisconnectText);
        Assert.True(actions.SendCtrlAltDelCommand.CanExecute(null));
        Assert.True(actions.FullScreenCommand.CanExecute(null));
        Assert.False(actions.BringToFrontCommand.CanExecute(null));
        Assert.False(actions.OpenInBrowserCommand.CanExecute(null));
        Assert.False(actions.ReopenInAppCommand.CanExecute(null));
        Assert.Equal(Strings.SessionInfo_NoValue, actions.KindText);
    }

    private static SessionActionsViewModel Actions(TestApp app, SessionViewModel session)
    {
        var actions = new SessionActionsViewModel(app.Sessions, app.CatalogService);
        actions.Initialize(session);
        return actions;
    }
}
