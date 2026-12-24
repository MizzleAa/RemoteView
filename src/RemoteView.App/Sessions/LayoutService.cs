namespace RemoteView.App.Sessions;

/// <summary>Layout presets (LY-01, ADR-0003).</summary>
public enum LayoutPreset
{
    /// <summary>One pane: every session is a tab.</summary>
    Tabs,

    /// <summary>Two panes side by side.</summary>
    Columns2,

    /// <summary>Two panes on top of each other.</summary>
    Rows2,

    /// <summary>One tall pane on the left, two stacked panes on the right.</summary>
    OnePlusTwo,

    /// <summary>Four panes.</summary>
    Grid2x2,
}

/// <summary>
/// A rectangle on the screen in physical pixels: the coordinates of the cursor and of Win32 windows, the same on every
/// monitor whatever its scale (LY-07: where a detached window opens).
/// </summary>
public readonly record struct ScreenRect(int Left, int Top, int Width, int Height)
{
    /// <summary>
    /// This rectangle moved into <paramref name="area"/> (a monitor's work area) as little as possible, and shrunk to the
    /// area's size where it is larger: a detached window never opens under the taskbar or off screen (LY-07). Every point
    /// of the area that it covered stays covered (a tab dropped near the edge stays under the pointer). An empty area
    /// changes nothing.
    /// </summary>
    public ScreenRect FitInto(ScreenRect area)
    {
        if (area.Width <= 0 || area.Height <= 0)
        {
            return this;
        }

        var width = Math.Min(Width, area.Width);
        var height = Math.Min(Height, area.Height);
        return new ScreenRect(
            Math.Clamp(Left, area.Left, area.Left + area.Width - width),
            Math.Clamp(Top, area.Top, area.Top + area.Height - height),
            width,
            height);
    }
}

/// <summary>One pane: its sessions (tab order) and the session it shows.</summary>
public sealed class PaneState
{
    private readonly List<Guid> _sessionIds = [];

    internal PaneState(Guid id)
    {
        Id = id;
    }

    public Guid Id { get; }

    public IReadOnlyList<Guid> SessionIds => _sessionIds;

    public Guid? ActiveSessionId { get; internal set; }

    internal List<Guid> Sessions => _sessionIds;
}

/// <summary>A detached window (LY-07): one pane (a tab group) and where the window is on the screen.</summary>
public sealed class FloatingWindowState
{
    internal FloatingWindowState(Guid id, PaneState pane, ScreenRect? bounds)
    {
        Id = id;
        Pane = pane;
        Bounds = bounds;
    }

    public Guid Id { get; }

    public PaneState Pane { get; }

    /// <summary>Where the window opens (a drop point, or over the pane the session left), then where the user moved it.</summary>
    public ScreenRect? Bounds { get; internal set; }
}

/// <summary>
/// Pure layout state (docs/ARCHITECTURE.md §6.2): the preset and its panes (tab groups) in the main window, the detached
/// windows with one pane each (LY-07), and which pane and session are active. No UI types; the views follow
/// <see cref="Changed"/>. Every session is in exactly one pane; a detached window never stays empty (it closes when its
/// last session leaves).
/// <para>
/// Two active panes: <see cref="MainActivePaneId"/> is the main window's (new sessions open there unless a pane is given,
/// the main title and preset changes follow it) and <see cref="ActivePaneId"/> is the pane activated last, which may be a
/// detached window's (the active session: sidebar session actions, full screen, the accent underline). When the active
/// pane is a main pane both are the same.
/// </para>
/// <para>
/// A preset change touches the main panes only and moves as few sessions as possible (each move reparents an RDP
/// window, LY-04); the existing panes keep their order and ids:
/// </para>
/// <list type="bullet">
/// <item>Same number of panes: nothing moves, only the shape changes (empty panes stay empty).</item>
/// <item>Fewer panes: only the sessions of the panes that disappear move, to the end of the last kept pane. Tabs is this
/// case: every session ends up in one pane, in pane order, and the active session stays shown.</item>
/// <item>More panes: each new pane takes one session from the pane with the most sessions (two or more), the last one
/// that pane does not show; the shown session of every existing pane stays. Panes left empty show a hint.</item>
/// </list>
/// </summary>
public sealed class LayoutService
{
    private readonly List<PaneState> _panes;
    private readonly List<FloatingWindowState> _floating = [];
    private readonly Func<Guid> _newId;
    private Guid _mainActivePaneId;
    private Guid _activePaneId;

    /// <param name="newId">Pane and window id factory (tests pass a deterministic one).</param>
    public LayoutService(Func<Guid>? newId = null)
    {
        _newId = newId ?? Guid.NewGuid;
        _panes = [new PaneState(_newId())];
        _mainActivePaneId = _panes[0].Id;
        _activePaneId = _mainActivePaneId;
    }

    /// <summary>Raised after every change of panes, windows, tab order or activation (not for <see cref="SetFloatingBounds"/>).</summary>
    public event EventHandler? Changed;

    public LayoutPreset Preset { get; private set; } = LayoutPreset.Tabs;

    /// <summary>The panes of the main window (the preset), in layout order.</summary>
    public IReadOnlyList<PaneState> Panes => _panes;

    /// <summary>The detached windows (LY-07), in the order they were opened.</summary>
    public IReadOnlyList<FloatingWindowState> FloatingWindows => _floating;

    /// <summary>Every pane: the main window's in layout order, then the detached windows'.</summary>
    public IEnumerable<PaneState> AllPanes => _panes.Concat(_floating.Select(window => window.Pane));

    /// <summary>The pane activated last (a main pane or a detached window's): the active session is its shown one.</summary>
    public Guid ActivePaneId => _activePaneId;

    /// <summary>The main window's active pane: new sessions open here, the main title and preset changes follow it.</summary>
    public Guid MainActivePaneId => _mainActivePaneId;

    public PaneState ActivePane => FindPane(_activePaneId) ?? MainActivePane;

    public PaneState MainActivePane => _panes.Find(pane => pane.Id == _mainActivePaneId) ?? _panes[0];

    /// <summary>The session shown in the active pane (null when that pane is empty).</summary>
    public Guid? ActiveSessionId => ActivePane.ActiveSessionId;

    /// <summary>The session shown in the main window's active pane (null when that pane is empty).</summary>
    public Guid? MainActiveSessionId => MainActivePane.ActiveSessionId;

    public static int PaneCount(LayoutPreset preset) => preset switch
    {
        LayoutPreset.Tabs => 1,
        LayoutPreset.Columns2 or LayoutPreset.Rows2 => 2,
        LayoutPreset.OnePlusTwo => 3,
        LayoutPreset.Grid2x2 => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, null),
    };

    /// <summary>A main pane or a detached window's pane, or null.</summary>
    public PaneState? FindPane(Guid paneId) => _panes.Find(pane => pane.Id == paneId) ?? FloatingWindowOfPane(paneId)?.Pane;

    /// <summary>The pane (main or detached) that holds <paramref name="sessionId"/>, or null.</summary>
    public PaneState? PaneOf(Guid sessionId) => AllPanes.FirstOrDefault(pane => pane.Sessions.Contains(sessionId));

    public bool IsMainPane(Guid paneId) => _panes.Exists(pane => pane.Id == paneId);

    public FloatingWindowState? FindFloatingWindow(Guid windowId) => _floating.Find(window => window.Id == windowId);

    public FloatingWindowState? FloatingWindowOfPane(Guid paneId) => _floating.Find(window => window.Pane.Id == paneId);

    /// <summary>The detached window that holds <paramref name="sessionId"/>, or null (it is in the main window or unknown).</summary>
    public FloatingWindowState? FloatingWindowOf(Guid sessionId) => _floating.Find(window => window.Pane.Sessions.Contains(sessionId));

    /// <summary>
    /// The session the window holding <paramref name="sessionId"/> treats as its own: the shown session of its pane for a
    /// detached window, of the main active pane for the main window. Null when the session is unknown.
    /// </summary>
    public Guid? WindowActiveSessionId(Guid sessionId) =>
        FloatingWindowOf(sessionId) is { } window ? window.Pane.ActiveSessionId
        : PaneOf(sessionId) is null ? null
        : MainActiveSessionId;

    /// <summary>
    /// Adds a session at the end of a pane and shows it: the main window's active pane, or <paramref name="paneId"/> (a main
    /// pane or a detached window's) — a device that a page in that pane asked for opens next to the page (GR.md §9.7).
    /// </summary>
    public void AddSession(Guid sessionId, Guid? paneId = null)
    {
        if (PaneOf(sessionId) is not null)
        {
            throw new InvalidOperationException($"Session {sessionId} is already in the layout.");
        }

        var pane = paneId is not Guid id ? MainActivePane
            : FindPane(id) ?? throw new KeyNotFoundException($"Pane {id} does not exist.");
        pane.Sessions.Add(sessionId);
        pane.ActiveSessionId = sessionId;
        SetActive(pane.Id);
        OnChanged();
    }

    /// <summary>
    /// Removes a session. Its pane shows the next tab (or the previous one); main panes stay even when empty, a detached
    /// window closes with its last session.
    /// </summary>
    public void RemoveSession(Guid sessionId)
    {
        if (PaneOf(sessionId) is not { } pane)
        {
            return;
        }

        TakeOut(pane, sessionId);
        AfterLeaving(pane);

        // Keep an active session when another pane still has one (main panes first).
        if (ActivePane.ActiveSessionId is null && AllPanes.FirstOrDefault(candidate => candidate.ActiveSessionId is not null) is { } other)
        {
            SetActive(other.Id);
        }

        OnChanged();
    }

    /// <summary>
    /// Puts <paramref name="newSessionId"/> where <paramref name="oldSessionId"/> was: same pane, tab position and
    /// activation (a session recreated with new settings).
    /// </summary>
    public void ReplaceSession(Guid oldSessionId, Guid newSessionId)
    {
        if (PaneOf(oldSessionId) is not { } pane)
        {
            throw new KeyNotFoundException($"Session {oldSessionId} is not in the layout.");
        }

        if (PaneOf(newSessionId) is not null)
        {
            throw new InvalidOperationException($"Session {newSessionId} is already in the layout.");
        }

        pane.Sessions[pane.Sessions.IndexOf(oldSessionId)] = newSessionId;
        if (pane.ActiveSessionId == oldSessionId)
        {
            pane.ActiveSessionId = newSessionId;
        }

        OnChanged();
    }

    /// <summary>Shows a session in its pane and makes that pane active.</summary>
    public void Activate(Guid sessionId)
    {
        if (PaneOf(sessionId) is not { } pane || (pane.ActiveSessionId == sessionId && _activePaneId == pane.Id))
        {
            return;
        }

        pane.ActiveSessionId = sessionId;
        SetActive(pane.Id);
        OnChanged();
    }

    /// <summary>Makes a pane active (a click in an empty pane, or a detached window that became the active window).</summary>
    public void ActivatePane(Guid paneId)
    {
        if (FindPane(paneId) is null || _activePaneId == paneId)
        {
            return;
        }

        SetActive(paneId);
        OnChanged();
    }

    /// <summary>
    /// Moves a session to <paramref name="paneId"/> (a main pane or a detached window's) at <paramref name="index"/>
    /// (counted after the session was taken out, clamped) and shows it there. Within one pane this reorders the tabs. A
    /// detached window left empty closes.
    /// </summary>
    public void MoveSession(Guid sessionId, Guid paneId, int index)
    {
        if (PaneOf(sessionId) is not { } source)
        {
            throw new KeyNotFoundException($"Session {sessionId} is not in the layout.");
        }

        var target = FindPane(paneId) ?? throw new KeyNotFoundException($"Pane {paneId} does not exist.");
        if (ReferenceEquals(source, target))
        {
            source.Sessions.Remove(sessionId);
        }
        else
        {
            TakeOut(source, sessionId);
        }

        target.Sessions.Insert(Math.Clamp(index, 0, target.Sessions.Count), sessionId);
        target.ActiveSessionId = sessionId;
        if (!ReferenceEquals(source, target))
        {
            AfterLeaving(source);
        }

        SetActive(target.Id);
        OnChanged();
    }

    /// <summary>
    /// LY-07: moves a session into a new detached window (its only tab, shown) and makes that window's pane active.
    /// <paramref name="bounds"/> is where the window opens (null: the views choose). Returns the new window's id. A
    /// detached window left empty closes.
    /// </summary>
    public Guid DetachSession(Guid sessionId, ScreenRect? bounds)
    {
        if (PaneOf(sessionId) is not { } source)
        {
            throw new KeyNotFoundException($"Session {sessionId} is not in the layout.");
        }

        TakeOut(source, sessionId);
        var window = new FloatingWindowState(_newId(), new PaneState(_newId()), bounds);
        window.Pane.Sessions.Add(sessionId);
        window.Pane.ActiveSessionId = sessionId;
        _floating.Add(window);
        AfterLeaving(source);
        SetActive(window.Pane.Id);
        OnChanged();
        return window.Id;
    }

    /// <summary>
    /// LY-07: closes a detached window (the user closed it, or "메인 창으로 합치기"). Its sessions join the end of the main
    /// window's active pane in their order, the session it showed is shown there, and that pane becomes active.
    /// </summary>
    public void CloseFloating(Guid windowId)
    {
        if (FindFloatingWindow(windowId) is not { } window)
        {
            return;
        }

        var shown = window.Pane.ActiveSessionId;
        var target = Merge(window);
        if (shown is Guid id)
        {
            target.ActiveSessionId = id;
        }

        SetActive(target.Id);
        OnChanged();
    }

    /// <summary>
    /// LY-07 "분리된 창 n개 모두 합치기": every detached window closes and its sessions join the main window's active pane
    /// (window by window, in order). The active session stays shown: when it was in a detached window, the main pane shows
    /// it now.
    /// </summary>
    public void CloseAllFloating()
    {
        if (_floating.Count == 0)
        {
            return;
        }

        var active = IsMainPane(_activePaneId) ? null : ActiveSessionId;
        PaneState? target = null;
        foreach (var window in _floating.ToList())
        {
            target = Merge(window);
        }

        if (active is Guid id)
        {
            target!.ActiveSessionId = id;
        }

        SetActive(target!.Id);
        OnChanged();
    }

    /// <summary>Records where a detached window is now (the user moved or resized it). Not a layout change: no event.</summary>
    public void SetFloatingBounds(Guid windowId, ScreenRect bounds)
    {
        if (FindFloatingWindow(windowId) is { } window)
        {
            window.Bounds = bounds;
        }
    }

    /// <summary>Shows the next (or previous) tab of the active pane, wrapping around. False when there is nothing to switch.</summary>
    public bool ActivateNext(bool forward) => ActivateNext(_activePaneId, forward);

    /// <summary>
    /// Shows the next (or previous) tab of <paramref name="paneId"/> (Ctrl+Tab of the window that shows it), wrapping
    /// around, and makes that pane active. False when there is nothing to switch.
    /// </summary>
    public bool ActivateNext(Guid paneId, bool forward)
    {
        if (FindPane(paneId) is not { } pane || pane.Sessions.Count < 2 || pane.ActiveSessionId is not { } current)
        {
            return false;
        }

        var index = pane.Sessions.IndexOf(current);
        var next = (index + (forward ? 1 : -1) + pane.Sessions.Count) % pane.Sessions.Count;
        pane.ActiveSessionId = pane.Sessions[next];
        SetActive(pane.Id);
        OnChanged();
        return true;
    }

    /// <summary>Applies a preset to the main window, moving as few sessions as possible (see the class remarks).</summary>
    public void ApplyPreset(LayoutPreset preset)
    {
        var count = PaneCount(preset);
        var activeSession = MainActiveSessionId;
        var activePane = MainActivePane;

        if (_panes.Count > count)
        {
            // Fewer panes: only the sessions of the panes that disappear move, in order, to the last kept pane.
            var keep = _panes[count - 1];
            foreach (var pane in _panes.Skip(count).ToList())
            {
                keep.Sessions.AddRange(pane.Sessions);
                _panes.Remove(pane);
            }

            if (!_panes.Contains(activePane))
            {
                // The active pane disappeared: the pane that took its sessions shows the same session.
                activePane = keep;
                keep.ActiveSessionId = activeSession ?? keep.ActiveSessionId;
            }

            keep.ActiveSessionId ??= keep.Sessions.Count > 0 ? keep.Sessions[0] : null;
        }
        else
        {
            // More panes: each new pane takes one hidden session of the fullest pane (shown sessions stay where they
            // are). Same number of panes: nothing moves.
            while (_panes.Count < count)
            {
                var pane = new PaneState(_newId());
                var donor = _panes.Where(candidate => candidate.Sessions.Count >= 2).MaxBy(candidate => candidate.Sessions.Count);
                if (donor is not null)
                {
                    var moved = donor.Sessions.Last(id => id != donor.ActiveSessionId);
                    donor.Sessions.Remove(moved);
                    pane.Sessions.Add(moved);
                    pane.ActiveSessionId = moved;
                }

                _panes.Add(pane);
            }
        }

        Preset = preset;
        SetMainActive(activePane.Id);
        OnChanged();
    }

    /// <summary>Takes a session out of its pane; the pane then shows the next tab (or the previous one).</summary>
    private static void TakeOut(PaneState pane, Guid sessionId)
    {
        var index = pane.Sessions.IndexOf(sessionId);
        pane.Sessions.RemoveAt(index);
        if (pane.ActiveSessionId == sessionId)
        {
            pane.ActiveSessionId = pane.Sessions.Count == 0 ? null : pane.Sessions[Math.Min(index, pane.Sessions.Count - 1)];
        }
    }

    /// <summary>
    /// A session left <paramref name="pane"/> (closed, moved, detached). An emptied detached window closes. An emptied
    /// main active pane hands over to a main pane that still shows a session (the main title keeps a session).
    /// </summary>
    private void AfterLeaving(PaneState pane)
    {
        if (pane.Sessions.Count > 0)
        {
            return;
        }

        if (FloatingWindowOfPane(pane.Id) is { } window)
        {
            _floating.Remove(window);
            if (_activePaneId == pane.Id)
            {
                _activePaneId = _mainActivePaneId;
            }

            return;
        }

        if (pane.Id == _mainActivePaneId && _panes.Find(candidate => candidate.ActiveSessionId is not null) is { } shown)
        {
            SetMainActive(shown.Id);
        }
    }

    /// <summary>Moves a detached window's sessions to the end of the main active pane and forgets the window.</summary>
    private PaneState Merge(FloatingWindowState window)
    {
        var target = MainActivePane;
        target.Sessions.AddRange(window.Pane.Sessions);
        target.ActiveSessionId ??= target.Sessions.Count > 0 ? target.Sessions[0] : null;
        window.Pane.Sessions.Clear();
        window.Pane.ActiveSessionId = null;
        _floating.Remove(window);
        return target;
    }

    /// <summary>Makes a pane (main or detached) the active one; a main pane is also the main window's active pane.</summary>
    private void SetActive(Guid paneId)
    {
        _activePaneId = paneId;
        if (IsMainPane(paneId))
        {
            _mainActivePaneId = paneId;
        }
    }

    /// <summary>Changes the main window's active pane; the active pane follows when it was the main window's.</summary>
    private void SetMainActive(Guid paneId)
    {
        if (_activePaneId == _mainActivePaneId || FindPane(_activePaneId) is null)
        {
            _activePaneId = paneId;
        }

        _mainActivePaneId = paneId;
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
