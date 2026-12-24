using RemoteView.App.Sessions;
using RemoteView.App.Views.Sessions;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// docs/plans/GR.md §9.6 m1, §9.7: a page of an in-app session asks for a Chrome Remote Desktop device in a new window (a
/// Ctrl+click in its device list). Who gets the keyboard (N1: the new tab, though the page it covers may still count as
/// focused), where the tab opens (N2: the page's pane, also in a detached window; a tab of another window comes to the front
/// with that window), which session shows it (a tab that has the device — only the tab, never an outside browser window —, its
/// saved connection, or a quick one), and when nothing opens (the app exits, the page's tab is closing). RDP keeps its rules.
/// </summary>
public sealed class SessionWorkspaceDeviceRequestTests
{
    private const string Device = "rv-test-device-6666abcd";
    private const string DeviceTitle = "Google 원격 · 6666abcd";

    /// <summary>
    /// The device list in a quick session, its page with the keyboard (the user just clicked in it). <c>Focus</c> gets the
    /// active session's title at every focus request.
    /// </summary>
    private static (TestApp App, SessionViewModel List, List<string> Focus) WithDeviceList()
    {
        var app = new TestApp();
        app.Sessions.Open(app.GoogleQuick(deviceId: null));
        var list = app.Sessions.Sessions.Single();
        app.Google(list).Enter(SessionState.Connected, app.Time.Now);
        app.Focus.FocusedSessionId = list.Id;
        var focus = new List<string>();
        app.Sessions.FocusRequested += (_, _) => focus.Add(app.Sessions.ActiveSession?.Title ?? "(none)");
        return (app, list, focus);
    }

    /// <summary>The user Ctrl+clicks <paramref name="deviceId"/> in <paramref name="page"/>; returns the session that is active then.</summary>
    private static SessionViewModel Ask(TestApp app, SessionViewModel page, string deviceId = Device)
    {
        app.Google(page).RequestDevice(TestApp.DeviceLink(deviceId));
        return Assert.IsType<SessionViewModel>(app.Sessions.ActiveSession);
    }

    // ----- N1: the keyboard -----

    /// <summary>
    /// N1: the new tab covers the page it was asked from, and that page may still count as focused. The new tab's first page
    /// (a PIN, or the Google sign-in) gets the keyboard anyway: the keys would go to the hidden device list. Once — its later
    /// pages follow the usual rules.
    /// </summary>
    [Theory]
    [InlineData(SessionState.Connected)]
    [InlineData(SessionState.LoggingOn)]
    public void NewTab_GetsTheKeyboard_ThoughThePageItCoversStillCountsAsFocused(SessionState firstPage)
    {
        var (app, list, focus) = WithDeviceList();

        var opened = Ask(app, list);

        Assert.NotSame(list, opened);
        Assert.False(list.IsSelected); // Covered by the new tab.
        opened.Start();
        Assert.Empty(focus); // Still opening: nothing to type into.

        app.Google(opened).Enter(firstPage, app.Time.Now);
        Assert.Equal([DeviceTitle], focus);

        // The wait is over: from now on a session that has the focus keeps it (as before, a hidden one too).
        app.Google(opened).Enter(SessionState.Connecting);
        app.Google(opened).Enter(SessionState.Connected, app.Time.Now);
        Assert.Single(focus);
    }

    /// <summary>
    /// N1: only a hidden tab is passed over. A session on screen that has the keyboard (the user types there) keeps it — and
    /// that ends the wait: the new tab does not take it later either, with an error screen.
    /// </summary>
    [Fact]
    public void NewTab_ASessionOnScreenHasTheKeyboard_KeepsIt()
    {
        var (app, list, focus) = WithDeviceList();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.ApplyPreset(LayoutPreset.Columns2); // [a] [device list]
        var a = app.Sessions.Sessions[1];
        var opened = Ask(app, list);
        Assert.True(a.IsSelected);
        Assert.True(opened.IsSelected);

        app.Focus.FocusedSessionId = a.Id;
        app.Google(opened).Enter(SessionState.Connected, app.Time.Now);
        Assert.Empty(focus);

        app.Focus.FocusedSessionId = null; // The user moved on to the sidebar.
        app.Google(opened).Fail(GoogleRemoteProblem.WebViewFailed);
        Assert.Empty(focus);
    }

    /// <summary>
    /// N1: the user went to another app before the new tab's page came. Coming back, Windows gives the focus back to the page
    /// the tab covers: the tab the user asked for stays shown (not the device list again) and gets the keyboard.
    /// </summary>
    [Fact]
    public void NewTab_ReadyWhileAnotherAppIsInFront_StaysShown_AndGetsTheKeyboardOnReturn()
    {
        var (app, list, focus) = WithDeviceList();
        var opened = Ask(app, list);
        app.Focus.IsMainWindowActive = false;

        app.Google(opened).Enter(SessionState.Connected, app.Time.Now);
        Assert.Empty(focus); // Never taken from another app.

        app.Focus.IsMainWindowActive = true;
        app.Focus.FocusedSessionId = list.Id;
        app.Sessions.OnMainWindowActivated();

        Assert.Same(opened, app.Sessions.ActiveSession);
        Assert.Equal([DeviceTitle], focus);

        // Used up: the next activation leaves the focus to Windows.
        app.Focus.FocusedSessionId = opened.Id;
        app.Sessions.OnMainWindowActivated();
        Assert.Single(focus);
        Assert.Same(opened, app.Sessions.ActiveSession);
    }

    /// <summary>N1: back before the page came: the new tab stays shown, and its page gets the keyboard when it comes.</summary>
    [Fact]
    public void NewTab_StillOpeningWhenTheUserIsBack_StaysShown_AndGetsTheKeyboardOnceItsPageComes()
    {
        var (app, list, focus) = WithDeviceList();
        var opened = Ask(app, list);
        opened.Start();

        // To another app and back: Windows gives the focus back to the covered page.
        app.Focus.FocusedSessionId = list.Id;
        app.Sessions.OnMainWindowActivated();

        Assert.Same(opened, app.Sessions.ActiveSession);
        Assert.Empty(focus);

        app.Google(opened).Enter(SessionState.Connected, app.Time.Now);
        Assert.Equal([DeviceTitle], focus);
    }

    /// <summary>N1: the device cannot open: its error screen's first button gets the keyboard — not the hidden device list, where Enter opens a device.</summary>
    [Fact]
    public void NewTab_CannotOpen_ItsFirstButtonGetsTheKeyboard()
    {
        var (app, list, focus) = WithDeviceList();
        var opened = Ask(app, list);
        opened.Start();
        Assert.Empty(focus);

        app.Google(opened).FailPage(WebPageFailure.Offline);

        Assert.True(opened.ShowsStatusActions);
        Assert.Equal([DeviceTitle], focus);
    }

    /// <summary>
    /// N1: the wait ends when the user places the focus — back to the device list's tab, or a click into a pane — and with a
    /// modal (it gives the focus back itself when it closes).
    /// </summary>
    [Fact]
    public void NewTab_TheUserPlacedTheFocusMeanwhile_IsNotOverruled()
    {
        var (app, list, focus) = WithDeviceList();
        var first = Ask(app, list);
        app.Sessions.Activate(list); // The user clicks the device list's tab.
        app.Google(first).Enter(SessionState.Connected, app.Time.Now);
        Assert.Equal([list.Title], focus);
        Assert.Same(list, app.Sessions.ActiveSession);

        var second = Ask(app, list, "rv-test-device-7777ijkl");
        app.Sessions.Panes[0].Activate(focus: false); // A click into the pane.
        app.Google(second).Enter(SessionState.Connected, app.Time.Now);
        Assert.Single(focus);

        app.Sessions.Activate(list);
        focus.Clear();
        var third = Ask(app, list, "rv-test-device-8888mnop");
        app.Dialogs.IsModalOpen = true;
        app.Google(third).Enter(SessionState.Connected, app.Time.Now);
        app.Dialogs.IsModalOpen = false;
        app.Google(third).Fail(GoogleRemoteProblem.WebViewFailed);
        Assert.Empty(focus);
    }

    /// <summary>
    /// N1 is for the session the user waits for only: the sessions of a batch connect (RDP) still take the keyboard from
    /// nobody — not from the session the user types into, though they cover its tab. The same for an in-app page with the
    /// keyboard, and while a device's tab is waited for behind them.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BatchConnect_AHiddenTabWithTheFocus_StillKeepsIt(bool inAppPage)
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(inAppPage ? app.GoogleQuick(deviceId: null) : app.Quick("typing.invalid"));
        var typing = app.Sessions.Sessions[0];
        if (inAppPage)
        {
            Ask(app, typing); // Its new tab is waited for; the batch covers that one too.
        }

        app.Focus.FocusedSessionId = typing.Id;
        var focusRequests = 0;
        app.Sessions.FocusRequested += (_, _) => focusRequests++;

        app.Sessions.OpenSequentially([TestApp.Web01, TestApp.Db01]);
        app.Rdp(app.Sessions.FindByConnection(TestApp.Web01)!).BecomeConnected(app.Time.Now);
        app.Time.Advance(SessionWorkspace.BatchConnectInterval);
        app.Rdp(app.Sessions.FindByConnection(TestApp.Db01)!).BecomeConnected(app.Time.Now);

        Assert.False(typing.IsSelected);
        Assert.Equal("db-01", app.Sessions.ActiveSession?.Title);
        Assert.Equal(0, focusRequests);

        // Windows put the keyboard back into the session the user typed into: that one is shown again, as before.
        app.Sessions.OnMainWindowActivated();
        Assert.Same(typing, app.Sessions.ActiveSession);
    }

    // ----- N2: the window -----

    /// <summary>
    /// N2: a device asked for in a detached window opens in that window, next to the page — a quick session and a saved
    /// connection alike — not in the main window behind it, which stays as it is and does not come to the front.
    /// </summary>
    [Fact]
    public void RequestInADetachedWindow_OpensInThatWindow_AndGetsTheKeyboardThere()
    {
        var (app, list, focus) = WithDeviceList();
        app.Sessions.Open(app.Quick("a.invalid"));
        var saved = app.AddGoogle("집 PC", "rv-test-device-0002efgh");
        app.Sessions.DetachSession(list);
        var window = Assert.Single(app.Sessions.FloatingWindows);
        var mainRequests = 0;
        app.Sessions.ActivationRequested += (_, _) => mainRequests++;
        focus.Clear();
        app.Focus.WindowActive = id => app.Sessions.Find(id) is { } session && app.Sessions.WindowOf(session) == window;

        var opened = Ask(app, list);

        Assert.Equal([list, opened], window.Pane.Sessions);
        Assert.Same(opened, window.Session);
        Assert.Equal(DeviceTitle, window.Title);
        Assert.Equal(["a.invalid"], app.Sessions.Panes[0].Sessions.Select(session => session.Title));
        Assert.Equal("a.invalid", app.Sessions.MainActiveSession?.Title);

        app.Google(opened).Enter(SessionState.Connected, app.Time.Now); // The covered page still counts as focused (N1).
        Assert.Equal([DeviceTitle], focus);

        var home = Ask(app, list, "rv-test-device-0002efgh");
        Assert.Equal(["Google 원격 · 목록", DeviceTitle, "집 PC"], window.Pane.Sessions.Select(session => session.Title));
        Assert.Equal(saved.Id, home.ConnectionId);
        Assert.Same(home, window.Session);
        Assert.Single(app.Sessions.Panes[0].Sessions);
        Assert.Equal(0, mainRequests);

        // Its page comes while another app is in front: it gets the keyboard when the user is back in this window.
        focus.Clear();
        app.Focus.WindowActive = _ => false;
        app.Google(home).Enter(SessionState.Connected, app.Time.Now);
        Assert.Empty(focus);
        app.Focus.WindowActive = id => app.Sessions.Find(id) is { } session && app.Sessions.WindowOf(session) == window;
        window.OnActivated();
        Assert.Equal(["집 PC"], focus);
    }

    /// <summary>N2: in a split main window the device joins the page's pane, also when another pane is the active one.</summary>
    [Fact]
    public void RequestInASplitWindow_OpensInThePagesPane()
    {
        var (app, list, _) = WithDeviceList();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.ApplyPreset(LayoutPreset.Columns2); // [a] [device list], a active
        Assert.Equal("a.invalid", app.Sessions.ActiveSession?.Title);

        var opened = Ask(app, list);

        Assert.Equal(["a.invalid"], app.Sessions.Panes[0].Sessions.Select(session => session.Title));
        Assert.Equal([list, opened], app.Sessions.Panes[1].Sessions);
        Assert.Same(opened, app.Sessions.Panes[1].SelectedSession);
        Assert.True(app.Sessions.Panes[1].IsActivePane);
    }

    /// <summary>
    /// N2: the device is open in the main window already, behind the detached window the user is in. The main window comes to
    /// the front and shows that tab, which gets the keyboard there — a remote desktop, or the first button of a status
    /// screen — and not the session Windows gives the focus back to as the window is activated.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RequestInADetachedWindow_TheTabIsInTheMainWindow_ThatWindowComesToTheFront_WithTheKeyboardInTheTab(bool failed)
    {
        var (app, list, focus) = WithDeviceList();
        app.Sessions.DetachSession(list);
        app.Sessions.Open(app.GoogleQuick(Device));
        app.Sessions.Open(app.Quick("a.invalid"));
        var (device, a) = (app.Sessions.Sessions[1], app.Sessions.Sessions[2]); // Main window: [device, a], a shown.
        app.Google(device).Enter(SessionState.Connected, app.Time.Now);
        if (failed)
        {
            app.Google(device).FailPage(WebPageFailure.ConnectionLost);
        }

        app.Sessions.FloatingWindows[0].OnActivated(); // The user is in the detached window.
        app.Focus.WindowActive = id => id == list.Id;
        var requests = 0;
        app.Sessions.ActivationRequested += (_, _) => requests++;

        app.Google(list).RequestDevice(TestApp.DeviceLink(Device));

        Assert.Equal(1, requests);
        Assert.Equal(3, app.Sessions.Sessions.Count); // No second session of the device.
        Assert.Same(device, app.Sessions.MainActiveSession);
        Assert.Same(device, app.Sessions.ActiveSession);

        // The main window is active now. Windows gave the focus back to a, which the device's tab covers.
        focus.Clear();
        app.Focus.WindowActive = id => id != list.Id;
        app.Focus.FocusedSessionId = a.Id;
        app.Sessions.OnMainWindowActivated();

        Assert.Same(device, app.Sessions.MainActiveSession);
        Assert.Equal([DeviceTitle], focus);
    }

    /// <summary>
    /// N2: the tab is in another detached window: that window comes to the front, not the main one — and in the page's own
    /// window no window is asked at all. Opening a connection again from the connection list (SS-02) never pulls the main
    /// window over a detached one, as before.
    /// </summary>
    [Fact]
    public void OnlyTheWindowThatShowsTheDevice_ComesToTheFront()
    {
        var (app, list, focus) = WithDeviceList();
        var saved = app.AddGoogle("집 PC", "rv-test-device-0002efgh");
        app.Sessions.Open(app.GoogleQuick(Device));
        app.Sessions.Open(app.Catalog.Resolve(saved.Id));
        var (device, home) = (app.Sessions.Sessions[1], app.Sessions.Sessions[2]);
        app.Google(device).Enter(SessionState.Connected, app.Time.Now);
        app.Sessions.DetachSession(device);
        var other = app.Sessions.FloatingWindows[0];
        var (main, detached) = (0, 0);
        app.Sessions.ActivationRequested += (_, _) => main++;
        other.ActivationRequested += (_, _) => detached++;

        // In the page's own window (the main one).
        Assert.Same(home, Ask(app, list, "rv-test-device-0002efgh"));
        Assert.Equal((0, 0), (main, detached));

        // In another detached window: it comes to the front, and the tab gets the keyboard once it is active.
        app.Focus.WindowActive = id => id != device.Id;
        Assert.Same(device, Ask(app, list));
        Assert.Equal((0, 1), (main, detached));
        focus.Clear();
        app.Focus.WindowActive = id => id == device.Id;
        other.OnActivated(); // The page's browser has not said yet that it lost the focus.
        Assert.Equal([DeviceTitle], focus);

        // SS-02 while the user is in the detached window: the tab is shown, the main window stays behind.
        app.Sessions.Open(app.Catalog.Resolve(saved.Id));
        Assert.Same(home, app.Sessions.ActiveSession);
        Assert.Equal(0, main);
    }

    // ----- Which session -----

    /// <summary>
    /// GR.md §9.7: the emergency browser window has the device. Only its tab is shown ([앱 안에서 다시 열기] is its main
    /// button): the outside window is not pulled to the front — the tab has [창으로 이동] for that — and the device gets no
    /// second session.
    /// </summary>
    [Fact]
    public void DeviceInTheEmergencyBrowserWindow_ShowsItsTab_NotTheOutsideWindow()
    {
        var (app, list, _) = WithDeviceList();
        var browserTab = app.OpenBrowserWindow(app.GoogleQuick(Device));
        var browser = app.Google(browserTab);
        browser.Opened(app.Time.Now);
        browser.WindowFound();
        app.Sessions.Activate(list);

        Assert.Same(browserTab, Ask(app, list));

        Assert.True(browserTab.ShowsReopenInApp);
        Assert.DoesNotContain("BringToFront", browser.Calls);
        Assert.Equal(2, app.Sessions.Sessions.Count);
        Assert.Single(app.GoogleFactory.BrowserWindows);
    }

    /// <summary>
    /// GR.md §9.6 m1 (decision of 2026-12-24): the device's saved connection is open, but its tab moved on to another device.
    /// Showing that tab would not open what the user picked: the device opens as a quick session, and the tab stays as it is.
    /// Asked for again, the quick session is shown.
    /// </summary>
    [Fact]
    public void SavedConnectionsTabShowsAnotherDevice_TheDeviceOpensAsAQuickSession()
    {
        var (app, list, _) = WithDeviceList();
        var saved = app.AddGoogle("집 PC", Device);
        var savedTab = Ask(app, list);
        Assert.Equal(saved.Id, savedTab.ConnectionId);
        app.Google(savedTab).ShowDevice(TestApp.DeviceLink("rv-test-device-7777ijkl"));
        app.Sessions.Activate(list);

        var opened = Ask(app, list);

        Assert.Equal([list, savedTab, opened], app.Sessions.Sessions);
        Assert.True(opened.IsQuickConnection);
        Assert.Equal(DeviceTitle, opened.Title);
        Assert.Equal(TestApp.DeviceLink(Device), opened.Connection.GoogleRemote!.DeviceUrl);
        Assert.False(opened.IsExternal);
        Assert.Equal(saved.Id, savedTab.ConnectionId);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-7777ijkl"), app.Google(savedTab).DeviceUrl);
        Assert.Contains(app.WorkspaceLog.Entries, entry => entry.Message.Contains("shows something else", StringComparison.Ordinal));
        Assert.DoesNotContain(app.WorkspaceLog.Entries, entry => entry.Message.Contains("rv-test-device", StringComparison.Ordinal));

        app.Sessions.Activate(list);
        Assert.Same(opened, Ask(app, list));
        Assert.Equal(3, app.Sessions.Sessions.Count);
    }

    /// <summary>
    /// The same from the saved connection's own tab: back at the device list, a Ctrl+click on its device did nothing (its own
    /// tab was "shown again"). It opens the device in a new tab now.
    /// </summary>
    [Fact]
    public void SavedConnectionsOwnDeviceList_ItsDeviceOpensInANewTab()
    {
        var app = new TestApp();
        var saved = app.AddGoogle("집 PC", Device);
        app.Sessions.Open(app.Catalog.Resolve(saved.Id));
        var savedTab = app.Sessions.Sessions.Single();
        app.Google(savedTab).ShowDevice(null); // Back at the device list.

        var opened = Ask(app, savedTab);

        Assert.NotSame(savedTab, opened);
        Assert.Equal(DeviceTitle, opened.Title);
        Assert.True(opened.IsQuickConnection);
        Assert.Equal(2, app.Sessions.Sessions.Count);
    }

    /// <summary>
    /// Several saved connections have the device's link: the first in the order of the connection tree opens, whichever was
    /// saved first. One rule: while its tab shows another device the device opens as a quick session — the next connection
    /// is not looked at.
    /// </summary>
    [Fact]
    public void SeveralSavedConnectionsOfTheDevice_TheFirstInTreeOrderOpens()
    {
        var (app, list, _) = WithDeviceList();
        var below = app.AddGoogle("집 PC (아래)", Device);
        var folder = app.Catalog.AddFolder("집", parentId: null);
        var above = app.AddGoogle("집 PC (위)", Device, parentId: folder.Id);
        app.Catalog.Move(folder.Id, newParent: null, index: 0); // The folder goes above the connection saved first.

        var opened = Ask(app, list);

        Assert.Equal(above.Id, opened.ConnectionId);
        Assert.Equal("집 PC (위)", opened.Title);
        Assert.Equal(above.Id, app.Settings.Current.RecentConnectionIds[0]);

        app.Google(opened).ShowDevice(TestApp.DeviceLink("rv-test-device-7777ijkl"));
        app.Sessions.Activate(list);
        Assert.True(Ask(app, list).IsQuickConnection);
        Assert.Null(app.Sessions.FindByConnection(below.Id));
    }

    // ----- Nothing opens -----

    /// <summary>The page's tab is closing (it waits for about:blank): what it asks for then opens nothing, and shows nothing.</summary>
    [Fact]
    public async Task ThePagesTabIsClosing_NothingOpens()
    {
        var (app, list, focus) = WithDeviceList();
        app.Sessions.Open(app.GoogleQuick("rv-test-device-0002efgh"));
        var other = app.Sessions.Sessions[1];
        app.Sessions.Activate(list);
        var aboutBlank = new TaskCompletionSource();
        app.Google(list).CloseResult = aboutBlank.Task;
        var close = app.Sessions.CloseAsync(list);
        Assert.True(list.IsClosing);
        Assert.True(app.Google(list).IsDeviceRequestFollowed); // Its tab is still there.
        focus.Clear();

        app.Google(list).RequestDevice(TestApp.DeviceLink(Device));
        app.Google(list).RequestDevice(TestApp.DeviceLink("rv-test-device-0002efgh")); // Open in another tab.

        Assert.Equal([list, other], app.Sessions.Sessions);
        Assert.Equal(2, app.GoogleFactory.Created.Count);
        Assert.Same(list, app.Sessions.ActiveSession);
        Assert.Empty(focus);

        aboutBlank.SetResult();
        await close;
        Assert.Equal([other], app.Sessions.Sessions);
    }

    /// <summary>The user confirmed the app exit: a page that still asks for a device opens nothing (its tab is not even closing yet).</summary>
    [Fact]
    public async Task TheAppExits_NothingOpens()
    {
        var (app, list, _) = WithDeviceList();
        var asked = 0;
        app.Sessions.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SessionWorkspace.IsShuttingDown))
            {
                Assert.False(list.IsClosing);
                asked++;
                app.Google(list).RequestDevice(TestApp.DeviceLink(Device));
            }
        };

        await app.Sessions.CloseAllAsync();

        Assert.Equal(1, asked);
        Assert.Single(app.GoogleFactory.Created);
        Assert.Empty(app.Sessions.Sessions);
    }
}

/// <summary>
/// N1, the views' side: which session has the keyboard focus, from what the session views say. An in-app page counts as focused
/// until its browser says otherwise, so the page of a hidden tab never stands in for the session on screen.
/// </summary>
public sealed class FocusedSessionTests
{
    private static readonly Guid A = new("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid B = new("00000000-0000-0000-0000-00000000000b");
    private static readonly Guid C = new("00000000-0000-0000-0000-00000000000c");

    [Fact]
    public void Focused_IsTheOneOnScreen_ThenAHiddenOne_ThenNone()
    {
        Assert.Equal(B, SessionViewRegistry.Focused([(A, true, false), (B, true, true), (C, false, true)]));
        Assert.Equal(A, SessionViewRegistry.Focused([(A, true, false), (B, false, true), (C, true, false)]));
        Assert.Null(SessionViewRegistry.Focused([(A, false, true), (B, false, false)]));
        Assert.Null(SessionViewRegistry.Focused([]));
    }
}
