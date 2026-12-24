using System.IO;
using Microsoft.Extensions.Logging;
using RemoteView.App.Services;
using RemoteView.App.Sessions;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Core.Sessions;

namespace RemoteView.App.GoogleRemote;

/// <summary>
/// A Google Remote session in a browser window (A, GR-02, docs/plans/GR.md §5.6) — the emergency way since the user decision
/// of 2026-12-21 (§9: every connection opens in the app; this session is made only for "브라우저로 열기"). <see cref="Connect"/>
/// picks the browser (D16, always the automatic rule), lists that browser's windows, starts it with one argument —
/// <c>--app=</c> and the checked start address (<see cref="GoogleRemoteLink.StartUrl"/>) — and is Connected at once. Then
/// it looks for the new window every
/// <see cref="FindInterval"/> for the whole <see cref="FindTimeout"/> (review fix A1):
/// <list type="bullet">
/// <item>The first new window is tracked at once (<see cref="CanBringToFront"/>); a second new window before the search
/// ends — the user opened one, or another start of that browser — releases it: never a guess.</item>
/// <item>The search is registered in <see cref="BrowserWindowSearches"/>: when another search of the same browser overlaps
/// it (another session, or this one's earlier search), neither tracks a window, and a window another session tracks is
/// never a candidate. A contested session offers no [다시 열기] until no search of that browser runs any more
/// (<see cref="IsWindowSearchContested"/>).</item>
/// <item>The period is half open: from <see cref="BrowserWindowSearches.Search.Ends"/> on no candidate is taken, the
/// same instant the register stops counting it (re-review fix).</item>
/// </list>
/// A tracked window is checked every <see cref="AliveInterval"/> once the search ended (and at every search tick before);
/// when it closes the session is Disconnected with <see cref="GoogleRemoteProblem.WindowClosed"/>. An untracked session
/// stays Connected and touches no window. Closing the tab, [연결 끊기] and app exit close only the tracked window
/// (WM_CLOSE, not waited for). The window is never pulled into the app (no SetParent, ADR-0006). The timers fire on the
/// thread pool and hand every tick to the UI thread's context; a tick of a stopped search is ignored (token). UI thread only.
/// </summary>
internal sealed class ExternalBrowserSession : IBrowserWindowSession
{
    /// <summary>How often the new browser window is looked for.</summary>
    public static readonly TimeSpan FindInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// How long the new browser window is looked for (GR-S0: about 550 ms with a separate profile). The search goes on for
    /// this long even after a window was found, so that a second new window can still release it.
    /// </summary>
    public static readonly TimeSpan FindTimeout = TimeSpan.FromSeconds(10);

    /// <summary>How often the tracked window is checked.</summary>
    public static readonly TimeSpan AliveInterval = TimeSpan.FromSeconds(2);

    private const string AppSwitch = "--app=";

    private readonly GoogleRemoteSettings _settings;
    private readonly IComponentProbe _probe;
    private readonly IExternalWindows _windows;
    private readonly BrowserWindowSearches _searches;
    private readonly TimeProvider _time;
    private readonly SynchronizationContext? _uiContext;
    private readonly ILogger _logger;

    /// <summary>Every new window the running search has seen (a second one releases the first).</summary>
    private readonly HashSet<nint> _seen = [];

    /// <summary>The executable whose windows are looked for, and its windows just before the start.</summary>
    private string? _executableName;
    private IReadOnlySet<nint>? _before;

    /// <summary>The running search (null once it ended, gave up or was contested).</summary>
    private BrowserWindowSearches.Search? _search;

    /// <summary>
    /// The browser whose overlapping searches made this one contested: set until none of them runs any more (the
    /// placeholder does not offer [다시 열기] meanwhile, re-review fix). Null otherwise.
    /// </summary>
    private string? _contestedExecutable;

    /// <summary>The tracked browser window, or null.</summary>
    private nint? _window;

    private ITimer? _timer;

    /// <summary>Identifies <see cref="_timer"/>: a tick posted by a timer that was stopped meanwhile is ignored.</summary>
    private object? _timerToken;

    private bool _closed;
    private bool _disposed;

    /// <param name="connection">A Google Remote connection (its device link decides what opens; its stored way is not read).</param>
    /// <param name="probe">Finds the browsers (registry and files only), at every start (D16).</param>
    /// <param name="windows">The Win32 side.</param>
    /// <param name="searches">The app's register of window searches (shared by every browser window session).</param>
    /// <param name="time">The clock of the window search and check.</param>
    /// <param name="uiContext">The UI thread's context the timers hand their ticks to; without one the window is not tracked.</param>
    /// <param name="logger">Never gets the device link: only its short id.</param>
    public ExternalBrowserSession(
        ResolvedConnection connection,
        IComponentProbe probe,
        IExternalWindows windows,
        BrowserWindowSearches searches,
        TimeProvider time,
        SynchronizationContext? uiContext,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(searches);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        if (connection.Protocol != ConnectionProtocol.GoogleRemote || connection.GoogleRemote is not { } settings)
        {
            throw new ArgumentException("The connection is not a Google Remote connection.", nameof(connection));
        }

        _settings = settings;
        _probe = probe;
        _windows = windows;
        _searches = searches;
        _time = time;
        _uiContext = uiContext;
        _logger = logger;
        ConnectionId = connection.ConnectionId;
        DisplayName = connection.Name;
        DeviceUrl = GoogleRemoteLink.TryNormalizeDeviceUrl(settings.DeviceUrl, out var deviceUrl) ? deviceUrl : null;
    }

    public event EventHandler? StateChanged;

    /// <summary>Never raised: the remote desktop is in the browser window, which keeps its own keys.</summary>
    public event EventHandler? FocusReleased
    {
        add { }
        remove { }
    }

    public Guid Id { get; } = Guid.NewGuid();

    public Guid? ConnectionId { get; }

    public string DisplayName { get; }

    public SessionState State { get; private set; } = SessionState.Idle;

    public DateTimeOffset? ConnectedAt { get; private set; }

    /// <summary>Always a browser window.</summary>
    public GoogleRemoteLaunch Launch => GoogleRemoteLaunch.Browser;

    /// <summary>The device link it opens (normalized), or null for the device list. A browser window never reports another one.</summary>
    public string? DeviceUrl { get; }

    public GoogleRemoteProblem Problem { get; private set; }

    public bool CanBringToFront => _window is not null;

    public BrowserKind? Browser { get; private set; }

    public bool IsFindingWindow => _search is not null && _window is null;

    public bool IsWindowSearchContested => _contestedExecutable is not null;

    /// <summary>Opens the browser window (once; use <see cref="Reconnect"/> for another one).</summary>
    public void Connect()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_closed || State is SessionState.Connecting or SessionState.Connected)
        {
            return;
        }

        Open();
    }

    /// <summary>
    /// [다시 열기]: opens a new browser window. The tracked one, if any, is asked to close first (the tab stands for one
    /// window); a window that was never tracked stays as it is. Within <see cref="FindTimeout"/> of the previous start
    /// the new search overlaps that one's period, so the new window is not tracked (review fix A1).
    /// </summary>
    public void Reconnect()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_closed)
        {
            return;
        }

        if (_window is { } window)
        {
            _windows.RequestClose(window);
            _logger.LogInformation("Google Remote session {SessionId}: its browser window was asked to close before reopening", Id);
        }

        Open();
    }

    /// <summary>[연결 끊기] ("창 닫기"): asks only the tracked window to close and ends the session.</summary>
    public void Disconnect()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_closed || State is not (SessionState.Connecting or SessionState.Connected))
        {
            return;
        }

        var closed = CloseTrackedWindow();
        ConnectedAt = null;
        Problem = GoogleRemoteProblem.None;
        _logger.LogInformation("Google Remote session {SessionId} ended by the user (browser window closed: {Closed})", Id, closed);
        SetState(SessionState.Disconnected);
    }

    /// <summary>Restores the tracked window and brings it to the front; false (and Disconnected) when it is gone.</summary>
    public bool BringToFront()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_closed || _window is not { } window)
        {
            return false;
        }

        if (!_windows.IsAlive(window))
        {
            WindowClosed();
            return false;
        }

        var activated = _windows.Activate(window);
        _logger.LogDebug("Google Remote session {SessionId}: browser window brought to the front ({Activated})", Id, activated);
        return activated;
    }

    /// <summary>No remote screen in the app: nothing to focus.</summary>
    public void FocusSession()
    {
    }

    /// <summary>The browser window has its own size.</summary>
    public void UpdateDisplay(SessionDisplay display)
    {
    }

    /// <summary>Tab closed or app exit: asks only the tracked window to close (not waited for) and stops tracking.</summary>
    public Task CloseAsync(TimeSpan timeout)
    {
        if (_closed || _disposed)
        {
            return Task.CompletedTask;
        }

        _closed = true;
        var closed = CloseTrackedWindow();
        _logger.LogInformation("Google Remote session {SessionId} closed (browser window closed: {Closed})", Id, closed);
        if (State is SessionState.Connecting or SessionState.Connected)
        {
            ConnectedAt = null;
            SetState(SessionState.Disconnected);
        }

        return Task.CompletedTask;
    }

    /// <summary>Stops tracking. Never closes a window (that is <see cref="CloseAsync"/>'s job).</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopTracking();
    }

    private string DeviceForLog => DeviceUrl is null ? "the device list" : "device …" + GoogleRemoteLink.ShortId(DeviceUrl);

    private void Open()
    {
        StopTracking();
        Problem = GoogleRemoteProblem.None;
        ConnectedAt = null;
        SetState(SessionState.Connecting);

        var selection = BrowserSelection.Choose(_probe);
        Browser = selection.Browser;
        if (selection.Path is not { } executable)
        {
            Problem = GoogleRemoteProblem.BrowserMissing;
            _logger.LogWarning("Google Remote session {SessionId}: no browser to open (neither Microsoft Edge nor Google Chrome)", Id);
            SetState(SessionState.Error);
            return;
        }

        var executableName = Path.GetFileName(executable);
        var before = _windows.Snapshot(executableName);

        // One argument only, built from the checked start address: no other switch can reach the command line.
        if (!_windows.Start(executable, [AppSwitch + GoogleRemoteLink.StartUrl(_settings)]))
        {
            Problem = GoogleRemoteProblem.LaunchFailed;
            _logger.LogWarning("Google Remote session {SessionId}: {Browser} could not be started", Id, selection.Browser);
            SetState(SessionState.Error);
            return;
        }

        ConnectedAt = _time.GetUtcNow();
        _logger.LogInformation("Google Remote session {SessionId}: {Browser} window opened for {Device}", Id, selection.Browser, DeviceForLog);
        StartSearch(executableName, before);
        SetState(SessionState.Connected);
    }

    private void StartSearch(string executableName, IReadOnlySet<nint> before)
    {
        if (_uiContext is null)
        {
            // The ticks could only run on the thread pool: rather not track than touch the session off the UI thread.
            // The app says once at startup that it has no UI context (AppServices), so this is only a debug line.
            _logger.LogDebug("Google Remote session {SessionId}: no UI thread context; its browser window is not tracked", Id);
            return;
        }

        var search = _searches.Begin(Id, executableName, _time.GetUtcNow(), FindTimeout, OnSearchContested);
        if (search.IsContested)
        {
            // Another start of this browser is still being looked for (another tab, or this one's previous window): the
            // new windows cannot be told apart, so none is tracked and no window will ever be closed for this tab.
            search.Detach();
            _logger.LogInformation("Google Remote session {SessionId}: another browser window search of {Executable} overlaps; its window is not tracked", Id, executableName);
            WaitWhileContested(executableName);
            return;
        }

        _search = search;
        _executableName = executableName;
        _before = before;
        StartTimer(FindInterval);
    }

    private void StartTimer(TimeSpan interval) => StartTimer(interval, interval);

    private void StartTimer(TimeSpan due, TimeSpan period)
    {
        StopTimer();
        var token = new object();
        _timerToken = token;
        _timer = _time.CreateTimer(OnTimer, token, due, period);
    }

    private void StopTimer()
    {
        _timer?.Dispose();
        _timer = null;
        _timerToken = null;
    }

    /// <summary>
    /// Forgets the window, the search and a contest it waits out (the window itself is not touched; the search's period
    /// still counts in the register).
    /// </summary>
    private void StopTracking()
    {
        StopTimer();
        EndSearch();
        _contestedExecutable = null;
        if (_window is { } window)
        {
            _searches.Release(Id, window);
            _windows.Forget(window);
            _window = null;
        }
    }

    /// <summary>
    /// The search was contested (re-review fix): the placeholder says so and offers no [다시 열기] until no search of
    /// <paramref name="executableName"/> runs any more — reopening meanwhile only adds another window of the same device.
    /// One timer waits for the last of them to end (and again when another began meanwhile).
    /// </summary>
    private void WaitWhileContested(string executableName)
    {
        _contestedExecutable = executableName;
        ContestGoesOn();
    }

    /// <summary>True (and the timer set) while a search of the contested browser still runs.</summary>
    private bool ContestGoesOn()
    {
        if (_contestedExecutable is not { } executable || _uiContext is null)
        {
            _contestedExecutable = null;
            return false;
        }

        var now = _time.GetUtcNow();
        if (_searches.BusyUntil(executable, now) is not { } until)
        {
            _contestedExecutable = null;
            return false;
        }

        StartTimer(until - now, Timeout.InfiniteTimeSpan);
        return true;
    }

    /// <summary>The search ends: no more candidates, no more notice from the register (its period still counts there).</summary>
    private void EndSearch()
    {
        _search?.Detach();
        _search = null;
        _executableName = null;
        _before = null;
        _seen.Clear();
    }

    /// <summary>
    /// Another search of the same browser began while this one runs (the register calls it at that moment, on the UI
    /// thread): a window found so far is released — not closed — and nothing is tracked.
    /// </summary>
    private void OnSearchContested()
    {
        if (_search is not { } search || _closed || _disposed)
        {
            return;
        }

        var released = _window is not null;
        StopTracking();
        _logger.LogInformation(
            "Google Remote session {SessionId}: another browser window search of the same browser began; no window is tracked (one was released: {Released})",
            Id,
            released);
        WaitWhileContested(search.ExecutableName);
        RaiseStateChanged();
    }

    /// <summary>A timer fired (a thread pool callback in the app): the tick runs on the UI thread's context.</summary>
    private void OnTimer(object? token)
    {
        if (_uiContext is not { } context)
        {
            return;
        }

        if (ReferenceEquals(SynchronizationContext.Current, context))
        {
            Tick(token);
        }
        else
        {
            context.Post(_ => Tick(token), null);
        }
    }

    private void Tick(object? token)
    {
        if (token is null || !ReferenceEquals(token, _timerToken) || _closed || _disposed)
        {
            return;
        }

        if (_window is { } window && !_windows.IsAlive(window))
        {
            WindowClosed();
            return;
        }

        if (_search is { } search)
        {
            Search(search);
            return;
        }

        if (_contestedExecutable is not null && !ContestGoesOn())
        {
            _logger.LogInformation("Google Remote session {SessionId}: no other browser window search runs any more; it can be reopened", Id);
            RaiseStateChanged();
        }
    }

    private void Search(BrowserWindowSearches.Search search)
    {
        if (_time.GetUtcNow() >= search.Ends)
        {
            // The period is over (half open, like the register's rule): no candidate any more — a window that opened since
            // its end may be another search's, which the register no longer saw as overlapping (re-review fix). A window
            // found before stays tracked.
            EndOfSearch();
            RaiseStateChanged();
            return;
        }

        foreach (var window in _windows.FindNew(_executableName!, _before!))
        {
            // A window another tab tracks is never this tab's (it may have been hidden while this one started).
            if (!_searches.IsTrackedByAnother(Id, window))
            {
                _seen.Add(window);
            }
        }

        if (_seen.Count > 1)
        {
            // Another window of that browser opened meanwhile: never guess (a wrong window would be closed with the tab).
            var count = _seen.Count;
            StopTracking();
            _logger.LogInformation("Google Remote session {SessionId}: {Count} new browser windows; none is tracked", Id, count);
            RaiseStateChanged();
            return;
        }

        if (_seen.Count == 1 && _window is null)
        {
            var candidate = _seen.First();
            if (!_searches.TryTrack(Id, candidate) || !_windows.Track(_executableName!, candidate))
            {
                // Gone already, or no longer that browser's window: nothing is tracked.
                _searches.Release(Id, candidate);
                StopTracking();
                _logger.LogInformation("Google Remote session {SessionId}: its new browser window could not be tracked", Id);
                RaiseStateChanged();
                return;
            }

            _window = candidate;
            _logger.LogInformation("Google Remote session {SessionId}: its browser window was found and is tracked", Id);
            RaiseStateChanged();
        }
    }

    /// <summary>
    /// The search's period is over: a window found in it stays tracked (checked every <see cref="AliveInterval"/> from now
    /// on); without one, nothing is tracked.
    /// </summary>
    private void EndOfSearch()
    {
        EndSearch();
        if (_window is null)
        {
            StopTracking();
            _logger.LogInformation("Google Remote session {SessionId}: no new browser window within {Seconds} s; not tracked", Id, (int)FindTimeout.TotalSeconds);
        }
        else
        {
            StartTimer(AliveInterval);
            _logger.LogDebug("Google Remote session {SessionId}: the window search ended; its browser window stays tracked", Id);
        }
    }

    /// <summary>The tracked window is gone (closed by the user or the browser).</summary>
    private void WindowClosed()
    {
        StopTracking();
        ConnectedAt = null;
        Problem = GoogleRemoteProblem.WindowClosed;
        _logger.LogInformation("Google Remote session {SessionId}: its browser window was closed", Id);
        SetState(SessionState.Disconnected);
    }

    /// <summary>Asks the tracked window (only that one) to close and stops tracking. True when there was one.</summary>
    private bool CloseTrackedWindow()
    {
        var window = _window;
        if (window is { } tracked)
        {
            // Before StopTracking: the Win32 side only closes a window it still tracks.
            _windows.RequestClose(tracked);
        }

        StopTracking();
        return window is not null;
    }

    private void SetState(SessionState state)
    {
        State = state;
        RaiseStateChanged();
    }

    /// <summary>Raises <see cref="StateChanged"/> after the session's own bookkeeping; a failing subscriber is logged and skipped.</summary>
    private void RaiseStateChanged()
    {
        if (StateChanged is not { } handler)
        {
            return;
        }

        foreach (var subscriber in handler.GetInvocationList())
        {
            try
            {
                ((EventHandler)subscriber)(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "A StateChanged subscriber of Google Remote session {SessionId} failed", Id);
            }
        }
    }
}
