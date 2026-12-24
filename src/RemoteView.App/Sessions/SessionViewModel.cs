using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.ViewModels;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Core.Sessions;
using RemoteView.Core.Tailscale;
using HintKind = RemoteView.Core.Tailscale.TailscaleHint;

namespace RemoteView.App.Sessions;

/// <summary>What the session area shows for a session (DESIGN-SYSTEM §2.3, §2.6).</summary>
public enum SessionScreen
{
    /// <summary>"Connecting…" / "여는 중…" (also before the first Connect call) or "Disconnecting…".</summary>
    Progress,

    /// <summary>
    /// The remote desktop (host visible): from the remote logon screen on (LoggingOn: no NLA, a logon banner or a password
    /// change needs input there), and while auto-reconnecting (the ActiveX shows its own overlay).
    /// </summary>
    Remote,

    /// <summary>
    /// A Google Remote browser window (A) is open: the remote desktop is in a browser window outside the app, so the tab
    /// shows a placeholder ([창으로 이동] [닫기]). There is no host in the app (GR-02, D5).
    /// </summary>
    External,

    /// <summary>Ended normally (local user, remote log off, server; a closed browser window): [다시 연결] [닫기].</summary>
    Disconnected,

    /// <summary>Failed: summary, details, the buttons that help ([다시 연결] [편집] [구성 요소 확인] …) and [닫기].</summary>
    Error,
}

/// <summary><see cref="SessionViewModel.Ready"/>: the remote desktop became usable.</summary>
public sealed class SessionReadyEventArgs(bool remoteWasShown) : EventArgs
{
    /// <summary>
    /// The remote desktop was already on screen before (the logon screen became the desktop, or an automatic
    /// reconnection finished): the user may have moved the keyboard focus since. False when it just replaced the
    /// connecting screen.
    /// </summary>
    public bool RemoteWasShown { get; } = remoteWasShown;
}

/// <summary>What the status screen and the tab ask the workspace to do.</summary>
public interface ISessionActions
{
    void Reconnect(SessionViewModel session);

    Task CloseAsync(SessionViewModel session);

    Task EditAsync(SessionViewModel session);

    /// <summary>
    /// [앱 안에서 다시 열기] of a Google Remote browser window session (A, user decision 2026-12-21 "항상 앱 안"): the same
    /// tab opens the connection in the app again; the browser window it tracks is asked to close like when the tab closes.
    /// </summary>
    void ReopenInApp(SessionViewModel session);

    /// <summary>[구성 요소 확인]: the components modal over the window that shows the session (GR-06).</summary>
    Task ShowComponentsAsync(SessionViewModel session);

    /// <summary>[Tailscale 열기] (VP-03): the Tailscale app starts; when it cannot, an error over the session's window.</summary>
    Task OpenTailscaleAsync(SessionViewModel session);

    /// <summary>
    /// [Tailscale 받기] (VP-03, user decision 2026-12-21): Tailscale's official download page in the default browser; when it
    /// cannot open, the address with [주소 복사] over the session's window.
    /// </summary>
    Task DownloadTailscaleAsync(SessionViewModel session);

    /// <summary>[외부 접속 준비] (VP-03, VP-04): the settings at '외부 접속', over the session's window.</summary>
    Task ShowRemoteAccessGuideAsync(SessionViewModel session);
}

/// <summary>
/// One open session (SS-01–04, GR-02/03): tab title, state, the status screen (RDP: Korean summary per
/// <see cref="DisconnectKind"/> with the Windows description; Google Remote: per <see cref="GoogleRemoteProblem"/>, and the
/// placeholder of a browser window), the tab tooltip and the session info card. Follows the
/// <see cref="IRemoteSession"/> events; the RDP-only ones (full screen, remote size, minimize) only for RDP. UI thread
/// only.
/// </summary>
public sealed partial class SessionViewModel : ObservableObject
{
    /// <summary>
    /// What the status screen, the tab and the info card show from the session. Raised on every session change: a Google
    /// Remote session can change them without a state change (a problem, its browser window found or lost).
    /// </summary>
    private static readonly string[] StatusProperties =
    [
        nameof(Screen), nameof(ShowsRemote), nameof(IsEnded), nameof(IsConnected), nameof(CanCancel), nameof(StateText),
        nameof(StatusTitle), nameof(StatusDetail), nameof(StatusCode), nameof(ShowsStatusActions), nameof(ShowsReconnect),
        nameof(IsReconnectPrimary), nameof(ShowsBringToFront), nameof(ShowsComponents), nameof(IsComponentsPrimary),
        nameof(ShowsReopenInApp), nameof(ShowsEdit), nameof(DeviceText), nameof(IsWindowSearchContested),
        nameof(ShowsStatusButtons), nameof(TailscaleHintText), nameof(ShowsTailscaleHint), nameof(ShowsOpenTailscale),
        nameof(IsOpenTailscalePrimary), nameof(ShowsDownloadTailscale), nameof(IsDownloadTailscalePrimary),
        nameof(ShowsRemoteAccessGuide),
    ];

    private readonly ISessionActions _actions;
    private readonly TimeProvider _time;
    private bool _detached;
    private TailscaleSessionHint? _tailscaleHint;

    /// <summary>The saved connection, or null for a quick connection (set when a quick connection is saved).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsQuickConnection), nameof(ShowsEdit))]
    private Guid? _connectionId;

    [ObservableProperty]
    private string _title;

    /// <summary>The session's state (the properties that depend on it are raised by <see cref="OnSessionChanged"/>).</summary>
    [ObservableProperty]
    private SessionState _state;

    [ObservableProperty]
    private bool _hasStarted;

    [ObservableProperty]
    private bool _isClosing;

    /// <summary>Shown in its pane (the selected tab of that pane).</summary>
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>
    /// The session activated last, in any window (LY-07): the sidebar's session actions and full screen, the accent
    /// underline of its tab, the focus after a modal.
    /// </summary>
    [ObservableProperty]
    private bool _isActive;

    [ObservableProperty]
    private bool _isFullScreen;

    [ObservableProperty]
    private string? _remoteSizeText;

    /// <exception cref="ArgumentException">
    /// The session is not of the connection's kind (an <see cref="IRdpSession"/> for RDP, an
    /// <see cref="IGoogleRemoteSession"/> for Google Remote).
    /// </exception>
    public SessionViewModel(IRemoteSession session, ResolvedConnection connection, string title, ISessionActions actions, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(time);
        var isGoogleRemote = connection.Protocol == ConnectionProtocol.GoogleRemote;
        Rdp = isGoogleRemote ? null : session as IRdpSession;
        GoogleRemote = isGoogleRemote ? session as IGoogleRemoteSession : null;
        if (Rdp is null && GoogleRemote is null)
        {
            throw new ArgumentException("The session is not of the connection's protocol.", nameof(session));
        }

        Session = session;
        Connection = connection;
        _actions = actions;
        _time = time;
        _title = title;
        _connectionId = connection.ConnectionId;
        _state = session.State;
        Address = isGoogleRemote ? Strings.Session_GoogleAddress : HostAddressParser.Format(connection.Host, connection.Port);
        UserName = isGoogleRemote ? null : FormatUser(connection.Credentials);

        session.StateChanged += OnSessionChanged;
        session.FocusReleased += OnFocusReleased;
        if (Rdp is { } rdp)
        {
            rdp.FullScreenChanged += OnSessionChanged;
            rdp.RemoteSizeChanged += OnSessionChanged;
            rdp.MinimizeRequested += OnMinimizeRequested;
        }
    }

    /// <summary>State, full screen, remote size or a Google Remote detail changed (after the properties were refreshed).</summary>
    public event EventHandler? SessionChanged;

    /// <summary>
    /// The remote desktop became usable: the session entered LoggingOn (the remote logon screen, or the in-app Google
    /// sign-in) or Connected (also after an automatic reconnection). Raised after <see cref="SessionChanged"/>; the
    /// arguments tell whether the remote desktop was already shown before. Never raised for a browser window session (A):
    /// its remote desktop is outside the app, and the app never takes the focus from it.
    /// </summary>
    public event EventHandler<SessionReadyEventArgs>? Ready;

    /// <summary>The user pressed the focus release hotkey (Ctrl+Alt+← / →) in the session.</summary>
    public event EventHandler? FocusReleased;

    /// <summary>The connection bar's minimize button was pressed in full screen (RDP).</summary>
    public event EventHandler? MinimizeRequested;

    public Guid Id => Session.Id;

    /// <summary>The session: RDP (<see cref="Rdp"/>) or Google Remote (<see cref="GoogleRemote"/>).</summary>
    public IRemoteSession Session { get; }

    /// <summary>The RDP session, or null for Google Remote (Ctrl+Alt+Del, full screen, remote size).</summary>
    public IRdpSession? Rdp { get; }

    /// <summary>The Google Remote session, or null for RDP.</summary>
    public IGoogleRemoteSession? GoogleRemote { get; }

    /// <summary>The settings the session was created with.</summary>
    public ResolvedConnection Connection { get; }

    /// <summary>The connection kind (<see cref="ResolvedConnection.Protocol"/>).</summary>
    public ConnectionProtocol Protocol => Connection.Protocol;

    public bool IsGoogleRemote => GoogleRemote is not null;

    /// <summary>
    /// A Google Remote browser window (A — the emergency "브라우저로 열기"): the remote desktop is in a browser window outside
    /// the app, the tab holds a placeholder and no host. Follows the session's way of opening, never the stored one.
    /// </summary>
    public bool IsExternal => GoogleRemote is { Launch: GoogleRemoteLaunch.Browser };

    /// <summary>RDP: host (and port when not 3389). Google Remote: "Google 원격".</summary>
    public string Address { get; }

    /// <summary><c>DOMAIN\user</c>, <c>user</c>, or null when Windows asks for it (always null for Google Remote).</summary>
    public string? UserName { get; }

    public bool IsQuickConnection => ConnectionId is null;

    /// <summary>The saved connection's settings changed while this session was open: reconnecting starts a new session.</summary>
    public bool HasNewSettings { get; internal set; }

    public bool IsConnected => State == SessionState.Connected;

    /// <summary>[취소] on the connecting screen.</summary>
    public bool CanCancel => State == SessionState.Connecting;

    public SessionScreen Screen => State switch
    {
        SessionState.Connected when IsExternal => SessionScreen.External,

        // LoggingOn: the remote logon screen (or the in-app Google sign-in) can need input, so it is shown (DESIGN-SYSTEM §2.3).
        SessionState.LoggingOn or SessionState.Connected or SessionState.Reconnecting when !IsExternal => SessionScreen.Remote,
        SessionState.Error => SessionScreen.Error,
        SessionState.Disconnected => SessionScreen.Disconnected,
        _ => SessionScreen.Progress,
    };

    /// <summary>
    /// The remote desktop host is visible (LoggingOn, Connected, Reconnecting; never for a browser window session). The
    /// status screen shows only while it is hidden (never over it).
    /// </summary>
    public bool ShowsRemote => Screen == SessionScreen.Remote;

    /// <summary>The accessible name of the remote desktop window: "원격 화면: {title}" (set on the host control by the view).</summary>
    public string HostAccessibleName => string.Format(CultureInfo.CurrentCulture, Strings.Session_HostAccessibleName, Title);

    /// <summary>The disconnected or error screen ([다시 연결] [닫기]).</summary>
    public bool IsEnded => Screen is SessionScreen.Disconnected or SessionScreen.Error;

    /// <summary>The button row of the status screen: ended, or the placeholder of a browser window (at least [닫기]).</summary>
    public bool ShowsStatusActions => IsEnded || Screen == SessionScreen.External;

    /// <summary>
    /// The status screen's one row of buttons shows: the ended screens and the placeholder (<see cref="ShowsStatusActions"/>,
    /// with [닫기]) or the connecting screen ([취소], after [Tailscale 열기|받기] when there is a hint — VP-03).
    /// </summary>
    public bool ShowsStatusButtons => ShowsStatusActions || CanCancel;

    /// <summary>
    /// The Tailscale hint of an RDP session to a Tailscale address (VP-03, DESIGN-SYSTEM §2.7), set by the workspace's
    /// <c>TailscaleSessionHints</c>; null when there is none. It shows on the connecting screen and on the error screen.
    /// </summary>
    public TailscaleSessionHint? TailscaleHint
    {
        get => _tailscaleHint;
        internal set
        {
            if (Equals(_tailscaleHint, value))
            {
                return;
            }

            _tailscaleHint = value;
            foreach (var name in StatusProperties)
            {
                OnPropertyChanged(name);
            }

            OnPropertyChanged(nameof(TailscaleHint));
        }
    }

    /// <summary>
    /// The hint's sentence for this screen (DESIGN-SYSTEM §2.7 table): the connecting screen's (only causes that block the
    /// connection) or the error screen's; null on every other screen and without a hint.
    /// </summary>
    public string? TailscaleHintText => TailscaleHint?.Diagnosis is not { } diagnosis ? null
        : IsConnectingScreen ? ConnectingHintText(diagnosis)
        : Screen == SessionScreen.Error ? ErrorHintText(diagnosis)
        : null;

    /// <summary>The hint box (<c>SessionStatus.TailscaleHint</c>) shows.</summary>
    public bool ShowsTailscaleHint => TailscaleHintText is not null;

    /// <summary>
    /// [Tailscale 열기]: this PC's Tailscale service is not running, it is off, signed out or waiting for approval — and
    /// its app is installed. The main button of the error screen; a secondary one before [취소] while connecting.
    /// </summary>
    public bool ShowsOpenTailscale => ShowsTailscaleHint && TailscaleHint!.CanOpenApp
        && ShownHint is HintKind.ServiceNotRunning or HintKind.Stopped or HintKind.NeedsLogin or HintKind.NeedsApproval;

    /// <summary>[Tailscale 열기] is the accent: on the error screen.</summary>
    public bool IsOpenTailscalePrimary => ShowsOpenTailscale && Screen == SessionScreen.Error;

    /// <summary>
    /// [Tailscale 받기] (user decision 2026-12-21): this PC has no Tailscale — the official download page. The main button of
    /// the error screen; a secondary one before [취소] while connecting.
    /// </summary>
    public bool ShowsDownloadTailscale => ShowsTailscaleHint && ShownHint == HintKind.NotInstalled;

    /// <summary>[Tailscale 받기] is the accent: on the error screen.</summary>
    public bool IsDownloadTailscalePrimary => ShowsDownloadTailscale && Screen == SessionScreen.Error;

    /// <summary>
    /// [외부 접속 준비] — always a secondary button, on the error screen: this PC has no Tailscale, or the other PC is not in
    /// the network, offline, signed out, or online (the settings' steps and security tips help there).
    /// </summary>
    public bool ShowsRemoteAccessGuide => ShowsTailscaleHint && Screen == SessionScreen.Error
        && ShownHint is HintKind.NotInstalled or HintKind.PeerNotFound or HintKind.PeerOffline or HintKind.PeerExpired or HintKind.PeerOnline;

    /// <summary>
    /// [다시 연결] (RDP, in-app) or [다시 열기] (browser window): whenever the session ended, whatever the problem, and on the
    /// placeholder once the browser window was not found. An in-app session always tries again in the app — also after a
    /// refused sign-in or a page outside the app's list (user decision 2026-12-21: an in-app session never leads to the
    /// browser). A missing browser or WebView2 runtime offers it too, next to [구성 요소 확인]: right after installing one,
    /// the user tries again from the tab (review fixes n8, n7; it is looked for again at every start). Not while the window
    /// search is contested (re-review fix): reopening then only adds another window of the same device.
    /// </summary>
    public bool ShowsReconnect => Screen switch
    {
        SessionScreen.Disconnected or SessionScreen.Error => true,
        SessionScreen.External => !IsWindowTracked && !IsFindingWindow && !IsWindowSearchContested,
        _ => false,
    };

    /// <summary>
    /// [다시 연결] is the main (accent) button when ended — except where [구성 요소 확인] helps first (a missing WebView2
    /// runtime) and on every screen of a browser window session, whose main button is [앱 안에서 다시 열기] (user decision
    /// 2026-12-21: the app never leads to the browser; there [다시 열기] — another browser window — is secondary). So every
    /// in-app problem but a missing runtime has [다시 연결] as its main button. No status screen offers the browser: the
    /// emergency browser window is the session actions' "브라우저로 열기" only (review fix n4 of 2026-12-21, GR.md §9.6).
    /// </summary>
    public bool IsReconnectPrimary => IsEnded && !ShowsComponents && !ShowsReopenInApp && !IsOpenTailscalePrimary && !IsDownloadTailscalePrimary;

    /// <summary>"다시 열기" for a browser window session (it opens a new window), "다시 연결" otherwise.</summary>
    public string ReconnectText => IsExternal ? Strings.Session_Reopen : Strings.Session_Reconnect;

    /// <summary>[창으로 이동] on the placeholder while its browser window is tracked (A) — a secondary button.</summary>
    public bool ShowsBringToFront => Screen == SessionScreen.External && IsWindowTracked;

    /// <summary>[구성 요소 확인] when a browser or the WebView2 runtime is missing.</summary>
    public bool ShowsComponents => Screen == SessionScreen.Error
        && Problem is GoogleRemoteProblem.BrowserMissing or GoogleRemoteProblem.WebViewRuntimeMissing;

    /// <summary>
    /// [구성 요소 확인] is the main button for a missing WebView2 runtime (B: trying again cannot help before it is
    /// installed). For a missing browser of the emergency browser window (A) it is secondary: going back into the app
    /// ([앱 안에서 다시 열기]) helps first.
    /// </summary>
    public bool IsComponentsPrimary => ShowsComponents && !ShowsReopenInApp;

    /// <summary>
    /// [앱 안에서 다시 열기] — the main button of every screen of a browser window session (A): its placeholder (also while
    /// the window is looked for, and when it cannot be told apart), its closed window, a missing browser and a failed start
    /// (user decision 2026-12-21 "항상 앱 안": the browser window is the emergency way only).
    /// </summary>
    public bool ShowsReopenInApp => IsExternal && Screen is SessionScreen.External or SessionScreen.Disconnected or SessionScreen.Error;

    /// <summary>
    /// [편집] on the error screen of a saved RDP connection; for Google Remote only when the in-app sign-in was refused
    /// ([연결 편집]: the saved connection's device link — a secondary choice after [다시 연결]). Not when this PC has no
    /// Tailscale (VP-03, user decision 2026-12-21): the cause is this PC, and the row keeps four buttons ([Tailscale 받기]
    /// [다시 연결] [외부 접속 준비] [닫기]); the session actions' "연결 편집" stays.
    /// </summary>
    public bool ShowsEdit => Screen == SessionScreen.Error && !IsQuickConnection
        && (GoogleRemote is null || Problem == GoogleRemoteProblem.SignInBlocked)
        && !ShowsDownloadTailscale;

    /// <summary>"편집" (RDP) or "연결 편집" (Google Remote).</summary>
    public string EditText => GoogleRemote is null ? Strings.Session_Edit : Strings.SessionActions_Edit;

    public string StatusTitle => Screen switch
    {
        SessionScreen.Progress when State == SessionState.Disconnecting => Strings.Session_Disconnecting,
        SessionScreen.Progress when GoogleRemote is not null => IsExternal ? Strings.Session_Google_OpeningBrowser : Strings.Session_Google_OpeningInApp,
        SessionScreen.Progress => string.Format(CultureInfo.CurrentCulture, Strings.Session_Connecting, Title),
        SessionScreen.External => IsWindowTracked ? Strings.Session_Google_ExternalOpen : Strings.Session_Google_ExternalStarted,
        SessionScreen.Error when GoogleRemote is not null => GoogleErrorSummary(),
        SessionScreen.Error => ErrorSummary(Rdp?.LastDisconnect?.Kind),
        SessionScreen.Disconnected when GoogleRemote is not null => GoogleEndedSummary(),
        SessionScreen.Disconnected => DisconnectedSummary(Rdp?.LastDisconnect?.Kind),
        _ => string.Empty,
    };

    /// <summary>
    /// The secondary text: RDP the Windows description of the disconnect (null when Windows has none); Google Remote what
    /// the placeholder or the problem means.
    /// </summary>
    public string? StatusDetail => Screen switch
    {
        SessionScreen.External when IsWindowTracked => string.Format(CultureInfo.CurrentCulture, Strings.Session_Google_ExternalOpenDetail, BrowserName),
        SessionScreen.External when IsFindingWindow => string.Format(CultureInfo.CurrentCulture, Strings.Session_Google_ExternalFindingDetail, BrowserName),
        SessionScreen.External when IsWindowSearchContested => Strings.Session_Google_ExternalContestedDetail,
        SessionScreen.External => Strings.Session_Google_ExternalUntrackedDetail,
        SessionScreen.Error when GoogleRemote is not null => Problem switch
        {
            GoogleRemoteProblem.BrowserMissing => Strings.Session_Google_BrowserMissingDetail,
            GoogleRemoteProblem.WebViewRuntimeMissing => Strings.Session_Google_RuntimeMissingDetail,
            GoogleRemoteProblem.SignInBlocked => Strings.Session_Google_SignInBlockedDetail,
            GoogleRemoteProblem.UnsupportedPage => UnsupportedPageText((Session as IInAppSession)?.RefusedHost),
            GoogleRemoteProblem.NavigationFailed => PageFailureText((Session as IInAppSession)?.PageFailure),
            _ => null,
        },
        SessionScreen.Error or SessionScreen.Disconnected when Rdp?.LastDisconnect is { Description: { Length: > 0 } description } => description,
        _ => null,
    };

    /// <summary>"오류 코드 260" on the error screen of an RDP session (useful when asking for help). Never for Google Remote.</summary>
    public string? StatusCode => Screen == SessionScreen.Error && Rdp?.LastDisconnect is { } info
        ? string.Format(CultureInfo.CurrentCulture, info.ExtendedReason == 0 ? Strings.Session_ErrorCode : Strings.Session_ErrorCodeExtended, info.Reason, info.ExtendedReason)
        : null;

    public string StateText => GoogleRemote is null ? RdpStateText(State) : GoogleStateText();

    /// <summary>
    /// "Google 원격" (tooltip, info card); null for RDP. No way of opening (2026-12-21: always in the app — an emergency
    /// browser window says so in its state, "브라우저 창에서 실행 중").
    /// </summary>
    public string? KindText => GoogleRemote is null ? null : Strings.Protocol_GoogleRemote;

    /// <summary>
    /// The Google Remote device: "…" and the last characters of its id (never the whole link, GR-08), or "장치 목록"; null
    /// for RDP.
    /// </summary>
    public string? DeviceText => GoogleRemote is null ? null
        : GoogleRemote.DeviceUrl is { } link && GoogleRemoteLink.TryNormalizeDeviceUrl(link, out var deviceUrl)
            ? string.Format(CultureInfo.CurrentCulture, Strings.SessionInfo_DeviceShort, GoogleRemoteLink.ShortId(deviceUrl))
            : Strings.SessionInfo_DeviceList;

    /// <summary>How long the session has been connected ("1시간 5분", "3분"), or null.</summary>
    public string? ConnectedForText
    {
        get
        {
            if (Session.ConnectedAt is not { } since)
            {
                return null;
            }

            var span = _time.GetUtcNow() - since;
            if (span < TimeSpan.Zero)
            {
                span = TimeSpan.Zero;
            }

            return span.TotalHours >= 1
                ? string.Format(CultureInfo.CurrentCulture, Strings.Duration_HoursMinutes, (int)span.TotalHours, span.Minutes)
                : string.Format(CultureInfo.CurrentCulture, Strings.Duration_Minutes, (int)span.TotalMinutes);
        }
    }

    /// <summary>
    /// Tab tooltip (it replaces a status bar). RDP: name, host, user, state, connected time. Google Remote: name, kind,
    /// device, state, connected time.
    /// </summary>
    public string ToolTip
    {
        get
        {
            var lines = new List<string> { Title };
            if (GoogleRemote is null)
            {
                lines.Add(string.Format(CultureInfo.CurrentCulture, Strings.SessionInfo_HostLine, Address));
                if (UserName is not null)
                {
                    lines.Add(string.Format(CultureInfo.CurrentCulture, Strings.SessionInfo_UserLine, UserName));
                }
            }
            else
            {
                lines.Add(KindText!);
                lines.Add(string.Format(CultureInfo.CurrentCulture, Strings.SessionInfo_DeviceLine, DeviceText));
            }

            lines.Add(string.Format(CultureInfo.CurrentCulture, Strings.SessionInfo_StateLine, StateText));
            if (ConnectedForText is { } connectedFor)
            {
                lines.Add(string.Format(CultureInfo.CurrentCulture, Strings.SessionInfo_ConnectedLine, connectedFor));
            }

            return string.Join(Environment.NewLine, lines);
        }
    }

    private GoogleRemoteProblem Problem => GoogleRemote?.Problem ?? GoogleRemoteProblem.None;

    /// <summary>The connecting screen of a connection attempt (not the one of a disconnect).</summary>
    private bool IsConnectingScreen => Screen == SessionScreen.Progress && State == SessionState.Connecting;

    /// <summary>The kind of the hint this screen shows (None when it shows none).</summary>
    private HintKind ShownHint => ShowsTailscaleHint ? TailscaleHint!.Diagnosis.Hint : HintKind.None;

    /// <summary>(A) The browser window was found and is tracked ([창으로 이동], closing the tab closes it).</summary>
    private bool IsWindowTracked => GoogleRemote is { CanBringToFront: true };

    /// <summary>(A) The browser was started and its window is still being looked for.</summary>
    private bool IsFindingWindow => Session is IBrowserWindowSession { IsFindingWindow: true };

    /// <summary>
    /// (A) Another search of the same browser overlapped this one: its window cannot be told apart for a while, and
    /// reopening then would only add another window of the same device (re-review fix — no [다시 열기] meanwhile).
    /// </summary>
    public bool IsWindowSearchContested => Session is IBrowserWindowSession { IsWindowSearchContested: true };

    private string BrowserName => (Session as IBrowserWindowSession)?.Browser switch
    {
        BrowserKind.Edge => Strings.Browser_Edge,
        BrowserKind.Chrome => Strings.Browser_Chrome,
        _ => Strings.Browser_Generic,
    };

    /// <summary>Connects the first time (the view calls this once the connecting screen is drawn and laid out).</summary>
    public void Start()
    {
        if (HasStarted || IsClosing || _detached)
        {
            return;
        }

        HasStarted = true;
        Session.Connect();
    }

    /// <summary>The pane size in physical pixels changed (an RDP session debounces and fits the remote desktop).</summary>
    public void UpdateDisplay(int width, int height, int scalePercent)
    {
        if (!IsClosing && !_detached && width > 0 && height > 0)
        {
            Session.UpdateDisplay(new SessionDisplay(width, height, scalePercent));
        }
    }

    /// <summary>
    /// Gives the keyboard focus to the remote desktop when it is shown (<see cref="ShowsRemote"/>: the logon screen, the
    /// desktop, or the reconnect overlay). Never for a browser window session: its window keeps its own focus.
    /// </summary>
    public void Focus()
    {
        if (ShowsRemote && !IsClosing && !_detached)
        {
            Session.FocusSession();
        }
    }

    /// <summary>Refreshes the connected time (tooltip, info card) before it is shown.</summary>
    public void RefreshTimes()
    {
        OnPropertyChanged(nameof(ConnectedForText));
        OnPropertyChanged(nameof(ToolTip));
    }

    /// <summary>Stops following the session (before it is disposed).</summary>
    internal void Detach()
    {
        if (_detached)
        {
            return;
        }

        _detached = true;
        Session.StateChanged -= OnSessionChanged;
        Session.FocusReleased -= OnFocusReleased;
        if (Rdp is { } rdp)
        {
            rdp.FullScreenChanged -= OnSessionChanged;
            rdp.RemoteSizeChanged -= OnSessionChanged;
            rdp.MinimizeRequested -= OnMinimizeRequested;
        }
    }

    partial void OnTitleChanged(string value)
    {
        OnPropertyChanged(nameof(StatusTitle));
        OnPropertyChanged(nameof(ToolTip));
        OnPropertyChanged(nameof(HostAccessibleName));
    }

    private static string? FormatUser(CredentialsSettings credentials)
    {
        if (string.IsNullOrWhiteSpace(credentials.UserName))
        {
            return null;
        }

        var user = credentials.UserName.Trim();
        return string.IsNullOrWhiteSpace(credentials.Domain) || user.Contains('\\', StringComparison.Ordinal) || user.Contains('@', StringComparison.Ordinal)
            ? user
            : credentials.Domain.Trim() + "\\" + user;
    }

    private static string ErrorSummary(DisconnectKind? kind) => kind switch
    {
        DisconnectKind.Network => Strings.Session_Error_Network,
        DisconnectKind.Authentication => Strings.Session_Error_Authentication,
        DisconnectKind.Server => Strings.Session_Error_Server,
        DisconnectKind.RemoteUser => Strings.Session_Ended_RemoteUser,
        DisconnectKind.Fatal => Strings.Session_Error_Fatal,
        _ => Strings.Session_Error_Unknown,
    };

    private static string DisconnectedSummary(DisconnectKind? kind) => kind switch
    {
        DisconnectKind.RemoteUser => Strings.Session_Ended_RemoteUser,
        DisconnectKind.Server => Strings.Session_Ended_Server,
        _ => Strings.Session_Ended_LocalUser,
    };

    private static string RdpStateText(SessionState state) => state switch
    {
        SessionState.Idle => Strings.SessionState_Idle,
        SessionState.Connecting => Strings.SessionState_Connecting,
        SessionState.LoggingOn => Strings.SessionState_LoggingOn,
        SessionState.Connected => Strings.SessionState_Connected,
        SessionState.Reconnecting => Strings.SessionState_Reconnecting,
        SessionState.Disconnecting => Strings.SessionState_Disconnecting,
        SessionState.Disconnected => Strings.SessionState_Disconnected,
        SessionState.Error => Strings.SessionState_Error,

        // A state added later must get its own text (a unit test walks every value); never call it an error.
        _ => state.ToString(),
    };

    /// <summary>여는 중 / Google에 로그인하는 중 / 브라우저 창에서 실행 중 (A) · 연결됨 (B) / 닫힘 / 오류 (DESIGN-SYSTEM §2.6).</summary>
    private string GoogleStateText() => State switch
    {
        SessionState.Connecting => Strings.SessionState_Google_Connecting,
        SessionState.LoggingOn => Strings.SessionState_Google_LoggingOn,
        SessionState.Connected => IsExternal ? Strings.SessionState_Google_External : Strings.SessionState_Connected,
        SessionState.Disconnected => Strings.SessionState_Google_Disconnected,
        _ => RdpStateText(State),
    };

    /// <summary>
    /// (B) A page outside the app's list (DESIGN-SYSTEM §2.6 '허용 밖 페이지'): names the host the session did not open —
    /// the host only, the session never hands over more — and says that [다시 연결] opens it again in the app.
    /// </summary>
    private static string UnsupportedPageText(string? refusedHost) => refusedHost is { Length: > 0 }
        ? string.Format(CultureInfo.CurrentCulture, Strings.Session_Google_UnsupportedPageHostDetail, refusedHost)
        : Strings.Session_Google_UnsupportedPageDetail;

    /// <summary>(B) What kept the page from opening, in Korean (DESIGN-SYSTEM §2.6 '페이지를 열지 못함'); null when unknown.</summary>
    private static string? PageFailureText(WebPageFailure? failure) => failure switch
    {
        WebPageFailure.Offline => Strings.Session_Google_PageOffline,
        WebPageFailure.NameNotResolved => Strings.Session_Google_PageNameNotResolved,
        WebPageFailure.CannotConnect => Strings.Session_Google_PageCannotConnect,
        WebPageFailure.Timeout => Strings.Session_Google_PageTimeout,
        WebPageFailure.ConnectionLost => Strings.Session_Google_PageConnectionLost,
        WebPageFailure.Certificate => Strings.Session_Google_PageCertificate,
        WebPageFailure.Authentication => Strings.Session_Google_PageAuthentication,
        WebPageFailure.Other => Strings.Session_Google_PageOther,
        _ => null,
    };

    /// <summary>The connecting screen's sentence of <paramref name="diagnosis"/> (DESIGN-SYSTEM §2.7 '연결 중 문구').</summary>
    private static string? ConnectingHintText(TailscaleDiagnosis diagnosis) => diagnosis.Hint switch
    {
        HintKind.NotInstalled => Strings.Session_TailscaleConnecting_NotInstalled,
        HintKind.ServiceNotRunning => Strings.Session_TailscaleConnecting_ServiceNotRunning,
        HintKind.Stopped => Strings.Session_TailscaleConnecting_Stopped,
        HintKind.NeedsLogin => Strings.Session_TailscaleConnecting_NeedsLogin,
        HintKind.NeedsApproval => Strings.Session_TailscaleConnecting_NeedsApproval,
        HintKind.Starting => Strings.Session_TailscaleConnecting_Starting,
        HintKind.PeerNotFound => Strings.Session_TailscaleConnecting_PeerNotFound,
        HintKind.PeerOffline => PeerText(Strings.Session_TailscaleConnecting_PeerOffline, diagnosis),
        HintKind.PeerExpired => PeerText(Strings.Session_TailscaleConnecting_PeerExpired, diagnosis),

        // Failures only (a connection that is still trying never gets them).
        _ => null,
    };

    /// <summary>A sentence about the other PC, with its device name.</summary>
    private static string PeerText(string format, TailscaleDiagnosis diagnosis) =>
        string.Format(CultureInfo.CurrentCulture, format, diagnosis.Peer?.Name ?? string.Empty);

    /// <summary>The error screen's sentence of <paramref name="diagnosis"/> (DESIGN-SYSTEM §2.7 '오류 화면 문구').</summary>
    private string? ErrorHintText(TailscaleDiagnosis diagnosis) => diagnosis.Hint switch
    {
        HintKind.NotInstalled => Strings.Session_TailscaleError_NotInstalled,
        HintKind.ServiceNotRunning => Strings.Session_TailscaleError_ServiceNotRunning,
        HintKind.Stopped => Strings.Session_TailscaleError_Stopped,
        HintKind.NeedsLogin => Strings.Session_TailscaleError_NeedsLogin,
        HintKind.NeedsApproval => Strings.Session_TailscaleError_NeedsApproval,
        HintKind.Starting => Strings.Session_TailscaleError_Starting,
        HintKind.PeerNotFound => Strings.Session_TailscaleError_PeerNotFound,
        HintKind.PeerOffline when diagnosis.Peer?.LastSeen is { } seen => string.Format(
            CultureInfo.CurrentCulture,
            Strings.Session_TailscaleError_PeerOffline,
            diagnosis.Peer.Name,
            TailscaleText.LastSeen(seen, _time.GetUtcNow(), _time.LocalTimeZone)),
        HintKind.PeerOffline => PeerText(Strings.Session_TailscaleError_PeerOfflineNoTime, diagnosis),
        HintKind.PeerExpired => PeerText(Strings.Session_TailscaleError_PeerExpired, diagnosis),

        // The address ends the sentence, so no particle has to follow it.
        HintKind.PeerNameNotResolved => (diagnosis.Peer?.IPv4 ?? diagnosis.Peer?.Addresses.FirstOrDefault()) is { } ip
            ? string.Format(CultureInfo.CurrentCulture, Strings.Session_TailscaleError_PeerNameNotResolved, ip)
            : Strings.Session_TailscaleError_PeerNameNotResolvedNoIp,
        HintKind.PeerOnline => PeerText(Strings.Session_TailscaleError_PeerOnline, diagnosis),

        // Review fix m2: the attempt started while this PC's Tailscale was not ready; it is on now — try again.
        HintKind.NowRunning => Strings.Session_TailscaleError_NowRunning,
        _ => null,
    };

    /// <summary>
    /// The title of a Google Remote error screen. A missing browser has one title: the emergency browser window always
    /// picks the browser automatically (there is no browser setting since 2026-12-21).
    /// </summary>
    private string GoogleErrorSummary() => Problem switch
    {
        GoogleRemoteProblem.BrowserMissing => Strings.Session_Google_BrowserMissing,
        GoogleRemoteProblem.LaunchFailed => Strings.Session_Google_LaunchFailed,
        GoogleRemoteProblem.WebViewRuntimeMissing => Strings.Session_Google_RuntimeMissing,
        GoogleRemoteProblem.WebViewFailed => Strings.Session_Google_WebViewFailed,
        GoogleRemoteProblem.NavigationFailed => Strings.Session_Google_NavigationFailed,
        GoogleRemoteProblem.SignInBlocked => Strings.Session_Google_SignInBlocked,
        GoogleRemoteProblem.UnsupportedPage => Strings.Session_Google_UnsupportedPage,
        _ => Strings.Session_Google_Failed,
    };

    /// <summary>(A) the browser window was closed, by the user or by the app ([연결 끊기]); (B) like RDP.</summary>
    private string GoogleEndedSummary() => !IsExternal
        ? Strings.Session_Ended_LocalUser
        : Problem == GoogleRemoteProblem.WindowClosed ? Strings.Session_Google_WindowClosed : Strings.Session_Google_WindowClosedByApp;

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        var previous = State;
        var remoteWasShown = ShowsRemote;
        State = Session.State;
        IsFullScreen = Rdp?.IsFullScreen ?? false;
        RemoteSizeText = Rdp?.RemoteSize is { } size
            ? string.Format(CultureInfo.CurrentCulture, Strings.SessionInfo_Resolution, size.Width, size.Height)
            : null;

        // Also without a state change: a new error while already in Error, a Google Remote problem or browser window.
        foreach (var name in StatusProperties)
        {
            OnPropertyChanged(name);
        }

        RefreshTimes();
        SessionChanged?.Invoke(this, EventArgs.Empty);
        if (State != previous && (State is SessionState.LoggingOn or SessionState.Connected) && !IsExternal)
        {
            Ready?.Invoke(this, new SessionReadyEventArgs(remoteWasShown));
        }
    }

    private void OnFocusReleased(object? sender, EventArgs e) => FocusReleased?.Invoke(this, EventArgs.Empty);

    private void OnMinimizeRequested(object? sender, EventArgs e) => MinimizeRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void Reconnect() => _actions.Reconnect(this);

    /// <summary>[취소] while connecting: ends the attempt (the screen then offers [다시 연결]).</summary>
    [RelayCommand]
    private void Cancel()
    {
        if (CanCancel && !IsClosing)
        {
            Session.Disconnect();
        }
    }

    /// <summary>[닫기] and the tab's ✕. Closing again while closing returns the running close (it never closes twice).</summary>
    [RelayCommand(AllowConcurrentExecutions = true)]
    private Task CloseAsync() => _actions.CloseAsync(this);

    [RelayCommand]
    private Task EditAsync() => _actions.EditAsync(this);

    /// <summary>[창으로 이동] (A): restores the tracked browser window and brings it to the front.</summary>
    [RelayCommand]
    private void BringToFront()
    {
        if (!IsClosing && !_detached)
        {
            GoogleRemote?.BringToFront();
        }
    }

    /// <summary>[앱 안에서 다시 열기] (A): back in the app, in the same tab; its tracked browser window closes like with the tab.</summary>
    [RelayCommand]
    private void ReopenInApp()
    {
        if (!IsClosing && !_detached)
        {
            _actions.ReopenInApp(this);
        }
    }

    /// <summary>[구성 요소 확인]: what is installed, with the official download pages (GR-06).</summary>
    [RelayCommand]
    private Task ShowComponentsAsync() => _actions.ShowComponentsAsync(this);

    /// <summary>[Tailscale 열기] (VP-03): the Tailscale app, where this PC's Tailscale is turned on or signed in.</summary>
    [RelayCommand]
    private Task OpenTailscaleAsync() => IsClosing || _detached ? Task.CompletedTask : _actions.OpenTailscaleAsync(this);

    /// <summary>[Tailscale 받기] (VP-03, user decision 2026-12-21): Tailscale's official download page.</summary>
    [RelayCommand]
    private Task DownloadTailscaleAsync() => IsClosing || _detached ? Task.CompletedTask : _actions.DownloadTailscaleAsync(this);

    /// <summary>[외부 접속 준비] (VP-03): the settings at '외부 접속'.</summary>
    [RelayCommand]
    private Task ShowRemoteAccessGuideAsync() => IsClosing || _detached ? Task.CompletedTask : _actions.ShowRemoteAccessGuideAsync(this);
}
