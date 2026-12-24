using RemoteView.App.GoogleRemote;
using RemoteView.App.Services;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// GR-02/03, D12, SS-02, GR.md §9 (2026-12-21, "항상 앱 안"): the workspace with Google Remote sessions — every connection
/// opens in the app (whatever way it was stored with), the emergency browser window only through [브라우저로 열기] and back
/// with [앱 안에서 다시 열기], opening a saved connection again (its tab, and its browser window to the front), settings
/// changes that count, the RDP-only actions, the components modal, and closing them all at exit.
/// </summary>
public sealed class SessionWorkspaceGoogleRemoteTests
{
    [Fact]
    public void Open_GoogleRemote_UsesTheGoogleFactory_InTheApp()
    {
        var app = new TestApp();

        app.Sessions.Open(app.GoogleQuick());
        app.Sessions.Open(app.Quick());

        var google = Assert.Single(app.GoogleFactory.Created);
        Assert.Single(app.Factory.Created);
        var session = app.Sessions.Sessions[0];
        Assert.Same(google, session.Session);
        Assert.True(session.IsGoogleRemote);
        Assert.False(session.IsExternal);
        Assert.Equal(GoogleRemoteLaunch.InApp, google.Launch);
        Assert.Equal("Google 원격 · 0001abcd", session.Title);
        Assert.Equal(ConnectionProtocol.GoogleRemote, google.Connection.Protocol);
        Assert.False(app.Sessions.Sessions[1].IsGoogleRemote);
        Assert.Contains(app.WorkspaceLog.Entries, entry => entry.Message.EndsWith("(quick connection, GoogleRemote)", StringComparison.Ordinal));
    }

    /// <summary>
    /// The reported fault (2026-12-21, '서버1(구글)'): a connection an older build stored as a browser window
    /// (<c>"launch": "browser"</c>) opens in the app — no outside browser starts — and the stored value is left as it is
    /// (no migration).
    /// </summary>
    [Fact]
    public void SavedAsBrowser_OpensInTheApp()
    {
        var app = new TestApp();
        var node = app.AddGoogle("서버1(구글)", launch: GoogleRemoteLaunch.Browser);

        app.Sessions.Open(app.Catalog.Resolve(node.Id));

        var session = Assert.Single(app.Sessions.Sessions);
        var google = Assert.Single(app.GoogleFactory.Created);
        Assert.Equal(GoogleRemoteLaunch.InApp, google.Launch);
        Assert.Empty(app.GoogleFactory.BrowserWindows);
        Assert.False(session.IsExternal);
        Assert.True(app.Sessions.HasInAppSessions);
        Assert.Equal(GoogleRemoteLaunch.Browser, ((ConnectionNode)app.Catalog.Find(node.Id)!).GoogleRemote!.Launch);
        Assert.Equal(0, app.Store.SaveCount);
    }

    /// <summary>GR-05 through the real workspace: quick connect's device link and its device list open in the app.</summary>
    [Fact]
    public async Task QuickConnect_DeviceLinkAndDeviceList_OpenInTheApp()
    {
        var app = new TestApp();
        app.SettingsStore.Stored = new AppSettings { GoogleRemoteDefaultLaunch = GoogleRemoteLaunch.Browser }; // An older build's default: not read.
        app.Settings.Load();

        var quick = new QuickConnectViewModel(app.CatalogService, app.Sessions, app.Clipboard, app.Dialogs) { Address = TestApp.DeviceLink() };
        await quick.PrimaryCommand.ExecuteAsync(null);
        new QuickConnectViewModel(app.CatalogService, app.Sessions, app.Clipboard, app.Dialogs).OpenDeviceListCommand.Execute(null);

        Assert.Equal(2, app.GoogleFactory.Created.Count);
        Assert.All(app.GoogleFactory.Created, created => Assert.Equal(GoogleRemoteLaunch.InApp, created.Launch));
        Assert.All(app.Sessions.Sessions, session => Assert.False(session.IsExternal));
        Assert.Equal(["Google 원격 · 0001abcd", "Google 원격"], app.Sessions.Sessions.Select(session => session.Title));
    }

    [Fact]
    public void OpenAgain_RevealsTheTabAndBringsTheWindowToFront()
    {
        var app = new TestApp();
        var node = app.AddGoogle("집 PC");
        var session = app.OpenBrowserWindow(app.Catalog.Resolve(node.Id));
        var google = app.Google(session);
        google.Opened(app.Time.Now);
        google.WindowFound();
        app.Sessions.Open(app.Quick());
        Assert.NotSame(session, app.Sessions.ActiveSession);

        app.Sessions.Open(app.Catalog.Resolve(node.Id));

        Assert.Equal(2, app.GoogleFactory.Created.Count); // The in-app session and its browser window: nothing new.
        Assert.Same(session, app.Sessions.ActiveSession);
        Assert.Equal(["BringToFront"], google.Calls.Where(call => call == "BringToFront"));
        Assert.Equal(node.Id, app.Settings.Current.RecentConnectionIds[0]);
    }

    /// <summary>
    /// Review fix n2: a batch connect's turn for a connection that is open already shows its tab but never pulls its
    /// browser window over what the user does meanwhile; opening it directly still does.
    /// </summary>
    [Fact]
    public void BatchTurn_OfAnOpenConnection_ShowsTheTabWithoutBringingTheWindowToFront()
    {
        var app = TestApp.WithSample();
        var node = app.AddGoogle("집 PC");
        var session = app.OpenBrowserWindow(app.Catalog.Resolve(node.Id));
        var google = app.Google(session);
        google.Opened(app.Time.Now);
        google.WindowFound();
        app.Sessions.Open(app.Quick());
        Assert.NotSame(session, app.Sessions.ActiveSession);

        app.Sessions.OpenSequentially([TestApp.Web01, node.Id]);
        app.Time.Advance(SessionWorkspace.BatchConnectInterval);

        Assert.Same(session, app.Sessions.ActiveSession); // Its turn showed the tab (no new session, no wait).
        Assert.Equal(2, app.GoogleFactory.Created.Count);
        Assert.DoesNotContain("BringToFront", google.Calls);

        app.Sessions.Open(app.Catalog.Resolve(node.Id)); // The user asks for it: the window comes to the front.
        Assert.Equal(["BringToFront"], google.Calls.Where(call => call == "BringToFront"));
    }

    /// <summary>Not tracked (or in the app): the tab is shown, no window is touched.</summary>
    [Fact]
    public void OpenAgain_WithoutATrackedWindow_OnlyShowsTheTab()
    {
        var app = new TestApp();
        var node = app.AddGoogle("집 PC");
        var session = app.OpenBrowserWindow(app.Catalog.Resolve(node.Id));
        var google = app.Google(session);
        google.Opened(app.Time.Now);
        google.WindowNotFound();

        app.Sessions.Open(app.Catalog.Resolve(node.Id));

        Assert.DoesNotContain("BringToFront", google.Calls);
        Assert.Equal(2, app.GoogleFactory.Created.Count);

        // An in-app session opened again only shows its tab too.
        var inAppNode = app.AddGoogle("사무실 PC", "rv-test-device-0003ijkl");
        app.Sessions.Open(app.Catalog.Resolve(inAppNode.Id));
        var inApp = app.Google(app.Sessions.Sessions[^1]);
        app.Sessions.Open(app.Catalog.Resolve(inAppNode.Id));
        Assert.DoesNotContain("BringToFront", inApp.Calls);
        Assert.Equal(3, app.GoogleFactory.Created.Count);
    }

    [Fact]
    public async Task CloseAll_ClosesGoogleRemoteSessions()
    {
        var app = new TestApp();
        app.Sessions.Open(app.GoogleQuick());
        app.Sessions.Open(app.Quick());
        var google = app.GoogleFactory.Created[0];
        var shell = app.CreateShell();

        Assert.True(await shell.ConfirmExitAsync());

        // Both kinds count in the exit question and both are closed in the documented order.
        Assert.Contains("2", Assert.Single(app.Dialogs.Confirms).Message, StringComparison.Ordinal);
        Assert.Empty(app.Sessions.Sessions);
        Assert.Equal(["CloseAsync", "Dispose"], google.Calls.Where(call => call is "CloseAsync" or "Dispose"));
        Assert.Contains(google.Id, app.Views.Released);
    }

    /// <summary>D15: Ctrl+Alt+Del and full screen are RDP features; the sidebar's full screen is dimmed for Google Remote.</summary>
    [Fact]
    public async Task RdpOnlyActions_AreNotOfferedForGoogleRemote()
    {
        var app = new TestApp();
        app.Sessions.Open(app.GoogleQuick());
        var session = app.Sessions.Sessions[0];
        var google = app.Google(session);
        google.Enter(SessionState.Connected, app.Time.Now);
        var shell = app.CreateShell();

        Assert.True(session.IsConnected);
        Assert.False(app.Sessions.CanToggleFullScreen);
        Assert.False(shell.ToggleFullScreenCommand.CanExecute(null));

        app.Sessions.ToggleFullScreen();
        await app.Sessions.RunAsync(session, SessionAction.SendCtrlAltDel);
        await app.Sessions.RunAsync(session, SessionAction.FullScreen);

        Assert.Equal(SessionState.Connected, session.State); // Nothing reached the session (it has no such members).

        // An RDP session still can.
        app.Sessions.Open(app.Quick());
        var rdp = app.Rdp(app.Sessions.Sessions[1]);
        rdp.BecomeConnected(app.Time.Now);
        Assert.True(app.Sessions.CanToggleFullScreen);
        app.Sessions.ToggleFullScreen();
        Assert.Contains("SetFullScreen(True)", rdp.Calls);
    }

    [Fact]
    public async Task RunAsync_BringToFront_BringsTheBrowserWindowToTheFront()
    {
        var app = new TestApp();
        var session = app.OpenBrowserWindow(app.GoogleQuick());
        var google = app.Google(session);
        google.Opened(app.Time.Now);
        google.WindowFound();

        await app.Sessions.RunAsync(session, SessionAction.BringToFront);
        await app.Sessions.RunAsync(session, SessionAction.Disconnect);

        Assert.Equal(["BringToFront", "Disconnect"], google.Calls.Where(call => call is "BringToFront" or "Disconnect"));
    }

    /// <summary>A Google Remote connection inherits no RDP setting: a folder's RDP change never asks it to reconnect.</summary>
    [Fact]
    public void FolderRdpSettingsChange_DoesNotMarkGoogleRemoteSessions()
    {
        var app = TestApp.WithSample();
        var node = app.AddGoogle("집 PC", parentId: TestApp.Operations);
        app.Sessions.Open(app.Catalog.Resolve(node.Id));
        var session = app.Sessions.Sessions[0];
        var folder = (FolderNode)app.Catalog.Find(TestApp.Operations)!;

        app.Catalog.Update(folder with { Settings = folder.Settings with { Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1024, Height = 768 } } });
        app.Catalog.Update(node with { Name = "집 PC 2" });

        Assert.False(session.HasNewSettings);
        Assert.Equal("집 PC 2", session.Title);
    }

    /// <summary>The device link is the setting that counts: a new one marks the session, and [다시 연결] opens it in its place.</summary>
    [Fact]
    public void OwnSettingsChange_MarksTheSessionAndReconnectOpensTheNewOne()
    {
        var app = new TestApp();
        var node = app.AddGoogle("집 PC");
        app.Sessions.Open(app.Catalog.Resolve(node.Id));
        var session = app.Sessions.Sessions[0];

        app.Catalog.Update(node with { GoogleRemote = node.GoogleRemote! with { DeviceUrl = TestApp.DeviceLink("rv-test-device-7777ijkl") } });

        Assert.True(session.HasNewSettings);
        app.Sessions.Reconnect(session);

        Assert.Equal(2, app.GoogleFactory.Created.Count);
        var replacement = Assert.Single(app.Sessions.Sessions);
        Assert.NotSame(session, replacement);
        Assert.Equal(app.Catalog.Resolve(node.Id).GoogleRemote, replacement.Connection.GoogleRemote);
        Assert.False(replacement.IsExternal);
        Assert.False(replacement.HasNewSettings);
        Assert.True(app.GoogleFactory.Created[0].IsDisposed);
    }

    /// <summary>
    /// GR.md §9: the stored way of opening is no setting any more — changing it (an older "browser" saved again as
    /// "inApp") does not mark an open session, because it opens the same way (in the app).
    /// </summary>
    [Fact]
    public void StoredLaunchChange_DoesNotMarkTheSession()
    {
        var app = new TestApp();
        var node = app.AddGoogle("집 PC", launch: GoogleRemoteLaunch.Browser);
        app.Sessions.Open(app.Catalog.Resolve(node.Id));
        var session = app.Sessions.Sessions[0];

        app.Catalog.Update(node with { GoogleRemote = node.GoogleRemote! with { Launch = GoogleRemoteLaunch.InApp } });

        Assert.False(session.HasNewSettings);
        app.Sessions.Reconnect(session);
        Assert.Single(app.GoogleFactory.Created);
        Assert.Contains("Reconnect", app.Google(session).Calls);
    }

    /// <summary>
    /// GR-03 D7: "브라우저로 열기" — the emergency way, from the session actions only (review fix n4 of 2026-12-21: no status
    /// screen offers it) — opens the tab in a browser window this time only, in the same tab position; the saved connection
    /// does not change.
    /// </summary>
    [Fact]
    public async Task OpenInBrowser_ReplacesTheTabWithABrowserSessionThisTimeOnly()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        var node = app.AddGoogle("집 PC");
        app.Sessions.Open(app.Catalog.Resolve(node.Id));
        app.Sessions.Open(app.Quick("b.invalid"));
        var session = app.Sessions.Sessions[1];
        app.Google(session).Fail(GoogleRemoteProblem.SignInBlocked);
        var pane = app.Sessions.Panes[0];

        await app.Sessions.RunAsync(session, SessionAction.OpenInBrowser);

        var replacement = Assert.Single(app.GoogleFactory.BrowserWindows);
        Assert.Equal(node.GoogleRemote!.DeviceUrl, replacement.Connection.GoogleRemote!.DeviceUrl);
        var tab = pane.Sessions[1];
        Assert.Same(replacement, tab.Session);
        Assert.True(tab.IsExternal);
        Assert.Equal("집 PC", tab.Title);
        Assert.Equal(node.Id, tab.ConnectionId);
        Assert.False(tab.HasNewSettings); // The same device as saved: [다시 열기] reopens this browser window.
        Assert.True(app.GoogleFactory.Created[0].IsDisposed);
        Assert.Equal(node, app.Catalog.Find(node.Id));
        Assert.Contains(app.WorkspaceLog.Entries, entry => entry.Message.Contains("opening in a browser window this time", StringComparison.Ordinal));
    }

    [Fact]
    public void OpenInBrowser_KeepsTheDeviceTheSessionShows()
    {
        var app = new TestApp();
        app.Sessions.Open(app.GoogleQuick(deviceId: null));
        var session = app.Sessions.Sessions[0];
        var google = app.Google(session);
        google.ShowDevice(TestApp.DeviceLink("rv-test-device-5555mnop"));
        google.Fail(GoogleRemoteProblem.WebViewFailed);

        app.Sessions.OpenInBrowser(session);

        var replacement = app.GoogleFactory.Created[1];
        Assert.Equal(GoogleRemoteLaunch.Browser, replacement.Launch);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-5555mnop"), replacement.Connection.GoogleRemote!.DeviceUrl);
        Assert.False(app.Sessions.Sessions.Single().HasNewSettings); // A quick connection has no saved settings.
    }

    /// <summary>A browser window session has nothing to open "in a browser": the call changes nothing.</summary>
    [Fact]
    public void OpenInBrowser_BrowserWindowSession_DoesNothing()
    {
        var app = new TestApp();
        var session = app.OpenBrowserWindow(app.GoogleQuick());

        app.Sessions.OpenInBrowser(session);

        Assert.Equal(2, app.GoogleFactory.Created.Count);
        Assert.Same(session, app.Sessions.Sessions.Single());
    }

    /// <summary>
    /// GR.md §9: [앱 안에서 다시 열기] turns the emergency browser window back into an in-app session in the same tab
    /// position — for the device that tab opened — and closes the browser window session like a closed tab (its
    /// CloseAsync, which asks only the tracked window to close).
    /// </summary>
    [Fact]
    public void ReopenInApp_ReplacesTheBrowserWindowSessionWithAnInAppOne()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        var node = app.AddGoogle("집 PC", deviceId: null);
        app.Sessions.Open(app.Catalog.Resolve(node.Id));
        var inApp = app.Google(app.Sessions.Sessions[1]);
        inApp.ShowDevice(TestApp.DeviceLink("rv-test-device-5555mnop"));
        app.Sessions.OpenInBrowser(app.Sessions.Sessions[1]);
        app.Sessions.Open(app.Quick("b.invalid"));
        var pane = app.Sessions.Panes[0];
        var browserTab = pane.Sessions[1];
        var browser = app.Google(browserTab);
        browser.Opened(app.Time.Now);
        browser.WindowFound();
        Assert.False(browserTab.HasNewSettings); // Review fix m3: the saved one opens the device list, where any device is fine.

        browserTab.ReopenInAppCommand.Execute(null);

        var replacement = app.GoogleFactory.Created[^1];
        Assert.Equal(GoogleRemoteLaunch.InApp, replacement.Launch);
        Assert.Equal(3, app.GoogleFactory.Created.Count);
        var tab = pane.Sessions[1];
        Assert.Same(replacement, tab.Session);
        Assert.False(tab.IsExternal);
        Assert.Equal("집 PC", tab.Title);
        Assert.Equal(node.Id, tab.ConnectionId);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-5555mnop"), replacement.Connection.GoogleRemote!.DeviceUrl);
        Assert.False(tab.HasNewSettings); // The tab's device: [다시 연결] reconnects to it (LinklessSavedConnection_…).
        Assert.Equal(["CloseAsync", "Dispose"], browser.Calls.Where(call => call is "CloseAsync" or "Dispose"));
        Assert.DoesNotContain(browserTab, app.Sessions.Sessions);
        Assert.True(app.Sessions.HasInAppSessions);
        Assert.Contains(app.WorkspaceLog.Entries, entry => entry.Message.Contains("reopening in the app", StringComparison.Ordinal));

        // Through the session actions too (sidebar → modal, rule 8).
        app.Sessions.OpenInBrowser(tab);
        var again = pane.Sessions[1];
        Assert.True(again.IsExternal);
        _ = app.Sessions.RunAsync(again, SessionAction.ReopenInApp);
        Assert.False(pane.Sessions[1].IsExternal);
        Assert.Equal(5, app.GoogleFactory.Created.Count);
    }

    /// <summary>
    /// The saved connection changed while the browser window was open: back in the app the tab keeps its device (like
    /// [브라우저로 열기] did) and says the saved settings differ — its [다시 연결] then opens the saved one.
    /// </summary>
    [Fact]
    public void ReopenInApp_SavedSettingsChanged_KeepsTheTabsDevice_AndReconnectOpensTheSavedOne()
    {
        var app = new TestApp();
        var node = app.AddGoogle("집 PC");
        var browserTab = app.OpenBrowserWindow(app.Catalog.Resolve(node.Id));
        app.Catalog.Update(node with { GoogleRemote = node.GoogleRemote! with { DeviceUrl = TestApp.DeviceLink("rv-test-device-7777ijkl") } });
        Assert.True(browserTab.HasNewSettings);

        app.Sessions.ReopenInApp(browserTab);

        var tab = app.Sessions.Sessions.Single();
        Assert.False(tab.IsExternal);
        Assert.Equal(node.GoogleRemote!.DeviceUrl, tab.Connection.GoogleRemote!.DeviceUrl);
        Assert.True(tab.HasNewSettings);

        app.Sessions.Reconnect(tab);
        var reopened = app.Sessions.Sessions.Single();
        Assert.False(reopened.IsExternal);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-7777ijkl"), reopened.Connection.GoogleRemote!.DeviceUrl);
        Assert.False(reopened.HasNewSettings);
    }

    /// <summary>An in-app session (or an RDP one) has nothing to reopen in the app: the call changes nothing.</summary>
    [Fact]
    public void ReopenInApp_InAppOrRdpSession_DoesNothing()
    {
        var app = new TestApp();
        app.Sessions.Open(app.GoogleQuick());
        app.Sessions.Open(app.Quick());

        app.Sessions.ReopenInApp(app.Sessions.Sessions[0]);
        app.Sessions.ReopenInApp(app.Sessions.Sessions[1]);

        Assert.Single(app.GoogleFactory.Created);
        Assert.Single(app.Factory.Created);
        Assert.Equal(2, app.Sessions.Sessions.Count);
    }

    /// <summary>
    /// Review fix n1 of 2026-12-21: the emergency browser window was this time only — the browser window session's
    /// [다시 열기] with new saved settings opens the new settings in the app. With the same settings [다시 열기] opens the
    /// browser window again (in place).
    /// </summary>
    [Fact]
    public void Reconnect_BrowserWindowWithNewSettings_OpensInTheApp()
    {
        var app = new TestApp();
        var node = app.AddGoogle("집 PC");
        var browserTab = app.OpenBrowserWindow(app.Catalog.Resolve(node.Id));
        var browser = app.Google(browserTab);
        browser.Opened(app.Time.Now);
        browser.WindowClosed();

        browserTab.ReconnectCommand.Execute(null); // The same settings: the browser window again.
        Assert.Contains("Reconnect", browser.Calls);
        Assert.Same(browserTab, app.Sessions.Sessions.Single());

        browser.WindowClosed();
        app.Catalog.Update(node with { GoogleRemote = node.GoogleRemote! with { DeviceUrl = TestApp.DeviceLink("rv-test-device-7777ijkl") } });
        Assert.True(browserTab.HasNewSettings);

        browserTab.ReconnectCommand.Execute(null);

        var tab = app.Sessions.Sessions.Single();
        Assert.False(tab.IsExternal);
        Assert.Equal(GoogleRemoteLaunch.InApp, app.Google(tab).Launch);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-7777ijkl"), tab.Connection.GoogleRemote!.DeviceUrl);
        Assert.Equal(node.Id, tab.ConnectionId);
        Assert.False(tab.HasNewSettings);
        Assert.Single(app.GoogleFactory.BrowserWindows); // Review fix n2: only '브라우저로 열기' made one.
        Assert.Contains(app.WorkspaceLog.Entries, entry => entry.Message.Contains("the connection settings changed (back in the app)", StringComparison.Ordinal));
    }

    /// <summary>
    /// Review fix n1: an emergency browser window that failed (no browser), edited and saved from its error screen,
    /// reconnects with the new settings in the app — not in a new browser window.
    /// </summary>
    [Fact]
    public async Task EditSave_BrowserWindowInError_ReconnectsInTheApp()
    {
        var app = new TestApp();
        app.UseRealModals();
        app.Dialogs.OnShowAsync = async (viewModel, _) =>
        {
            var editor = Assert.IsType<ConnectionEditorViewModel>(viewModel);
            editor.DeviceUrlText = TestApp.DeviceLink("rv-test-device-7777ijkl");
            await editor.PrimaryCommand.ExecuteAsync(null);
            return editor.Result;
        };
        var node = app.AddGoogle("집 PC");
        var browserTab = app.OpenBrowserWindow(app.Catalog.Resolve(node.Id));
        app.Google(browserTab).Fail(GoogleRemoteProblem.BrowserMissing);

        await app.Sessions.EditAsync(browserTab);

        var tab = app.Sessions.Sessions.Single();
        Assert.NotSame(browserTab, tab);
        Assert.False(tab.IsExternal);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-7777ijkl"), tab.Connection.GoogleRemote!.DeviceUrl);
        Assert.Equal("집 PC", tab.Title);
        Assert.Single(app.GoogleFactory.BrowserWindows);
    }

    /// <summary>
    /// GR.md §9 with the real browser window session: [앱 안에서 다시 열기] asks the browser window it tracks to close — the
    /// same as closing the tab — and a window it never tracked stays as it is.
    /// </summary>
    [Fact]
    public void ReopenInApp_ClosesOnlyTheTrackedWindow()
    {
        var app = new TestApp();
        var windows = new FakeExternalWindows();
        var probe = new FakeComponentProbe();
        var searches = new BrowserWindowSearches();
        var time = app.Time;
        var factory = new GoogleRemoteSessionFactory(
            probe, windows, searches, time, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, new ImmediateSynchronizationContext(),
            _ => new FakeWebViewControl(), () => "159.0.4402.55", new FakeSystemLauncher());
        var workspace = new SessionWorkspace(
            app.Factory, factory, app.Settings, app.Dialogs, app.CatalogService, app.Views, app.Focus, app.Tailscale, app.Launcher, app.Clipboard, time, app.WorkspaceLog, new ImmediateSynchronizationContext());

        // Tracked: the window appears with the start and is found.
        windows.OnStart = () => windows.Show("chrome.exe", 0x1001);
        workspace.Open(app.GoogleQuick());
        workspace.OpenInBrowser(workspace.Sessions.Single());
        var tracked = workspace.Sessions.Single();
        Assert.IsType<ExternalBrowserSession>(tracked.Session);
        tracked.Start();
        time.Advance(ExternalBrowserSession.FindInterval);
        Assert.True(tracked.GoogleRemote!.CanBringToFront);

        workspace.ReopenInApp(tracked);

        Assert.Equal([(nint)0x1001], windows.CloseRequests);
        Assert.False(windows.IsOpen(0x1001));
        Assert.IsType<WebViewSession>(workspace.Sessions.Single().Session);

        // Not tracked (no new window): nothing is closed.
        time.Advance(ExternalBrowserSession.FindTimeout);
        windows.OnStart = null;
        workspace.OpenInBrowser(workspace.Sessions.Single());
        var untracked = workspace.Sessions.Single();
        Assert.IsType<ExternalBrowserSession>(untracked.Session);
        untracked.Start();
        time.Advance(ExternalBrowserSession.FindTimeout);
        Assert.False(untracked.GoogleRemote!.CanBringToFront);

        workspace.ReopenInApp(untracked);

        Assert.Equal([(nint)0x1001], windows.CloseRequests);
        Assert.IsType<WebViewSession>(workspace.Sessions.Single().Session);
    }

    /// <summary>GR-04: "연결 저장" hands the editor the device the session shows now.</summary>
    [Fact]
    public void SaveConnection_PrefillsTheDeviceTheSessionShows()
    {
        var app = new TestApp();
        app.Sessions.Open(app.GoogleQuick(deviceId: null));
        app.Sessions.Open(app.Quick());
        var google = app.Sessions.Sessions[0];
        var rdp = app.Sessions.Sessions[1];

        Assert.Null(SessionWorkspace.ConnectionToSave(google).GoogleRemote!.DeviceUrl);
        app.Google(google).ShowDevice(TestApp.DeviceLink("rv-test-device-3333qrst"));

        var connection = SessionWorkspace.ConnectionToSave(google);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-3333qrst"), connection.GoogleRemote!.DeviceUrl);
        Assert.Same(rdp.Connection, SessionWorkspace.ConnectionToSave(rdp));
    }

    [Fact]
    public async Task ShowComponents_OpensTheComponentsModalOverTheSessionsWindow()
    {
        var app = new TestApp();
        app.Sessions.Open(app.GoogleQuick());
        app.Sessions.Open(app.GoogleQuick("rv-test-device-0002efgh"));
        var main = app.Sessions.Sessions[0];
        var detached = app.Sessions.Sessions[1];
        app.Sessions.DetachSession(detached);

        await app.Sessions.ShowComponentsAsync(main);
        await app.Sessions.ShowComponentsAsync(detached);

        Assert.Equal([typeof(ComponentsViewModel), typeof(ComponentsViewModel)], app.Dialogs.Requested);
        Assert.Equal(DialogOwner.Main, app.Dialogs.Owners[0].Owner);
        Assert.Equal(app.Sessions.OwnerOf(detached), app.Dialogs.Owners[1].Owner);
        Assert.NotEqual(DialogOwner.Main, app.Dialogs.Owners[1].Owner);
    }

    /// <summary>
    /// A browser window (A) never asks for the keyboard focus itself (no Ready: its outside window keeps its own); an
    /// in-app session (B) follows the RDP rules. The one request a browser window's tab sees is the replaced tab's (review
    /// fix n8): its placeholder's own first button, once — inside the app, which never takes the activation.
    /// </summary>
    [Fact]
    public void Ready_OnlyForInAppSessions()
    {
        var app = new TestApp();
        var focusRequests = 0;
        app.Sessions.FocusRequested += (_, _) => focusRequests++;
        var browser = app.Google(app.OpenBrowserWindow(app.GoogleQuick()));
        focusRequests = 0;

        browser.Opened(app.Time.Now);
        Assert.Equal(1, focusRequests); // n8: the tab the user was in shows its placeholder.
        focusRequests = 0;
        browser.WindowFound();
        browser.WindowClosed();
        browser.Opened(app.Time.Now); // [다시 열기] in place.
        Assert.Equal(0, focusRequests);

        app.Sessions.Open(app.GoogleQuick("rv-test-device-0002efgh"));
        focusRequests = 0;
        app.Google(app.Sessions.Sessions[1]).Enter(SessionState.LoggingOn);
        Assert.Equal(1, focusRequests);
    }

    /// <summary>GR-07: the settings know whether an in-app session is open (closing ones too) — RDP and browser windows do not count.</summary>
    [Fact]
    public async Task HasInAppSessions_FollowsTheInAppSessions()
    {
        var app = new TestApp();
        var changes = 0;
        app.Sessions.SessionsChanged += (_, _) => changes++;
        app.Sessions.Open(app.Quick());
        app.OpenBrowserWindow(app.GoogleQuick());
        Assert.False(app.Sessions.HasInAppSessions);

        app.Sessions.Open(app.GoogleQuick("rv-test-device-0002efgh"));
        Assert.True(app.Sessions.HasInAppSessions);
        Assert.True(changes > 0);

        var inApp = app.Sessions.Sessions.Single(session => session is { IsGoogleRemote: true, IsExternal: false });
        await app.Sessions.CloseAsync(inApp);
        Assert.False(app.Sessions.HasInAppSessions);
        Assert.True(app.Sessions.HasSessions);
    }

    /// <summary>
    /// The in-app browser ended for good (its browser process, or WPF shut the control down): [다시 연결] starts a new session
    /// in the same tab position — with the saved connection's settings — instead of reopening the dead control.
    /// </summary>
    [Fact]
    public void Reconnect_InAppSessionThatNeedsANewSession_StartsANewOneInItsPlace()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        var node = app.AddGoogle("집 PC");
        app.Sessions.Open(app.Catalog.Resolve(node.Id));
        app.Sessions.Open(app.Quick("b.invalid"));
        var session = app.Sessions.Sessions[1];
        var broken = app.Google(session);
        broken.Fail(GoogleRemoteProblem.WebViewFailed);
        broken.NeedsNewSession = true;
        var pane = app.Sessions.Panes[0];

        session.ReconnectCommand.Execute(null);

        Assert.Equal(2, app.GoogleFactory.Created.Count);
        Assert.True(broken.IsDisposed);
        Assert.DoesNotContain("Reconnect", broken.Calls);
        var replacement = app.GoogleFactory.Created[1];
        Assert.Same(replacement, pane.Sessions[1].Session);
        Assert.Equal("집 PC", pane.Sessions[1].Title);
        Assert.Equal(node.Id, pane.Sessions[1].ConnectionId);
        Assert.Equal(GoogleRemoteLaunch.InApp, replacement.Launch);
        Assert.Contains(app.WorkspaceLog.Entries, entry => entry.Message.Contains("cannot be used again", StringComparison.Ordinal));

        // A session whose control is fine reconnects in place.
        app.Google(pane.Sessions[1]).Fail(GoogleRemoteProblem.NavigationFailed);
        pane.Sessions[1].ReconnectCommand.Execute(null);
        Assert.Equal(2, app.GoogleFactory.Created.Count);
        Assert.Contains("Reconnect", replacement.Calls);
    }

    /// <summary>
    /// Re-review fix N3 of 2026-12-24 (docs/plans/GR.md §9.6 m3): the in-app browser of a tab whose connection has no device
    /// link of its own — a saved connection for the device list, or quick connect's device list — ended for good: [다시 연결]
    /// opens the device the tab showed, not the device list again. A link of its own still wins over a device the tab moved
    /// to, and a tab at the device list goes back there.
    /// </summary>
    [Fact]
    public void Reconnect_InAppBrowserEnded_WithoutALinkOfItsOwn_KeepsTheTabsDevice()
    {
        var app = new TestApp();
        var shown = TestApp.DeviceLink("rv-test-device-5555mnop");
        var linkless = app.AddGoogle("장치 목록 PC", deviceId: null);
        var linked = app.AddGoogle("집 PC", "rv-test-device-0002efgh");

        // Opens the connection, goes to a device (or stays at the device list), loses the browser and reconnects.
        SessionViewModel Renew(ResolvedConnection connection, string? device)
        {
            app.Sessions.Open(connection);
            var tab = app.Sessions.Sessions[^1];
            var google = app.Google(tab);
            google.ShowDevice(device);
            google.Fail(GoogleRemoteProblem.WebViewFailed);
            google.NeedsNewSession = true;
            tab.ReconnectCommand.Execute(null);
            var renewed = app.Sessions.Sessions[^1];
            Assert.NotSame(tab, renewed);
            Assert.True(google.IsDisposed);
            Assert.Equal(GoogleRemoteLaunch.InApp, app.Google(renewed).Launch);
            return renewed;
        }

        var saved = Renew(app.Catalog.Resolve(linkless.Id), shown);
        Assert.Equal(shown, saved.Connection.GoogleRemote!.DeviceUrl);
        Assert.Equal(linkless.Id, saved.ConnectionId);
        Assert.Equal("장치 목록 PC", saved.Title);
        Assert.False(saved.HasNewSettings); // The saved one opens the device list, where any device is fine (m3).
        Assert.Null(((ConnectionNode)app.Catalog.Find(linkless.Id)!).GoogleRemote!.DeviceUrl); // The connection itself stays.

        var quick = Renew(app.GoogleQuick(deviceId: null), shown);
        Assert.Equal(shown, quick.Connection.GoogleRemote!.DeviceUrl);
        Assert.True(quick.IsQuickConnection);

        var own = Renew(app.Catalog.Resolve(linked.Id), shown);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-0002efgh"), own.Connection.GoogleRemote!.DeviceUrl);
        var quickOwn = Renew(app.GoogleQuick("rv-test-device-0003ijkl"), shown);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-0003ijkl"), quickOwn.Connection.GoogleRemote!.DeviceUrl);

        Assert.Null(Renew(app.GoogleQuick(deviceId: null), device: null).Connection.GoogleRemote!.DeviceUrl);
    }

    /// <summary>
    /// Review fix M1 of 2026-12-21 (the reported scenario): a quick session saved as "집 PC" keeps that connection and its
    /// title through '브라우저로 열기' and [앱 안에서 다시 열기] — it does not go back to a quick session (no '연결 저장'
    /// again), and opening "집 PC" from the list shows this tab: no second session of the same device (SS-02 — Chrome
    /// Remote Desktop takes one client per device, the other one would be cut off).
    /// </summary>
    [Fact]
    public async Task SavedQuickSession_BrowserWindowAndBack_KeepsItsConnectionAndTitle()
    {
        var app = new TestApp();
        app.UseRealModals();
        app.Dialogs.OnShowAsync = async (viewModel, _) =>
        {
            var editor = Assert.IsType<ConnectionEditorViewModel>(viewModel);
            editor.Name = "집 PC";
            await editor.PrimaryCommand.ExecuteAsync(null);
            return editor.Result;
        };
        app.Sessions.Open(app.GoogleQuick());
        await app.Sessions.SaveConnectionAsync(app.Sessions.Sessions.Single());
        var id = Assert.IsType<Guid>(app.Sessions.Sessions.Single().ConnectionId);
        Assert.Equal("집 PC", app.Sessions.Sessions.Single().Title);

        app.Sessions.OpenInBrowser(app.Sessions.Sessions.Single());

        var browserTab = app.Sessions.Sessions.Single();
        Assert.True(browserTab.IsExternal);
        Assert.Equal(id, browserTab.ConnectionId);
        Assert.Equal(id, app.Google(browserTab).ConnectionId);
        Assert.Equal("집 PC", browserTab.Title);
        Assert.False(browserTab.HasNewSettings); // The device the editor saved.

        app.Sessions.ReopenInApp(browserTab);

        var tab = app.Sessions.Sessions.Single();
        Assert.False(tab.IsExternal);
        Assert.Equal(id, tab.ConnectionId);
        Assert.Equal(id, app.Google(tab).ConnectionId);
        Assert.Equal("집 PC", tab.Title);
        Assert.Equal("집 PC", tab.Connection.Name);
        Assert.False(tab.IsQuickConnection); // '연결 저장' is not offered again.
        Assert.False(tab.HasNewSettings);

        var created = app.GoogleFactory.Created.Count;
        app.Sessions.Open(app.Catalog.Resolve(id));

        Assert.Equal(created, app.GoogleFactory.Created.Count);
        Assert.Same(tab, app.Sessions.Sessions.Single());
        Assert.Same(tab, app.Sessions.ActiveSession);
    }

    /// <summary>Review fix M1: a name changed while the tab is open stays through both ways (not the name it was opened with).</summary>
    [Fact]
    public void RenamedConnection_BrowserWindowAndBack_KeepsTheNewName()
    {
        var app = new TestApp();
        var node = app.AddGoogle("집 PC");
        app.Sessions.Open(app.Catalog.Resolve(node.Id));
        app.Catalog.Update(node with { Name = "집 PC 2" });
        Assert.Equal("집 PC 2", app.Sessions.Sessions.Single().Title);

        app.Sessions.OpenInBrowser(app.Sessions.Sessions.Single());

        var browserTab = app.Sessions.Sessions.Single();
        Assert.Equal("집 PC 2", browserTab.Title);
        Assert.Equal("집 PC 2", browserTab.Connection.Name);
        Assert.False(browserTab.HasNewSettings); // A name is no setting.

        app.Catalog.Update((ConnectionNode)app.Catalog.Find(node.Id)! with { Name = "집 PC 3" }); // While in the browser window.
        Assert.Equal("집 PC 3", browserTab.Title);
        app.Sessions.ReopenInApp(browserTab);

        var tab = app.Sessions.Sessions.Single();
        Assert.Equal("집 PC 3", tab.Title);
        Assert.Equal("집 PC 3", tab.Connection.Name);
        Assert.Equal("집 PC 3", app.Google(tab).DisplayName);
        Assert.Equal(node.Id, tab.ConnectionId);
        Assert.False(tab.HasNewSettings);
    }

    /// <summary>
    /// Review fix M1: a connection deleted while its tab is open leaves a quick session — also through [앱 안에서 다시 열기],
    /// '브라우저로 열기' and the new session that replaces an in-app browser that ended for good: the deleted id never comes
    /// back. The tab keeps its name.
    /// </summary>
    [Fact]
    public void DeletedConnection_BrowserWindowAndBack_StaysAQuickSession()
    {
        var app = new TestApp();
        var node = app.AddGoogle("집 PC");
        app.Sessions.Open(app.Catalog.Resolve(node.Id));
        app.Sessions.OpenInBrowser(app.Sessions.Sessions.Single());
        var browserTab = app.Sessions.Sessions.Single();

        app.Catalog.Delete(node.Id);
        Assert.Null(browserTab.ConnectionId);
        app.Sessions.ReopenInApp(browserTab);

        var tab = app.Sessions.Sessions.Single();
        Assert.False(tab.IsExternal);
        Assert.Null(tab.ConnectionId);
        Assert.Null(app.Google(tab).ConnectionId);
        Assert.True(tab.IsQuickConnection);
        Assert.Equal("집 PC", tab.Title);
        Assert.False(tab.HasNewSettings);

        // A new session in place of an in-app browser that ended for good: a quick session too.
        app.Google(tab).Fail(GoogleRemoteProblem.WebViewFailed);
        app.Google(tab).NeedsNewSession = true;
        tab.ReconnectCommand.Execute(null);
        var renewed = app.Sessions.Sessions.Single();
        Assert.NotSame(tab, renewed);
        Assert.Null(renewed.ConnectionId);
        Assert.Null(app.Google(renewed).ConnectionId);
        Assert.Equal("집 PC", renewed.Title);

        // And '브라우저로 열기' again.
        app.Sessions.OpenInBrowser(renewed);
        Assert.Null(app.Sessions.Sessions.Single().ConnectionId);
        Assert.Equal("집 PC", app.Sessions.Sessions.Single().Title);
        Assert.Null(app.Catalog.Find(node.Id));
    }

    /// <summary>
    /// Review fix m3 of 2026-12-21: a saved connection without a device link opens the device list, where any device can
    /// be picked — a tab that went to a device and back through a browser window is not "changed", and its [다시 연결]
    /// reconnects to its device in place instead of starting a device list session. A link of its own counts again.
    /// </summary>
    [Fact]
    public void LinklessSavedConnection_BrowserWindowAndBack_ReconnectsToTheTabsDevice()
    {
        var app = new TestApp();
        var node = app.AddGoogle("집 PC", deviceId: null);
        app.Sessions.Open(app.Catalog.Resolve(node.Id));
        app.Google(app.Sessions.Sessions.Single()).ShowDevice(TestApp.DeviceLink("rv-test-device-5555mnop"));
        app.Sessions.OpenInBrowser(app.Sessions.Sessions.Single());
        Assert.False(app.Sessions.Sessions.Single().HasNewSettings);

        app.Sessions.ReopenInApp(app.Sessions.Sessions.Single());

        var tab = app.Sessions.Sessions.Single();
        Assert.False(tab.HasNewSettings);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-5555mnop"), tab.Connection.GoogleRemote!.DeviceUrl);
        var google = app.Google(tab);
        google.Fail(GoogleRemoteProblem.NavigationFailed);

        tab.ReconnectCommand.Execute(null);

        Assert.Same(tab, app.Sessions.Sessions.Single()); // In place: its own device (saved link → captured → device list).
        Assert.Contains("Reconnect", google.Calls);
        Assert.Equal(3, app.GoogleFactory.Created.Count);

        // The saved connection gets a link of its own: another device counts again — and losing it again does not.
        app.Catalog.Update(node with { GoogleRemote = node.GoogleRemote! with { DeviceUrl = TestApp.DeviceLink("rv-test-device-7777ijkl") } });
        Assert.True(tab.HasNewSettings);
        app.Catalog.Update(node with { GoogleRemote = node.GoogleRemote! with { DeviceUrl = null } });
        Assert.False(tab.HasNewSettings);
    }

    /// <summary>
    /// Review fix m1 of 2026-12-21: a device the in-app page asks for in a new window (a Ctrl+click or middle click in its
    /// device list) opens in a new tab in the app — never in a browser window — as a quick session named by its short id;
    /// asked for again, the tab that shows it is shown (one client per device). The log has the short id only, and a tab
    /// that is gone hands on nothing.
    /// </summary>
    [Fact]
    public async Task PageAsksForADeviceInANewWindow_OpensItInTheApp()
    {
        var app = new TestApp();
        app.Sessions.Open(app.GoogleQuick(deviceId: null));
        var list = app.Sessions.Sessions.Single();
        var page = app.Google(list);
        Assert.True(page.IsDeviceRequestFollowed);

        page.RequestDevice(TestApp.DeviceLink("rv-test-device-6666abcd"));

        Assert.Equal(2, app.Sessions.Sessions.Count);
        var opened = app.Sessions.Sessions[1];
        Assert.False(opened.IsExternal);
        Assert.True(opened.IsQuickConnection);
        Assert.Equal("Google 원격 · 6666abcd", opened.Title);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-6666abcd"), opened.Connection.GoogleRemote!.DeviceUrl);
        Assert.Equal(GoogleRemoteLaunch.InApp, app.Google(opened).Launch);
        Assert.Same(opened, app.Sessions.ActiveSession);
        Assert.Empty(app.GoogleFactory.BrowserWindows);

        app.Sessions.Activate(list);
        page.RequestDevice(TestApp.DeviceLink("rv-test-device-6666abcd"));

        Assert.Equal(2, app.Sessions.Sessions.Count);
        Assert.Same(opened, app.Sessions.ActiveSession);
        var log = string.Join('\n', app.WorkspaceLog.Entries.Select(entry => entry.Message));
        Assert.Contains("device …6666abcd in a new window", log, StringComparison.Ordinal);
        Assert.DoesNotContain("rv-test-device-6666abcd", log, StringComparison.Ordinal);
        Assert.DoesNotContain("/access/session/", log, StringComparison.Ordinal);

        await app.Sessions.CloseAsync(list);
        Assert.False(page.IsDeviceRequestFollowed); // Its tab is gone: nothing follows it any more.
    }

    /// <summary>
    /// Review fix m1: the device's saved connection opens (SS-02 — its tab when it is open, and it joins the recent list);
    /// a tab that shows the device already — also a quick one — is shown instead of a second session of that device.
    /// </summary>
    [Fact]
    public void PageAsksForADeviceInANewWindow_ReusesTheTabThatShowsIt_OrItsSavedConnection()
    {
        var app = new TestApp();
        var saved = app.AddGoogle("집 PC", "rv-test-device-0002efgh");
        app.Sessions.Open(app.GoogleQuick(deviceId: null));
        var list = app.Sessions.Sessions.Single();
        var page = app.Google(list);

        page.RequestDevice(TestApp.DeviceLink("rv-test-device-0002efgh"));

        var savedTab = app.Sessions.Sessions[1];
        Assert.Equal(saved.Id, savedTab.ConnectionId);
        Assert.Equal("집 PC", savedTab.Title);
        Assert.Equal(saved.Id, app.Settings.Current.RecentConnectionIds[0]);

        app.Sessions.Activate(list);
        page.RequestDevice(TestApp.DeviceLink("rv-test-device-0002efgh"));
        Assert.Equal(2, app.Sessions.Sessions.Count);
        Assert.Same(savedTab, app.Sessions.ActiveSession);

        app.Sessions.Open(app.GoogleQuick("rv-test-device-0003ijkl"));
        var quick = app.Sessions.Sessions[2];
        app.Sessions.Activate(list);
        page.RequestDevice(TestApp.DeviceLink("rv-test-device-0003ijkl"));

        Assert.Equal(3, app.Sessions.Sessions.Count);
        Assert.Same(quick, app.Sessions.ActiveSession);
        Assert.Equal(3, app.GoogleFactory.Created.Count);
        Assert.Empty(app.GoogleFactory.BrowserWindows);
    }

    /// <summary>
    /// Review fix n8 of 2026-12-21: when the tab the user is in gets a new session in its place, the keyboard focus left
    /// with the old view — the new screen asks for it once it settles: a browser window's placeholder or an error screen
    /// (its first button), once; a page that shows follows the Ready rules. Not for a tab the user is not in, not when the
    /// user placed the focus meanwhile, not while a modal is open (it gives the focus back when it closes).
    /// </summary>
    [Fact]
    public void ReplacedTab_ItsNewScreensFirstButton_GetsTheFocus_OnceItSettles()
    {
        var app = new TestApp();
        var focusRequests = 0;
        app.Sessions.FocusRequested += (_, _) => focusRequests++;
        app.Sessions.Open(app.GoogleQuick());
        focusRequests = 0;

        app.Sessions.OpenInBrowser(app.Sessions.Sessions.Single());
        var browserTab = app.Sessions.Sessions.Single();
        var browser = app.Google(browserTab);
        browserTab.Start();
        Assert.Equal(0, focusRequests); // Still starting: no button to focus yet.
        browser.Opened(app.Time.Now);
        Assert.Equal(1, focusRequests); // The placeholder: [앱 안에서 다시 열기].
        browser.WindowFound();
        Assert.Equal(1, focusRequests); // Once.

        browserTab.ReopenInAppCommand.Execute(null);
        var inApp = app.Google(app.Sessions.Sessions.Single());
        inApp.Fail(GoogleRemoteProblem.WebViewRuntimeMissing);
        Assert.Equal(2, focusRequests); // The error screen: [구성 요소 확인].

        app.Sessions.OpenInBrowser(app.Sessions.Sessions.Single());
        app.Sessions.ReopenInApp(app.Sessions.Sessions.Single());
        var page = app.Google(app.Sessions.Sessions.Single());
        page.Enter(SessionState.LoggingOn);
        Assert.Equal(3, focusRequests); // The page shows: the Ready rules gave it the focus.
        page.Fail(GoogleRemoteProblem.WebViewFailed);
        Assert.Equal(3, focusRequests); // Settled already.

        // The user clicked into the pane meanwhile: the focus is where the user put it.
        app.Sessions.OpenInBrowser(app.Sessions.Sessions.Single());
        app.Sessions.ActivatePane(app.Sessions.Panes[0], focus: false);
        app.Google(app.Sessions.Sessions.Single()).Opened(app.Time.Now);
        Assert.Equal(3, focusRequests);

        // A modal open when it settles keeps the focus.
        app.Sessions.ReopenInApp(app.Sessions.Sessions.Single());
        app.Dialogs.IsModalOpen = true;
        app.Google(app.Sessions.Sessions.Single()).Fail(GoogleRemoteProblem.WebViewFailed);
        Assert.Equal(3, focusRequests);
        app.Dialogs.IsModalOpen = false;

        // The keyboard is in a session's remote desktop (the user types there): it stays.
        app.Sessions.OpenInBrowser(app.Sessions.Sessions.Single());
        app.Focus.FocusedSessionId = Guid.NewGuid();
        app.Google(app.Sessions.Sessions.Single()).Opened(app.Time.Now);
        Assert.Equal(3, focusRequests);
        app.Focus.FocusedSessionId = null;

        // Not the tab the user is in.
        app.Sessions.Open(app.GoogleQuick("rv-test-device-0002efgh"));
        var other = app.Sessions.Sessions[0];
        Assert.NotSame(other, app.Sessions.ActiveSession);
        focusRequests = 0;
        app.Sessions.OpenInBrowser(other);
        app.Google(app.Sessions.Sessions.Single(session => session.IsExternal)).Opened(app.Time.Now);
        Assert.Equal(0, focusRequests);
    }
}
