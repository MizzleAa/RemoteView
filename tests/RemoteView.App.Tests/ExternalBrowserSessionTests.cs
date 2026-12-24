using RemoteView.App.GoogleRemote;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// Browser windows that exist only in the test (GR-02): a start runs <see cref="OnStart"/> (which usually "opens" a
/// window); the test shows and closes windows of an executable at will. Like the real one it is fail-closed: only a
/// tracked window (<see cref="Track"/>) is alive, can be activated or is closed — but every request is recorded, so a test
/// sees a session that asks for a window it does not track. Never starts a process.
/// </summary>
internal sealed class FakeExternalWindows : IExternalWindows
{
    private readonly Dictionary<string, HashSet<nint>> _windows = new(StringComparer.OrdinalIgnoreCase);

    public List<(string Executable, IReadOnlyList<string> Arguments)> Started { get; } = [];

    public bool StartSucceeds { get; set; } = true;

    /// <summary>Runs after a successful start (for example: a new window appears).</summary>
    public Action? OnStart { get; set; }

    public int FindCalls { get; private set; }

    public List<nint> Activated { get; } = [];

    public List<nint> CloseRequests { get; } = [];

    /// <summary>The windows a session tracks now (<see cref="Track"/> until <see cref="Forget"/> or a close).</summary>
    public HashSet<nint> Tracked { get; } = [];

    public void Show(string executableName, nint window) => Windows(executableName).Add(window);

    /// <summary>The user (or the browser) closes a window.</summary>
    public void Close(nint window)
    {
        foreach (var windows in _windows.Values)
        {
            windows.Remove(window);
        }
    }

    /// <summary>The window is on the desktop (whether or not a session tracks it).</summary>
    public bool IsOpen(nint window) => _windows.Values.Any(windows => windows.Contains(window));

    public bool Start(string executable, IReadOnlyList<string> arguments)
    {
        Started.Add((executable, [.. arguments]));
        if (StartSucceeds)
        {
            OnStart?.Invoke();
        }

        return StartSucceeds;
    }

    public IReadOnlySet<nint> Snapshot(string executableName) => new HashSet<nint>(Windows(executableName));

    public IReadOnlyList<nint> FindNew(string executableName, IReadOnlySet<nint> before)
    {
        FindCalls++;
        return [.. Windows(executableName).Where(window => !before.Contains(window))];
    }

    public bool Track(string executableName, nint window)
    {
        if (!Windows(executableName).Contains(window))
        {
            return false;
        }

        Tracked.Add(window);
        return true;
    }

    public void Forget(nint window) => Tracked.Remove(window);

    public bool IsAlive(nint window) => Tracked.Contains(window) && IsOpen(window);

    public bool Activate(nint window)
    {
        Activated.Add(window);
        return IsAlive(window);
    }

    public void RequestClose(nint window)
    {
        CloseRequests.Add(window);
        if (IsAlive(window))
        {
            Close(window);
        }

        Tracked.Remove(window);
    }

    private HashSet<nint> Windows(string executableName)
    {
        if (!_windows.TryGetValue(executableName, out var windows))
        {
            windows = [];
            _windows.Add(executableName, windows);
        }

        return windows;
    }
}

/// <summary>A stand-in for the UI thread's context that keeps what is posted until the test runs it.</summary>
internal sealed class QueuedSynchronizationContext : SynchronizationContext
{
    private readonly Queue<(SendOrPostCallback Callback, object? State)> _posted = new();

    public int Pending => _posted.Count;

    public override void Post(SendOrPostCallback d, object? state) => _posted.Enqueue((d, state));

    public void RunAll()
    {
        while (_posted.TryDequeue(out var item))
        {
            item.Callback(item.State);
        }
    }
}

/// <summary>
/// GR-02, docs/plans/GR.md §5.6: the browser window session (A) — which browser (D16), the one argument it gets, the
/// search for its new window (500 ms for 10 s, exactly one window is tracked), the check that it is still open (2 s), and
/// that only the tracked window is ever brought to the front or closed. Fake windows, a manual clock; no browser starts.
/// </summary>
public sealed class ExternalBrowserSessionTests
{
    private const string DeviceId = "rv-test-device-0001abcd";
    private static readonly nint ChromeWindow = 0x1001;
    private static readonly nint OtherChromeWindow = 0x1002;
    private static readonly nint EdgeWindow = 0x2001;

    [Fact]
    public void Connect_StartsTheBrowserWithOnlyTheAppSwitchAndTheValidatedUrl()
    {
        var test = new Harness();
        var session = test.Create(TestApp.DeviceLink(DeviceId));

        session.Connect();

        var (executable, arguments) = Assert.Single(test.Windows.Started);
        Assert.Equal(FakeComponentProbe.ChromePath, executable); // Automatic: the default browser (Chrome on this PC).
        Assert.Equal(["--app=" + TestApp.DeviceLink(DeviceId)], arguments);
        Assert.Equal(SessionState.Connected, session.State);
        Assert.Equal(GoogleRemoteProblem.None, session.Problem);
        Assert.Equal(test.Time.Now, session.ConnectedAt);
        Assert.Equal(BrowserKind.Chrome, session.Browser);
        Assert.Equal(GoogleRemoteLaunch.Browser, session.Launch);
        Assert.Equal(TestApp.DeviceLink(DeviceId), session.DeviceUrl);
    }

    [Fact]
    public void Connect_WithoutALink_OpensTheDeviceList()
    {
        var test = new Harness();
        var session = test.Create(deviceUrl: null);

        session.Connect();

        Assert.Equal(["--app=" + GoogleRemoteLink.AccessUrl], Assert.Single(test.Windows.Started).Arguments);
        Assert.Null(session.DeviceUrl);
    }

    /// <summary>A hand-edited link that does not normalize never reaches the command line: the device list opens.</summary>
    [Theory]
    [InlineData("https://remotedesktop.google.com/access/session/abc --incognito")]
    [InlineData("https://evil.example/access/session/abc")]
    [InlineData("--remote-debugging-port=9222")]
    [InlineData("http://remotedesktop.google.com/access/session/abc")]
    public void Connect_LinkThatDoesNotNormalize_OpensTheDeviceListOnly(string stored)
    {
        var test = new Harness();
        var session = test.Create(stored);

        session.Connect();

        Assert.Equal(["--app=" + GoogleRemoteLink.AccessUrl], Assert.Single(test.Windows.Started).Arguments);
        Assert.Null(session.DeviceUrl);
    }

    /// <summary>D16: automatic is the default https handler when it is Edge or Chrome, otherwise Chrome, then Edge.</summary>
    [Theory]
    [InlineData(BrowserKind.Edge, true, true, BrowserKind.Edge)]
    [InlineData(BrowserKind.Chrome, true, true, BrowserKind.Chrome)]
    [InlineData(null, true, true, BrowserKind.Chrome)]
    [InlineData(null, true, false, BrowserKind.Edge)]
    [InlineData(BrowserKind.Chrome, true, false, BrowserKind.Edge)]
    [InlineData(BrowserKind.Edge, false, true, BrowserKind.Chrome)]
    public void Auto_UsesTheDefaultBrowserThenChromeThenEdge(BrowserKind? defaultBrowser, bool edge, bool chrome, BrowserKind expected)
    {
        var test = new Harness();
        test.Probe.SetDefault(defaultBrowser);
        test.Probe.Set(RemoteComponent.Edge, edge, "1.0.0.0");
        test.Probe.Set(RemoteComponent.Chrome, chrome, "1.0.0.0");
        var session = test.Create(TestApp.DeviceLink(DeviceId));

        session.Connect();

        Assert.Equal(expected == BrowserKind.Edge ? FakeComponentProbe.EdgePath : FakeComponentProbe.ChromePath, Assert.Single(test.Windows.Started).Executable);
        Assert.Equal(expected, session.Browser);
    }

    /// <summary>
    /// D16 since GR.md §9: there is no browser setting any more — the stored one (an older build's "edge") is never read;
    /// with neither browser the session is BrowserMissing without a name, and nothing starts.
    /// </summary>
    [Fact]
    public void Auto_NeitherBrowser_IsBrowserMissingWithoutAName()
    {
        var test = new Harness();
        test.Probe.Set(RemoteComponent.Edge, false);
        test.Probe.Set(RemoteComponent.Chrome, false);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        var changes = 0;
        session.StateChanged += (_, _) => changes++;

        session.Connect();

        Assert.Equal(SessionState.Error, session.State);
        Assert.Equal(GoogleRemoteProblem.BrowserMissing, session.Problem);
        Assert.Null(session.Browser);
        Assert.Null(session.ConnectedAt);
        Assert.Empty(test.Windows.Started);
        Assert.Equal(2, changes); // Connecting, Error.
    }

    /// <summary>The browser is picked again at every start (D16): one installed meanwhile is used by [다시 열기].</summary>
    [Fact]
    public void Reconnect_PicksTheBrowserAgain()
    {
        var test = new Harness();
        test.Probe.Set(RemoteComponent.Edge, false);
        test.Probe.Set(RemoteComponent.Chrome, false);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();
        Assert.Equal(GoogleRemoteProblem.BrowserMissing, session.Problem);

        test.Probe.Set(RemoteComponent.Edge, true, "159.0.4402.55");
        session.Reconnect();

        Assert.Equal(FakeComponentProbe.EdgePath, Assert.Single(test.Windows.Started).Executable);
        Assert.Equal(BrowserKind.Edge, session.Browser);
        Assert.Equal(SessionState.Connected, session.State);
    }

    [Fact]
    public void StartFails_IsLaunchFailed()
    {
        var test = new Harness();
        test.Windows.StartSucceeds = false;
        var session = test.Create(TestApp.DeviceLink(DeviceId));

        session.Connect();

        Assert.Single(test.Windows.Started);
        Assert.Equal(SessionState.Error, session.State);
        Assert.Equal(GoogleRemoteProblem.LaunchFailed, session.Problem);
        Assert.False(session.IsFindingWindow);
        Assert.Equal(0, test.Time.PendingTimers);
    }

    [Fact]
    public void NewWindowFound_CanBringToFront()
    {
        var test = new Harness();
        test.Windows.Show("chrome.exe", OtherChromeWindow); // The user's own Chrome window, open before.
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", ChromeWindow);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        var changes = 0;
        session.StateChanged += (_, _) => changes++;

        session.Connect();
        Assert.True(session.IsFindingWindow);
        Assert.False(session.CanBringToFront);

        test.Time.Advance(ExternalBrowserSession.FindInterval);

        Assert.True(session.CanBringToFront);
        Assert.False(session.IsFindingWindow);
        Assert.Equal(3, changes); // Connecting, Connected, window found.
        Assert.True(session.BringToFront());
        Assert.Equal([ChromeWindow], test.Windows.Activated);
    }

    [Fact]
    public void NoWindowWithinTenSeconds_StaysOpenWithoutTracking()
    {
        var test = new Harness();
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();

        test.Time.Advance(ExternalBrowserSession.FindTimeout);

        Assert.Equal(SessionState.Connected, session.State);
        Assert.False(session.IsFindingWindow);
        Assert.False(session.CanBringToFront);

        // Every 500 ms while the period runs (0.5 … 9.5 s); the tick at 10 s only ends it: the period is half open, like
        // the register's (re-review fix).
        Assert.Equal(19, test.Windows.FindCalls);
        Assert.Equal(0, test.Time.PendingTimers);

        // A window that shows up later is not taken for it, and nothing can be brought to the front.
        test.Windows.Show("chrome.exe", ChromeWindow);
        test.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.False(session.CanBringToFront);
        Assert.False(session.BringToFront());
        Assert.Empty(test.Windows.Activated);
    }

    /// <summary>Two new windows (the user opened another one meanwhile): never a guess, so no wrong window is closed later.</summary>
    [Fact]
    public void SeveralNewWindows_AreNotTracked()
    {
        var test = new Harness();
        test.Windows.OnStart = () =>
        {
            test.Windows.Show("chrome.exe", ChromeWindow);
            test.Windows.Show("chrome.exe", OtherChromeWindow);
        };
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();

        test.Time.Advance(ExternalBrowserSession.FindInterval);

        Assert.False(session.CanBringToFront);
        Assert.False(session.IsFindingWindow);
        Assert.Equal(0, test.Time.PendingTimers);
        Assert.Equal(SessionState.Connected, session.State);

        _ = session.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(test.Windows.CloseRequests);
    }

    /// <summary>Windows are compared by executable name: a window of the other browser is not its window.</summary>
    [Fact]
    public void WindowOfAnotherBrowser_IsNotItsWindow()
    {
        var test = new Harness();
        test.Windows.OnStart = () => test.Windows.Show("msedge.exe", EdgeWindow);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();

        test.Time.Advance(ExternalBrowserSession.FindTimeout);

        Assert.False(session.CanBringToFront);
    }

    [Fact]
    public void TrackedWindowClosed_IsDisconnectedWindowClosed()
    {
        var test = new Harness();
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", ChromeWindow);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();
        test.Time.Advance(ExternalBrowserSession.FindInterval);

        test.Windows.Close(ChromeWindow);
        test.Time.Advance(ExternalBrowserSession.AliveInterval);

        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.Equal(GoogleRemoteProblem.WindowClosed, session.Problem);
        Assert.False(session.CanBringToFront);
        Assert.Null(session.ConnectedAt);
        Assert.Equal(0, test.Time.PendingTimers);
    }

    [Fact]
    public void BringToFront_WindowGone_IsWindowClosed()
    {
        var test = new Harness();
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", ChromeWindow);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();
        test.Time.Advance(ExternalBrowserSession.FindInterval);
        test.Windows.Close(ChromeWindow);

        Assert.False(session.BringToFront());

        Assert.Empty(test.Windows.Activated);
        Assert.Equal(GoogleRemoteProblem.WindowClosed, session.Problem);
    }

    [Fact]
    public async Task Close_ClosesOnlyTheTrackedWindow()
    {
        var test = new Harness();
        test.Windows.Show("chrome.exe", OtherChromeWindow);
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", ChromeWindow);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();
        test.Time.Advance(ExternalBrowserSession.FindInterval);

        await session.CloseAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([ChromeWindow], test.Windows.CloseRequests);
        Assert.True(test.Windows.IsOpen(OtherChromeWindow));
        Assert.False(test.Windows.IsOpen(ChromeWindow));
        Assert.Empty(test.Windows.Tracked);
        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.Equal(0, test.Time.PendingTimers);

        // Closing again or disposing touches nothing more.
        await session.CloseAsync(TimeSpan.FromSeconds(5));
        session.Dispose();
        Assert.Single(test.Windows.CloseRequests);
    }

    [Fact]
    public async Task Close_Untracked_TouchesNoWindow()
    {
        var test = new Harness();
        test.Windows.Show("chrome.exe", OtherChromeWindow);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();

        await session.CloseAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(test.Windows.CloseRequests);
        Assert.Empty(test.Windows.Activated);
        Assert.Equal(0, test.Time.PendingTimers);
    }

    [Fact]
    public void Disconnect_ClosesTheTrackedWindowAndEnds()
    {
        var test = new Harness();
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", ChromeWindow);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();
        test.Time.Advance(ExternalBrowserSession.FindInterval);

        session.Disconnect();

        Assert.Equal([ChromeWindow], test.Windows.CloseRequests);
        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.Equal(GoogleRemoteProblem.None, session.Problem);
        Assert.False(session.CanBringToFront);
    }

    /// <summary>[다시 열기] once the first search is over: the tracked window closes, the new one is tracked.</summary>
    [Fact]
    public void Reconnect_ClosesTheTrackedWindowAndOpensANewOne()
    {
        var test = new Harness();
        var next = ChromeWindow;
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", next++);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();
        test.Time.Advance(ExternalBrowserSession.FindTimeout);

        session.Reconnect();
        test.Time.Advance(ExternalBrowserSession.FindInterval);

        Assert.Equal(2, test.Windows.Started.Count);
        Assert.Equal([ChromeWindow], test.Windows.CloseRequests);
        Assert.True(session.BringToFront());
        Assert.Equal([ChromeWindow + 1], test.Windows.Activated);
    }

    /// <summary>
    /// Review fix A1: [다시 열기] while the first search still runs — its period overlaps the new search, so the new
    /// window is never tracked (the window found first still closes: it was this tab's).
    /// </summary>
    [Fact]
    public async Task Reconnect_WhileSearching_TracksNoNewWindow()
    {
        var test = new Harness();
        var next = ChromeWindow;
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", next++);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();
        test.Time.Advance(ExternalBrowserSession.FindInterval);
        Assert.True(session.CanBringToFront);

        session.Reconnect();
        test.Time.Advance(ExternalBrowserSession.FindTimeout);

        Assert.Equal([ChromeWindow], test.Windows.CloseRequests);
        Assert.False(session.CanBringToFront);
        Assert.False(session.IsFindingWindow);
        Assert.Equal(SessionState.Connected, session.State);
        Assert.Equal(0, test.Time.PendingTimers);
        Assert.Contains(test.Log.Entries, entry => entry.Message.Contains("another browser window search of chrome.exe overlaps", StringComparison.Ordinal));

        await session.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([ChromeWindow], test.Windows.CloseRequests); // The second window is left alone.
        Assert.True(test.Windows.IsOpen(ChromeWindow + 1));
    }

    /// <summary>
    /// Review fix A1, the reviewed scenario: two Google Remote connections of a batch, one second apart, the browser not
    /// running yet — their windows come up only after both started (in either order). Neither session can tell which
    /// window is its own, so neither tracks one, and closing either tab closes no window.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoSearchesOfOneBrowser_Overlapping_TrackNothing_AndCloseNothing(bool secondWindowFirst)
    {
        var test = new Harness();
        var first = test.Create(TestApp.DeviceLink(DeviceId));
        var second = test.Create(TestApp.DeviceLink("rv-test-device-0002efgh"));
        var changes = 0;
        first.StateChanged += (_, _) => changes++;

        first.Connect();
        test.Time.Advance(TimeSpan.FromSeconds(1)); // The batch interval: no window yet.
        second.Connect();
        test.Windows.Show("chrome.exe", secondWindowFirst ? OtherChromeWindow : ChromeWindow);
        test.Time.Advance(ExternalBrowserSession.FindInterval);
        test.Windows.Show("chrome.exe", secondWindowFirst ? ChromeWindow : OtherChromeWindow);
        test.Time.Advance(ExternalBrowserSession.FindTimeout);

        Assert.False(first.CanBringToFront);
        Assert.False(second.CanBringToFront);
        Assert.False(first.IsFindingWindow);
        Assert.False(second.IsFindingWindow);
        Assert.Equal(SessionState.Connected, first.State);
        Assert.Equal(SessionState.Connected, second.State);

        // Connecting, Connected, the search given up when the second one began, and the contest over once neither runs.
        Assert.Equal(4, changes);
        Assert.False(first.IsWindowSearchContested);
        Assert.False(second.IsWindowSearchContested);
        Assert.Empty(test.Windows.Tracked);
        Assert.Equal(0, test.Time.PendingTimers);

        await second.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(test.Windows.CloseRequests);
        await first.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(test.Windows.CloseRequests);
        Assert.Empty(test.Windows.Activated);
        Assert.True(test.Windows.IsOpen(ChromeWindow) && test.Windows.IsOpen(OtherChromeWindow));
    }

    /// <summary>
    /// Re-review fix (the reviewer's repro): the period is half open for the session too. A's last tick falls due exactly at
    /// the end of its period; B starts at that instant — the register no longer counts A, so B is not contested — and B's
    /// window shows before A's tick runs. A takes no window then (closing A's tab would have closed B's window); B tracks it.
    /// </summary>
    [Fact]
    public async Task TheTickAtTheEndOfThePeriod_TakesNoWindow()
    {
        var context = new QueuedSynchronizationContext();
        var test = new Harness(context);
        var first = test.Create(TestApp.DeviceLink(DeviceId));
        first.Connect();
        test.Time.Advance(ExternalBrowserSession.FindTimeout - ExternalBrowserSession.FindInterval);
        context.RunAll();
        test.Time.Advance(ExternalBrowserSession.FindInterval); // The 20th tick (now == Ends) waits on the UI context.
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", OtherChromeWindow);
        var second = test.Create(TestApp.DeviceLink("rv-test-device-0002efgh"));
        second.Connect();
        Assert.False(second.IsWindowSearchContested);
        context.RunAll();

        Assert.False(first.CanBringToFront);
        Assert.False(first.IsFindingWindow);
        await first.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(test.Windows.CloseRequests);

        test.Time.Advance(ExternalBrowserSession.FindInterval);
        context.RunAll();
        Assert.True(second.CanBringToFront);
    }

    /// <summary>
    /// Re-review fix: a contested tab offers no [다시 열기] while a search of its browser still runs — each press would only
    /// add another window of the same device — and says so once none runs any more (a later start extends the wait).
    /// </summary>
    [Fact]
    public void ContestedSearch_HoldsBackReopening_UntilNoSearchOfThatBrowserRuns()
    {
        var test = new Harness();
        var first = test.Create(TestApp.DeviceLink(DeviceId));
        var second = test.Create(TestApp.DeviceLink("rv-test-device-0002efgh"));
        var third = test.Create(TestApp.DeviceLink("rv-test-device-0003ijkl"));
        first.Connect(); // Its period: 0 … 10 s.
        Assert.False(first.IsWindowSearchContested);
        test.Time.Advance(TimeSpan.FromSeconds(3));
        second.Connect(); // 3 … 13 s: both contested.
        Assert.True(first.IsWindowSearchContested);
        Assert.True(second.IsWindowSearchContested);
        Assert.False(first.IsFindingWindow);
        var changes = 0;
        first.StateChanged += (_, _) => changes++;

        test.Time.Advance(TimeSpan.FromSeconds(7)); // 10 s: the first's own period is over, the second's goes on.
        Assert.True(first.IsWindowSearchContested);
        test.Time.Advance(TimeSpan.FromSeconds(2));
        third.Connect(); // 12 … 22 s: contested with the second (and the first waits for it too).
        test.Time.Advance(TimeSpan.FromSeconds(1)); // 13 s.
        Assert.True(first.IsWindowSearchContested);
        Assert.Equal(0, changes);

        test.Time.Advance(TimeSpan.FromSeconds(9)); // 22 s: none runs any more.
        Assert.False(first.IsWindowSearchContested);
        Assert.False(second.IsWindowSearchContested);
        Assert.False(third.IsWindowSearchContested);
        Assert.Equal(1, changes);
        Assert.Equal(0, test.Time.PendingTimers);
        Assert.Contains(test.Log.Entries, entry => entry.Message.Contains("can be reopened", StringComparison.Ordinal));
    }

    /// <summary>
    /// Review fix A1: a window found before another search of the same browser began is released (not closed) when it
    /// begins — it could be the other start's window as well.
    /// </summary>
    [Fact]
    public async Task WindowFoundBeforeAnotherSearchBegan_IsReleased_NotClosed()
    {
        var test = new Harness();
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", ChromeWindow);
        var first = test.Create(TestApp.DeviceLink(DeviceId));
        first.Connect();
        test.Time.Advance(ExternalBrowserSession.FindInterval);
        Assert.True(first.CanBringToFront);
        var changes = 0;
        first.StateChanged += (_, _) => changes++;

        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", OtherChromeWindow);
        var second = test.Create(TestApp.DeviceLink("rv-test-device-0002efgh"));
        second.Connect();

        Assert.False(first.CanBringToFront); // At once: the register tells the running search when the other begins.
        Assert.Equal(1, changes);
        Assert.False(first.BringToFront());
        test.Time.Advance(ExternalBrowserSession.FindTimeout);
        Assert.False(second.CanBringToFront);
        Assert.Equal(SessionState.Connected, first.State); // Released, not "closed".

        await first.CloseAsync(TimeSpan.FromSeconds(5));
        await second.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(test.Windows.CloseRequests);
        Assert.Empty(test.Windows.Activated);
    }

    /// <summary>
    /// Review fix A1: the search goes on for the whole 10 seconds — a second new window before it ends (the user opened
    /// one) releases the window found first, and the tab closes none.
    /// </summary>
    [Fact]
    public async Task AnotherNewWindowBeforeTheSearchEnds_ReleasesTheFoundOne()
    {
        var test = new Harness();
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", ChromeWindow);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();
        test.Time.Advance(ExternalBrowserSession.FindInterval);
        Assert.True(session.CanBringToFront);

        test.Time.Advance(TimeSpan.FromSeconds(6));
        test.Windows.Show("chrome.exe", OtherChromeWindow); // The user's own new window, before the search ended.
        test.Time.Advance(ExternalBrowserSession.FindInterval);

        Assert.False(session.CanBringToFront);
        Assert.Equal(0, test.Time.PendingTimers);
        await session.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Empty(test.Windows.CloseRequests);
    }

    /// <summary>Once the search ended, a new window of that browser (the user's) changes nothing: the found one stays tracked.</summary>
    [Fact]
    public void AnotherNewWindowAfterTheSearchEnded_ChangesNothing()
    {
        var test = new Harness();
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", ChromeWindow);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();
        test.Time.Advance(ExternalBrowserSession.FindTimeout);

        test.Windows.Show("chrome.exe", OtherChromeWindow);
        test.Time.Advance(ExternalBrowserSession.AliveInterval * 3);

        Assert.True(session.CanBringToFront);
        Assert.Equal(1, test.Time.PendingTimers); // Only the alive check.
        Assert.True(session.BringToFront());
        Assert.Equal([ChromeWindow], test.Windows.Activated);
    }

    /// <summary>
    /// Review fix A1: a window another tab tracks is never a candidate — here it was hidden for a moment while the second
    /// tab started (so it is new to that tab's search); the second tab tracks its own window only.
    /// </summary>
    [Fact]
    public async Task WindowTrackedByAnotherSession_IsNoCandidate()
    {
        var test = new Harness();
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", ChromeWindow);
        var first = test.Create(TestApp.DeviceLink(DeviceId));
        first.Connect();
        test.Time.Advance(ExternalBrowserSession.FindTimeout);
        Assert.True(first.CanBringToFront);

        test.Windows.Close(ChromeWindow); // Hidden while the second tab starts (between two alive checks of the first).
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", OtherChromeWindow);
        var second = test.Create(TestApp.DeviceLink("rv-test-device-0002efgh"));
        second.Connect();
        test.Windows.Show("chrome.exe", ChromeWindow);
        test.Time.Advance(ExternalBrowserSession.FindTimeout);

        Assert.True(first.CanBringToFront);
        Assert.True(second.CanBringToFront);
        await second.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([OtherChromeWindow], test.Windows.CloseRequests);
        Assert.True(test.Windows.IsOpen(ChromeWindow));
        Assert.True(first.BringToFront());
        Assert.Equal([ChromeWindow], test.Windows.Activated);
    }

    /// <summary>Searches of different browsers never collide: each tracks its own window.</summary>
    [Fact]
    public void SearchesOfDifferentBrowsers_BothTrack()
    {
        var test = new Harness();
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", ChromeWindow);
        var chrome = test.Create(TestApp.DeviceLink(DeviceId));
        chrome.Connect();
        test.Probe.SetDefault(BrowserKind.Edge); // The automatic rule now picks Edge (the default browser).
        test.Windows.OnStart = () => test.Windows.Show("msedge.exe", EdgeWindow);
        var edge = test.Create(TestApp.DeviceLink("rv-test-device-0002efgh"));
        edge.Connect();

        test.Time.Advance(ExternalBrowserSession.FindTimeout);

        Assert.True(chrome.CanBringToFront);
        Assert.True(edge.CanBringToFront);
        Assert.Equal([ChromeWindow, EdgeWindow], test.Windows.Tracked.Order());
    }

    [Fact]
    public void Reconnect_AfterTheWindowClosed_OpensAgain()
    {
        var test = new Harness();
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", ChromeWindow);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();
        test.Time.Advance(ExternalBrowserSession.FindInterval);
        test.Windows.Close(ChromeWindow);
        test.Time.Advance(ExternalBrowserSession.AliveInterval);

        session.Reconnect();

        Assert.Equal(2, test.Windows.Started.Count);
        Assert.Equal(SessionState.Connected, session.State);
        Assert.Equal(GoogleRemoteProblem.None, session.Problem);
        Assert.Empty(test.Windows.CloseRequests);
    }

    /// <summary>The timers hand every tick to the UI thread's context; a tick of a search that stopped meanwhile is ignored.</summary>
    [Fact]
    public async Task Ticks_RunOnTheUiContext_AndLateOnesAreIgnored()
    {
        var context = new QueuedSynchronizationContext();
        var test = new Harness(context);
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", ChromeWindow);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();

        test.Time.Advance(ExternalBrowserSession.FindInterval);
        Assert.Equal(1, context.Pending);
        Assert.Equal(0, test.Windows.FindCalls); // Nothing ran on the timer's thread.

        await session.CloseAsync(TimeSpan.FromSeconds(5));
        context.RunAll();

        Assert.Equal(0, test.Windows.FindCalls);
        Assert.False(session.CanBringToFront);
        Assert.Empty(test.Windows.CloseRequests);
    }

    [Fact]
    public void NoUiContext_OpensWithoutTracking()
    {
        var test = new Harness(uiContext: null);
        var session = test.Create(TestApp.DeviceLink(DeviceId));

        session.Connect();

        Assert.Equal(SessionState.Connected, session.State);
        Assert.False(session.IsFindingWindow);
        Assert.Equal(0, test.Time.PendingTimers);
    }

    [Fact]
    public void Dispose_StopsTrackingAndClosesNothing()
    {
        var test = new Harness();
        test.Windows.OnStart = () => test.Windows.Show("chrome.exe", ChromeWindow);
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();
        test.Time.Advance(ExternalBrowserSession.FindInterval);

        session.Dispose();

        Assert.Equal(0, test.Time.PendingTimers);
        Assert.Empty(test.Windows.CloseRequests);
        Assert.Throws<ObjectDisposedException>(session.Connect);
    }

    [Fact]
    public void RemoteScreenCalls_DoNothing()
    {
        var test = new Harness();
        var session = test.Create(TestApp.DeviceLink(DeviceId));
        session.Connect();

        session.FocusSession();
        session.UpdateDisplay(new SessionDisplay(1600, 900, 100));

        Assert.Single(test.Windows.Started);
        Assert.Empty(test.Windows.Activated);
    }

    [Fact]
    public void RdpConnection_IsRefused()
    {
        var test = new Harness();
        var rdp = InheritanceResolver.ResolveForQuickConnect(SettingsSet.Default, "rv-smoke.invalid", 3389);

        Assert.Throws<ArgumentException>(() => new ExternalBrowserSession(
            rdp, test.Probe, test.Windows, test.Searches, test.Time, test.Context, new TestLogger<ExternalBrowserSession>()));
    }

    /// <summary>
    /// The pieces of browser window sessions: fake windows, a fake PC, the app's register of window searches, a manual
    /// clock and a UI context that runs posts at once. Every session it creates shares them (like the app's).
    /// </summary>
    private sealed class Harness(SynchronizationContext? uiContext)
    {
        public Harness()
            : this(new ImmediateSynchronizationContext())
        {
        }

        public FakeExternalWindows Windows { get; } = new();

        public FakeComponentProbe Probe { get; } = new();

        public BrowserWindowSearches Searches { get; } = new();

        public ManualTimeProvider Time { get; } = new();

        public SynchronizationContext? Context { get; } = uiContext;

        public TestLogger<ExternalBrowserSession> Log { get; } = new();

        /// <param name="deviceUrl">The stored device link (anything a hand-edited file may hold).</param>
        /// <param name="launch">The stored way of opening: the browser window session never reads it (GR.md §9).</param>
        public ExternalBrowserSession Create(string? deviceUrl, GoogleRemoteLaunch launch = GoogleRemoteLaunch.InApp)
        {
            var connection = InheritanceResolver.ResolveGoogleRemoteQuickConnect(SettingsSet.Default, "Google 원격 · test", new GoogleRemoteSettings()) with
            {
                // Set directly (not through the resolver): a stored link may be anything a hand-edited file holds.
                GoogleRemote = new GoogleRemoteSettings { DeviceUrl = deviceUrl, Launch = launch },
            };
            return new ExternalBrowserSession(connection, Probe, Windows, Searches, Time, Context, Log);
        }
    }
}
