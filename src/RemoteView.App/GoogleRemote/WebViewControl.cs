using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using RemoteView.App.Sessions;

namespace RemoteView.App.GoogleRemote;

/// <summary>
/// The real web control of an in-app session (<see cref="IWebViewControl"/> over the WPF WebView2, GR.md §5.7). It turns
/// the WebView2 events into the boundary's own arguments and back: only public WebView2 API, no reflection (the WPF control
/// keeps its CoreWebView2Controller to itself, so keys come from WPF PreviewKeyDown — the control raises it from
/// AcceleratorKeyPressed and hands Handled back — and focus from WPF GotFocus/LostFocus). Permission answers are never
/// saved in the profile. Made only for an in-app session: the first one loads Microsoft.Web.WebView2.*. UI thread only.
/// <list type="bullet">
/// <item>The browser starts in the app's start window (<see cref="WebViewStartWindow"/>, review fix M1·M2), moved first
/// over the window the session is shown in (re-review m3: that monitor's scale), then the WPF control moves into its
/// <see cref="WebViewFrame"/> — the element the session view hosts — and stays the same control for good (moving
/// reparents its window, never recreates it).</item>
/// <item>Disposing lets go of every event one by one (a closed browser throws on that) and always disposes the WPF control
/// and tells the environment (review fix M4); while the browser is still being made it waits for that first, so no
/// browser is left behind (review fix m3).</item>
/// </list>
/// </summary>
internal sealed class WebViewControl : IWebViewControl
{
    private readonly WebViewElement _view;
    private readonly WebViewFrame _frame = new();
    private readonly WebViewEnvironmentProvider _environment;
    private readonly Guid _sessionId;
    private readonly ILogger _logger;
    private CoreWebView2? _core;

    /// <summary>The window the browser was started in (the app's start window): the WPF WebView2 shuts its browser down when it closes.</summary>
    private Window? _startWindow;

    /// <summary>The start of the browser (<see cref="InitializeAsync"/>), once it was asked for.</summary>
    private Task? _starting;

    /// <summary><c>EnsureCoreWebView2Async</c> runs (the WPF control is making its browser): disposing waits for it (m3).</summary>
    private bool _creating;

    /// <summary>The handler of external app launches is on (not every WebView2 runtime has the event).</summary>
    private bool _externalSchemesHandled;

    private bool _disposed;
    private bool _viewDisposed;

#if DEBUG
    /// <summary>DevTools are on (Debug-only switch): F12 in the page opens them.</summary>
    private bool _devTools;
#endif

    public WebViewControl(WebViewEnvironmentProvider environment, Guid sessionId, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(logger);
        _environment = environment;
        _sessionId = sessionId;
        _logger = logger;
        _view = new WebViewElement(sessionId, logger);
        _view.PreviewKeyDown += OnPreviewKeyDown;
        _view.GotFocus += OnGotFocus;
        _view.LostFocus += OnLostFocus;
        environment.ControlCreated();
        logger.LogInformation("WebView2 control created for session {SessionId}", sessionId);
    }

    public event EventHandler<WebViewNavigationStartingEventArgs>? NavigationStarting;

    public event EventHandler? SourceChanged;

    public event EventHandler<WebViewNavigationCompletedEventArgs>? NavigationCompleted;

    public event EventHandler<WebViewProcessFailedEventArgs>? ProcessFailed;

    public event EventHandler<WebViewPermissionRequestedEventArgs>? PermissionRequested;

    public event EventHandler<WebViewNewWindowRequestedEventArgs>? NewWindowRequested;

    public event EventHandler<WebViewKeyEventArgs>? KeyDown;

    public event EventHandler? GotFocus;

    public event EventHandler? LostFocus;

    public event EventHandler? Lost;

    public FrameworkElement Element => _frame;

    public string? Source
    {
        get
        {
            try
            {
                return _core?.Source;
            }
            catch (Exception ex) when (ex is InvalidOperationException or COMException)
            {
                return null;
            }
        }
    }

    /// <summary>Starts the browser once: a call while it starts (or after it started) gets the same start; a failed one starts again.</summary>
    public Task InitializeAsync(WebViewOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (_starting is { IsFaulted: false, IsCanceled: false } running)
        {
            return running;
        }

        return _starting = StartAsync(options);
    }

    public void Navigate(string url)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var core = _core ?? throw new InvalidOperationException("The in-app browser is not ready.");
        core.Navigate(url);
    }

    public void Focus()
    {
        if (!_disposed)
        {
            _view.Focus();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var core = _core;
        var startWindow = _startWindow;
        _core = null;
        _startWindow = null;
        List<Action> detach = [];
        if (startWindow is not null)
        {
            detach.Add(() => startWindow.Closed -= OnStartWindowClosed);
        }

        if (core is not null)
        {
            detach.AddRange(
            [
                () => core.NavigationStarting -= OnNavigationStarting,
                () => core.SourceChanged -= OnSourceChanged,
                () => core.NavigationCompleted -= OnNavigationCompleted,
                () => core.ProcessFailed -= OnProcessFailed,
                () => core.PermissionRequested -= OnPermissionRequested,
                () => core.NewWindowRequested -= OnNewWindowRequested,
                () => core.WindowCloseRequested -= OnWindowCloseRequested,
            ]);
            if (_externalSchemesHandled)
            {
                detach.Add(() => core.LaunchingExternalUriScheme -= OnLaunchingExternalUriScheme);
            }
        }

        detach.AddRange(
        [
            () => _view.PreviewKeyDown -= OnPreviewKeyDown,
            () => _view.GotFocus -= OnGotFocus,
            () => _view.LostFocus -= OnLostFocus,
        ]);
        Teardown(
            detach,
            () =>
            {
                if (_creating)
                {
                    // m3: the WPF control is still making its browser; disposing it now would leave that browser behind
                    // (holding the user data folder). StartAsync disposes it as soon as the browser is made.
                    _logger.LogInformation("Session {SessionId}: the in-app browser is still starting; its control is disposed once it started", _sessionId);
                    return;
                }

                DisposeView();
            },
            failure => _logger.LogDebug("Session {SessionId}: letting go of a WebView2 event failed ({Error})", _sessionId, failure.GetType().Name));
    }

    /// <summary>
    /// Review fix M4: lets go of the browser's events one by one — removing a handler from a browser that is gone throws
    /// (InvalidOperationException for 0x8007139F, or a COMException), and the rest must still be let go of — then runs
    /// <paramref name="finish"/> whatever happened before (dispose the WPF control and tell the environment: otherwise "로그인
    /// 정보 지우기" would count the in-app session as open until the app restarts). Any other exception still ends in
    /// <paramref name="finish"/> and is rethrown.
    /// </summary>
    internal static void Teardown(IEnumerable<Action> detach, Action finish, Action<Exception> failed)
    {
        ArgumentNullException.ThrowIfNull(detach);
        ArgumentNullException.ThrowIfNull(finish);
        ArgumentNullException.ThrowIfNull(failed);
        try
        {
            foreach (var step in detach)
            {
                try
                {
                    step();
                }
                catch (Exception ex) when (ex is InvalidOperationException or COMException)
                {
                    failed(ex);
                }
            }
        }
        finally
        {
            finish();
        }
    }

    /// <summary>
    /// Review fix m6: the session's decision about a top-level navigation, fail-closed — when reading the navigation or
    /// deciding about it fails, the navigation is cancelled (a page the rules could not judge never loads).
    /// </summary>
    internal static bool ShouldCancel(Func<WebViewNavigationStartingEventArgs> read, EventHandler<WebViewNavigationStartingEventArgs>? decide, object sender, Action<Exception> failed)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(failed);
        try
        {
            var args = read();
            decide?.Invoke(sender, args);
            return args.Cancel;
        }
        catch (Exception ex)
        {
            failed(ex);
            return true;
        }
    }

    /// <summary>The WebView2 error status of a failed navigation as the status screen tells it apart.</summary>
    internal static WebPageFailure Failure(CoreWebView2WebErrorStatus status) => status switch
    {
        CoreWebView2WebErrorStatus.OperationCanceled => WebPageFailure.Canceled,
        CoreWebView2WebErrorStatus.Disconnected => WebPageFailure.Offline,
        CoreWebView2WebErrorStatus.HostNameNotResolved => WebPageFailure.NameNotResolved,
        CoreWebView2WebErrorStatus.CannotConnect or CoreWebView2WebErrorStatus.ServerUnreachable => WebPageFailure.CannotConnect,
        CoreWebView2WebErrorStatus.Timeout => WebPageFailure.Timeout,
        CoreWebView2WebErrorStatus.ConnectionAborted or CoreWebView2WebErrorStatus.ConnectionReset => WebPageFailure.ConnectionLost,
        CoreWebView2WebErrorStatus.CertificateCommonNameIsIncorrect or CoreWebView2WebErrorStatus.CertificateExpired
            or CoreWebView2WebErrorStatus.ClientCertificateContainsErrors or CoreWebView2WebErrorStatus.CertificateRevoked
            or CoreWebView2WebErrorStatus.CertificateIsInvalid => WebPageFailure.Certificate,
        CoreWebView2WebErrorStatus.ValidAuthenticationCredentialsRequired
            or CoreWebView2WebErrorStatus.ValidProxyAuthenticationRequired => WebPageFailure.Authentication,
        _ => WebPageFailure.Other,
    };

    /// <summary>The WebView2 kind of a process failure as the policy tells it apart.</summary>
    internal static WebViewProcessFailure Failure(CoreWebView2ProcessFailedKind kind) => kind switch
    {
        CoreWebView2ProcessFailedKind.BrowserProcessExited => WebViewProcessFailure.BrowserProcessExited,
        CoreWebView2ProcessFailedKind.RenderProcessExited => WebViewProcessFailure.RenderProcessExited,
        CoreWebView2ProcessFailedKind.RenderProcessUnresponsive => WebViewProcessFailure.RenderProcessUnresponsive,
        _ => WebViewProcessFailure.Other,
    };

#if DEBUG
    /// <summary>
    /// UI tests only (Debug builds, <see cref="WebViewTestControl"/>): runs <paramref name="script"/> in the page — the
    /// about:blank test page, never Google.
    /// </summary>
    internal Task RunTestScriptAsync(string script) => _core is { } core ? core.ExecuteScriptAsync(script) : Task.CompletedTask;

    /// <summary>
    /// UI tests only (<see cref="TestSwitches.WebViewStartHold"/>, Debug builds, re-review m3): the start holds here — the
    /// browser is made, the control still counts as starting — until the test's release file exists (at most two
    /// minutes), so a test can close the tab in that moment. WebView2's own creation cannot be paused; this is the same
    /// state for the control (a dispose now waits for the start to finish).
    /// </summary>
    private async Task HoldStartForTestAsync()
    {
        if (TestSwitches.WebViewStartHold is not { } release)
        {
            return;
        }

        _logger.LogWarning("Test switch: the start of session {SessionId}'s in-app browser holds until it is released", _sessionId);
        var held = System.Diagnostics.Stopwatch.StartNew();
        while (!System.IO.File.Exists(release) && held.Elapsed < TimeSpan.FromMinutes(2))
        {
            await Task.Delay(50);
        }

        _logger.LogWarning("Test switch: the start of session {SessionId}'s in-app browser goes on after {ElapsedMs} ms", _sessionId, held.ElapsedMilliseconds);
    }
#endif

    /// <summary>The settings before the first navigation. The user agent stays as WebView2 sets it (ADR-0006 D1).</summary>
    private static void Apply(CoreWebView2Settings settings, WebViewOptions options)
    {
        settings.IsPasswordAutosaveEnabled = options.PasswordAutosave;
        settings.IsGeneralAutofillEnabled = options.GeneralAutofill;
        settings.AreBrowserAcceleratorKeysEnabled = options.BrowserAcceleratorKeys;
        settings.AreDevToolsEnabled = options.DevTools;
        settings.AreDefaultContextMenusEnabled = options.DefaultContextMenus;
        settings.IsStatusBarEnabled = options.StatusBar;
        settings.IsZoomControlEnabled = options.ZoomControl;
        settings.IsPinchZoomEnabled = options.PinchZoom;
        settings.IsSwipeNavigationEnabled = options.SwipeNavigation;
        settings.IsWebMessageEnabled = options.WebMessages;
        settings.AreHostObjectsAllowed = options.HostObjects;
    }

    /// <summary>
    /// The start (once per control, again after a failure): the environment, then the browser — made while the WPF control
    /// sits in the app's start window (review fix M1·M2: WPF remembers that window, which never closes, instead of one the
    /// user can close), which first moves over the window this control's frame is in (re-review m3: the browser starts at
    /// the scale of the monitor it is shown on) — then the control moves into its frame, the settings apply and the events
    /// are followed.
    /// </summary>
    private async Task StartAsync(WebViewOptions options)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var environment = await _environment.GetAsync();
        ObjectDisposedException.ThrowIf(_disposed, this);
        var start = _environment.StartWindow();
        start.Hold(_view, Window.GetWindow(_frame));
        _creating = true;
        try
        {
            await _view.EnsureCoreWebView2Async(environment);
#if DEBUG
            await HoldStartForTestAsync();
#endif
        }
        finally
        {
            _creating = false;
            start.Release(_view);
            if (_disposed)
            {
                // m3: disposed while the browser was being made. The WPF control has it now: disposing closes it.
                DisposeView();
            }
        }

        ObjectDisposedException.ThrowIf(_disposed, this);
        _startWindow = start.Window;
        _startWindow.Closed += OnStartWindowClosed;
        _frame.Child = _view;
        var core = _view.CoreWebView2 ?? throw new InvalidOperationException("The WebView2 control has no browser.");
        Apply(core.Settings, options);
#if DEBUG
        _devTools = options.DevTools;
#endif
        core.NavigationStarting += OnNavigationStarting;
        core.SourceChanged += OnSourceChanged;
        core.NavigationCompleted += OnNavigationCompleted;
        core.ProcessFailed += OnProcessFailed;
        core.PermissionRequested += OnPermissionRequested;
        core.NewWindowRequested += OnNewWindowRequested;
        core.WindowCloseRequested += OnWindowCloseRequested;
        try
        {
            core.LaunchingExternalUriScheme += OnLaunchingExternalUriScheme;
            _externalSchemesHandled = true;
        }
        catch (NotImplementedException)
        {
            // An older runtime: it asks the user itself before another app opens.
            _logger.LogInformation("Session {SessionId}: this WebView2 runtime cannot refuse external app launches by itself", _sessionId);
        }

        _core = core;
        _logger.LogInformation("WebView2 browser ready for session {SessionId}", _sessionId);
    }

    /// <summary>Disposes the WPF control (its browser closes) and tells the environment — once, whatever fails.</summary>
    private void DisposeView()
    {
        if (_viewDisposed)
        {
            return;
        }

        _viewDisposed = true;
        try
        {
            _view.Dispose();
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            _logger.LogWarning("Session {SessionId}: disposing the WebView2 control failed ({Error})", _sessionId, ex.GetType().Name);
        }
        finally
        {
            _environment.ControlDisposed();
            _logger.LogInformation("WebView2 control disposed for session {SessionId}", _sessionId);
        }
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        var cancel = ShouldCancel(
            () => new WebViewNavigationStartingEventArgs(e.Uri, e.NavigationId, e.IsUserInitiated, e.IsRedirected),
            NavigationStarting,
            this,
            failure => _logger.LogError("Session {SessionId}: a navigation could not be judged ({Error}); it was stopped", _sessionId, failure.GetType().Name));
        if (!cancel)
        {
            return;
        }

        try
        {
            e.Cancel = true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            _logger.LogWarning("Session {SessionId}: a navigation could not be stopped ({Error})", _sessionId, ex.GetType().Name);
        }
    }

    private void OnSourceChanged(object? sender, CoreWebView2SourceChangedEventArgs e) => SourceChanged?.Invoke(this, EventArgs.Empty);

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e) =>
        NavigationCompleted?.Invoke(this, new WebViewNavigationCompletedEventArgs(e.NavigationId, e.IsSuccess, e.IsSuccess ? WebPageFailure.Other : Failure(e.WebErrorStatus)));

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e) =>
        ProcessFailed?.Invoke(this, new WebViewProcessFailedEventArgs(Failure(e.ProcessFailedKind), e.ProcessFailedKind.ToString()));

    /// <summary>Answered at once, never with the browser's own prompt and never remembered in the profile.</summary>
    private void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        var args = new WebViewPermissionRequestedEventArgs(
            e.Uri,
            e.PermissionKind == CoreWebView2PermissionKind.ClipboardRead ? WebViewPermission.ClipboardRead : WebViewPermission.Other,
            e.PermissionKind.ToString());
        PermissionRequested?.Invoke(this, args);
        e.SavesInProfile = false;
        e.State = args.Allowed == true ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
    }

    /// <summary>The browser never opens a window of its own (D11); where the page goes is the session's call.</summary>
    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        NewWindowRequested?.Invoke(this, new WebViewNewWindowRequestedEventArgs(e.Uri, e.IsUserInitiated));
    }

    /// <summary>
    /// The page called <c>window.close()</c> (review fix M2). The WPF WebView2 closes the window its browser started in — the
    /// app's start window, which refuses — so nothing closes; this only says so.
    /// </summary>
    private void OnWindowCloseRequested(object? sender, object e) =>
        _logger.LogInformation("Session {SessionId}: the page asked to close its window; nothing closes", _sessionId);

    /// <summary>Review fix m7: a page (or a frame in it) never starts another app (mailto:, ms-settings:, …) — no prompt, no launch.</summary>
    private void OnLaunchingExternalUriScheme(object? sender, CoreWebView2LaunchingExternalUriSchemeEventArgs e)
    {
        try
        {
            e.Cancel = true;
            _logger.LogInformation("Session {SessionId}: a page asked to open another app ({Scheme}); refused", _sessionId, WebViewPolicy.HostForLog(e.Uri));
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            _logger.LogWarning("Session {SessionId}: an external app launch could not be refused ({Error})", _sessionId, ex.GetType().Name);
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
#if DEBUG
        if (_devTools && key == Key.F12 && e.KeyboardDevice.Modifiers == ModifierKeys.None)
        {
            // Debug builds with the DevTools switch: the browser's own F12 is off (no browser shortcuts), so the app opens
            // them — after the key callback, where WebView2 calls may fail.
            e.Handled = true;
            if (!e.IsRepeat)
            {
                _view.Dispatcher.BeginInvoke(OpenDevTools);
            }

            return;
        }
#endif
        var args = new WebViewKeyEventArgs(key, e.KeyboardDevice.Modifiers, e.IsRepeat);
        KeyDown?.Invoke(this, args);
        if (args.Handled)
        {
            e.Handled = true;
        }
    }

#if DEBUG
    private void OpenDevTools()
    {
        try
        {
            _core?.OpenDevToolsWindow();
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            _logger.LogWarning("Session {SessionId}: DevTools could not be opened ({Error})", _sessionId, ex.GetType().Name);
        }
    }
#endif

    private void OnGotFocus(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, _view))
        {
            GotFocus?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, _view))
        {
            LostFocus?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnStartWindowClosed(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        _logger.LogWarning("Session {SessionId}: the window the in-app browser started in closed; WPF shut the browser down", _sessionId);
        Lost?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// What the session view hosts for an in-app session (review fix M1·M2): a frame that holds the session's WPF WebView2
/// once its browser has started in the start window. The view never knows which control is inside. UI Automation sees
/// it as a pane (the web host, "원격 화면: …") with the browser inside.
/// </summary>
internal sealed class WebViewFrame : Border
{
    protected override AutomationPeer OnCreateAutomationPeer() => new FramePeer(this);

    private sealed class FramePeer(WebViewFrame owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

        protected override string GetClassNameCore() => nameof(WebViewFrame);
    }
}

/// <summary>
/// The WPF WebView2 of an in-app session. It logs when its host window is made and destroyed ("Web host handle created" /
/// "destroyed": a UI test checks that tab switches, presets, pane moves, detaching and merging never recreate it), and
/// paints the theme's surface color (RV.Color.Surface, followed on theme changes) where the page has not drawn yet — no
/// white flash in the dark theme. The color is set before the browser starts, so the browser starts with it.
/// <para>
/// Review fix B1: a key the page did not handle stays the page's. WebView2 raises the page's accelerator keys as WPF
/// PreviewKeyDown/Up and its own class handler then raises them again as bubbling KeyDown/Up — which run the window's
/// key bindings (Ctrl+W closed this tab and with it the remote session, Ctrl+Tab switched tabs, Ctrl+K opened a modal).
/// This control's class handlers do not call that one: the instance handlers still get the key (Ctrl+Alt+← / → gives the
/// keyboard back to the app), nothing bubbles, and every other key goes to the page — like an RDP session, where the
/// app's shortcuts go to the remote desktop while it has the focus.
/// </para>
/// </summary>
internal sealed class WebViewElement : WebView2
{
    private static readonly DependencyProperty SurfaceProperty = DependencyProperty.Register(
        "Surface", typeof(Brush), typeof(WebViewElement), new PropertyMetadata(null, OnSurfaceChanged));

    private readonly Guid _sessionId;
    private readonly ILogger _logger;

    public WebViewElement(Guid sessionId, ILogger logger)
    {
        _sessionId = sessionId;
        _logger = logger;
        SetResourceReference(SurfaceProperty, "RV.Color.Surface");
        if (GetValue(SurfaceProperty) is not SolidColorBrush && Application.Current?.TryFindResource("RV.Color.Surface") is SolidColorBrush surface)
        {
            ApplyBackground(surface.Color);
        }
    }

    protected override System.Runtime.InteropServices.HandleRef BuildWindowCore(System.Runtime.InteropServices.HandleRef hwndParent)
    {
        var handle = base.BuildWindowCore(hwndParent);
        _logger.LogInformation("Web host handle created (session {SessionId}, 0x{Handle:X})", _sessionId, handle.Handle.ToInt64());
        return handle;
    }

    protected override void DestroyWindowCore(System.Runtime.InteropServices.HandleRef hwnd)
    {
        _logger.LogInformation("Web host handle destroyed (session {SessionId}, 0x{Handle:X})", _sessionId, hwnd.Handle.ToInt64());
        base.DestroyWindowCore(hwnd);
    }

    /// <summary>B1: deliberately not WebView2's (it would raise the key again as a bubbling KeyDown; see the class remarks).</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
    }

    /// <summary>B1: deliberately not WebView2's (it would raise the key again as a bubbling KeyUp).</summary>
    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
    }

    private static void OnSurfaceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is WebViewElement element && e.NewValue is SolidColorBrush brush)
        {
            element.ApplyBackground(brush.Color);
        }
    }

    private void ApplyBackground(Color color) =>
        DefaultBackgroundColor = System.Drawing.Color.FromArgb(color.A, color.R, color.G, color.B);
}
