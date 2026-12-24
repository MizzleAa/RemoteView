using Microsoft.Extensions.Logging.Abstractions;
using RemoteView.App.GoogleRemote;
using RemoteView.App.Services;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// Review fix A1 (docs/plans/GR.md §5.6): the app's register of browser window searches — searches of one browser that
/// overlap in time are all contested (none tracks a window), also an earlier search of the same session and one its
/// session gave up; searches of different browsers, or one that began after another ended, are not; a window one session
/// tracks is never another session's candidate.
/// </summary>
public sealed class BrowserWindowSearchesTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Period = ExternalBrowserSession.FindTimeout;

    /// <summary>
    /// Re-review fix: how long a contested session waits before it offers to reopen — until the last running search of
    /// its browser ends (half open: one that ends now no longer runs); other browsers do not count.
    /// </summary>
    [Fact]
    public void BusyUntil_IsTheEndOfTheLastRunningSearchOfThatBrowser()
    {
        var searches = new BrowserWindowSearches();
        Assert.Null(searches.BusyUntil("chrome.exe", Start));

        searches.Begin(Guid.NewGuid(), "chrome.exe", Start, Period, () => { });
        searches.Begin(Guid.NewGuid(), "CHROME.EXE", Start + TimeSpan.FromSeconds(4), Period, () => { });
        searches.Begin(Guid.NewGuid(), "msedge.exe", Start + TimeSpan.FromSeconds(8), Period, () => { });

        Assert.Equal(Start + TimeSpan.FromSeconds(14), searches.BusyUntil("chrome.exe", Start + TimeSpan.FromSeconds(5)));
        Assert.Equal(Start + TimeSpan.FromSeconds(14), searches.BusyUntil("Chrome.exe", Start + TimeSpan.FromSeconds(13)));
        Assert.Null(searches.BusyUntil("chrome.exe", Start + TimeSpan.FromSeconds(14)));
        Assert.Equal(Start + TimeSpan.FromSeconds(18), searches.BusyUntil("msedge.exe", Start + TimeSpan.FromSeconds(14)));
        Assert.Null(searches.BusyUntil("firefox.exe", Start));
    }

    [Fact]
    public void Begin_Alone_IsNotContested()
    {
        var searches = new BrowserWindowSearches();
        var told = 0;

        var search = searches.Begin(Guid.NewGuid(), "chrome.exe", Start, Period, () => told++);

        Assert.False(search.IsContested);
        Assert.Equal(Start + Period, search.Ends);
        Assert.Equal(0, told);
    }

    [Fact]
    public void Begin_WhileAnotherSearchOfTheBrowserRuns_ContestsBoth_AndTellsTheRunningOneOnce()
    {
        var searches = new BrowserWindowSearches();
        var toldFirst = 0;
        var toldSecond = 0;
        var toldThird = 0;
        var first = searches.Begin(Guid.NewGuid(), "chrome.exe", Start, Period, () => toldFirst++);

        var second = searches.Begin(Guid.NewGuid(), "CHROME.EXE", Start + TimeSpan.FromSeconds(1), Period, () => toldSecond++);
        var third = searches.Begin(Guid.NewGuid(), "chrome.exe", Start + TimeSpan.FromSeconds(2), Period, () => toldThird++);

        Assert.True(first.IsContested);
        Assert.True(second.IsContested);
        Assert.True(third.IsContested);
        Assert.Equal(1, toldFirst); // Once, when the second began (the third finds it contested already).
        Assert.Equal(0, toldSecond); // Born contested: its session reads it from the result.
        Assert.Equal(0, toldThird);
    }

    /// <summary>[다시 열기] while searching: the same session's earlier search overlaps too — even after it was given up.</summary>
    [Fact]
    public void Begin_TheSameSessionsEarlierSearch_CountsEvenWhenDetached()
    {
        var searches = new BrowserWindowSearches();
        var session = Guid.NewGuid();
        var told = 0;
        var earlier = searches.Begin(session, "msedge.exe", Start, Period, () => told++);
        earlier.Detach(); // The session stopped looking (it reopened).

        var again = searches.Begin(session, "msedge.exe", Start + TimeSpan.FromSeconds(3), Period, () => told++);

        Assert.True(again.IsContested);
        Assert.True(earlier.IsContested);
        Assert.Equal(0, told); // A detached search is not told any more.
    }

    [Theory]
    [InlineData(10_000, false)] // Begins exactly when the other one ends.
    [InlineData(9_999, true)]
    [InlineData(25_000, false)]
    public void Begin_AfterTheOtherPeriodEnded_IsNotContested(int laterMs, bool contested)
    {
        var searches = new BrowserWindowSearches();
        var first = searches.Begin(Guid.NewGuid(), "chrome.exe", Start, Period, () => { });

        var later = searches.Begin(Guid.NewGuid(), "chrome.exe", Start + TimeSpan.FromMilliseconds(laterMs), Period, () => { });

        Assert.Equal(contested, later.IsContested);
        Assert.Equal(contested, first.IsContested);
    }

    [Fact]
    public void Begin_AnotherBrowser_IsNotContested()
    {
        var searches = new BrowserWindowSearches();
        var chrome = searches.Begin(Guid.NewGuid(), "chrome.exe", Start, Period, () => { });

        var edge = searches.Begin(Guid.NewGuid(), "msedge.exe", Start + TimeSpan.FromSeconds(1), Period, () => { });

        Assert.False(chrome.IsContested);
        Assert.False(edge.IsContested);
    }

    /// <summary>
    /// A callback runs while the register tells the overlapping searches: it may release its window and even begin a
    /// search again (a session that reopens at once) — the register stays consistent and that search is contested too.
    /// </summary>
    [Fact]
    public void Begin_ACallbackThatChangesTheRegister_KeepsItConsistent()
    {
        var searches = new BrowserWindowSearches();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        BrowserWindowSearches.Search? reopened = null;
        Assert.True(searches.TryTrack(a, 0x1001));
        var first = searches.Begin(a, "chrome.exe", Start, Period, () =>
        {
            searches.Release(a, 0x1001);
            reopened = searches.Begin(a, "chrome.exe", Start, Period, () => { });
        });

        var second = searches.Begin(b, "chrome.exe", Start + TimeSpan.FromSeconds(1), Period, () => { });

        Assert.True(first.IsContested);
        Assert.True(second.IsContested);
        Assert.NotNull(reopened);
        Assert.True(reopened.IsContested);
        Assert.False(searches.IsTrackedByAnother(b, 0x1001)); // Released by the callback.
    }

    [Fact]
    public void TrackedWindows_AreNoCandidatesOfOtherSessions()
    {
        var searches = new BrowserWindowSearches();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        Assert.True(searches.TryTrack(a, 0x1001));

        Assert.False(searches.IsTrackedByAnother(a, 0x1001));
        Assert.True(searches.IsTrackedByAnother(b, 0x1001));
        Assert.False(searches.TryTrack(b, 0x1001));
        Assert.False(searches.IsTrackedByAnother(b, 0x1002));

        searches.Release(b, 0x1001); // Only the session that tracks it can release it.
        Assert.True(searches.IsTrackedByAnother(b, 0x1001));
        searches.Release(a, 0x1001);
        Assert.False(searches.IsTrackedByAnother(b, 0x1001));
        Assert.True(searches.TryTrack(b, 0x1001));
    }
}

/// <summary>
/// Review fix A1: the Win32 side is fail-closed — a real window that no session tracks is never "alive", so it can never
/// be activated or closed. Only reads Win32 state (no window is ever activated or asked to close by this test).
/// </summary>
public sealed class ExternalWindowsTests
{
    [Fact]
    public void AWindowNoSessionTracks_IsNeverAlive()
    {
        var windows = new ExternalWindows(new TestLogger<ExternalWindows>());
        var real = Interop.NativeMethods.TopLevelWindows().FirstOrDefault(Interop.NativeMethods.IsWindow);
        Assert.SkipWhen(real == 0, "This desktop has no top-level window.");

        Assert.False(windows.IsAlive(real));
        Assert.False(windows.IsAlive(0));
        Assert.False(windows.Track("rv-no-such-browser.exe", real)); // Not a window of that executable: not tracked.
        Assert.False(windows.IsAlive(real));
    }
}

/// <summary>
/// The Google Remote session factory: every connection opens in the app (GR.md §9, 2026-12-21), a browser window only on
/// request (the emergency "브라우저로 열기"); and (review fix A3) it hands its sessions the app's one UI thread context, given
/// when it is made — never the context of whoever calls <c>Create</c>.
/// </summary>
public sealed class GoogleRemoteSessionFactoryTests
{
    [Fact]
    public async Task Sessions_PostTheirTicksToTheGivenUiContext_NotToTheCallersContext()
    {
        var app = new TestApp();
        var windows = new FakeExternalWindows();
        windows.OnStart = () => windows.Show("chrome.exe", 0x1001);
        var time = new ManualTimeProvider();
        var ui = new QueuedSynchronizationContext();
        var caller = new QueuedSynchronizationContext();
        var factory = new GoogleRemoteSessionFactory(
            new FakeComponentProbe(), windows, new BrowserWindowSearches(), TestApp.WebViews(time), new FakeSystemLauncher(), time, NullLoggerFactory.Instance, new UiThreadContext(ui));

        IGoogleRemoteSession session;
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(caller);
        try
        {
            session = factory.CreateBrowserWindow(app.GoogleQuick());
            session.Connect();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }

        // The app's timers fire on the thread pool.
        await Task.Run(() => time.Advance(ExternalBrowserSession.FindInterval), TestContext.Current.CancellationToken);

        Assert.Equal(0, caller.Pending);
        Assert.Equal(1, ui.Pending);
        Assert.False(session.CanBringToFront);
        ui.RunAll();
        Assert.True(session.CanBringToFront);
    }

    /// <summary>An app without a UI context: the sessions open their browser window and never track it.</summary>
    [Fact]
    public void WithoutAUiContext_SessionsOpenWithoutTracking()
    {
        var app = new TestApp();
        var windows = new FakeExternalWindows();
        windows.OnStart = () => windows.Show("chrome.exe", 0x1001);
        var time = new ManualTimeProvider();
        var factory = new GoogleRemoteSessionFactory(
            new FakeComponentProbe(), windows, new BrowserWindowSearches(), TestApp.WebViews(time), new FakeSystemLauncher(), time, NullLoggerFactory.Instance, new UiThreadContext(null));

        var session = factory.CreateBrowserWindow(app.GoogleQuick());
        session.Connect();
        time.Advance(ExternalBrowserSession.FindTimeout);

        Assert.Equal(SessionState.Connected, session.State);
        Assert.False(session.CanBringToFront);
        Assert.Equal(0, time.PendingTimers);
    }

    /// <summary>
    /// GR.md §9 (2026-12-21, "항상 앱 안"): <c>Create</c> makes an in-app session over one web control made for it (with
    /// its id) whatever way the connection was stored with — "browser" (an older build's default, like '서버1(구글)') and
    /// "inApp" alike. Only <c>CreateBrowserWindow</c> (the emergency "브라우저로 열기") makes a browser window session, and
    /// it makes no web control and starts no browser before it connects.
    /// </summary>
    [Theory]
    [InlineData(GoogleRemoteLaunch.Browser)]
    [InlineData(GoogleRemoteLaunch.InApp)]
    public void Create_IsAlwaysInTheApp_WhateverWasStored(GoogleRemoteLaunch stored)
    {
        var app = new TestApp();
        var controls = new List<(Guid SessionId, FakeWebViewControl Control)>();
        var windows = new FakeExternalWindows();
        var factory = new GoogleRemoteSessionFactory(
            new FakeComponentProbe(),
            windows,
            new BrowserWindowSearches(),
            new ManualTimeProvider(),
            NullLoggerFactory.Instance,
            new ImmediateSynchronizationContext(),
            id =>
            {
                var control = new FakeWebViewControl();
                controls.Add((id, control));
                return control;
            },
            () => "159.0.4402.55",
            new FakeSystemLauncher());
        var connection = app.GoogleQuick() with { GoogleRemote = new GoogleRemoteSettings { DeviceUrl = TestApp.DeviceLink(), Launch = stored } };

        var inApp = factory.Create(connection);

        var session = Assert.IsType<WebViewSession>(inApp);
        var (id, control) = Assert.Single(controls);
        Assert.Equal(session.Id, id);
        Assert.Equal(GoogleRemoteLaunch.InApp, session.Launch);
        session.Connect();
        Assert.Equal(["Initialize", "Navigate:" + TestApp.DeviceLink()], control.Calls);
        Assert.Empty(windows.Started);

        var browser = factory.CreateBrowserWindow(connection);
        Assert.IsType<ExternalBrowserSession>(browser);
        Assert.Equal(GoogleRemoteLaunch.Browser, browser.Launch);
        Assert.Single(controls); // No web control for a browser window.
        Assert.Empty(windows.Started); // Nothing starts before it connects.
    }

    /// <summary>Both ways refuse an RDP connection.</summary>
    [Fact]
    public void RdpConnection_IsRefusedByBothWays()
    {
        var app = new TestApp();
        var time = new ManualTimeProvider();
        var factory = new GoogleRemoteSessionFactory(
            new FakeComponentProbe(), new FakeExternalWindows(), new BrowserWindowSearches(), TestApp.WebViews(time), new FakeSystemLauncher(), time, NullLoggerFactory.Instance, new UiThreadContext(null));

        Assert.Throws<ArgumentException>(() => factory.Create(app.Quick()));
        Assert.Throws<ArgumentException>(() => factory.CreateBrowserWindow(app.Quick()));
    }
}
