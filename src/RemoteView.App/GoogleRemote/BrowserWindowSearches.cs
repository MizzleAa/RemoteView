namespace RemoteView.App.GoogleRemote;

/// <summary>
/// The register of browser window searches (GR-02, docs/plans/GR.md §5.6, review fix A1) — one for the whole app. A
/// browser window session (A) finds the window it opened by comparing that browser's windows before and after its
/// start; two searches of the same browser that run at the same time cannot tell their windows apart (each could take
/// the other's window and close it with its own tab). So:
/// <list type="bullet">
/// <item>
/// Searches of one executable whose periods overlap are all <b>contested</b> and none of them tracks a window: a new
/// search is contested at once, and every running one is told (<c>onContested</c>, once). An earlier search of the same
/// session counts too ([다시 열기] while it searched), also one that its session gave up meanwhile: a search's period is
/// fixed when it begins and lasts until it ends, whatever its session does.
/// </item>
/// <item>A window that another session tracks is never a candidate (<see cref="IsTrackedByAnother"/>).</item>
/// <item>
/// A period is half open: it counts from its start until just before <see cref="Search.Ends"/>. At <c>Ends</c> it is over
/// for everyone — the register no longer counts it against a new search, and its session takes no candidate any more
/// (re-review fix: a window that opens from then on may be another search's).
/// </item>
/// <item>A contested session waits until no search of its browser runs (<see cref="BusyUntil"/>) before it offers to reopen.</item>
/// </list>
/// Pure logic, no Win32 (the windows themselves are <see cref="IExternalWindows"/>'s). UI thread only.
/// </summary>
internal sealed class BrowserWindowSearches
{
    private readonly List<Search> _searches = [];

    /// <summary>Window → the session that tracks it.</summary>
    private readonly Dictionary<nint, Guid> _tracked = [];

    /// <summary>
    /// Registers the search of <paramref name="sessionId"/> for a new window of <paramref name="executableName"/>
    /// ("chrome.exe", case ignored) from <paramref name="now"/> for <paramref name="period"/>. When another search of that
    /// executable has not ended yet, both are contested: the new one is returned contested (its callback is not called)
    /// and the running one's <c>onContested</c> runs now, once.
    /// </summary>
    public Search Begin(Guid sessionId, string executableName, DateTimeOffset now, TimeSpan period, Action onContested)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableName);
        ArgumentNullException.ThrowIfNull(onContested);
        _searches.RemoveAll(search => search.Ends <= now);
        var search = new Search(sessionId, executableName, now + period, onContested);
        var overlapping = _searches
            .Where(other => string.Equals(other.ExecutableName, executableName, StringComparison.OrdinalIgnoreCase))
            .ToList();
        _searches.Add(search);
        if (overlapping.Count > 0)
        {
            search.Contest(notify: false);
            foreach (var other in overlapping)
            {
                // A callback may stop its session's tracking (and release a window): the list above is a copy.
                other.Contest(notify: true);
            }
        }

        return search;
    }

    /// <summary>Another session tracks <paramref name="window"/>: it is never a candidate of <paramref name="sessionId"/>'s search.</summary>
    public bool IsTrackedByAnother(Guid sessionId, nint window) => _tracked.TryGetValue(window, out var owner) && owner != sessionId;

    /// <summary>
    /// When the last search of <paramref name="executableName"/> that still runs at <paramref name="now"/> ends (null: none
    /// runs) — until then a new search of that browser would be contested.
    /// </summary>
    public DateTimeOffset? BusyUntil(string executableName, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableName);
        DateTimeOffset? until = null;
        foreach (var search in _searches)
        {
            if (search.Ends > now && string.Equals(search.ExecutableName, executableName, StringComparison.OrdinalIgnoreCase)
                && (until is null || search.Ends > until))
            {
                until = search.Ends;
            }
        }

        return until;
    }

    /// <summary>
    /// <paramref name="sessionId"/> tracks <paramref name="window"/> from now on. False (nothing changes) when another
    /// session tracks it already.
    /// </summary>
    public bool TryTrack(Guid sessionId, nint window)
    {
        if (IsTrackedByAnother(sessionId, window))
        {
            return false;
        }

        _tracked[window] = sessionId;
        return true;
    }

    /// <summary><paramref name="sessionId"/> no longer tracks <paramref name="window"/> (released, closed, or gone).</summary>
    public void Release(Guid sessionId, nint window)
    {
        if (_tracked.TryGetValue(window, out var owner) && owner == sessionId)
        {
            _tracked.Remove(window);
        }
    }

    /// <summary>One session's search for its new browser window, from its start for a fixed period.</summary>
    internal sealed class Search
    {
        private Action? _onContested;

        internal Search(Guid sessionId, string executableName, DateTimeOffset ends, Action onContested)
        {
            SessionId = sessionId;
            ExecutableName = executableName;
            Ends = ends;
            _onContested = onContested;
        }

        public Guid SessionId { get; }

        public string ExecutableName { get; }

        /// <summary>
        /// When the period ends: until just before then a new search of the same executable is contested with this one, and
        /// from then on this one takes no candidate (half open, like the register's own rule).
        /// </summary>
        public DateTimeOffset Ends { get; }

        /// <summary>Another search of the same executable overlapped this one: it tracks no window.</summary>
        public bool IsContested { get; private set; }

        /// <summary>
        /// The session stopped looking (it found its window and the period ended, gave up, reopened, closed): it is not told
        /// any more. Its period still counts against the searches that begin before it ends.
        /// </summary>
        public void Detach() => _onContested = null;

        internal void Contest(bool notify)
        {
            if (IsContested)
            {
                return;
            }

            IsContested = true;
            var callback = _onContested;
            _onContested = null;
            if (notify)
            {
                callback?.Invoke();
            }
        }
    }
}
