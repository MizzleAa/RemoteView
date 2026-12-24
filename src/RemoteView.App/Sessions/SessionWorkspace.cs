using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Sessions;

/// <summary>What the session actions modal asked for (run after the modal closed, so the session has the focus).</summary>
public enum SessionAction
{
    Reconnect,
    Disconnect,

    /// <summary>RDP only.</summary>
    SendCtrlAltDel,

    /// <summary>RDP only.</summary>
    FullScreen,
    Edit,
    Save,
    Move,

    /// <summary>"새 창으로 분리" (LY-07).</summary>
    Detach,
    Close,

    /// <summary>"창으로 이동": the browser window of a Google Remote session (A) comes to the front.</summary>
    BringToFront,

    /// <summary>"브라우저로 열기": an in-app Google Remote session (B) opens in a browser window this time (the emergency way).</summary>
    OpenInBrowser,

    /// <summary>"앱 안에서 다시 열기": a Google Remote browser window session (A) opens in the app again (2026-12-21).</summary>
    ReopenInApp,
}

/// <summary>
/// The open sessions and their layout (docs/ARCHITECTURE.md §6): creates sessions through
/// <see cref="IRdpSessionFactory"/> or — for Google Remote connections, always in the app (docs/plans/GR.md §9) —
/// <see cref="IAppGoogleRemoteSessionFactory"/>, keeps
/// <see cref="PaneViewModel"/>s (main window) and <see cref="FloatingWindowViewModel"/>s (detached windows, LY-07) in sync
/// with <see cref="LayoutService"/>, and closes sessions in the order the RDP host needs (CloseAsync → layout → detach the
/// view → Dispose). Every running close is tracked, so app exit waits for tabs that were already closing (SS-11). The RDP
/// sessions to Tailscale addresses get the hints of their status screens (VP-03, <see cref="TailscaleSessionHints"/> —
/// never waited for). No WPF types: the views follow <see cref="LayoutChanged"/>. UI thread only.
/// </summary>
public sealed partial class SessionWorkspace : ObservableObject, ISessionWorkspace, ISessionActions
{
    /// <summary>
    /// How long a closing session may wait for OnDisconnected (docs/ARCHITECTURE.md §7). The session may take up to
    /// 2 seconds more when it has to call Disconnect after the timeout (IRdpSession.CloseAsync).
    /// </summary>
    public static readonly TimeSpan CloseTimeout = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How far apart a batch connect opens its sessions (CM-05, M4 D7): the first at once, then one per interval, so the
    /// RDP controls do not all start connecting (and asking for credentials) at the same moment.
    /// </summary>
    public static readonly TimeSpan BatchConnectInterval = TimeSpan.FromSeconds(1);

    private readonly IRdpSessionFactory _factory;
    private readonly IAppGoogleRemoteSessionFactory _googleFactory;
    private readonly IAppSettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly ICatalogService _catalog;
    private readonly ISessionViewRegistry _views;
    private readonly IKeyboardFocusState _focus;
    private readonly ITailscaleStatus _tailscale;
    private readonly ISystemLauncher _launcher;
    private readonly IClipboardText _clipboard;
    private readonly TimeProvider _time;
    private readonly ILogger<SessionWorkspace> _logger;
    private readonly Dictionary<Guid, string> _baseNames = [];

    /// <summary>The Tailscale hints of the RDP sessions to Tailscale addresses (VP-03).</summary>
    private readonly TailscaleSessionHints _hints;

    /// <summary>The close of each session that is closing (CloseAsync → layout → view → Dispose), until it finished.</summary>
    private readonly Dictionary<Guid, Task> _closing = [];

    /// <summary>The remote desktop size last logged per session (SS-06: one log line per change).</summary>
    private readonly Dictionary<Guid, (int Width, int Height)> _loggedRemoteSizes = [];

    /// <summary>The saved connections a batch connect still has to open, in order (M4 D7).</summary>
    private readonly Queue<Guid> _batch = new();

    /// <summary>The user confirmed the app exit: no new session is opened any more.</summary>
    private bool _shuttingDown;

    /// <summary>Waits <see cref="BatchConnectInterval"/> before the next connection of the batch (null: not waiting).</summary>
    private ITimer? _batchTimer;

    /// <summary>
    /// Identifies <see cref="_batchTimer"/>: a turn the timer handed to the UI thread runs only while it is still the
    /// current timer, so a turn that arrives after the batch was cancelled (or replaced) cannot open early.
    /// </summary>
    private object? _batchTimerToken;

    /// <summary>
    /// The UI thread's context, given by the composition root (<see cref="UiThreadContext"/>, one for the app at Normal
    /// priority, review fix A3 — the workspace never reads the creating thread's current context). The batch timer fires
    /// on the thread pool and hands every turn back to it, so a batch never creates a session (an RDP ActiveX) off the UI
    /// thread (rule 2, review fix m4). Null when the app has none: then a batch cannot start
    /// (<see cref="OpenSequentially"/> throws) instead of opening sessions on the timer's thread.
    /// </summary>
    private readonly SynchronizationContext? _uiContext;

    /// <summary>
    /// The session that gets the keyboard focus once its window (the main window or its detached window) is active again
    /// (review fix M1, ARCHITECTURE §6.3): its remote desktop appeared, or it was to be focused, while that window was in
    /// the background. Forgotten when the user moves the focus (a tab, a click into a pane) or another focus request
    /// comes, and used up when its window is activated.
    /// </summary>
    private Guid? _focusWhenActivated;

    /// <summary>
    /// The session the user waits for — always a Google Remote one, never RDP (ARCHITECTURE §6.3, GR.md §9.7):
    /// <list type="bullet">
    /// <item>The one that took the place of the tab the user was in (<see cref="Recreate"/>: [앱 안에서 다시 열기], [다시 연결],
    /// the session actions' "브라우저로 열기"): the keyboard focus left with the old view (review fix n8 of 2026-12-21).</item>
    /// <item>The tab of a device a page asked for in a new window (<see cref="OnInAppDeviceRequested"/>): a new tab, which
    /// covers the page — and the page may still count as focused (re-review fix N1) — or a tab of another window that shows
    /// the device already (N2).</item>
    /// </list>
    /// Its screen gets the focus once it settles: the status screen's first button as soon as the button row shows
    /// (<see cref="FocusWhenSettled"/>: a browser window's placeholder, an end, an error), a remote desktop by the rules of
    /// <see cref="OnSessionReady"/> — but a hidden tab never keeps the focus from it (<see cref="FocusKeeper"/>). Forgotten
    /// once that is decided, and when the user places the focus, another focus request comes, or the session closes.
    /// </summary>
    private Guid? _awaited;

    /// <summary>
    /// The session activated last, in any window (LY-07: it may be in a detached window): the sidebar's session actions
    /// and full screen, F11, Ctrl+., the accent underline, and the keyboard focus after a modal.
    /// </summary>
    [ObservableProperty]
    private SessionViewModel? _activeSession;

    /// <summary>The session shown in the main window's active pane: the main window's title and Ctrl+W there.</summary>
    [ObservableProperty]
    private SessionViewModel? _mainActiveSession;

    /// <summary>
    /// Creates the workspace: <paramref name="ui"/> is where batch connects open their later sessions;
    /// <paramref name="tailscale"/>, <paramref name="launcher"/> and <paramref name="clipboard"/> serve the Tailscale hints
    /// of the status screens (VP-03).
    /// </summary>
    public SessionWorkspace(
        IRdpSessionFactory factory,
        IAppGoogleRemoteSessionFactory googleFactory,
        IAppSettingsService settings,
        IDialogService dialogs,
        ICatalogService catalog,
        ISessionViewRegistry views,
        IKeyboardFocusState focus,
        ITailscaleStatus tailscale,
        ISystemLauncher launcher,
        IClipboardText clipboard,
        TimeProvider time,
        ILogger<SessionWorkspace> logger,
        UiThreadContext ui)
        : this(factory, googleFactory, settings, dialogs, catalog, views, focus, tailscale, launcher, clipboard, time, logger, ui?.Context)
    {
        ArgumentNullException.ThrowIfNull(ui);
    }

    /// <summary>Tests: <paramref name="uiContext"/> stands in for the UI thread's context.</summary>
    internal SessionWorkspace(
        IRdpSessionFactory factory,
        IAppGoogleRemoteSessionFactory googleFactory,
        IAppSettingsService settings,
        IDialogService dialogs,
        ICatalogService catalog,
        ISessionViewRegistry views,
        IKeyboardFocusState focus,
        ITailscaleStatus tailscale,
        ISystemLauncher launcher,
        IClipboardText clipboard,
        TimeProvider time,
        ILogger<SessionWorkspace> logger,
        SynchronizationContext? uiContext)
    {
        ArgumentNullException.ThrowIfNull(tailscale);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(clipboard);
        _factory = factory;
        _googleFactory = googleFactory;
        _settings = settings;
        _dialogs = dialogs;
        _catalog = catalog;
        _views = views;
        _focus = focus;
        _tailscale = tailscale;
        _launcher = launcher;
        _clipboard = clipboard;
        _time = time;
        _logger = logger;
        _uiContext = uiContext;

        // D5: Tailscale addresses; with the UI tests' switch also the .invalid smoke host (VPN.md §5.7). The hints run on
        // the UI context's next turn, after the state change that asked for them — for Connecting, after Connect() (m1).
        _hints = new TailscaleSessionHints(
            tailscale,
            logger,
            host => TailscaleSessionHints.IsTailscaleHost(host, TestSwitches.TailscaleAliasesInvalidHosts),
            uiContext);
        Layout = new LayoutService();
        Layout.Changed += OnLayoutChanged;
        _catalog.Catalog.Changed += OnCatalogChanged;
        OnLayoutChanged(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public event EventHandler? SessionsChanged;

    /// <inheritdoc />
    public event EventHandler? BatchChanged;

    /// <summary>
    /// Panes, detached windows, tab order or the shown sessions changed (after <see cref="Panes"/> and
    /// <see cref="FloatingWindows"/> were updated).
    /// </summary>
    public event EventHandler? LayoutChanged;

    /// <summary>
    /// The active session should get the keyboard focus (tab switch, move, detach, merge, close, it just reached the logon
    /// screen or the desktop, or its window became active while it waited for the focus).
    /// </summary>
    public event EventHandler? FocusRequested;

    /// <summary>
    /// A session of the main window released the keyboard focus (Ctrl+Alt+← / →): the shell moves it to the sidebar. A
    /// detached window's session raises <see cref="FloatingWindowViewModel.FocusReleased"/> instead.
    /// </summary>
    public event EventHandler? FocusReleased;

    /// <summary>
    /// A full-screen session of the main window asked to minimize it (connection bar). A detached window's session raises
    /// <see cref="FloatingWindowViewModel.MinimizeRequested"/> instead.
    /// </summary>
    public event EventHandler? MinimizeRequested;

    /// <summary>
    /// The main window should come to the front: a page in a detached window asked for a device whose tab is in the main
    /// window (GR.md §9.7 N2). A detached window raises <see cref="FloatingWindowViewModel.ActivationRequested"/> instead.
    /// </summary>
    public event EventHandler? ActivationRequested;

    public LayoutService Layout { get; }

    /// <summary>All open sessions in the order they were opened.</summary>
    public ObservableCollection<SessionViewModel> Sessions { get; } = [];

    /// <summary>The panes of the current preset (main window), in layout order.</summary>
    public ObservableCollection<PaneViewModel> Panes { get; } = [];

    /// <summary>The detached windows (LY-07) in the order they were opened. Updated before <see cref="LayoutChanged"/>.</summary>
    public ObservableCollection<FloatingWindowViewModel> FloatingWindows { get; } = [];

    public LayoutPreset Preset => Layout.Preset;

    public bool HasSessions => Sessions.Count > 0;

    /// <inheritdoc />
    public bool HasInAppSessions => Sessions.Any(session => session is { IsGoogleRemote: true, IsExternal: false });

    /// <summary>
    /// Full screen of the active session (in any window, LY-07) needs a connected RDP session (the ActiveX ignores it
    /// otherwise). Google Remote has no full screen in the app (GR-09): the sidebar's button is dimmed for it.
    /// </summary>
    public bool CanToggleFullScreen => ActiveSession is { IsConnected: true, IsClosing: false, Rdp: not null };

    /// <summary>
    /// The app exit was confirmed (<see cref="CloseAllAsync"/> runs): <see cref="Open"/> is ignored and the shell disables
    /// its sidebar and open commands. Raises PropertyChanged when it turns on.
    /// </summary>
    public bool IsShuttingDown => _shuttingDown;

    /// <inheritdoc />
    public int PendingBatchCount => _batch.Count;

    /// <inheritdoc />
    public void Open(ResolvedConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (_shuttingDown)
        {
            // The window stays open until every session is closed; nothing new may start in the meantime.
            _logger.LogInformation("Open of {Name} ignored: the app is closing", connection.Name);
            return;
        }

        if (connection.ConnectionId is Guid id && FindByConnection(id) is { } open)
        {
            // SS-02: a saved connection has one session; opening it again shows that tab (in its window).
            _settings.AddRecentConnection(id);
            Reveal(open, byUser: true);
            return;
        }

        OpenTab(connection, paneId: null);
    }

    /// <summary>
    /// A new session and its tab at the end of <paramref name="paneId"/> (null: the main window's active pane), shown there.
    /// A saved connection joins the recent ones.
    /// </summary>
    private SessionViewModel OpenTab(ResolvedConnection connection, Guid? paneId)
    {
        if (connection.ConnectionId is Guid saved)
        {
            _settings.AddRecentConnection(saved);
        }

        var session = Add(connection, id => Layout.AddSession(id, paneId));
        _logger.LogInformation(
            "Session {SessionId} opened for {Name} ({Kind}, {Protocol})",
            session.Id,
            connection.Name,
            connection.ConnectionId is null ? "quick connection" : "saved connection",
            connection.Protocol);
        return session;
    }

    /// <inheritdoc />
    public int OpenSequentially(IReadOnlyList<Guid> connectionIds)
    {
        ArgumentNullException.ThrowIfNull(connectionIds);
        if (_uiContext is null)
        {
            // The timer would open the later sessions on the thread pool: RDP ActiveX off the UI thread (rule 2).
            throw new InvalidOperationException(
                "Batch connect needs the UI thread's synchronization context: create the session workspace on the UI thread.");
        }

        if (_shuttingDown)
        {
            _logger.LogInformation("Batch connect of {Count} connections ignored: the app is closing", connectionIds.Count);
            return 0;
        }

        var queued = 0;
        foreach (var id in connectionIds)
        {
            if (_catalog.Catalog.Find(id) is ConnectionNode && !_batch.Contains(id))
            {
                _batch.Enqueue(id);
                queued++;
            }
        }

        if (queued == 0)
        {
            return 0;
        }

        _logger.LogInformation(
            "Batch connect: {Count} connections queued, {Interval} ms apart",
            queued,
            (int)BatchConnectInterval.TotalMilliseconds);

        if (_batchTimer is null)
        {
            OpenNextInBatch();
        }
        else
        {
            // A batch is waiting for its next turn: the new connections join the end of its queue.
            OnBatchChanged();
        }

        return queued;
    }

    /// <inheritdoc />
    public int CancelBatch()
    {
        var dropped = DropBatch();
        if (dropped > 0)
        {
            _logger.LogInformation("Batch connect stopped by the user ({Count} connections not opened)", dropped);
        }

        return dropped;
    }

    /// <inheritdoc />
    public bool TryActivate(Guid connectionId)
    {
        if (FindByConnection(connectionId) is not { } session)
        {
            return false;
        }

        Reveal(session, byUser: true);
        return true;
    }

    /// <inheritdoc />
    public SessionState? GetState(Guid connectionId) => FindByConnection(connectionId)?.State;

    public SessionViewModel? FindByConnection(Guid connectionId) =>
        Sessions.FirstOrDefault(session => session.ConnectionId == connectionId && !session.IsClosing);

    public SessionViewModel? Find(Guid sessionId) => Sessions.FirstOrDefault(session => session.Id == sessionId);

    /// <summary>The detached window that shows <paramref name="session"/>, or null when it is in the main window.</summary>
    public FloatingWindowViewModel? WindowOf(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return Layout.FloatingWindowOf(session.Id) is { } state ? FloatingWindows.FirstOrDefault(window => window.Id == state.Id) : null;
    }

    /// <summary>The window a modal about <paramref name="session"/> belongs to when the session's own window asked for it.</summary>
    public DialogOwner OwnerOf(SessionViewModel session) => WindowOf(session) is { } window ? window.Owner : DialogOwner.Main;

    /// <summary>Shows a session (its pane becomes active) and focuses it.</summary>
    public void Activate(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        Layout.Activate(session.Id);
        RequestFocus();
    }

    /// <summary>
    /// Makes a pane active. <paramref name="focus"/> is false when the user clicked into the pane (the click already
    /// puts the keyboard focus where it belongs).
    /// </summary>
    public void ActivatePane(PaneViewModel pane, bool focus = true)
    {
        ArgumentNullException.ThrowIfNull(pane);

        // A click into a pane (also into the active one) is the user placing the focus: nothing waits for it any more.
        _focusWhenActivated = null;
        _awaited = null;
        if (Layout.ActivePaneId == pane.Id)
        {
            return;
        }

        Layout.ActivatePane(pane.Id);
        if (focus)
        {
            RequestFocus();
        }
    }

    /// <summary>Ctrl+Tab / Ctrl+Shift+Tab of the main window: within its active pane.</summary>
    public void ActivateNext(bool forward)
    {
        if (Layout.ActivateNext(Layout.MainActivePaneId, forward))
        {
            RequestFocus();
        }
    }

    /// <summary>Ctrl+Tab / Ctrl+Shift+Tab of a detached window: within its pane.</summary>
    public void ActivateNext(PaneViewModel pane, bool forward)
    {
        ArgumentNullException.ThrowIfNull(pane);
        if (Layout.ActivateNext(pane.Id, forward))
        {
            RequestFocus();
        }
    }

    /// <summary>Moves a session to a pane at a tab position (drag and drop, LY-03).</summary>
    public void MoveSession(SessionViewModel session, PaneViewModel pane, int index)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(pane);
        if (session.IsClosing)
        {
            return;
        }

        Layout.MoveSession(session.Id, pane.Id, index);
        RequestFocus();
    }

    /// <summary>Moves a session to the end of a pane's tabs (session actions, LY-03).</summary>
    public void MoveSession(SessionViewModel session, Guid paneId)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.IsClosing || Layout.FindPane(paneId) is not { } pane)
        {
            return;
        }

        Layout.MoveSession(session.Id, paneId, pane.SessionIds.Count);
        RequestFocus();
    }

    /// <summary>
    /// LY-07 "새 창으로 분리" and a tab dropped outside the app: the session moves into a new detached window (its view is
    /// reparented, never recreated) and gets the focus there. <paramref name="bounds"/> is where the window opens; without
    /// it, over the pane the session leaves (<see cref="ISessionViewRegistry.SuggestDetachedBounds"/>). A session that is
    /// already alone in a detached window stays where it is.
    /// </summary>
    public void DetachSession(SessionViewModel session, ScreenRect? bounds = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.IsClosing || _shuttingDown || !Sessions.Contains(session) || WindowOf(session) is { Pane.Sessions.Count: 1 })
        {
            return;
        }

        bounds ??= _views.SuggestDetachedBounds(session.Id);
        var windowId = Layout.DetachSession(session.Id, bounds);
        _logger.LogInformation("Session {SessionId} detached to window {WindowId}", session.Id, windowId);
        RequestFocus();
    }

    /// <summary>
    /// LY-07 "메인 창으로 합치기" (and closing the window): its sessions join the end of the main window's active pane,
    /// still connected; the session it showed is shown there and focused.
    /// </summary>
    public void MergeFloating(FloatingWindowViewModel window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (Layout.FindFloatingWindow(window.Id) is not { } state)
        {
            return;
        }

        var count = state.Pane.SessionIds.Count;
        Layout.CloseFloating(window.Id);
        _logger.LogInformation("Window {WindowId} merged into the main window ({Count} sessions)", window.Id, count);
        RequestFocus();
    }

    /// <summary>LY-07 "분리된 창 n개 모두 합치기" (layout modal): every detached window joins the main window.</summary>
    public void MergeAllFloating()
    {
        var count = Layout.FloatingWindows.Count;
        if (count == 0)
        {
            return;
        }

        Layout.CloseAllFloating();
        _logger.LogInformation("{Count} detached windows merged into the main window", count);
        RequestFocus();
    }

    /// <summary>A detached window was moved or resized (kept for the layout; no layout change).</summary>
    public void UpdateFloatingBounds(FloatingWindowViewModel window, ScreenRect bounds)
    {
        ArgumentNullException.ThrowIfNull(window);
        Layout.SetFloatingBounds(window.Id, bounds);
    }

    public void ApplyPreset(LayoutPreset preset)
    {
        if (preset == Layout.Preset)
        {
            return;
        }

        _logger.LogInformation("Layout {From} -> {To} with {Count} sessions", Layout.Preset, preset, Sessions.Count);
        Layout.ApplyPreset(preset);
    }

    /// <summary>Full screen of the active RDP session (sidebar, F11). Leaving it is the connection bar's job.</summary>
    public void ToggleFullScreen()
    {
        if (CanToggleFullScreen && ActiveSession is { Rdp: { } rdp } session)
        {
            rdp.SetFullScreen(!session.IsFullScreen);
        }
    }

    /// <summary>
    /// Asks the views to focus the active session (after layout, on the dispatcher). The latest request wins over a focus
    /// that waited for the main window (tab switch, move, closed tab): when the app is in the background, the views put
    /// it back with <see cref="DeferFocusUntilActivated"/>.
    /// </summary>
    public void RequestFocus()
    {
        _focusWhenActivated = null;
        _awaited = null;
        FocusRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The views could not focus the active session because another app is in front (they never take the activation):
    /// it gets the focus when the main window is active again (<see cref="OnMainWindowActivated"/>, review fix M1).
    /// </summary>
    public void DeferFocusUntilActivated()
    {
        if (ActiveSession is { IsClosing: false } session)
        {
            _focusWhenActivated = session.Id;
        }
    }

    /// <summary>
    /// The main window became active (the user came back from another app or another window, or a modal closed); called
    /// by the main window once the activation settled (Windows restored the focus, a click that activated the window was
    /// handled). The active session does not change — the sidebar must reach a detached window's session too (LY-07) —
    /// unless Windows put the keyboard back into a session of the main window: that one is the active session then. Not
    /// while the main window shows the session the user waits for (<see cref="_awaited"/>): Windows may give the focus back
    /// to the page that tab covers, and showing the page again would hide what the user asked for (N1).
    /// Then a session that waits for the focus may get it (<see cref="GiveWaitingFocus"/>).
    /// </summary>
    public void OnMainWindowActivated()
    {
        var showsAwaited = _awaited is Guid awaited && awaited == Layout.MainActiveSessionId;
        if (!showsAwaited && _focus.FocusedSessionId is Guid focused && Find(focused) is { IsClosing: false } session && WindowOf(session) is null)
        {
            Layout.Activate(focused);
        }

        GiveWaitingFocus();
    }

    /// <summary>
    /// A detached window became active (LY-07), once the activation settled: its session is the active session now (the
    /// sidebar, F11 and the accent follow it; the focus is where Windows or the click put it). Then a session that waits
    /// for the focus may get it.
    /// </summary>
    public void OnFloatingWindowActivated(FloatingWindowViewModel window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (Layout.FindFloatingWindow(window.Id) is { } state)
        {
            Layout.ActivatePane(state.Pane.Id);
        }

        GiveWaitingFocus();
    }

    /// <summary>
    /// The waiting focus (review fix M1): the session gets it when its window is the active one now, it is still the
    /// session its window shows, it shows the remote desktop, is not closing, no modal is open and no session has the
    /// focus — the user did not place it meanwhile. It also becomes the active session (keyboard and sidebar agree).
    /// While its window is still in the background it keeps waiting. The session the user waits for (<see cref="_awaited"/>)
    /// gets it like after a tab switch: whatever screen it shows, and whatever session Windows gave the focus back to (a
    /// click that places the focus ends the wait first).
    /// </summary>
    private void GiveWaitingFocus()
    {
        if (_focusWhenActivated is not Guid id || _dialogs.IsModalOpen || !_focus.IsWindowActive(id))
        {
            // Nothing waits, or not yet: a modal gives the focus back itself; its window may be in the background still.
            return;
        }

        _focusWhenActivated = null;
        var isAwaited = _awaited == id;
        if (Find(id) is not { } session || Layout.WindowActiveSessionId(id) != id || session.IsClosing || !(session.ShowsRemote || isAwaited))
        {
            _logger.LogDebug("Session {SessionId} no longer waits for the focus (not shown or closing)", id);
            return;
        }

        if (!isAwaited && _focus.FocusedSessionId is Guid focused)
        {
            _logger.LogDebug("Session {SessionId}: the keyboard focus is in session {Focused} after the activation", id, focused);
            return;
        }

        _logger.LogDebug("Session {SessionId} gets the focus now that its window is active again", id);
        Layout.Activate(id);
        RequestFocus();
    }

    /// <summary>
    /// Shows a session that was asked for again (SS-02); a detached window that shows it comes to the front. The browser
    /// window of a Google Remote session (A) comes to the front too while it is tracked — only when the user asked for
    /// this connection (<paramref name="byUser"/>): a batch connect's turn shows the tab but never pulls an outside window
    /// over what the user does meanwhile (review fix n2). Neither does a device a page of the app asked for (GR.md §9.7): the
    /// app never leads to an outside window by itself, and the tab has [창으로 이동] for it.
    /// </summary>
    private void Reveal(SessionViewModel session, bool byUser)
    {
        Activate(session);
        WindowOf(session)?.RequestActivation();
        if (byUser && session is { IsExternal: true, GoogleRemote: { CanBringToFront: true } google })
        {
            google.BringToFront();
        }
    }

    /// <summary>
    /// The next turn of the batch (M4 D7): connections deleted meanwhile are skipped, open ones are shown without a wait,
    /// and the first one that needs a new session opens; the turn after it waits <see cref="BatchConnectInterval"/>.
    /// </summary>
    private void OpenNextInBatch()
    {
        DisposeBatchTimer();
        while (_batch.Count > 0 && !_shuttingDown)
        {
            var id = _batch.Dequeue();
            if (_catalog.Catalog.Find(id) is not ConnectionNode)
            {
                _logger.LogInformation("Batch connect: connection {ConnectionId} was deleted meanwhile; skipped", id);
                continue;
            }

            if (FindByConnection(id) is { } open)
            {
                // Already open (SS-02): shown in its turn, no new session and no wait — and no browser window pulled to
                // the front (review fix n2).
                _settings.AddRecentConnection(id);
                Reveal(open, byUser: false);
                continue;
            }

            try
            {
                Open(_catalog.Catalog.Resolve(id));
            }
            finally
            {
                // Even when this open failed (the error is reported by the app's handler), the rest keeps its turns and
                // the list's notice stays true.
                if (_batch.Count > 0 && !_shuttingDown)
                {
                    var token = new object();
                    _batchTimerToken = token;
                    _batchTimer = _time.CreateTimer(OnBatchTimer, token, BatchConnectInterval, Timeout.InfiniteTimeSpan);
                }

                OnBatchChanged();
            }

            return;
        }

        _batch.Clear();
        OnBatchChanged();
    }

    /// <summary>
    /// The batch interval passed (a thread pool callback in the app): the next turn runs on the UI thread's context,
    /// never on the timer's thread. <paramref name="state"/> is the token of the timer that fired.
    /// </summary>
    private void OnBatchTimer(object? state)
    {
        if (_uiContext is not { } context)
        {
            return; // Cannot happen: a batch only starts with a UI context (OpenSequentially).
        }

        if (ReferenceEquals(SynchronizationContext.Current, context))
        {
            RunBatchTurn(state);
        }
        else
        {
            context.Post(_ => RunBatchTurn(state), null);
        }
    }

    /// <summary>
    /// A turn the batch timer asked for. Ignored when that timer is no longer the current one: the batch was cancelled
    /// (or dropped at exit) after the timer fired, and a new batch may already be waiting for its own interval.
    /// </summary>
    private void RunBatchTurn(object? token)
    {
        if (token is null || !ReferenceEquals(token, _batchTimerToken))
        {
            _logger.LogDebug("Batch connect: a turn of a stopped batch was ignored");
            return;
        }

        OpenNextInBatch();
    }

    private void DisposeBatchTimer()
    {
        _batchTimer?.Dispose();
        _batchTimer = null;
        _batchTimerToken = null;
    }

    /// <summary>Drops the connections the batch has not opened yet (cancel, app exit). Returns how many.</summary>
    private int DropBatch()
    {
        DisposeBatchTimer();
        var dropped = _batch.Count;
        _batch.Clear();
        if (dropped > 0)
        {
            OnBatchChanged();
        }

        return dropped;
    }

    /// <summary>App exit: the connections the batch has not opened yet are dropped.</summary>
    private void StopBatch()
    {
        var dropped = DropBatch();
        if (dropped > 0)
        {
            _logger.LogInformation("Batch connect stopped: the app is closing ({Count} connections not opened)", dropped);
        }
    }

    private void OnBatchChanged() => BatchChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// [다시 연결]: a session whose saved settings changed is recreated with them — a Google Remote one in the app, also an
    /// emergency browser window (review fix n1 of 2026-12-21: the browser window was this time only) — others reconnect in
    /// place (an emergency browser window opens its browser window again).
    /// </summary>
    public void Reconnect(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.IsClosing || !Sessions.Contains(session))
        {
            return;
        }

        if (session.HasNewSettings && session.ConnectionId is Guid id && _catalog.Catalog.Find(id) is ConnectionNode)
        {
            _ = Recreate(session, _catalog.Catalog.Resolve(id), session.IsExternal ? "the connection settings changed (back in the app)" : "the connection settings changed");
            return;
        }

        if (session.Session is IInAppSession { NeedsNewSession: true })
        {
            // Its in-app browser ended (or WPF shut it down): the control cannot be used again, a new session takes the tab
            // (a saved connection with its saved settings — also a quick session that was saved meanwhile; otherwise the
            // tab's own settings under its identity now, review fix M1: a deleted connection stays a quick session).
            var connection = session.ConnectionId is Guid saved && _catalog.Catalog.Find(saved) is ConnectionNode
                ? _catalog.Catalog.Resolve(saved)
                : TabConnection(session);
            if (connection.GoogleRemote is { DeviceUrl: null })
            {
                // Re-review fix N3: without a link of its own (the device list) it goes on with the device the tab showed,
                // like reconnecting in place does; the user does not pick it again.
                connection = WithShownDevice(connection, session);
            }

            _ = Recreate(session, connection, "its in-app browser cannot be used again");
            return;
        }

        session.HasStarted = true;
        session.Session.Reconnect();
    }

    /// <summary>
    /// Runs what the session actions modal asked for. <paramref name="owner"/> is the window the modal was opened over:
    /// a modal the action opens (connection editor) goes there too.
    /// </summary>
    public async Task RunAsync(SessionViewModel session, SessionAction action, Guid? paneId = null, DialogOwner owner = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.IsClosing || !Sessions.Contains(session))
        {
            return;
        }

        switch (action)
        {
            case SessionAction.Reconnect:
                Reconnect(session);
                break;
            case SessionAction.Disconnect:
                session.Session.Disconnect();
                break;
            case SessionAction.SendCtrlAltDel:
                // RDP only: a Google Remote session has no Ctrl+Alt+Del of its own (D15).
                session.Rdp?.SendCtrlAltDel();
                break;
            case SessionAction.FullScreen:
                if (session is { IsConnected: true, Rdp: { } rdp })
                {
                    rdp.SetFullScreen(true);
                }

                break;
            case SessionAction.BringToFront:
                session.GoogleRemote?.BringToFront();
                break;
            case SessionAction.OpenInBrowser:
                OpenInBrowser(session);
                break;
            case SessionAction.ReopenInApp:
                ReopenInApp(session);
                break;
            case SessionAction.Edit:
                await EditAsync(session, owner);
                break;
            case SessionAction.Save:
                await SaveConnectionAsync(session, owner);
                break;
            case SessionAction.Move when paneId is Guid target:
                MoveSession(session, target);
                break;
            case SessionAction.Detach:
                DetachSession(session);
                break;
            case SessionAction.Close:
                await CloseAsync(session);
                break;
        }
    }

    /// <summary>
    /// Closes a tab (SS-01): CloseAsync (waits for OnDisconnected, at most <see cref="CloseTimeout"/> plus the session's
    /// disconnect grace), then the view leaves the layout, the WindowsFormsHost lets go of the host control, and the
    /// session is disposed. Closing a tab that is already closing returns that close.
    /// </summary>
    public Task CloseAsync(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (_closing.TryGetValue(session.Id, out var running))
        {
            return running;
        }

        if (session.IsClosing || !Sessions.Contains(session))
        {
            return Task.CompletedTask;
        }

        var close = BeginClose(session);
        RaiseSessionsChanged();
        return close;
    }

    /// <summary>Ctrl+W in the main window: closes its shown tab (a detached window closes its own, LY-07).</summary>
    public Task CloseActiveAsync() => MainActiveSession is { } session ? CloseAsync(session) : Task.CompletedTask;

    /// <summary>
    /// App exit (SS-11), after the user confirmed it: no session opens any more, every open session is closed in
    /// parallel (each one cleaned up in the safe order), and the tabs that were already closing are waited for too — until
    /// no session is left.
    /// </summary>
    public async Task CloseAllAsync()
    {
        if (!_shuttingDown)
        {
            // The shell disables the sidebar and the commands that open something from now on (review fix m2).
            _shuttingDown = true;
            StopBatch();
            OnPropertyChanged(nameof(IsShuttingDown));
        }

        while (Sessions.Count > 0)
        {
            var open = Sessions.Where(session => !session.IsClosing).ToList();
            if (open.Count > 0)
            {
                _logger.LogInformation("Closing {Count} sessions", open.Count);
                foreach (var session in open)
                {
                    // A close that finished at once is not tracked: log its failure here or it would be lost.
                    var close = BeginClose(session);
                    if (close.IsFaulted)
                    {
                        foreach (var failure in close.Exception!.InnerExceptions)
                        {
                            _logger.LogError(failure, "A session failed to close");
                        }
                    }
                }

                RaiseSessionsChanged();
            }

            if (Sessions.Count == 0)
            {
                // Every close finished at once (sessions that were never connected).
                break;
            }

            var running = _closing.Values.ToList();
            if (running.Count == 0)
            {
                // Only sessions whose cleanup failed are left (logged); waiting cannot change that.
                _logger.LogWarning("{Count} sessions could not be removed while closing", Sessions.Count);
                break;
            }

            _logger.LogInformation("Waiting for {Count} sessions to close", running.Count);
            var all = Task.WhenAll(running);
            try
            {
                await all;
            }
            catch (Exception ex)
            {
                // The app is exiting: one session's failure must not keep the others (or the window) open. Awaiting
                // rethrows only the first failure; every one is logged (a canceled close has none of its own).
                IReadOnlyList<Exception> failures = all.Exception?.InnerExceptions is { Count: > 0 } inner ? inner : [ex];
                foreach (var failure in failures)
                {
                    _logger.LogError(failure, "A session failed to close");
                }
            }
        }
    }

    /// <summary>
    /// [편집] on the error screen: edits the saved connection over the window that shows the session (LY-07).
    /// </summary>
    public Task EditAsync(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return EditAsync(session, OwnerOf(session));
    }

    /// <summary>
    /// [편집] / "연결 편집": edits the saved connection over <paramref name="owner"/>. Saving from the error screen
    /// reconnects with the new settings. A quick connection (or a deleted one) is offered to be saved instead.
    /// </summary>
    public async Task EditAsync(SessionViewModel session, DialogOwner owner)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.ConnectionId is not Guid id || _catalog.Catalog.Find(id) is not ConnectionNode)
        {
            await SaveConnectionAsync(session, owner);
            return;
        }

        var saved = await _dialogs.ShowModalAsync<ConnectionEditorViewModel>(editor => editor.InitializeEdit(id), owner);
        if (saved && session.HasNewSettings && session.State == SessionState.Error && Sessions.Contains(session))
        {
            Reconnect(session);
        }
    }

    /// <summary>
    /// "브라우저로 열기" of an in-app Google Remote session (B, GR-03 D7) — the emergency way, from the session actions only
    /// (no status screen offers it, review fix n4 of 2026-12-21): the same tab position gets a new session that opens the
    /// connection in a browser window (<see cref="IAppGoogleRemoteSessionFactory.CreateBrowserWindow"/>), this time only —
    /// the one place that asks for one. The device the session shows now is kept, and the tab's identity (its saved
    /// connection and name, <see cref="TabConnection"/>); the saved connection is not changed. Its screens offer
    /// [앱 안에서 다시 열기] (<see cref="ReopenInApp"/>).
    /// </summary>
    public void OpenInBrowser(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.IsClosing || _shuttingDown || !Sessions.Contains(session) || !session.IsGoogleRemote || session.IsExternal)
        {
            return;
        }

        _ = Recreate(session, WithShownDevice(TabConnection(session), session), "opening in a browser window this time", inBrowserWindow: true);
    }

    /// <summary>
    /// [앱 안에서 다시 열기] of a Google Remote browser window session (A, user decision 2026-12-21 "항상 앱 안",
    /// docs/plans/GR.md §9) — the way back of <see cref="OpenInBrowser"/>: the same tab position gets an in-app session for
    /// the device that tab opened, under the tab's identity (its saved connection and name, <see cref="TabConnection"/> —
    /// review fix M1). When the saved connection differs, the new tab says so and its [다시 연결] opens the saved one. The
    /// browser window session is closed like a closed tab (<see cref="IRemoteSession.CloseAsync"/>): only the browser
    /// window it tracks is asked to close; one it never found is left as it is (its screens say so, review fix m2). Not for
    /// an in-app session (nothing to do).
    /// </summary>
    public void ReopenInApp(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.IsClosing || _shuttingDown || !Sessions.Contains(session) || !session.IsExternal)
        {
            return;
        }

        _ = Recreate(session, TabConnection(session), "reopening in the app");
    }

    /// <summary>[구성 요소 확인] (GR-06): the components modal over the window that shows the session (LY-07).</summary>
    public Task ShowComponentsAsync(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return _dialogs.ShowModalAsync<ComponentsViewModel>(owner: OwnerOf(session));
    }

    /// <summary>
    /// [Tailscale 열기] of a status screen (VP-03): the Tailscale app starts (turning it on and signing in happen there); the
    /// gateway forgets its last result, so the next connection checks again. When it cannot start, an error over the
    /// window that shows the session (DESIGN-SYSTEM §2.7).
    /// </summary>
    public async Task OpenTailscaleAsync(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!_tailscale.OpenApp())
        {
            await _dialogs.ShowModalAsync(
                MessageViewModel.Error(Strings.RemoteAccess_OpenTailscaleFailedTitle, Strings.RemoteAccess_OpenTailscaleFailedMessage, null),
                OwnerOf(session));
        }
    }

    /// <summary>
    /// [Tailscale 받기] of a status screen (VP-03, user decision 2026-12-21): Tailscale's official download page in the
    /// default browser; when it cannot open, the address with [주소 복사] over the window that shows the session.
    /// </summary>
    public Task DownloadTailscaleAsync(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return OfficialPage.OpenAsync(_launcher, _dialogs, _clipboard, ComponentLinks.DownloadPage(RemoteComponent.Tailscale), OwnerOf(session));
    }

    /// <summary>
    /// [외부 접속 준비] of a status screen (VP-03): the settings at '외부 접속' — the steps, this PC's check and the security
    /// tips — over the window that shows the session (LY-07).
    /// </summary>
    public Task ShowRemoteAccessGuideAsync(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return _dialogs.ShowModalAsync<SettingsViewModel>(settings => settings.SelectedSection = SettingsSection.RemoteAccess, OwnerOf(session));
    }

    /// <summary>
    /// "연결 저장" for a quick connection: the editor opens prefilled over <paramref name="owner"/>; the session then
    /// belongs to the new connection. A Google Remote session hands over the device it shows now (the in-app session may
    /// have moved from the device list to a device, GR-04).
    /// </summary>
    public async Task SaveConnectionAsync(SessionViewModel session, DialogOwner owner = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        var connection = ConnectionToSave(session);
        ConnectionEditorViewModel? editor = null;
        var saved = await _dialogs.ShowModalAsync<ConnectionEditorViewModel>(
            vm =>
            {
                vm.InitializeFromConnection(connection);
                editor = vm;
            },
            owner);
        if (!saved || editor?.SavedConnectionId is not Guid id || !Sessions.Contains(session))
        {
            return;
        }

        session.ConnectionId = id;
        _settings.AddRecentConnection(id);
        if (_catalog.Catalog.Find(id) is ConnectionNode node)
        {
            Retitle(session, node.Name);
        }

        _logger.LogInformation("Session {SessionId} saved as connection {ConnectionId}", session.Id, id);
        RaiseSessionsChanged();
    }

    /// <summary>
    /// What "연결 저장" prefills the editor with: the session's connection, for Google Remote with the device the session
    /// shows now (an in-app session can move from the device list to a device, GR-04; on the device list the link it was
    /// opened with is kept).
    /// </summary>
    internal static ResolvedConnection ConnectionToSave(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return WithShownDevice(session.Connection, session);
    }

    /// <summary>
    /// <paramref name="connection"/> for the device <paramref name="session"/> shows now ("연결 저장", "브라우저로 열기", and
    /// the new session after its in-app browser ended). While it shows none (the device list), and for RDP, the connection
    /// as it is.
    /// </summary>
    private static ResolvedConnection WithShownDevice(ResolvedConnection connection, SessionViewModel session) =>
        connection.GoogleRemote is { } settings && session.GoogleRemote?.DeviceUrl is { } device
            ? connection with { GoogleRemote = settings with { DeviceUrl = device } }
            : connection;

    /// <summary>
    /// What a new session in a tab's place opens with when it keeps the tab's own settings (review fix M1 of 2026-12-21):
    /// the settings the tab's session was created with, under the tab's identity now — the saved connection it belongs to
    /// now ("연결 저장" gives a quick session one; a deleted connection leaves none) and its name now (renames follow the
    /// tab). The session's connection alone is a snapshot of when it was created: with it the new session went back to a
    /// quick connection (and opening the saved one made a second tab of the same device, SS-02), to an old name, or to a
    /// deleted connection's id.
    /// </summary>
    private ResolvedConnection TabConnection(SessionViewModel session) =>
        session.Connection with
        {
            ConnectionId = session.ConnectionId,
            Name = _baseNames.GetValueOrDefault(session.Id, session.Connection.Name),
        };

    /// <summary>
    /// Review fix m1 of 2026-12-21 ("항상 앱 안", docs/plans/GR.md §9.6, §9.7): a page of an in-app session asked to open a
    /// Chrome Remote Desktop device in a new window (a Ctrl+click or middle click in its device list) — it opens in a tab
    /// in the app, never in a browser window:
    /// <list type="number">
    /// <item>A tab that shows that device already is shown (<see cref="ShowRequestedDevice"/>): Chrome Remote Desktop takes one
    /// client per device, a second tab would cut the first off.</item>
    /// <item>Otherwise the saved connection with that link opens (the first in tree order) — unless its tab is open: then it
    /// shows another device or the device list, and showing it would not open what the user picked.</item>
    /// <item>Otherwise a quick session "Google 원격 · {short id}", as quick connect makes it.</item>
    /// </list>
    /// A new tab opens where the page is — its pane, also in a detached window (N2) — and the user waits for it
    /// (<see cref="_awaited"/>, N1). Nothing when the page's tab is gone or closing meanwhile, or the app exits. The log has
    /// the short id only.
    /// </summary>
    private void OnInAppDeviceRequested(object? sender, InAppDeviceRequestedEventArgs e)
    {
        if (_shuttingDown || sender is not IGoogleRemoteSession page || Find(page.Id) is not { IsClosing: false } source)
        {
            return;
        }

        if (!GoogleRemoteLink.TryNormalizeDeviceUrl(e.DeviceUrl, out var link))
        {
            return; // Cannot happen: the session hands over normalized links only.
        }

        var shortId = GoogleRemoteLink.ShortId(link);
        if (Sessions.FirstOrDefault(session => !session.IsClosing && session.GoogleRemote is { } google
            && string.Equals(google.DeviceUrl, link, StringComparison.Ordinal)) is { } showing)
        {
            _logger.LogInformation("Session {SessionId} asked for device …{ShortId} in a new window: session {Showing} shows it already", source.Id, shortId, showing.Id);
            ShowRequestedDevice(showing, source);
            return;
        }

        var connection = QuickConnectViewModel.CreateConnection(_catalog.Catalog.Defaults, link, userName: null)!;
        if (_catalog.Catalog.Search(string.Empty).FirstOrDefault(node => node.Protocol == ConnectionProtocol.GoogleRemote
            && string.Equals(node.GoogleRemote?.DeviceUrl, link, StringComparison.Ordinal)) is not { } saved)
        {
            _logger.LogInformation("Session {SessionId} asked for device …{ShortId} in a new window: it opens as a quick connection", source.Id, shortId);
        }
        else if (FindByConnection(saved.Id) is { } elsewhere)
        {
            _logger.LogInformation(
                "Session {SessionId} asked for device …{ShortId} in a new window: it opens as a quick connection (session {Elsewhere} of connection {ConnectionId} shows something else)",
                source.Id,
                shortId,
                elsewhere.Id,
                saved.Id);
        }
        else
        {
            _logger.LogInformation("Session {SessionId} asked for device …{ShortId} in a new window: it opens as connection {ConnectionId}", source.Id, shortId, saved.Id);
            connection = _catalog.Catalog.Resolve(saved.Id);
        }

        _awaited = OpenTab(connection, Layout.PaneOf(source.Id)?.Id).Id;
    }

    /// <summary>
    /// The device a page of <paramref name="source"/> asked for is in <paramref name="showing"/> already: its tab is shown and
    /// focused — the tab only; an emergency browser window stays where it is (the placeholder's main button is [앱 안에서 다시
    /// 열기]). A tab of another window brings that window to the front and gets the focus there once the window is active
    /// (N2) — not the session Windows gives the focus back to as it activates the window.
    /// </summary>
    private void ShowRequestedDevice(SessionViewModel showing, SessionViewModel source)
    {
        Reveal(showing, byUser: false); // A detached window that shows it is asked to come to the front here.
        if (!_focus.IsWindowActive(showing.Id))
        {
            _awaited = showing.Id;
            _focusWhenActivated = showing.Id;
        }

        if (WindowOf(showing) is null && WindowOf(source) is not null)
        {
            ActivationRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Creates the session of <paramref name="connection"/> and its tab (<paramref name="place"/> puts it in the layout).
    /// Google Remote opens in the app — or, only when <paramref name="inBrowserWindow"/> (the emergency way), in a browser
    /// window.
    /// </summary>
    private SessionViewModel Add(ResolvedConnection connection, Action<Guid> place, bool inBrowserWindow = false)
    {
        // D12: the connection kind picks the factory (both create the session on this, the UI, thread).
        IRemoteSession remote = connection.Protocol != ConnectionProtocol.GoogleRemote ? _factory.Create(connection)
            : inBrowserWindow ? _googleFactory.CreateBrowserWindow(connection)
            : _googleFactory.Create(connection);
        var session = new SessionViewModel(remote, connection, UniqueTitle(connection.Name, null), this, _time);
        _baseNames[session.Id] = connection.Name;
        session.SessionChanged += OnSessionChanged;
        session.Ready += OnSessionReady;
        session.FocusReleased += OnSessionFocusReleased;
        session.MinimizeRequested += OnSessionMinimizeRequested;
        if (remote is IInAppSession inApp)
        {
            inApp.DeviceRequested += OnInAppDeviceRequested;
        }

        // VP-03: an RDP session to a Tailscale address gets the hints of its status screens (it connects later, never waits).
        _hints.Attach(session);
        Sessions.Add(session);
        OnPropertyChanged(nameof(HasSessions));

        // The layout raises Changed: the panes take the session, the layout host creates its view (which connects).
        place(session.Id);
        RaiseSessionsChanged();
        return session;
    }

    /// <summary>
    /// Replaces a session by a new one with other settings, in the same pane and tab position (a Google Remote one in a
    /// browser window when <paramref name="inBrowserWindow"/>). <paramref name="reason"/> goes to the log. The new session
    /// knows whether the saved connection differs from the settings it was created with (<see cref="SessionViewModel.HasNewSettings"/>).
    /// </summary>
    private SessionViewModel Recreate(SessionViewModel old, ResolvedConnection connection, string reason, bool inBrowserWindow = false)
    {
        _logger.LogInformation("Session {SessionId}: {Reason}; starting a new session in its place", old.Id, reason);

        // The tab the user is in (its status screen's button or its session actions): its new screen gets the focus (n8).
        var wasActive = ReferenceEquals(ActiveSession, old);

        // Closing first, so the new tab takes over the title ("db-01", not "db-01 (2)").
        old.IsClosing = true;
        var replacement = Add(connection, id => Layout.ReplaceSession(old.Id, id), inBrowserWindow);
        _ = BeginClose(old);
        if (replacement.ConnectionId is Guid id && _catalog.Catalog.Find(id) is ConnectionNode)
        {
            // For example a device the in-app session moved to that is not the saved one: [다시 연결] then opens the saved one.
            replacement.HasNewSettings = !SameSettings(_catalog.Catalog.Resolve(id), replacement.Connection);
        }

        if (wasActive && replacement.IsGoogleRemote && !replacement.IsClosing)
        {
            // Review fix n8 of 2026-12-21: the focus left with the old view. RDP's replacement ([다시 연결] after new
            // settings) keeps its behaviour.
            _awaited = replacement.Id;
            FocusWhenSettled(replacement);
        }

        return replacement;
    }

    /// <summary>
    /// Review fixes n8, N1: the session the user waits for (<see cref="_awaited"/>) gets the focus once its screen settles
    /// — the status screen's button row shows (its first button takes it; like a remote desktop that appears for the first
    /// time, a shell control that kept the focus meanwhile does not hold it back). A remote desktop is left to
    /// <see cref="OnSessionReady"/>, which follows. A closing session, one the user left (it is no longer the active
    /// session), an open modal (it gives the focus back when it closes) and the keyboard in a session on screen (the user
    /// types there, <see cref="FocusKeeper"/>) let it go.
    /// </summary>
    private void FocusWhenSettled(SessionViewModel session)
    {
        if (_awaited != session.Id || !session.ShowsStatusActions)
        {
            return; // Still starting (its buttons are not there yet), or its remote desktop shows.
        }

        var takesFocus = !session.IsClosing && ReferenceEquals(ActiveSession, session) && !_dialogs.IsModalOpen && FocusKeeper(session) is null;
        EndWait(session);
        if (takesFocus)
        {
            _logger.LogDebug("The user waits for session {SessionId}; its {Screen} screen gets the focus", session.Id, session.Screen);
            RequestFocus();
        }
    }

    /// <summary>
    /// The session whose remote desktop has the keyboard focus and keeps it from <paramref name="session"/> — the user types
    /// there, or it is <paramref name="session"/> itself — or null when none does. For the session the user waits for
    /// (<see cref="_awaited"/>) a hidden tab is none: the page its new tab covers may still count as focused, and the keys
    /// (a PIN) would go to a page nobody sees (re-review fix N1). For any other session a hidden tab keeps the focus as
    /// before: the sessions of a batch connect, RDP above all, take the keyboard from nobody.
    /// </summary>
    private Guid? FocusKeeper(SessionViewModel session) =>
        _focus.FocusedSessionId is Guid focused && !(_awaited == session.Id && IsHiddenTab(focused)) ? focused : null;

    /// <summary>Another tab of its pane is shown instead of it.</summary>
    private bool IsHiddenTab(Guid sessionId) => Layout.PaneOf(sessionId) is { } pane && pane.ActiveSessionId != sessionId;

    /// <summary>
    /// Starts closing a session and tracks the close until it finished (<see cref="CloseAllAsync"/> waits for it).
    /// </summary>
    private Task BeginClose(SessionViewModel session)
    {
        session.IsClosing = true;
        var close = CloseAndRemoveAsync(session);
        if (!close.IsCompleted)
        {
            _closing[session.Id] = close;
        }

        return close;
    }

    private async Task CloseAndRemoveAsync(SessionViewModel session)
    {
        try
        {
            await CloseSessionAsync(session);
        }
        finally
        {
            _closing.Remove(session.Id);
            Remove(session);
        }
    }

    private async Task CloseSessionAsync(SessionViewModel session)
    {
        try
        {
            await session.Session.CloseAsync(CloseTimeout);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            _logger.LogWarning(ex, "Session {SessionId}: closing failed; disposing it anyway", session.Id);
        }
    }

    /// <summary>
    /// The documented cleanup order: layout → view (detach WindowsFormsHost.Child) → Dispose. When the layout or the
    /// view fails, the RDP session is still disposed and removed (the failure then surfaces from the close task).
    /// </summary>
    private void Remove(SessionViewModel session)
    {
        if (!Sessions.Contains(session))
        {
            return;
        }

        var wasActive = ReferenceEquals(ActiveSession, session);
        try
        {
            Layout.RemoveSession(session.Id);
            _views.Release(session.Id);
        }
        finally
        {
            session.SessionChanged -= OnSessionChanged;
            session.Ready -= OnSessionReady;
            session.FocusReleased -= OnSessionFocusReleased;
            session.MinimizeRequested -= OnSessionMinimizeRequested;
            _hints.Detach(session);
            if (session.Session is IInAppSession inApp)
            {
                inApp.DeviceRequested -= OnInAppDeviceRequested;
            }

            session.Detach();
            session.Session.Dispose();
            Sessions.Remove(session);
            _baseNames.Remove(session.Id);
            _loggedRemoteSizes.Remove(session.Id);
            if (_focusWhenActivated == session.Id)
            {
                _focusWhenActivated = null;
            }

            EndWait(session);
        }

        _logger.LogInformation("Session {SessionId} closed", session.Id);
        OnPropertyChanged(nameof(HasSessions));
        RaiseSessionsChanged();
        if (wasActive)
        {
            RequestFocus();
        }
    }

    /// <summary>"name", or "name (2)", "name (3)" … when another tab already has that title.</summary>
    private string UniqueTitle(string name, SessionViewModel? except)
    {
        var used = Sessions
            .Where(session => !ReferenceEquals(session, except) && !session.IsClosing)
            .Select(session => session.Title)
            .ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (!used.Contains(name))
        {
            return name;
        }

        for (var number = 2; ; number++)
        {
            var candidate = string.Format(CultureInfo.CurrentCulture, Strings.Session_TitleNumbered, name, number);
            if (!used.Contains(candidate))
            {
                return candidate;
            }
        }
    }

    private void Retitle(SessionViewModel session, string name)
    {
        if (_baseNames.TryGetValue(session.Id, out var current) && string.Equals(current, name, StringComparison.Ordinal))
        {
            return;
        }

        _baseNames[session.Id] = name;
        session.Title = UniqueTitle(name, session);
    }

    private void OnLayoutChanged(object? sender, EventArgs e)
    {
        var existing = Panes.ToDictionary(pane => pane.Id);
        var layoutPanes = Layout.Panes;
        for (var index = 0; index < layoutPanes.Count; index++)
        {
            var state = layoutPanes[index];
            if (!existing.TryGetValue(state.Id, out var pane))
            {
                pane = new PaneViewModel(state.Id, this);
            }

            pane.Index = index;
            pane.Label = PaneViewModel.LabelFor(Layout.Preset, index);
            pane.IsSplit = layoutPanes.Count > 1;
            Sync(pane.Sessions, [.. state.SessionIds.Select(Find).OfType<SessionViewModel>()]);
            pane.SelectedSession = state.ActiveSessionId is Guid selected ? Find(selected) : null;
            pane.IsActivePane = state.Id == Layout.MainActivePaneId;

            var position = Panes.IndexOf(pane);
            if (position < 0)
            {
                Panes.Insert(index, pane);
            }
            else if (position != index)
            {
                Panes.Move(position, index);
            }
        }

        while (Panes.Count > layoutPanes.Count)
        {
            // A pane that disappears (fewer panes): its sessions already joined another pane.
            var removed = Panes[^1];
            removed.Sessions.Clear();
            removed.SelectedSession = null;
            Panes.RemoveAt(Panes.Count - 1);
        }

        SyncFloatingWindows();

        var active = Layout.ActiveSessionId is Guid id ? Find(id) : null;
        foreach (var session in Sessions)
        {
            session.IsSelected = Layout.PaneOf(session.Id)?.ActiveSessionId == session.Id;
            session.IsActive = ReferenceEquals(session, active);
        }

        var activeChanged = !ReferenceEquals(ActiveSession, active);
        ActiveSession = active;
        MainActiveSession = Layout.MainActiveSessionId is Guid main ? Find(main) : null;
        OnPropertyChanged(nameof(Preset));
        Raise(LayoutChanged, nameof(LayoutChanged));
        if (activeChanged)
        {
            RaiseSessionsChanged();
        }
    }

    /// <summary>
    /// Keeps <see cref="FloatingWindows"/> equal to the layout's detached windows (LY-07): new windows get a view model
    /// with their pane, every pane follows its tabs, and a window that left the layout (merged, emptied) is removed.
    /// </summary>
    private void SyncFloatingWindows()
    {
        foreach (var state in Layout.FloatingWindows)
        {
            if (FloatingWindows.FirstOrDefault(candidate => candidate.Id == state.Id) is not { } window)
            {
                window = new FloatingWindowViewModel(state.Id, new PaneViewModel(state.Pane.Id, this, isFloating: true), state.Bounds, this, _dialogs);
                FloatingWindows.Add(window);
            }

            var pane = window.Pane;
            pane.Label = Strings.Pane_Floating;
            pane.IsSplit = false;
            Sync(pane.Sessions, [.. state.Pane.SessionIds.Select(Find).OfType<SessionViewModel>()]);
            pane.SelectedSession = state.Pane.ActiveSessionId is Guid selected ? Find(selected) : null;
            pane.IsActivePane = true;
        }

        foreach (var gone in FloatingWindows.Where(window => Layout.FindFloatingWindow(window.Id) is null).ToList())
        {
            gone.Pane.Sessions.Clear();
            gone.Pane.SelectedSession = null;
            FloatingWindows.Remove(gone);
            gone.Detach();
        }
    }

    /// <summary>Makes <paramref name="target"/> equal to <paramref name="items"/> with as few changes as possible.</summary>
    private static void Sync<T>(ObservableCollection<T> target, IReadOnlyList<T> items)
        where T : class
    {
        for (var index = 0; index < items.Count; index++)
        {
            var position = target.IndexOf(items[index]);
            if (position < 0)
            {
                target.Insert(index, items[index]);
            }
            else if (position != index)
            {
                target.Move(position, index);
            }
        }

        while (target.Count > items.Count)
        {
            target.RemoveAt(target.Count - 1);
        }
    }

    /// <summary>
    /// Saved connections changed: tabs follow renames, sessions whose settings changed reconnect with the new ones,
    /// and sessions of deleted connections become quick connections (they can be saved again).
    /// </summary>
    private void OnCatalogChanged(object? sender, CatalogChangedEventArgs e)
    {
        var changed = false;
        foreach (var session in Sessions.Where(session => session.ConnectionId is not null && !session.IsClosing))
        {
            var id = session.ConnectionId!.Value;
            if (_catalog.Catalog.Find(id) is not ConnectionNode node)
            {
                session.ConnectionId = null;
                changed = true;
                continue;
            }

            Retitle(session, node.Name);
            var fresh = _catalog.Catalog.Resolve(id);
            session.HasNewSettings = !SameSettings(fresh, session.Connection);
        }

        if (changed)
        {
            RaiseSessionsChanged();
        }
    }

    /// <summary>
    /// The session (<paramref name="session"/>: the settings it was created with) would open the way the saved connection
    /// (<paramref name="saved"/>) does now. RDP: everything that reaches the ActiveX is equal (the name and the inheritance
    /// origins do not matter). Google Remote: only its device link counts — it inherits no RDP setting, so a folder's RDP
    /// change never asks it to reconnect, and the stored way of opening is not read any more (2026-12-21: always in the
    /// app), so changing it neither. A saved connection without a device link opens the device list, where any device can
    /// be picked: every device is the same as it (review fix m3 of 2026-12-21 — a tab that went to a device and back
    /// through a browser window reconnects to that device, not to the device list).
    /// </summary>
    private static bool SameSettings(ResolvedConnection saved, ResolvedConnection session) =>
        saved.Protocol == session.Protocol && (saved.Protocol == ConnectionProtocol.GoogleRemote
            ? saved.GoogleRemote?.DeviceUrl is null
                || string.Equals(saved.GoogleRemote.DeviceUrl, session.GoogleRemote?.DeviceUrl, StringComparison.Ordinal)
            : saved with { Name = session.Name, Origins = session.Origins } == session);

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (sender is SessionViewModel session)
        {
            LogRemoteSize(session);
            FocusWhenSettled(session);
        }

        OnPropertyChanged(nameof(CanToggleFullScreen));
        RaiseSessionsChanged();
    }

    /// <summary>
    /// SS-06: the remote desktop took a new size (the size a connection starts with, dynamic resolution after a pane,
    /// window or preset change, full screen). One Information line per change, so a resize can be followed in the log
    /// (QA-10, the real-server test). A connection that ends forgets the size: the next one logs its size again.
    /// </summary>
    private void LogRemoteSize(SessionViewModel session)
    {
        if (session.Rdp?.RemoteSize is not { } size)
        {
            _loggedRemoteSizes.Remove(session.Id);
            return;
        }

        if (_loggedRemoteSizes.TryGetValue(session.Id, out var logged) && logged == size)
        {
            return;
        }

        _loggedRemoteSizes[session.Id] = size;
        _logger.LogInformation("Session {SessionId}: remote desktop {Width}x{Height}", session.Id, size.Width, size.Height);
    }

    /// <summary>
    /// A session reached the remote logon screen or the desktop (the ActiveX does not take the focus itself,
    /// GrabFocusOnConnect = false). Only the session its window shows (the shown tab of the main window's active pane, or
    /// of its detached window, LY-07) gets the focus, never a hidden tab or a session of another pane (ARCHITECTURE §6.3):
    /// <list type="bullet">
    /// <item>A modal keeps the focus; it gives it to the active session when it closes.</item>
    /// <item>
    /// Another app (or another window of the app) in front keeps it too. When the remote desktop just replaced the
    /// connecting screen, the session gets the focus once its window is active again (review fix M1: otherwise the keys
    /// would go to the shell, where Ctrl+W closes the tab). Otherwise Windows gives back the focus the user left.
    /// </item>
    /// <item>
    /// The user's focus stays where it is (review fix m1): in a session (this one already has it, or the user types
    /// into another one), and — once the remote desktop was shown — on the shell control the user moved it to
    /// (Ctrl+Alt+← / →), also when the login completes or an automatic reconnection finishes.
    /// </item>
    /// <item>
    /// The session the user waits for (<see cref="_awaited"/>, Google Remote only) gets it although a hidden tab still has
    /// it (re-review fix N1); while its window is in the background it goes on waiting (<see cref="GiveWaitingFocus"/>).
    /// </item>
    /// </list>
    /// The session that gets the focus becomes the active session (the keyboard and the sidebar agree).
    /// </summary>
    private void OnSessionReady(object? sender, SessionReadyEventArgs e)
    {
        if (sender is not SessionViewModel session)
        {
            return;
        }

        if (session.IsClosing || Layout.WindowActiveSessionId(session.Id) != session.Id)
        {
            EndWait(session);
            return;
        }

        if (_dialogs.IsModalOpen)
        {
            EndWait(session);
            _logger.LogDebug("Session {SessionId} is {State}; the modal keeps the focus", session.Id, session.State);
            return;
        }

        if (!_focus.IsWindowActive(session.Id))
        {
            if (!e.RemoteWasShown)
            {
                _focusWhenActivated = session.Id;
            }

            _logger.LogDebug("Session {SessionId} is {State} while its window is in the background (focus on activation: {Waits})", session.Id, session.State, !e.RemoteWasShown);
            return;
        }

        var keeper = FocusKeeper(session);
        EndWait(session);
        if (keeper is Guid focused)
        {
            _logger.LogDebug("Session {SessionId} is {State}; the keyboard focus stays in session {Focused}", session.Id, session.State, focused);
            return;
        }

        if (e.RemoteWasShown && _focus.ShellHasFocus)
        {
            _logger.LogDebug("Session {SessionId} is {State}; the keyboard focus stays on the shell", session.Id, session.State);
            return;
        }

        Layout.Activate(session.Id);
        RequestFocus();
    }

    /// <summary>The user no longer waits for <paramref name="session"/> (<see cref="_awaited"/>): its screen showed and the focus was decided, or it closed.</summary>
    private void EndWait(SessionViewModel session)
    {
        if (_awaited == session.Id)
        {
            _awaited = null;
        }
    }

    /// <summary>Ctrl+Alt+← / → in a session: its window moves the focus to its own controls (sidebar, or a detached window's title bar).</summary>
    private void OnSessionFocusReleased(object? sender, EventArgs e)
    {
        if (sender is SessionViewModel session && WindowOf(session) is { } window)
        {
            window.RaiseFocusReleased();
            return;
        }

        FocusReleased?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The connection bar's minimize in full screen: the session's window is minimized.</summary>
    private void OnSessionMinimizeRequested(object? sender, EventArgs e)
    {
        if (sender is SessionViewModel session && WindowOf(session) is { } window)
        {
            window.RaiseMinimizeRequested();
            return;
        }

        MinimizeRequested?.Invoke(this, EventArgs.Empty);
    }

    partial void OnActiveSessionChanged(SessionViewModel? value) => OnPropertyChanged(nameof(CanToggleFullScreen));

    private void RaiseSessionsChanged() => Raise(SessionsChanged, nameof(SessionsChanged));

    /// <summary>
    /// Calls every subscriber even when one throws, so the cleanup order in <see cref="Remove"/> (layout → view →
    /// Dispose) always completes. Failures are logged — the same isolation the Rdp layer uses for its events.
    /// </summary>
    private void Raise(EventHandler? handler, string eventName)
    {
        if (handler is null)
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
                _logger.LogError(ex, "A {Event} subscriber failed", eventName);
            }
        }
    }
}
