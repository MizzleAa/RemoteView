using System.Windows;
using Microsoft.Extensions.Logging;
using RemoteView.App.Services;
using RemoteView.App.Sessions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Core.Sessions;

namespace RemoteView.App.GoogleRemote;

/// <summary>
/// A Google Remote session inside the app (B, GR-03, docs/plans/GR.md §5.7) — the way every Google Remote connection opens
/// since the user decision of 2026-12-21 ("항상 앱 안", §9). One web control for the session's whole life
/// (<see cref="IWebSessionView.HostElement"/>): the session view moves it between tabs, panes and windows and never
/// recreates it. The control sits behind <see cref="IWebViewControl"/>, so no WebView2 type is in this class.
/// <list type="bullet">
/// <item><see cref="Connect"/>: no WebView2 runtime → WebViewRuntimeMissing; otherwise the control is created in the
/// app's shared environment with the settings of <see cref="WebViewPolicy.Options"/> and only then navigates.</item>
/// <item>Every top-level navigation goes through <see cref="WebViewPolicy.Navigation"/>: a Google sign-in page is
/// LoggingOn, a refused sign-in SignInBlocked, a page outside the allowed hosts is cancelled (UnsupportedPage, naming its
/// host — <see cref="RefusedHost"/> — or, for a link the user clicked in the web client, shown in the default browser while
/// the session goes on), the web client is Connected. The app's own about:blank is recognized before the page is
/// classified.</item>
/// <item>A device session page (SourceChanged) becomes <see cref="DeviceUrl"/> (GR-04, "연결 저장").</item>
/// <item>Only CRD may read the clipboard; what a page hands on is opened only when the user asked for it, and at most one
/// every <see cref="WebViewPolicy.ExternalOpenInterval"/> (review fix M3) — a CRD device asked for in a new window as a new
/// tab in the app (<see cref="DeviceRequested"/>, review fix m1 of 2026-12-21), any other page in the default browser;
/// Ctrl+Alt+← / → gives the keyboard back (<see cref="FocusReleased"/>, posted after the key callback).</item>
/// <item><see cref="Disconnect"/> goes to about:blank (Disconnecting → Disconnected; a signed-in or signing-in page that
/// stays where it is goes on, review fix m2); <see cref="CloseAsync"/> goes to about:blank, waits briefly, then disposes
/// the control — outside the control's own callbacks, and the close ends whatever disposing throws.</item>
/// </list>
/// Logs carry the session id, hosts, page kinds and the short device id only (never an address, query or title). UI
/// thread only; the timers hand their ticks to the UI thread's context.
/// </summary>
internal sealed class WebViewSession : IInAppSession, IWebSessionView
{
    /// <summary>How long [연결 끊기] waits for about:blank before it looks at the page itself.</summary>
    public static readonly TimeSpan DisconnectTimeout = TimeSpan.FromSeconds(2);

    /// <summary>How long closing waits for about:blank (at most) before the control is disposed.</summary>
    public static readonly TimeSpan CloseNavigationTimeout = TimeSpan.FromSeconds(1);

    private readonly GoogleRemoteSettings _settings;
    private readonly IWebViewControl _control;
    private readonly Func<string?> _runtimeVersion;
    private readonly ISystemLauncher _launcher;
    private readonly string? _startOverride;
    private readonly WebViewOptions _options;
    private readonly TimeProvider _time;
    private readonly SynchronizationContext? _uiContext;
    private readonly ILogger _logger;

    /// <summary>Navigations the session cancelled: their failed completion is not a page failure.</summary>
    private readonly HashSet<ulong> _cancelled = [];

    /// <summary>The app's about:blank navigations on their way, and what they were asked for.</summary>
    private readonly Dictionary<ulong, AppPageRequest> _appPageNavigations = [];

    /// <summary>
    /// The app's latest about:blank request whose navigation has not started yet: the next about:blank navigation is the
    /// app's, for this purpose (a later request replaces an earlier one, as its navigation replaces the earlier one's). A
    /// page that goes to about:blank by itself is Outside like any other. Forgotten when it arrives, at a new open and when
    /// its wait ran out (review fix n1) — except a [연결 끊기] the page did not follow (m2): it stays for this open, so the
    /// page's later leaving still ends the session.
    /// </summary>
    private AppPageRequest? _appPageAsked;

    /// <summary>The last device session the page showed (Reconnect prefers the saved link, then this one).</summary>
    private string? _capturedDeviceUrl;

    /// <summary>Counts the opens: an initialization that finishes after [연결 끊기], a newer open or closing does nothing.</summary>
    private int _generation;

    private bool _initialized;

    /// <summary>
    /// The start of the control's browser while it runs (one at a time: a [다시 연결] meanwhile waits for the same start and
    /// only the newest open navigates). Null again when it failed, so the next open tries again.
    /// </summary>
    private Task? _starting;

    /// <summary>The control cannot be used again (browser process ended, or WPF shut it down): <see cref="NeedsNewSession"/>.</summary>
    private bool _broken;

    /// <summary>
    /// What the session was before [연결 끊기]: a page that does not leave goes on as that (review fix m2) — when it was
    /// Connected or LoggingOn (re-review m2: never Connecting).
    /// </summary>
    private SessionState _resumeState;

    private DateTimeOffset? _resumeConnectedAt;

    /// <summary>
    /// When the session last handed something on — a page to the default browser, or (review fix m1 of 2026-12-21) a device
    /// to a new tab in the app (review fix M3: one every two seconds at most).
    /// </summary>
    private DateTimeOffset? _lastExternalOpen;

    /// <summary>
    /// When the log last named a page of the Chrome Remote Desktop site that was asked for in a new window and opens nowhere
    /// (re-review fix of 2026-12-24): its own time, so such a page never takes the turn of a device or link asked for after it.
    /// </summary>
    private DateTimeOffset? _lastCrdPageRefusal;

    /// <summary>Requests of the page to open something dropped since the last one that was logged (only their number is logged).</summary>
    private int _droppedExternalOpens;

    private bool _closed;
    private bool _disposed;
    private bool _controlDisposed;
    private TaskCompletionSource? _closing;
    private ITimer? _timer;

    /// <summary>Identifies <see cref="_timer"/>: a tick posted by a timer that was stopped meanwhile is ignored.</summary>
    private object? _timerToken;

    /// <param name="connection">A Google Remote connection (its settings decide what opens).</param>
    /// <param name="createControl">Makes the session's one web control (given the session id, for its log lines).</param>
    /// <param name="runtimeVersion">The installed WebView2 runtime, or null when there is none.</param>
    /// <param name="launcher">Opens the https pages a page hands to the default browser.</param>
    /// <param name="startOverride">
    /// Debug UI tests only (REMOTEVIEW_TEST_GOOGLE_START): every open goes to this page (about:blank) instead of Google.
    /// </param>
    /// <param name="devTools">DevTools on (a Debug-only switch; always off in Release builds).</param>
    /// <param name="time">The clock of the about:blank waits and of the default browser's rate.</param>
    /// <param name="uiContext">The UI thread's context: posted work (focus release, disposing after about:blank) runs there.</param>
    /// <param name="logger">Never gets an address: hosts, page kinds and the short device id only.</param>
    public WebViewSession(
        ResolvedConnection connection,
        Func<Guid, IWebViewControl> createControl,
        Func<string?> runtimeVersion,
        ISystemLauncher launcher,
        string? startOverride,
        bool devTools,
        TimeProvider time,
        SynchronizationContext? uiContext,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(createControl);
        ArgumentNullException.ThrowIfNull(runtimeVersion);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        if (connection.Protocol != ConnectionProtocol.GoogleRemote || connection.GoogleRemote is not { } settings)
        {
            throw new ArgumentException("The connection is not a Google Remote connection.", nameof(connection));
        }

        _settings = settings;
        _runtimeVersion = runtimeVersion;
        _launcher = launcher;
        _startOverride = startOverride;
        _options = WebViewPolicy.Options(devTools);
        _time = time;
        _uiContext = uiContext;
        _logger = logger;
        ConnectionId = connection.ConnectionId;
        DisplayName = connection.Name;
        DeviceUrl = GoogleRemoteLink.TryNormalizeDeviceUrl(settings.DeviceUrl, out var deviceUrl) ? deviceUrl : null;

        _control = createControl(Id) ?? throw new InvalidOperationException("No web control was made.");
        _control.NavigationStarting += OnNavigationStarting;
        _control.SourceChanged += OnSourceChanged;
        _control.NavigationCompleted += OnNavigationCompleted;
        _control.ProcessFailed += OnProcessFailed;
        _control.PermissionRequested += OnPermissionRequested;
        _control.NewWindowRequested += OnNewWindowRequested;
        _control.KeyDown += OnKeyDown;
        _control.GotFocus += OnGotFocus;
        _control.LostFocus += OnLostFocus;
        _control.Lost += OnLost;
    }

    /// <summary>Why the app opened about:blank.</summary>
    private enum AppPage
    {
        /// <summary>The test start page (REMOTEVIEW_TEST_GOOGLE_START): it stands for the web client (Connected).</summary>
        Start,

        /// <summary>[연결 끊기]: Disconnected once it is there.</summary>
        Disconnect,

        /// <summary>Closing: the control is disposed once it is there.</summary>
        Close,
    }

    public event EventHandler? StateChanged;

    /// <summary>Ctrl+Alt+← / → in the page (posted after the key callback returned).</summary>
    public event EventHandler? FocusReleased;

    /// <summary>
    /// A device the page asked for in a new window, for a new tab in the app (review fix m1 of 2026-12-21; posted after the
    /// new window callback returned).
    /// </summary>
    public event EventHandler<InAppDeviceRequestedEventArgs>? DeviceRequested;

    public Guid Id { get; } = Guid.NewGuid();

    public Guid? ConnectionId { get; }

    public string DisplayName { get; }

    public SessionState State { get; private set; } = SessionState.Idle;

    /// <summary>When the session first reached a page of the web client in this open.</summary>
    public DateTimeOffset? ConnectedAt { get; private set; }

    public GoogleRemoteLaunch Launch => GoogleRemoteLaunch.InApp;

    /// <summary>
    /// The device the page shows: the saved link at first, a device picked in the device list later (GR-04), null while
    /// the device list shows. Always a normalized link.
    /// </summary>
    public string? DeviceUrl { get; private set; }

    public GoogleRemoteProblem Problem { get; private set; }

    /// <summary>Never: the page is in the app.</summary>
    public bool CanBringToFront => false;

    public WebPageFailure? PageFailure { get; private set; }

    /// <summary>The host of the page the session refused (UnsupportedPage), from <see cref="WebViewPolicy.RefusedHost"/>.</summary>
    public string? RefusedHost { get; private set; }

    public bool NeedsNewSession => _broken;

    public FrameworkElement HostElement => _control.Element;

    public bool HasFocus { get; private set; }

    /// <summary>Tests: the running initialization of the control (completed when there is none).</summary>
    internal Task Opening { get; private set; } = Task.CompletedTask;

    private bool IsLive => State is SessionState.Connecting or SessionState.LoggingOn or SessionState.Connected;

    /// <summary>Opens the saved device (or the device list) the first time.</summary>
    public void Connect()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_closed || IsLive || State == SessionState.Disconnecting)
        {
            return;
        }

        Open(_startOverride ?? GoogleRemoteLink.StartUrl(_settings));
    }

    /// <summary>
    /// [다시 연결]: the saved link, else the device the page showed last, else the device list (GR.md §5.7). A control that
    /// cannot be used again is not reopened — the workspace starts a new session for it (<see cref="NeedsNewSession"/>).
    /// </summary>
    public void Reconnect()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_closed)
        {
            return;
        }

        if (_broken)
        {
            _logger.LogInformation("Google Remote session {SessionId}: its in-app browser cannot be used again; it needs a new session", Id);
            return;
        }

        var device = GoogleRemoteLink.TryNormalizeDeviceUrl(_settings.DeviceUrl, out var saved) ? saved : _capturedDeviceUrl;
        Open(_startOverride ?? GoogleRemoteLink.StartUrl(_settings with { DeviceUrl = device }));
    }

    /// <summary>
    /// [연결 끊기] (also [취소] while connecting): the page goes to about:blank (Disconnecting), then Disconnected. When
    /// about:blank has not come in <see cref="DisconnectTimeout"/> and the page is still there (it asked whether to leave and
    /// the user stayed), a session that was Connected or LoggingOn goes on as it was (review fix m2); one that was still
    /// connecting ends (re-review m2: its page was hidden, so nobody could answer).
    /// </summary>
    public void Disconnect()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_closed || !IsLive)
        {
            return;
        }

        _resumeState = State;
        _resumeConnectedAt = ConnectedAt;
        _generation++;
        StopTimer();
        ConnectedAt = null;
        Problem = GoogleRemoteProblem.None;
        PageFailure = null;
        RefusedHost = null;
        _logger.LogInformation("Google Remote session {SessionId} disconnected by the user", Id);
        if (!_initialized || _broken)
        {
            SetState(SessionState.Disconnected);
            return;
        }

        if (_uiContext is null)
        {
            // Nothing could wait for about:blank on the UI thread: end now, then ask for it.
            SetState(SessionState.Disconnected);
            OpenAppPage(AppPage.Disconnect);
            return;
        }

        SetState(SessionState.Disconnecting);
        StartTimer(DisconnectTimeout, AppPage.Disconnect);
        OpenAppPage(AppPage.Disconnect);
    }

    /// <summary>Never: the page is in the app (there is no outside window).</summary>
    public bool BringToFront() => false;

    /// <summary>Gives the page the keyboard focus (once it exists).</summary>
    public void FocusSession()
    {
        if (_initialized && !_broken && !_closed && !_disposed)
        {
            _control.Focus();
        }
    }

    /// <summary>The page follows the size of its pane by itself.</summary>
    public void UpdateDisplay(SessionDisplay display)
    {
    }

    /// <summary>
    /// Tab closed or app exit: about:blank first (the remote desktop session ends cleanly), waits for it at most
    /// <see cref="CloseNavigationTimeout"/> (or <paramref name="timeout"/> when shorter), then disposes the control. Closing
    /// again returns the running close.
    /// </summary>
    public Task CloseAsync(TimeSpan timeout)
    {
        if (_disposed)
        {
            return Task.CompletedTask;
        }

        if (_closing is not null)
        {
            return _closing.Task;
        }

        _closed = true;
        _generation++;
        StopTimer();
        _closing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _logger.LogInformation("Google Remote session {SessionId} closing", Id);
        if (_initialized && !_broken && _uiContext is not null)
        {
            var wait = timeout > TimeSpan.Zero && timeout < CloseNavigationTimeout ? timeout : CloseNavigationTimeout;
            StartTimer(wait, AppPage.Close);
            OpenAppPage(AppPage.Close);
        }
        else
        {
            // Never started (or gone), or nothing could wait on the UI thread: dispose now.
            FinishClose();
        }

        return _closing.Task;
    }

    /// <summary>Disposes the control (when closing did not already). A running close ends, whatever disposing throws.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopTimer();
        try
        {
            DisposeControl();
        }
        finally
        {
            _closing?.TrySetResult();
        }
    }

    private string DeviceForLog => DeviceUrl is null ? "the device list" : "device …" + GoogleRemoteLink.ShortId(DeviceUrl);

    private void Open(string url)
    {
        _generation++;
        StopTimer();

        // n1: what the app asked for in an earlier open never counts for this one.
        _appPageAsked = null;
        _appPageNavigations.Clear();
        Problem = GoogleRemoteProblem.None;
        PageFailure = null;
        RefusedHost = null;
        ConnectedAt = null;
        SetState(SessionState.Connecting);

        if (_broken)
        {
            Fail(GoogleRemoteProblem.WebViewFailed);
            return;
        }

        if (_runtimeVersion() is null)
        {
            _logger.LogWarning("Google Remote session {SessionId}: no WebView2 runtime; it cannot open in the app", Id);
            Fail(GoogleRemoteProblem.WebViewRuntimeMissing);
            return;
        }

        if (_initialized)
        {
            Navigate(url);
            return;
        }

        _starting ??= _control.InitializeAsync(_options);
        Opening = InitializeAndNavigateAsync(_starting, url, _generation);
    }

    /// <summary>
    /// Waits for the control's browser to start (once for the session), then navigates — unless this open was ended or
    /// replaced meanwhile.
    /// </summary>
    private async Task InitializeAndNavigateAsync(Task starting, string url, int generation)
    {
        try
        {
            await starting;
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_starting, starting))
            {
                _starting = null; // The next open starts it again.
            }

            if (generation != _generation || _closed || _disposed)
            {
                return;
            }

            // The type and code only: the message may name local folders.
            _logger.LogWarning("Google Remote session {SessionId}: the in-app browser could not start ({Error}, 0x{Code:X8})", Id, ex.GetType().Name, ex.HResult);
            Fail(GoogleRemoteProblem.WebViewFailed);
            return;
        }

        _initialized = true;
        if (generation != _generation || _closed || _disposed || State != SessionState.Connecting)
        {
            return;
        }

        Navigate(url);
    }

    private void Navigate(string url)
    {
        if (WebViewPolicy.IsBlank(url))
        {
            _logger.LogInformation("Google Remote session {SessionId}: opening the test page (about:blank) instead of Google", Id);
            OpenAppPage(AppPage.Start);
            return;
        }

        _logger.LogInformation("Google Remote session {SessionId}: opening {Device} in the app", Id, DeviceForLog);
        try
        {
            _control.Navigate(url);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or System.Runtime.InteropServices.COMException)
        {
            _logger.LogWarning("Google Remote session {SessionId}: the in-app browser did not navigate ({Error})", Id, ex.GetType().Name);
            Fail(GoogleRemoteProblem.WebViewFailed);
        }
    }

    /// <summary>The app's about:blank for <paramref name="purpose"/>; when it cannot even start, its purpose is done at once.</summary>
    private void OpenAppPage(AppPage purpose)
    {
        var request = new AppPageRequest(purpose, _generation);
        _appPageAsked = request;
        try
        {
            _control.Navigate(WebViewPolicy.BlankPage);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or System.Runtime.InteropServices.COMException)
        {
            _logger.LogDebug("Google Remote session {SessionId}: about:blank could not start ({Error})", Id, ex.GetType().Name);
            _appPageAsked = null;
            if (purpose == AppPage.Start)
            {
                Fail(GoogleRemoteProblem.WebViewFailed);
            }
            else
            {
                AppPageDone(request);
            }
        }
    }

    /// <summary>
    /// The app's about:blank arrived. What it was for is done only while the session still waits for it in the same open
    /// (an about:blank of an earlier [연결 끊기] that arrives after a new open does nothing). A [연결 끊기] whose page had
    /// stayed (m2) ends the session now that the page left after all.
    /// </summary>
    private void AppPageDone(AppPageRequest request)
    {
        switch (request.Purpose)
        {
            case AppPage.Disconnect when request.Generation == _generation && !_closed && (State == SessionState.Disconnecting || IsLive):
                StopTimer();
                ConnectedAt = null;
                SetState(SessionState.Disconnected);
                break;
            case AppPage.Close when _closed:
                // Never inside the control's own callback: disposing waits for the UI thread's next turn.
                Post(FinishClose);
                break;
        }
    }

    /// <summary>
    /// Disposes the control and ends the close. The close ends even when disposing throws something unexpected (the
    /// exception still surfaces): an app exit waits for every close and must never wait forever.
    /// </summary>
    private void FinishClose()
    {
        if (_closing is null || _closing.Task.IsCompleted)
        {
            return;
        }

        StopTimer();
        _appPageAsked = null;
        try
        {
            DisposeControl();
            _logger.LogInformation("Google Remote session {SessionId} closed (in-app browser disposed)", Id);
        }
        finally
        {
            if (State is not (SessionState.Idle or SessionState.Disconnected or SessionState.Error))
            {
                ConnectedAt = null;
                SetState(SessionState.Disconnected);
            }

            _closing.TrySetResult();
        }
    }

    private void DisposeControl()
    {
        if (_controlDisposed)
        {
            return;
        }

        _controlDisposed = true;
        HasFocus = false;
        if (_droppedExternalOpens > 0)
        {
            _logger.LogInformation("Google Remote session {SessionId}: {Count} requests of the page to open something were dropped", Id, _droppedExternalOpens);
            _droppedExternalOpens = 0;
        }

        _control.NavigationStarting -= OnNavigationStarting;
        _control.SourceChanged -= OnSourceChanged;
        _control.NavigationCompleted -= OnNavigationCompleted;
        _control.ProcessFailed -= OnProcessFailed;
        _control.PermissionRequested -= OnPermissionRequested;
        _control.NewWindowRequested -= OnNewWindowRequested;
        _control.KeyDown -= OnKeyDown;
        _control.GotFocus -= OnGotFocus;
        _control.LostFocus -= OnLostFocus;
        _control.Lost -= OnLost;
        try
        {
            _control.Dispose();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            _logger.LogWarning("Google Remote session {SessionId}: disposing the in-app browser failed ({Error})", Id, ex.GetType().Name);
        }
    }

    private void OnNavigationStarting(object? sender, WebViewNavigationStartingEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        var navigation = WebViewPolicy.Navigation(e.Uri, isAppPage: _appPageAsked is not null);
        if (navigation.Kind == WebViewNavigationKind.AppPage)
        {
            var request = _appPageAsked!.Value;
            _appPageAsked = null;
            _appPageNavigations[e.NavigationId] = request;
            if (request.Purpose == AppPage.Start && request.Generation == _generation && State == SessionState.Connecting && !_closed)
            {
                // The test page stands for the web client.
                ConnectedAt = _time.GetUtcNow();
                SetState(SessionState.Connected);
            }

            return;
        }

        if (_closed || !IsLive)
        {
            // Ended, closing or an error on screen: nothing may load now but the app's own page (and never a page outside
            // the allowed hosts, D11). An error screen keeps its page as it is.
            if (navigation.Cancel || _closed || State is SessionState.Disconnecting or SessionState.Disconnected)
            {
                Cancel(e);
                _logger.LogDebug("Google Remote session {SessionId}: a navigation to {Host} was stopped (the session is {State})", Id, navigation.Host, State);
            }

            return;
        }

        switch (navigation.Kind)
        {
            case WebViewNavigationKind.Outside:
                Cancel(e);
                if (State == SessionState.Connected && e.IsUserInitiated && !e.IsRedirected)
                {
                    // m1: a link the user clicked in the web client leads outside the allowed hosts. The default browser shows
                    // it; the session goes on (a redirect or a script that leaves is no such click).
                    OpenOutside(e.Uri, e.IsUserInitiated, "a link outside the allowed hosts");
                    break;
                }

                _logger.LogInformation("Google Remote session {SessionId}: a page outside the allowed hosts ({Host}) was refused", Id, navigation.Host);
                Fail(GoogleRemoteProblem.UnsupportedPage, refusedHost: WebViewPolicy.RefusedHost(e.Uri));
                break;
            case WebViewNavigationKind.SignInRejected:
                _logger.LogWarning("Google Remote session {SessionId}: Google refused the sign-in in the app ({Host})", Id, navigation.Host);
                Fail(GoogleRemoteProblem.SignInBlocked);
                break;
            case WebViewNavigationKind.SignIn:
                if (State != SessionState.LoggingOn)
                {
                    _logger.LogInformation("Google Remote session {SessionId}: Google sign-in ({Host})", Id, navigation.Host);
                    SetState(SessionState.LoggingOn);
                }

                break;
            default:
                _logger.LogDebug("Google Remote session {SessionId}: page {Page} ({Host})", Id, navigation.Page, navigation.Host);
                if (State != SessionState.Connected)
                {
                    ConnectedAt ??= _time.GetUtcNow();
                    _logger.LogInformation("Google Remote session {SessionId}: connected ({Page})", Id, navigation.Page);
                    SetState(SessionState.Connected);
                }

                break;
        }
    }

    private void Cancel(WebViewNavigationStartingEventArgs e)
    {
        e.Cancel = true;
        _cancelled.Add(e.NavigationId);
    }

    /// <summary>GR-04: the device the page shows (a device session), or none (the device list).</summary>
    private void OnSourceChanged(object? sender, EventArgs e)
    {
        var text = _disposed || _closed ? null : _control.Source;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var source))
        {
            return;
        }

        switch (GoogleRemoteLink.Classify(source))
        {
            case GoogleRemotePage.DeviceSession when GoogleRemoteLink.TryNormalizeDeviceUrl(text, out var device):
                _capturedDeviceUrl = device;
                if (DeviceUrl != device)
                {
                    DeviceUrl = device;
                    _logger.LogInformation("Google Remote session {SessionId}: device …{ShortId} opened", Id, GoogleRemoteLink.ShortId(device));
                    RaiseStateChanged();
                }

                break;
            case GoogleRemotePage.DeviceList when DeviceUrl is not null:
                DeviceUrl = null;
                _logger.LogDebug("Google Remote session {SessionId}: back at the device list", Id);
                RaiseStateChanged();
                break;
        }
    }

    private void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (_appPageNavigations.Remove(e.NavigationId, out var request))
        {
            AppPageDone(request);
            return;
        }

        if (_cancelled.Remove(e.NavigationId) || e.IsSuccess || !WebViewPolicy.IsPageFailure(e.Failure) || _closed || !IsLive)
        {
            return;
        }

        _logger.LogWarning("Google Remote session {SessionId}: the page could not be opened ({Failure})", Id, e.Failure);
        Fail(GoogleRemoteProblem.NavigationFailed, e.Failure);
    }

    private void OnProcessFailed(object? sender, WebViewProcessFailedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (!WebViewPolicy.EndsThePage(e.Failure))
        {
            _logger.LogInformation("Google Remote session {SessionId}: a helper process of the in-app browser ended ({Kind}); the page goes on", Id, e.KindName);
            return;
        }

        var gone = WebViewPolicy.NeedsNewControl(e.Failure);
        if (gone)
        {
            _broken = true;
        }

        _logger.LogWarning("Google Remote session {SessionId}: the in-app browser failed ({Kind})", Id, e.KindName);
        BrowserFailed();
        if (gone)
        {
            // Only after the error was raised (re-review nit): the session view moves the keyboard to the status screen
            // when the page had it then (review fix m1).
            HasFocus = false;
        }
    }

    /// <summary>
    /// WPF shut the control down (the window it started in closed — only the app's exit closes that one): it cannot be
    /// used again, and a close that waits for about:blank finishes at once (review fix n2). The page stops counting as
    /// focused only after the error was raised, like a browser process that ended.
    /// </summary>
    private void OnLost(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _broken = true;
        if (!_closed)
        {
            _logger.LogWarning("Google Remote session {SessionId}: the in-app browser was shut down with the window it started in", Id);
        }

        BrowserFailed();
        HasFocus = false;
    }

    private void BrowserFailed()
    {
        if (_closed)
        {
            // Closing waits for about:blank, which will never come: finish now.
            if (_broken)
            {
                Post(FinishClose);
            }

            return;
        }

        StopTimer();
        Fail(GoogleRemoteProblem.WebViewFailed);
    }

    /// <summary>D11: only Chrome Remote Desktop may read the clipboard; everything else is denied without a prompt.</summary>
    private void OnPermissionRequested(object? sender, WebViewPermissionRequestedEventArgs e)
    {
        var allowed = !_disposed && !_closed && WebViewPolicy.AllowsPermission(e.Uri, e.Permission);
        e.Allowed = allowed;
        _logger.LogInformation(
            "Google Remote session {SessionId}: permission {Permission} asked by {Host}: {Decision}",
            Id,
            e.KindName,
            WebViewPolicy.HostForLog(e.Uri),
            allowed ? "allowed" : "denied");
    }

    /// <summary>
    /// D11: never a window in the app. Review fix m1 of 2026-12-21 ("항상 앱 안"): a Chrome Remote Desktop device the page
    /// asks for in a new window (a Ctrl+click or middle click in the device list) becomes a new tab in the app
    /// (<see cref="DeviceRequested"/>) — never the default browser; another page of that site opens nowhere (one log line:
    /// its host and kind, at most one every two seconds); any other page goes to the default browser. A device or a page
    /// opens only when the user asked for it, at most one every two seconds (M3) — a page that opens nowhere does not count
    /// (re-review fix of 2026-12-24).
    /// </summary>
    private void OnNewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (_disposed || _closed)
        {
            return;
        }

        var target = WebViewPolicy.NewWindow(e.Uri);
        switch (target.Kind)
        {
            case WebViewNewWindowKind.CrdDevice:
                RequestDeviceTab(target.DeviceUrl!, e.IsUserInitiated);
                break;
            case WebViewNewWindowKind.CrdPage:
                if (TakeTurn(e.Uri, e.IsUserInitiated, "a new window of the Chrome Remote Desktop site", ref _lastCrdPageRefusal, out _) is { } dropped)
                {
                    _logger.LogInformation(
                        "Google Remote session {SessionId}: a new window of the Chrome Remote Desktop site was not opened ({Host}, {Page}; {Dropped} dropped before it)",
                        Id,
                        target.Host,
                        target.Page,
                        dropped);
                }

                break;
            default:
                OpenOutside(e.Uri, e.IsUserInitiated, "a new window");
                break;
        }
    }

    /// <summary>
    /// Review fix m1 of 2026-12-21: a device the page asked for in a new window opens in a new tab in the app — the
    /// workspace opens it (<see cref="DeviceRequested"/>, on the UI thread's next turn: never inside the control's
    /// callback). The log has the short id only.
    /// </summary>
    private void RequestDeviceTab(string deviceUrl, bool isUserInitiated)
    {
        if (TakeTurn(deviceUrl, isUserInitiated, "a device in a new window", ref _lastExternalOpen, out _) is not { } dropped)
        {
            return;
        }

        _logger.LogInformation(
            "Google Remote session {SessionId}: the page asked for device …{ShortId} in a new window; it opens in a new tab in the app ({Dropped} dropped before it)",
            Id,
            GoogleRemoteLink.ShortId(deviceUrl),
            dropped);
        Post(() => RaiseDeviceRequested(deviceUrl));
    }

    /// <summary>
    /// Review fix M3: hands <paramref name="uri"/> to the default browser when <see cref="WebViewPolicy.ExternalOpen"/> says
    /// so. A page that keeps asking cannot flood the default browser, nor the log (<see cref="TakeTurn"/>).
    /// </summary>
    private void OpenOutside(string? uri, bool isUserInitiated, string what)
    {
        if (TakeTurn(uri, isUserInitiated, what, ref _lastExternalOpen, out var target) is not { } dropped)
        {
            return;
        }

        var opened = _launcher.OpenUrl(target!);
        _logger.LogInformation(
            "Google Remote session {SessionId}: {What} ({Host}) was handed to the default browser: {Opened} ({Dropped} dropped before it)",
            Id,
            what,
            WebViewPolicy.HostForLog(target!),
            opened,
            dropped);
    }

    /// <summary>
    /// The M3 rule for whatever a page hands on (<see cref="WebViewPolicy.ExternalOpen"/>: https, asked for by the user, one
    /// every <see cref="WebViewPolicy.ExternalOpenInterval"/> since <paramref name="last"/>): the number of requests dropped
    /// since the last one that went through — then it is this one's turn (<paramref name="target"/>,
    /// <paramref name="last"/> is now) — or null when this one is dropped too. A dropped request is logged with its reason
    /// the first time after one went through; later ones are only counted, and the count is logged with the next one that
    /// goes through (or when the session closes).
    /// </summary>
    private int? TakeTurn(string? uri, bool isUserInitiated, string what, ref DateTimeOffset? last, out Uri? target)
    {
        var now = _time.GetUtcNow();
        var decision = WebViewPolicy.ExternalOpen(uri, isUserInitiated, now, last);
        target = decision.Target;
        if (target is null)
        {
            if (++_droppedExternalOpens == 1)
            {
                _logger.LogInformation(
                    "Google Remote session {SessionId}: {What} was not opened ({Reason}); more of them are only counted",
                    Id,
                    what,
                    decision.Refusal);
            }

            return null;
        }

        last = now;
        var dropped = _droppedExternalOpens;
        _droppedExternalOpens = 0;
        return dropped;
    }

    /// <summary>Ctrl+Alt+← / →: handled (the page never gets it), the release is posted after the key callback returned.</summary>
    private void OnKeyDown(object? sender, WebViewKeyEventArgs e)
    {
        if (_disposed || !WebViewPolicy.IsFocusReleaseKey(e.Key, e.Modifiers))
        {
            return;
        }

        e.Handled = true;
        if (!e.IsRepeat)
        {
            Post(RaiseFocusReleased);
        }
    }

    private void OnGotFocus(object? sender, EventArgs e) => HasFocus = true;

    private void OnLostFocus(object? sender, EventArgs e) => HasFocus = false;

    /// <summary>
    /// The error screen for <paramref name="problem"/>: <paramref name="failure"/> for NavigationFailed,
    /// <paramref name="refusedHost"/> (the host name only) for UnsupportedPage; anything an earlier problem left is gone.
    /// </summary>
    private void Fail(GoogleRemoteProblem problem, WebPageFailure? failure = null, string? refusedHost = null)
    {
        ConnectedAt = null;
        Problem = problem;
        PageFailure = failure;
        RefusedHost = refusedHost;
        SetState(SessionState.Error);
    }

    private void StartTimer(TimeSpan due, AppPage purpose)
    {
        StopTimer();
        var token = new object();
        _timerToken = token;
        _timer = _time.CreateTimer(_ => Post(() => OnTimer(token, purpose)), null, due, Timeout.InfiniteTimeSpan);
    }

    private void StopTimer()
    {
        _timer?.Dispose();
        _timer = null;
        _timerToken = null;
    }

    /// <summary>
    /// about:blank did not arrive in time. Closing: the control is disposed anyway. [연결 끊기] (review fix m2): when its
    /// about:blank is on its way, or the page is gone, the session ended; when the page is still there — it asked whether to
    /// leave and the user stayed, or it holds on — a session that was Connected or LoggingOn goes on as it was (and ends
    /// when the page leaves after all). A session that was still connecting ends instead (re-review m2): the progress
    /// screen hid the page, so nobody could answer it, and going back to Connecting would start the same wait again at the
    /// next [취소] — with no way out but closing the tab.
    /// </summary>
    private void OnTimer(object token, AppPage purpose)
    {
        if (!ReferenceEquals(token, _timerToken) || _disposed)
        {
            return;
        }

        StopTimer();
        _logger.LogDebug("Google Remote session {SessionId}: about:blank did not arrive in time ({Purpose})", Id, purpose);
        if (purpose == AppPage.Close)
        {
            FinishClose();
            return;
        }

        if (State != SessionState.Disconnecting || _closed)
        {
            return;
        }

        var source = _control.Source;
        var onItsWay = _appPageNavigations.Values.Any(request => request.Purpose == AppPage.Disconnect && request.Generation == _generation);
        if (onItsWay || WebViewPolicy.IsBlank(source) || !Uri.TryCreate(source, UriKind.Absolute, out _))
        {
            _appPageAsked = null;
            SetState(SessionState.Disconnected);
            return;
        }

        if (_resumeState is not (SessionState.Connected or SessionState.LoggingOn))
        {
            // The request stays for this open: a page that leaves later still lands on the app's about:blank (and is gone).
            _logger.LogWarning("Google Remote session {SessionId}: the page did not leave for the disconnect while connecting; the session ends", Id);
            SetState(SessionState.Disconnected);
            return;
        }

        _logger.LogWarning("Google Remote session {SessionId}: the page did not leave for the disconnect; the session goes on ({State})", Id, _resumeState);
        ConnectedAt = _resumeConnectedAt;
        SetState(_resumeState);
    }

    /// <summary>Runs <paramref name="action"/> on the UI thread's next turn (at once when the app has no UI thread context).</summary>
    private void Post(Action action)
    {
        if (_uiContext is { } context)
        {
            context.Post(_ => action(), null);
        }
        else
        {
            action();
        }
    }

    private void SetState(SessionState state)
    {
        State = state;
        RaiseStateChanged();
    }

    private void RaiseFocusReleased()
    {
        if (!_disposed)
        {
            Raise(FocusReleased, nameof(FocusReleased));
        }
    }

    private void RaiseStateChanged() => Raise(StateChanged, nameof(StateChanged));

    /// <summary>The device a page asked for (posted): only while the session is open — a closed one hands on nothing.</summary>
    private void RaiseDeviceRequested(string deviceUrl)
    {
        if (_disposed || _closed || DeviceRequested is not { } handler)
        {
            return;
        }

        var args = new InAppDeviceRequestedEventArgs(deviceUrl);
        foreach (var subscriber in handler.GetInvocationList())
        {
            try
            {
                ((EventHandler<InAppDeviceRequestedEventArgs>)subscriber)(this, args);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "A {Event} subscriber of Google Remote session {SessionId} failed", nameof(DeviceRequested), Id);
            }
        }
    }

    /// <summary>Raises an event after the session's own bookkeeping; a failing subscriber is logged and skipped.</summary>
    private void Raise(EventHandler? handler, string name)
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
                _logger.LogError(ex, "A {Event} subscriber of Google Remote session {SessionId} failed", name, Id);
            }
        }
    }

    /// <summary>An about:blank the app asked for: why, and in which open.</summary>
    private readonly record struct AppPageRequest(AppPage Purpose, int Generation);
}
