#if DEBUG
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Extensions.Logging;
using RemoteView.App.Sessions;
using RemoteView.Core.Services;

namespace RemoteView.App.GoogleRemote;

/// <summary>
/// UI tests only (Debug builds, REMOTEVIEW_TEST_GOOGLE_START=signin-blocked|navigation-failed|window-close|external-scheme):
/// the real web control on about:blank, plus one outcome after the first about:blank arrived. <c>signin-blocked</c> and
/// <c>navigation-failed</c> tell the session about a top-level navigation that never happens (no page is loaded, nothing
/// reaches Google): Google's refused sign-in page, or a page of the web client that fails because the network is gone.
/// <c>window-close</c> has the about:blank page itself call <c>window.close()</c> (review fix M2). <c>external-scheme</c>
/// has a frame of the about:blank page navigate to a made-up <c>mailto:</c> address (review fix m7: the control refuses
/// to start another app — a frame, because the session itself already stops a top-level navigation that leaves the
/// allowed hosts). The session's own rules decide what follows, so the UI test sees the real status screens. Later opens
/// ([다시 연결]) are plain about:blank again.
/// </summary>
internal sealed class WebViewTestControl : IWebViewControl
{
    /// <summary>The simulated navigations' ids: far from WebView2's own (which count up from 1).</summary>
    private const ulong SimulatedNavigation = ulong.MaxValue - 16;

    /// <summary>Google's refused sign-in page (GR.md §5.2): only its address is shown to the session.</summary>
    private const string RefusedSignIn = "https://accounts.google.com/v3/signin/rejected";

    private readonly IWebViewControl _inner;
    private readonly TestGoogleStart _outcome;
    private readonly ILogger _logger;
    private bool _simulated;

    public WebViewTestControl(IWebViewControl inner, TestGoogleStart outcome, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(logger);
        _inner = inner;
        _outcome = outcome;
        _logger = logger;
        inner.NavigationStarting += (_, e) => NavigationStarting?.Invoke(this, e);
        inner.SourceChanged += (_, e) => SourceChanged?.Invoke(this, e);
        inner.NavigationCompleted += OnNavigationCompleted;
        inner.ProcessFailed += (_, e) => ProcessFailed?.Invoke(this, e);
        inner.PermissionRequested += (_, e) => PermissionRequested?.Invoke(this, e);
        inner.NewWindowRequested += (_, e) => NewWindowRequested?.Invoke(this, e);
        inner.KeyDown += (_, e) => KeyDown?.Invoke(this, e);
        inner.GotFocus += (_, e) => GotFocus?.Invoke(this, e);
        inner.LostFocus += (_, e) => LostFocus?.Invoke(this, e);
        inner.Lost += (_, e) => Lost?.Invoke(this, e);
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

    public FrameworkElement Element => _inner.Element;

    public string? Source => _inner.Source;

    public Task InitializeAsync(WebViewOptions options) => _inner.InitializeAsync(options);

    public void Navigate(string url) => _inner.Navigate(url);

    public void Focus() => _inner.Focus();

    public void Dispose() => _inner.Dispose();

    private void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
    {
        NavigationCompleted?.Invoke(this, e);
        if (_simulated || !e.IsSuccess)
        {
            return;
        }

        _simulated = true;
        switch (_outcome)
        {
            case TestGoogleStart.SignInBlocked:
                _logger.LogWarning("Test switch: simulating Google's refused sign-in page (nothing is loaded)");
                NavigationStarting?.Invoke(this, new WebViewNavigationStartingEventArgs(RefusedSignIn, SimulatedNavigation));
                break;
            case TestGoogleStart.NavigationFailed:
                _logger.LogWarning("Test switch: simulating a page of the web client that cannot be opened (nothing is loaded)");
                NavigationStarting?.Invoke(this, new WebViewNavigationStartingEventArgs(GoogleRemoteLink.AccessUrl, SimulatedNavigation));
                NavigationCompleted?.Invoke(this, new WebViewNavigationCompletedEventArgs(SimulatedNavigation, isSuccess: false, WebPageFailure.Offline));
                break;
            case TestGoogleStart.WindowClose:
                _ = RunInThePageAsync("window.close(); 0", "the about:blank page calls window.close()");
                break;
            case TestGoogleStart.ExternalScheme:
                _ = RunInThePageAsync(
                    "(() => { const frame = document.createElement('iframe'); document.body.appendChild(frame); frame.src = 'mailto:rv-test@example.invalid'; return 0; })()",
                    "a frame of the about:blank page asks to open another app (mailto:)");
                break;
        }
    }

    /// <summary>A script in the about:blank page (the way a web page would do it itself).</summary>
    private async Task RunInThePageAsync(string script, string what)
    {
        if (_inner is not WebViewControl real)
        {
            return;
        }

        _logger.LogWarning("Test switch: {What}", what);
        try
        {
            await real.RunTestScriptAsync(script);
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            _logger.LogWarning("Test switch: the page's script could not run ({Error})", ex.GetType().Name);
        }
    }
}
#endif
