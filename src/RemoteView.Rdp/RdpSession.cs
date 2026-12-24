using System.Windows.Forms;
using Microsoft.Extensions.Logging;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;
using RemoteView.Rdp.ActiveX;
using RemoteView.Rdp.Settings;

namespace RemoteView.Rdp;

/// <summary>
/// One RDP session: the state machine of docs/ARCHITECTURE.md §5, the commands of <see cref="IRdpSession"/> and its
/// events, over an <see cref="IRdpControl"/> (the ActiveX). Every member must be called on the UI thread that created
/// the session; ActiveX events arrive on that thread too. Commands called from inside an ActiveX event (for example
/// from a StateChanged handler) are queued and run right after the event returns.
/// </summary>
/// <remarks>
/// Events (RDP-HOSTING-GUIDE §4): every step finishes its own work first (state, connection info, the follow-up of a
/// close or a reconnect, the CloseAsync result) and raises the .NET events last, each subscriber in its own try/catch.
/// A subscriber that throws or calls back into the session therefore cannot leave the state machine half done.
/// FocusReleased and MinimizeRequested are posted: their handlers move the focus or minimize the window, which must
/// not happen inside the control's own input handling.
/// </remarks>
internal sealed class RdpSession : IRdpSession, IRdpSessionView, IRdpControlEvents
{
    /// <summary>Delay between the last <see cref="UpdateDisplay"/> and the resize request (RDP-HOSTING-GUIDE §5).</summary>
    public static readonly TimeSpan DisplayDebounce = TimeSpan.FromMilliseconds(300);

    /// <summary>
    /// When the close timeout passes while the control is still connected (no OnConfirmClose or OnDisconnected came),
    /// the session calls Disconnect() and waits this much longer before it releases the ActiveX (RDP-HOSTING-GUIDE §2-5).
    /// </summary>
    public static readonly TimeSpan CloseDisconnectGrace = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Once OnConfirmClose allowed the close, the control drops the connection by itself and OnDisconnected follows.
    /// The session waits this long for the event before it calls Disconnect() itself, and only when the control still
    /// reports a connection then. The close timeout still bounds the whole close (RDP-HOSTING-GUIDE §2-5).
    /// </summary>
    public static readonly TimeSpan ConfirmedCloseGrace = TimeSpan.FromSeconds(2);

    /// <summary>
    /// When Disconnect() fails while the control still reports a connection (it is already ending it by itself), the
    /// session waits this long for OnDisconnected before it ends the connection itself. A close waits until its own
    /// timeout instead (RDP-HOSTING-GUIDE §2-5).
    /// </summary>
    public static readonly TimeSpan DisconnectFailureGrace = TimeSpan.FromSeconds(2);

    /// <summary>Ctrl+Alt+Del as key-down/key-up scan codes (RD-B03).</summary>
    private static readonly int[] CtrlAltDelScanCodes =
    [
        RdpConstants.ScanCodeControl, RdpConstants.ScanCodeAlt, RdpConstants.ScanCodeDelete,
        RdpConstants.ScanCodeDelete, RdpConstants.ScanCodeAlt, RdpConstants.ScanCodeControl,
    ];

    private static readonly bool[] CtrlAltDelKeyUp = [false, false, false, true, true, true];

    private readonly ResolvedConnection _connection;
    private readonly Control _hostControl;
    private readonly IUiDispatcher _dispatcher;
    private readonly Func<IRdpControlEvents, IRdpControl?> _createControl;
    private readonly ICredentialProtector _protector;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    private IRdpControl? _control;
    private bool _controlUnusable;
    private bool _fatalErrorReported;
    private bool _reconnectPending;
    private int _callbackDepth;
    private bool _disposed;

    private TaskCompletionSource? _closeCompletion;
    private ITimer? _closeTimer;
    private bool _closeFinished;
    private bool _closeDisconnectForced;

    /// <summary>A short wait for OnDisconnected while the control ends the connection by itself (see StartDisconnectWait).</summary>
    private ITimer? _disconnectWaitTimer;
    private int _disconnectWaitToken;

    private SessionDisplay? _display;
    private SessionDisplay? _fullScreenDisplay;
    private ITimer? _displayTimer;
    private RdpResizeBehavior _resizeBehavior = RdpResizeBehavior.None;
    private DynamicResizeStep _dynamicResizeStep;
    private RdpDisplayUpdate? _appliedDisplay;
    private bool _resizeReconnectInFlight;

    public RdpSession(
        Guid id,
        ResolvedConnection connection,
        Control hostControl,
        IUiDispatcher dispatcher,
        Func<IRdpControlEvents, IRdpControl?> createControl,
        ICredentialProtector protector,
        TimeProvider timeProvider,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(hostControl);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(createControl);
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        Id = id;
        _connection = connection;
        _hostControl = hostControl;
        _dispatcher = dispatcher;
        _createControl = createControl;
        _protector = protector;
        _time = timeProvider;
        _logger = logger;
    }

    public event EventHandler? StateChanged;

    public event EventHandler? FocusReleased;

    public event EventHandler? FullScreenChanged;

    public event EventHandler? MinimizeRequested;

    public event EventHandler? RemoteSizeChanged;

    /// <summary>UpdateSessionDisplaySettings → Reconnect(w, h) → SmartSizing (RDP-HOSTING-GUIDE §5).</summary>
    private enum DynamicResizeStep
    {
        DisplaySettings,
        Reconnect,
        SmartSizing,
    }

    /// <summary>Events a step raises once its own work is done, in this order.</summary>
    [Flags]
    private enum PendingEvents
    {
        None = 0,
        RemoteSizeChanged = 1,
        FullScreenChanged = 2,
        StateChanged = 4,
    }

    public Guid Id { get; }

    public Guid? ConnectionId => _connection.ConnectionId;

    public string DisplayName => _connection.Name;

    public string Host => _connection.Host;

    public SessionState State { get; private set; } = SessionState.Idle;

    public DisconnectInfo? LastDisconnect { get; private set; }

    public DateTimeOffset? ConnectedAt { get; private set; }

    public (int Width, int Height)? RemoteSize { get; private set; }

    public bool IsFullScreen { get; private set; }

    public Control HostControl => _hostControl;

    /// <summary>The CoClass of the current ActiveX, or null when none exists (diagnostics and tests).</summary>
    internal string? ControlClassName => _control?.ClassName;

    /// <summary>How many ActiveX instances this session has created.</summary>
    internal int ControlGeneration { get; private set; }

    /// <summary>The current ActiveX boundary, or null when none exists (smoke tests read its state and monitor).</summary>
    internal IRdpControl? CurrentControl => _control;

    private bool IsClosing => _closeCompletion is not null;

    /// <summary>A connection attempt or a connection that Disconnect() can end.</summary>
    private bool HasConnection =>
        State is SessionState.Connecting or SessionState.LoggingOn or SessionState.Connected or SessionState.Reconnecting;

    public void Connect()
    {
        VerifyAccess();
        ThrowIfClosed();
        RunOrDefer(ConnectCore);
    }

    public void Disconnect()
    {
        VerifyAccess();
        _reconnectPending = false;
        RunOrDefer(DisconnectCore);
    }

    public void Reconnect()
    {
        VerifyAccess();
        ThrowIfClosed();
        RunOrDefer(ReconnectCore);
    }

    public void SendCtrlAltDel()
    {
        VerifyAccess();
        RunOrDefer(SendCtrlAltDelCore);
    }

    public void SetFullScreen(bool fullScreen)
    {
        VerifyAccess();
        RunOrDefer(() => SetFullScreenCore(fullScreen));
    }

    public void UpdateDisplay(SessionDisplay display)
    {
        VerifyAccess();
        if (_disposed || display.Width <= 0 || display.Height <= 0)
        {
            // Hidden or minimized pane: keep the last size and update once it is visible again.
            return;
        }

        _display = display;
        if (State == SessionState.Connected && _resizeBehavior == RdpResizeBehavior.Dynamic)
        {
            RestartDisplayTimer();
        }
    }

    public void FocusSession()
    {
        VerifyAccess();
        FocusCore();
    }

    public Task CloseAsync(TimeSpan timeout)
    {
        VerifyAccess();
        if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The timeout must not be negative.");
        }

        if (_closeCompletion is not null)
        {
            return _closeCompletion.Task;
        }

        _closeCompletion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _reconnectPending = false;
        if (_disposed)
        {
            _closeCompletion.TrySetResult();
        }
        else
        {
            RunOrDefer(() => BeginClose(timeout));
        }

        return _closeCompletion.Task;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        VerifyAccess();
        _disposed = true;
        _reconnectPending = false;
        DisposeTimer(ref _displayTimer);
        DisposeTimer(ref _closeTimer);
        DisposeTimer(ref _disconnectWaitTimer);
        RunOrDefer(ReleaseAll);
    }

    void IRdpControlEvents.OnConnecting()
    {
        using var scope = EnterCallback();
        _logger.LogDebug("Session {SessionId}: OnConnecting", Id);
        if (State is SessionState.Idle or SessionState.Disconnected or SessionState.Error)
        {
            SetState(SessionState.Connecting);
        }
    }

    void IRdpControlEvents.OnConnected()
    {
        using var scope = EnterCallback();

        // Transport connected; nobody is logged on yet (ARCHITECTURE §5). From here the remote logon screen can show
        // and need input (no NLA, a logon banner, a password change). A resize reconnect or an automatic reconnection
        // raises this event too; they keep their state.
        _logger.LogDebug("Session {SessionId}: OnConnected", Id);
        if (State == SessionState.Connecting)
        {
            SetState(SessionState.LoggingOn);
        }
    }

    void IRdpControlEvents.OnLoginComplete()
    {
        using var scope = EnterCallback();
        _resizeReconnectInFlight = false;
        if (State == SessionState.Connected)
        {
            // A resize Reconnect(w, h) logged on again: apply the pane size reported meanwhile.
            _logger.LogDebug("Session {SessionId}: login complete again (resize reconnect)", Id);
            ScheduleDisplayCatchUp();
            return;
        }

        if (State is not (SessionState.Connecting or SessionState.LoggingOn or SessionState.Reconnecting))
        {
            // Only a connection that is logging on becomes Connected. A late event (the connection is ending, has
            // ended, or never started) changes nothing (review fix, 2026-12-18).
            _logger.LogInformation("Session {SessionId}: login complete ignored while {State}", Id, State);
            return;
        }

        ConnectedAt ??= _time.GetUtcNow();
        _ = ChangeState(SessionState.Connected);

        // Catch up with pane changes made while connecting, logging on or reconnecting.
        ScheduleDisplayCatchUp();
        Raise(StateChanged, nameof(StateChanged));
    }

    void IRdpControlEvents.OnDisconnected(int reason)
    {
        using var scope = EnterCallback();
        var control = _control;
        var extended = control is null ? 0 : TryGet("ExtendedDisconnectReason", control.GetExtendedDisconnectReason, 0);
        var description = control is null ? null : TryGet<string?>("GetErrorDescription", () => control.GetErrorDescription(reason, extended), null);
        var generic = control is null || !DisconnectClassifier.IsNormal(reason)
            ? null
            : TryGet<string?>("GetErrorDescription", () => control.GetErrorDescription(0, 0), null);
        var info = DisconnectClassifier.Create(reason, extended, description, generic);
        _logger.LogInformation(
            "Session {SessionId} disconnected: reason {Reason} (0x{ReasonHex:X}), extended {ExtendedReason}, {Kind}",
            Id,
            info.Reason,
            info.Reason,
            info.ExtendedReason,
            info.Kind);
        HandleDisconnected(info);
    }

    void IRdpControlEvents.OnFatalError(int errorCode)
    {
        using var scope = EnterCallback();
        _logger.LogError("Session {SessionId}: RDP fatal error {ErrorCode}; the next connection uses a new ActiveX", Id, errorCode);
        _controlUnusable = true;
        _fatalErrorReported = true;
        _resizeReconnectInFlight = false;
        StopDisplayTimer();
        LastDisconnect = DisconnectClassifier.FromFatalError(errorCode);
        EndConnection(SessionState.Error);
    }

    void IRdpControlEvents.OnWarning(int warningCode) =>
        _logger.LogWarning("Session {SessionId}: RDP warning {WarningCode}", Id, warningCode);

    void IRdpControlEvents.OnLogonError(int errorCode) =>
        _logger.LogInformation("Session {SessionId}: RDP logon event {LogonCode}", Id, errorCode);

    void IRdpControlEvents.OnAutoReconnecting(int reason, bool networkAvailable, int attempt, int maxAttempts)
    {
        using var scope = EnterCallback();
        _logger.LogInformation(
            "Session {SessionId}: auto-reconnecting after reason {Reason}, attempt {Attempt}/{MaxAttempts}, network {NetworkAvailable}",
            Id,
            reason,
            attempt,
            maxAttempts,
            networkAvailable);
        if (State is SessionState.Connected or SessionState.Reconnecting)
        {
            SetState(SessionState.Reconnecting);
        }
    }

    void IRdpControlEvents.OnAutoReconnected()
    {
        using var scope = EnterCallback();
        _logger.LogInformation("Session {SessionId}: auto-reconnected", Id);
        _resizeReconnectInFlight = false;
        var changed = State == SessionState.Reconnecting && ChangeState(SessionState.Connected);
        ScheduleDisplayCatchUp();
        if (changed)
        {
            Raise(StateChanged, nameof(StateChanged));
        }
    }

    void IRdpControlEvents.OnEnterFullScreenMode()
    {
        using var scope = EnterCallback();
        if (IsFullScreen)
        {
            return;
        }

        IsFullScreen = true;

        // SS-08: with dynamic resolution the remote desktop takes the monitor's size and scale, once this event returned.
        _dispatcher.Post(FitToMonitor);
        Raise(FullScreenChanged, nameof(FullScreenChanged));
    }

    void IRdpControlEvents.OnLeaveFullScreenMode()
    {
        using var scope = EnterCallback();
        var changed = IsFullScreen;
        IsFullScreen = false;
        _fullScreenDisplay = null;

        // Back in the pane: give it focus and fit the remote size to the pane once (RDP-HOSTING-GUIDE §6).
        _dispatcher.Post(() =>
        {
            if (_disposed)
            {
                return;
            }

            _appliedDisplay = null;
            FlushDisplay();
            FocusCore();
        });
        if (changed)
        {
            Raise(FullScreenChanged, nameof(FullScreenChanged));
        }
    }

    /// <summary>Only raised for container-handled full screen, which is off (ContainerHandledFullScreen = 0).</summary>
    void IRdpControlEvents.OnRequestFullScreenChange(bool goFullScreen) =>
        _logger.LogDebug("Session {SessionId}: full screen change requested ({GoFullScreen})", Id, goFullScreen);

    void IRdpControlEvents.OnRequestContainerMinimize()
    {
        using var scope = EnterCallback();
        _logger.LogDebug("Session {SessionId}: minimize requested", Id);
        PostEvent(() => MinimizeRequested, nameof(MinimizeRequested));
    }

    void IRdpControlEvents.OnFocusReleased(int direction)
    {
        using var scope = EnterCallback();
        _logger.LogDebug("Session {SessionId}: focus released ({Direction})", Id, direction);
        PostEvent(() => FocusReleased, nameof(FocusReleased));
    }

    bool IRdpControlEvents.OnConfirmClose()
    {
        using var scope = EnterCallback();

        // Only RequestClose (CloseAsync) triggers this, after the App already confirmed closing with the user: allow it.
        // The control then ends the connection by itself; no Disconnect() here or right after (RDP-HOSTING-GUIDE §2-5).
        _logger.LogInformation("Session {SessionId}: close confirmed", Id);
        if (IsClosing && !_closeFinished && HasConnection)
        {
            BeginConfirmedClose();
        }

        return true;
    }

    void IRdpControlEvents.OnRemoteDesktopSizeChange(int width, int height)
    {
        using var scope = EnterCallback();
        if (_resizeReconnectInFlight && State == SessionState.Connected)
        {
            // The resize reconnect took effect.
            _resizeReconnectInFlight = false;
            ScheduleDisplayCatchUp();
        }

        if (RemoteSize == (width, height))
        {
            return;
        }

        RemoteSize = (width, height);
        Raise(RemoteSizeChanged, nameof(RemoteSizeChanged));
    }

    void IRdpControlEvents.OnAuthenticationWarning(bool displayed) =>
        _logger.LogInformation("Session {SessionId}: server authentication warning {Shown}", Id, displayed ? "shown" : "dismissed");

    void IRdpControlEvents.OnNetworkStatusChanged(uint qualityLevel, int bandwidth, int roundTripTime) =>
        _logger.LogDebug(
            "Session {SessionId}: network quality {Quality}, bandwidth {Bandwidth} kbps, RTT {RoundTripTime} ms",
            Id,
            qualityLevel,
            bandwidth,
            roundTripTime);

    private void ConnectCore()
    {
        if (_disposed || IsClosing || HasConnection || State == SessionState.Disconnecting)
        {
            return;
        }

        _reconnectPending = false;
        _fatalErrorReported = false;
        StopDisplayTimer();
        LastDisconnect = null;

        var reused = _control is not null && !_controlUnusable;
        if (!EnsureControl())
        {
            FailLocally(DisconnectKind.Fatal);
            return;
        }

        SetState(SessionState.Connecting);
        if (_disposed || State != SessionState.Connecting || StartConnection())
        {
            // Started, or a StateChanged subscriber already disconnected, closed or disposed the session.
            return;
        }

        if (reused && !_disposed && State == SessionState.Connecting)
        {
            // A reused control refused the new connection: retry once with a fresh ActiveX.
            _logger.LogWarning("Session {SessionId}: retrying with a new ActiveX instance", Id);
            _controlUnusable = true;
            if (EnsureControl() && StartConnection())
            {
                return;
            }
        }

        if (State == SessionState.Connecting)
        {
            FailLocally(DisconnectKind.Unknown);
        }
    }

    /// <summary>Maps, applies and calls Connect() on the current control. False when it could not start.</summary>
    private bool StartConnection()
    {
        var control = _control!;
        var display = CurrentDisplay();
        var plan = RdpSettingsMapper.Map(_connection, display, _protector);
        var (desktopScale, _) = RdpDisplayMath.ScaleFactors(display.ScalePercent);

        // The property names must not look like secrets: the log masker (Infrastructure Logging) would hide the value.
        _logger.LogInformation(
            "Session {SessionId}: connecting to {Host}:{Port} ({ClassName}), {Width}x{Height} at {Scale}%, {ColorDepth} bpp, resize {Resize}, credentials {CredentialMode} (password {CredentialSource})",
            Id,
            plan.Server,
            plan.Port,
            control.ClassName,
            plan.DesktopWidth,
            plan.DesktopHeight,
            desktopScale,
            plan.ColorDepth,
            plan.ResizeBehavior,
            _connection.Credentials.Mode,
            plan.PasswordSource);
        if (plan.PasswordSource == RdpPasswordSource.DecryptionFailed)
        {
            _logger.LogWarning(
                "Session {SessionId}: the stored password could not be decrypted (another Windows user or PC); Windows will ask for credentials",
                Id);
        }

        _resizeBehavior = plan.ResizeBehavior;
        _dynamicResizeStep = DynamicResizeStep.DisplaySettings;
        _resizeReconnectInFlight = false;
        _appliedDisplay = plan.ResizeBehavior == RdpResizeBehavior.Dynamic && display.Width > 0 && display.Height > 0
            ? RdpDisplayMath.ToDisplayUpdate(display)
            : null;

        var applied = TryGet("Apply", () => control.Apply(plan), false);
        _ = plan.Password?.Take();
        _ = plan.Gateway?.Password?.Take();
        if (!applied)
        {
            return false;
        }

        // The first Connect() in a process blocks the UI thread for about a second while mstscax initializes
        // (0.8–2 s measured on 2026-12-18); later connections return in about 35 ms.
        return TryCall("Connect", control.Connect);
    }

    private void DisconnectCore()
    {
        if (_disposed || _control is not { } control || !HasConnection)
        {
            return;
        }

        StopDisplayTimer();

        // Disconnect first and announce Disconnecting after it, so no subscriber gets in between (RDP-HOSTING-GUIDE §4).
        var changed = ChangeState(SessionState.Disconnecting);
        if (!TryCall("Disconnect", control.Disconnect) && State == SessionState.Disconnecting)
        {
            var connection = ReadConnectionState(control);
            if (connection is null or RdpConnectionState.NotConnected)
            {
                // Disconnect fails when the control is not connected (Learn, IMsTscAx::Disconnect; E_FAIL before
                // Connect(), 2026-12-18): no OnDisconnected will follow.
                _logger.LogInformation(
                    "Session {SessionId}: the control has no connection (Connected {ConnectionState}); ending without OnDisconnected",
                    Id,
                    Describe(connection));
                HandleDisconnected(DisconnectClassifier.Create(DisconnectClassifier.ReasonLocal, 0, null, null));
                return;
            }

            // It also fails while the control is already ending the connection by itself (E_FAIL after OnConfirmClose
            // on a real server, 2026-12-19). Its OnDisconnected carries the real reason: stay Disconnecting and wait —
            // until the close timeout when closing, otherwise for DisconnectFailureGrace.
            _logger.LogInformation(
                "Session {SessionId}: Disconnect() failed but the control still reports {ConnectionState}; waiting for OnDisconnected",
                Id,
                Describe(connection));
            if (!IsClosing)
            {
                StartDisconnectWait(DisconnectFailureGrace, EndAfterFailedDisconnect);
            }
        }

        // OnDisconnected can arrive inside Disconnect(); then the session has already moved on and said so.
        if (changed && State == SessionState.Disconnecting)
        {
            Raise(StateChanged, nameof(StateChanged));
        }
    }

    /// <summary>
    /// OnConfirmClose allowed the close. RequestClose sent the server a Shutdown Request PDU; with a logged-on user the
    /// server denies it, the control asks the container (OnConfirmClose), and once allowed the control itself sends the
    /// MCS Disconnect Provider Ultimatum PDU and drops the connection. OnDisconnected follows. A Disconnect() of the
    /// session's own now fails with E_FAIL (real server, 2026-12-19): handled as "already disconnected" it released the
    /// ActiveX before the event, losing the reason. So the session only waits, and calls Disconnect() when no event came
    /// within <see cref="ConfirmedCloseGrace"/> (<see cref="DisconnectAfterConfirmedClose"/>). Runs inside the event; it
    /// makes no ActiveX call.
    /// </summary>
    /// <remarks>
    /// Sources (checked 2026-12-19): Microsoft Learn under https://learn.microsoft.com/windows/win32/termserv/ —
    /// imsrdpclient-requestclose (controlCloseWaitForEvents: wait for OnDisconnected or OnConfirmClose; OnConfirmClose
    /// fires when the user is logged on), imstscaxevents-onconfirmclose (VARIANT_TRUE: the user wants to close the
    /// connection), controlclosestatus; [MS-RDPBCGR] 1.3.1.4.1 "User-Initiated on Client" and 3.2.5.4.2 "Processing
    /// Shutdown Request Denied PDU" (after the denial, if the user chooses to disconnect, the client sends the MCS
    /// Disconnect Provider Ultimatum PDU and drops the connection).
    /// </remarks>
    private void BeginConfirmedClose()
    {
        StopDisplayTimer();
        _logger.LogInformation(
            "Session {SessionId}: the control ends the connection by itself; waiting for OnDisconnected (Disconnect() only if it has not come within {GraceMilliseconds} ms)",
            Id,
            (int)ConfirmedCloseGrace.TotalMilliseconds);
        StartDisconnectWait(ConfirmedCloseGrace, DisconnectAfterConfirmedClose);
        SetState(SessionState.Disconnecting);
    }

    /// <summary>
    /// <see cref="ConfirmedCloseGrace"/> passed after OnConfirmClose without OnDisconnected. If the control still reports a
    /// connection, the disconnection may not have started: ask for it. Either way the close now ends with OnDisconnected
    /// or at the close timeout; a failed Disconnect() ends nothing (the control may be ending the connection already).
    /// </summary>
    private void DisconnectAfterConfirmedClose()
    {
        if (!IsClosing || _closeFinished || _closeDisconnectForced || State != SessionState.Disconnecting || _control is not { } control)
        {
            return;
        }

        var connection = ReadConnectionState(control);
        if (connection == RdpConnectionState.NotConnected)
        {
            _logger.LogInformation(
                "Session {SessionId}: no OnDisconnected {GraceMilliseconds} ms after the close was confirmed, but the control already dropped the connection; waiting for the event until the close timeout",
                Id,
                (int)ConfirmedCloseGrace.TotalMilliseconds);
            return;
        }

        _logger.LogWarning(
            "Session {SessionId}: no OnDisconnected {GraceMilliseconds} ms after the close was confirmed and the control still reports {ConnectionState}; calling Disconnect()",
            Id,
            (int)ConfirmedCloseGrace.TotalMilliseconds,
            Describe(connection));
        TryCall("Disconnect", control.Disconnect);
    }

    /// <summary>
    /// <see cref="DisconnectFailureGrace"/> passed after a Disconnect() that failed while the control still reported a
    /// connection, and no OnDisconnected came: end the connection here, as for a control without a connection. During a
    /// close its timeout decides instead.
    /// </summary>
    private void EndAfterFailedDisconnect()
    {
        if (IsClosing || State != SessionState.Disconnecting)
        {
            return;
        }

        _logger.LogWarning(
            "Session {SessionId}: no OnDisconnected {GraceMilliseconds} ms after Disconnect() failed; ending the connection without it",
            Id,
            (int)DisconnectFailureGrace.TotalMilliseconds);
        HandleDisconnected(DisconnectClassifier.Create(DisconnectClassifier.ReasonLocal, 0, null, null));
    }

    private void ReconnectCore()
    {
        if (_disposed || IsClosing)
        {
            return;
        }

        switch (State)
        {
            case SessionState.Idle or SessionState.Disconnected or SessionState.Error:
                ConnectCore();
                break;
            case SessionState.Disconnecting:
                _reconnectPending = true;
                break;
            default:
                // Connecting, logging on or connected: disconnect first; OnDisconnected starts the new connection.
                _reconnectPending = true;
                DisconnectCore();
                break;
        }
    }

    private void SendCtrlAltDelCore()
    {
        // Logged on, or at the remote logon screen (a logon banner can ask for Ctrl+Alt+Del; so can a password change).
        if (_disposed || _control is not { } control || State is not (SessionState.Connected or SessionState.LoggingOn))
        {
            return;
        }

        // SendKeys delivers to the focused control (M0 V10: delivery needs a real server to confirm).
        TryCall("Focus", control.Focus);
        TryCall("NonScriptable.SendKeys", () => control.SendKeys(CtrlAltDelScanCodes, CtrlAltDelKeyUp));
    }

    private void SetFullScreenCore(bool fullScreen)
    {
        if (_disposed || _control is not { } control || State != SessionState.Connected || IsFullScreen == fullScreen)
        {
            return;
        }

        // IsFullScreen follows OnEnterFullScreenMode / OnLeaveFullScreenMode.
        TryCall("FullScreen", () => control.SetFullScreen(fullScreen));
    }

    private void FocusCore()
    {
        if (_disposed || _control is not { } control)
        {
            return;
        }

        TryCall("Focus", control.Focus);
    }

    private void HandleDisconnected(DisconnectInfo info)
    {
        _resizeReconnectInFlight = false;
        StopDisplayTimer();
        if (!_fatalErrorReported)
        {
            LastDisconnect = info;
        }

        EndConnection(_fatalErrorReported || !DisconnectClassifier.IsNormal(info.Reason) ? SessionState.Error : SessionState.Disconnected);
    }

    /// <summary>
    /// Disconnected or Error: forgets the connection, finishes a pending close or starts a pending reconnect, and only
    /// then raises the events (a throwing or re-entrant subscriber cannot stop either).
    /// </summary>
    private void EndConnection(SessionState state)
    {
        StopDisconnectWait();
        var events = ClearConnectionInfo();
        if (ChangeState(state))
        {
            events |= PendingEvents.StateChanged;
        }

        AfterTerminalState();
        RaiseEvents(events);
    }

    /// <summary>After Disconnected or Error: finish a pending close, or start a pending reconnect.</summary>
    private void AfterTerminalState()
    {
        if (IsClosing)
        {
            // Never release the ActiveX inside its own event: post it.
            _dispatcher.Post(FinishClose);
            return;
        }

        if (_reconnectPending)
        {
            _reconnectPending = false;
            _dispatcher.Post(ConnectCore);
        }
    }

    private void FailLocally(DisconnectKind kind)
    {
        LastDisconnect = DisconnectClassifier.FromLocalFailure(kind);
        EndConnection(SessionState.Error);
    }

    private bool EnsureControl()
    {
        if (_control is not null && !_controlUnusable)
        {
            return true;
        }

        ReleaseControl();
        _controlUnusable = false;
        try
        {
            _control = _createControl(this);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogError(ex, "Session {SessionId}: creating the RDP ActiveX failed", Id);
            _control = null;
        }

        if (_control is null)
        {
            return false;
        }

        ControlGeneration++;
        return true;
    }

    private SessionDisplay CurrentDisplay()
    {
        if (_display is { } display)
        {
            return display;
        }

        // No UpdateDisplay yet: use the host panel once it is placed and laid out. Otherwise (0, 0) makes the mapper
        // use the configured size, and UpdateDisplay fits it to the pane after login.
        var scale = _hostControl.DeviceDpi > 0 ? (int)Math.Round(_hostControl.DeviceDpi * 100.0 / 96.0) : 100;
        return _hostControl.Parent is not null && _hostControl.IsHandleCreated
            ? new SessionDisplay(_hostControl.ClientSize.Width, _hostControl.ClientSize.Height, scale)
            : new SessionDisplay(0, 0, scale);
    }

    /// <summary>The size the remote desktop should have: the monitor's while full screen, otherwise the pane's.</summary>
    private SessionDisplay? TargetDisplay() => IsFullScreen && _fullScreenDisplay is { } monitor ? monitor : _display;

    private void RestartDisplayTimer()
    {
        _displayTimer ??= _time.CreateTimer(
            static state => ((RdpSession)state!).PostFromTimer(((RdpSession)state!).FlushDisplay),
            this,
            Timeout.InfiniteTimeSpan,
            Timeout.InfiniteTimeSpan);
        _displayTimer.Change(DisplayDebounce, Timeout.InfiniteTimeSpan);
    }

    private void StopDisplayTimer() => _displayTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

    /// <summary>
    /// Runs <paramref name="elapsed"/> on the UI thread after <paramref name="delay"/>, unless the wait is stopped first:
    /// the connection ended (OnDisconnected, OnFatalError), the close finished or timed out, another wait started, or
    /// the session was disposed. A callback the timer had already queued is dropped too.
    /// </summary>
    private void StartDisconnectWait(TimeSpan delay, Action elapsed)
    {
        StopDisconnectWait();
        var token = _disconnectWaitToken;
        _disconnectWaitTimer = _time.CreateTimer(_ => PostFromTimer(Run), null, delay, Timeout.InfiniteTimeSpan);

        void Run()
        {
            if (_disposed || token != _disconnectWaitToken)
            {
                return;
            }

            StopDisconnectWait();
            elapsed();
        }
    }

    private void StopDisconnectWait()
    {
        _disconnectWaitToken++;
        DisposeTimer(ref _disconnectWaitTimer);
    }

    /// <summary>After login or a reconnect: apply the latest target size if it differs (debounced).</summary>
    private void ScheduleDisplayCatchUp()
    {
        if (State == SessionState.Connected && _resizeBehavior == RdpResizeBehavior.Dynamic && TargetDisplay() is not null)
        {
            RestartDisplayTimer();
        }
    }

    /// <summary>
    /// Full screen with dynamic resolution (SS-08): the remote desktop takes the size and scale of the monitor the
    /// session is on (RDP-HOSTING-GUIDE §6). Pane sizes reported meanwhile wait until full screen ends. Before login
    /// (Ctrl+Alt+Break on the logon screen) the size is kept and applied by the catch-up after login.
    /// </summary>
    private void FitToMonitor()
    {
        if (_disposed || !IsFullScreen || _control is not { } control || _resizeBehavior != RdpResizeBehavior.Dynamic)
        {
            return;
        }

        _fullScreenDisplay = TryGet<SessionDisplay?>("MonitorDisplay", () => control.GetMonitorDisplay(), null);
        if (_fullScreenDisplay is not { } monitor)
        {
            _logger.LogWarning("Session {SessionId}: the monitor is unknown; the remote desktop keeps its size in full screen", Id);
            return;
        }

        _logger.LogInformation(
            "Session {SessionId}: full screen on a {Width}x{Height} monitor at {Scale}%",
            Id,
            monitor.Width,
            monitor.Height,
            monitor.ScalePercent);
        StopDisplayTimer();
        FlushDisplay();
    }

    /// <summary>Applies the target size: UpdateSessionDisplaySettings → Reconnect(w, h) → SmartSizing.</summary>
    private void FlushDisplay()
    {
        if (_disposed || _control is not { } control || State != SessionState.Connected
            || _resizeBehavior != RdpResizeBehavior.Dynamic || TargetDisplay() is not { } display)
        {
            return;
        }

        if (_resizeReconnectInFlight)
        {
            // The reconnect's end (login, auto-reconnected or the new remote size) schedules the next attempt.
            return;
        }

        var update = RdpDisplayMath.ToDisplayUpdate(display);
        if (update == _appliedDisplay)
        {
            return;
        }

        if (_dynamicResizeStep == DynamicResizeStep.DisplaySettings)
        {
            if (TryCall("UpdateSessionDisplaySettings", () => control.UpdateSessionDisplaySettings(update)))
            {
                _appliedDisplay = update;
                _logger.LogDebug(
                    "Session {SessionId}: display {Width}x{Height} at {Scale}%",
                    Id,
                    update.DesktopWidth,
                    update.DesktopHeight,
                    update.DesktopScaleFactor);
                return;
            }

            _logger.LogWarning("Session {SessionId}: dynamic resolution failed; falling back to Reconnect(w, h)", Id);
            _dynamicResizeStep = DynamicResizeStep.Reconnect;
        }

        if (_dynamicResizeStep == DynamicResizeStep.Reconnect)
        {
            var started = false;
            if (TryCall("Reconnect", () => started = control.Reconnect(update.DesktopWidth, update.DesktopHeight)) && started)
            {
                _appliedDisplay = update;
                _resizeReconnectInFlight = true;
                return;
            }

            _logger.LogWarning("Session {SessionId}: Reconnect(w, h) was not possible; falling back to smart sizing", Id);
            _dynamicResizeStep = DynamicResizeStep.SmartSizing;
        }

        // The control now scales the remote image to the pane by itself.
        TryCall("AdvancedSettings9.SmartSizing", () => control.SetSmartSizing(true));
        _resizeBehavior = RdpResizeBehavior.SmartSizing;
    }

    private void BeginClose(TimeSpan timeout)
    {
        if (_closeFinished)
        {
            return;
        }

        StopDisplayTimer();
        if (_control is not { } control || State is SessionState.Idle or SessionState.Disconnected or SessionState.Error)
        {
            FinishClose();
            return;
        }

        if (timeout != Timeout.InfiniteTimeSpan)
        {
            _closeTimer = _time.CreateTimer(
                static state => ((RdpSession)state!).PostFromTimer(((RdpSession)state!).OnCloseTimeout),
                this,
                timeout,
                Timeout.InfiniteTimeSpan);
        }

        if (State == SessionState.Disconnecting)
        {
            return;
        }

        // IMsTscAx.Connected is logged for the real-server record (RDP-HOSTING-GUIDE §2-5).
        var connection = ReadConnectionState(control);
        var status = TryGet("RequestClose", control.RequestClose, RdpCloseStatus.CanProceed);
        _logger.LogInformation(
            "Session {SessionId}: closing, RequestClose returned {Status} while {State} (Connected {ConnectionState})",
            Id,
            status,
            State,
            Describe(connection));
        if (status == RdpCloseStatus.CanProceed || State != SessionState.Connected)
        {
            // controlCloseCanProceed, or nobody is logged on yet (Connecting, LoggingOn) or the connection is being
            // re-established: OnConfirmClose only fires for a logged-on user (RequestClose remarks; while connecting it
            // returns controlCloseWaitForEvents and nothing follows). Does nothing when an OnConfirmClose raised inside
            // RequestClose already left the control to end the connection (Disconnecting).
            DisconnectCore();
        }

        // Otherwise (controlCloseWaitForEvents, logged on) OnConfirmClose or OnDisconnected follows (Learn,
        // ControlCloseStatus). After OnConfirmClose the control ends the connection by itself (BeginConfirmedClose).
    }

    private void OnCloseTimeout()
    {
        if (_closeFinished)
        {
            return;
        }

        // From here the close timeout decides (no Disconnect() from the shorter wait after OnConfirmClose).
        StopDisconnectWait();
        if (!_closeDisconnectForced && _control is { } control && IsStillConnected(control))
        {
            // No OnDisconnected came (nor OnConfirmClose, or the control did not end the connection after it), and the
            // ActiveX still holds the connection: releasing it now would tear a live connection down. Disconnect first and
            // give OnDisconnected a short moment (RDP-HOSTING-GUIDE §2-5). If that Disconnect() fails while the control
            // still reports a connection, the grace period still runs.
            _closeDisconnectForced = true;
            _logger.LogWarning(
                "Session {SessionId}: the close timed out while {State} and the control is still connected; disconnecting, then releasing it within {GraceMilliseconds} ms",
                Id,
                State,
                (int)CloseDisconnectGrace.TotalMilliseconds);
            _closeTimer?.Change(CloseDisconnectGrace, Timeout.InfiniteTimeSpan);
            ForceDisconnect(control);
            return;
        }

        _logger.LogWarning("Session {SessionId}: no OnDisconnected before the close timeout; releasing the ActiveX anyway", Id);
        FinishClose();
    }

    /// <summary>
    /// IMsTscAx.Connected is not 0 (connected or still connecting). When it cannot be read, a session that has not
    /// called Disconnect() yet counts as connected.
    /// </summary>
    private bool IsStillConnected(IRdpControl control) =>
        ReadConnectionState(control) is { } state ? state != RdpConnectionState.NotConnected : HasConnection;

    /// <summary>
    /// IMsTscAx.Connected: 0 not connected, 1 connected, 2 connecting (Learn, IMsTscAx::Connected). Null when it cannot
    /// be read (the failure is logged).
    /// </summary>
    private RdpConnectionState? ReadConnectionState(IRdpControl control) =>
        TryGet<RdpConnectionState?>("Connected", () => control.GetConnectionState(), null);

    /// <summary>The close timed out: Disconnect() now (again, if the first one did not end the connection).</summary>
    private void ForceDisconnect(IRdpControl control)
    {
        if (HasConnection)
        {
            // Disconnecting from here on. When Disconnect() fails and the control reports no connection, the connection
            // ends right away and the close finishes; when it still reports one, the grace period runs.
            DisconnectCore();
            return;
        }

        if (!TryCall("Disconnect", control.Disconnect) && !IsStillConnected(control))
        {
            // E_FAIL and the control has no connection after all, so no OnDisconnected will follow.
            FinishClose();
        }

        // Otherwise OnDisconnected or the end of the grace period finishes the close.
    }

    private void FinishClose()
    {
        if (_closeFinished)
        {
            return;
        }

        _closeFinished = true;
        DisposeTimer(ref _closeTimer);
        StopDisconnectWait();
        StopDisplayTimer();
        ReleaseControl();
        var events = PendingEvents.None;
        if (State is not (SessionState.Idle or SessionState.Disconnected or SessionState.Error))
        {
            LastDisconnect ??= DisconnectClassifier.Create(DisconnectClassifier.ReasonLocal, 0, null, null);
            events = ClearConnectionInfo();
            if (ChangeState(SessionState.Disconnected))
            {
                events |= PendingEvents.StateChanged;
            }
        }

        // The close is done before anyone hears about it: a subscriber that throws cannot keep CloseAsync waiting.
        _closeCompletion?.TrySetResult();
        RaiseEvents(events);
    }

    private void ReleaseAll()
    {
        if (_control is { } control && HasConnection)
        {
            _logger.LogWarning("Session {SessionId}: disposed while {State}; disconnecting without waiting (call CloseAsync first)", Id, State);
            TryCall("Disconnect", control.Disconnect);
        }

        ReleaseControl();
        _hostControl.Dispose();
        _closeFinished = true;
        _closeCompletion?.TrySetResult();
    }

    private void ReleaseControl()
    {
        var control = _control;
        _control = null;
        if (control is null)
        {
            return;
        }

        try
        {
            control.Dispose();
        }
        catch (Exception ex) when (ComErrors.IsComFailure(ex) || ex is InvalidOperationException)
        {
            _logger.LogWarning("Session {SessionId}: releasing the ActiveX failed: {ExceptionType} HRESULT 0x{HResult:X8}", Id, ex.GetType().Name, ex.HResult);
        }
    }

    /// <summary>Changes the state without raising StateChanged. True when it changed (the caller raises it when done).</summary>
    private bool ChangeState(SessionState state)
    {
        if (State == state)
        {
            return false;
        }

        var previous = State;
        State = state;
        _logger.LogInformation("Session {SessionId}: {PreviousState} -> {State}", Id, previous, state);
        return true;
    }

    /// <summary>Changes the state and raises StateChanged at once (for steps with nothing left to do afterwards).</summary>
    private void SetState(SessionState state)
    {
        if (ChangeState(state))
        {
            Raise(StateChanged, nameof(StateChanged));
        }
    }

    /// <summary>Forgets the ended connection (time, remote size, full screen). Returns the events to raise.</summary>
    private PendingEvents ClearConnectionInfo()
    {
        var events = PendingEvents.None;
        ConnectedAt = null;
        _fullScreenDisplay = null;
        if (RemoteSize is not null)
        {
            RemoteSize = null;
            events |= PendingEvents.RemoteSizeChanged;
        }

        if (IsFullScreen)
        {
            IsFullScreen = false;
            events |= PendingEvents.FullScreenChanged;
        }

        return events;
    }

    private void RaiseEvents(PendingEvents events)
    {
        if ((events & PendingEvents.RemoteSizeChanged) != 0)
        {
            Raise(RemoteSizeChanged, nameof(RemoteSizeChanged));
        }

        if ((events & PendingEvents.FullScreenChanged) != 0)
        {
            Raise(FullScreenChanged, nameof(FullScreenChanged));
        }

        if ((events & PendingEvents.StateChanged) != 0)
        {
            Raise(StateChanged, nameof(StateChanged));
        }
    }

    /// <summary>
    /// Calls each subscriber in turn. One that throws is logged and skipped: it must not stop the others, the state
    /// machine or the caller (and never reaches the ActiveX).
    /// </summary>
    private void Raise(EventHandler? handler, string eventName)
    {
        if (handler is null)
        {
            return;
        }

        foreach (var subscriber in Delegate.EnumerateInvocationList(handler))
        {
            try
            {
                subscriber(this, EventArgs.Empty);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogError(ex, "Session {SessionId}: a {EventName} subscriber failed", Id, eventName);
            }
        }
    }

    /// <summary>Raises an event once the current ActiveX callback has returned (posted; skipped once disposed).</summary>
    private void PostEvent(Func<EventHandler?> handler, string eventName) =>
        _dispatcher.Post(() =>
        {
            if (!_disposed)
            {
                Raise(handler(), eventName);
            }
        });

    private bool TryCall(string member, Action call)
    {
        try
        {
            call();
            return true;
        }
        catch (Exception ex) when (ComErrors.IsComFailure(ex))
        {
            _logger.LogWarning(
                "Session {SessionId}: RDP call {Member} failed: {ExceptionType} HRESULT 0x{HResult:X8}",
                Id,
                member,
                ex.GetType().Name,
                ex.HResult);
            return false;
        }
    }

    private T TryGet<T>(string member, Func<T> get, T fallback)
    {
        var value = fallback;
        return TryCall(member, () => value = get()) ? value : fallback;
    }

    private void RunOrDefer(Action action)
    {
        if (_callbackDepth > 0)
        {
            _dispatcher.Post(action);
        }
        else
        {
            action();
        }
    }

    private void PostFromTimer(Action action)
    {
        try
        {
            _dispatcher.Post(action);
        }
        catch (InvalidOperationException)
        {
            // The UI thread is gone (shutdown); nothing left to update.
        }
    }

    private CallbackScope EnterCallback()
    {
        _callbackDepth++;
        return new CallbackScope(this);
    }

    private void VerifyAccess()
    {
        if (!_dispatcher.CheckAccess())
        {
            throw new InvalidOperationException("RDP session members must be called on the UI thread that created the session.");
        }
    }

    private void ThrowIfClosed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsClosing)
        {
            throw new InvalidOperationException("The session was closed.");
        }
    }

    private static void DisposeTimer(ref ITimer? timer)
    {
        timer?.Dispose();
        timer = null;
    }

    /// <summary>IMsTscAx.Connected for the log ("unknown" when it could not be read).</summary>
    private static string Describe(RdpConnectionState? state) => state?.ToString() ?? "unknown";

    /// <summary>Marks code that runs inside an ActiveX event, so commands issued from handlers are queued.</summary>
    private readonly struct CallbackScope(RdpSession session) : IDisposable
    {
        public void Dispose() => session._callbackDepth--;
    }
}
