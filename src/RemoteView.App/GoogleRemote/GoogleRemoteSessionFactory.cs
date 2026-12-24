using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using RemoteView.App.Services;
using RemoteView.App.Sessions;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.App.GoogleRemote;

/// <summary>
/// Creates Google Remote sessions (D12). Every Google Remote connection opens in the app (B, user decision 2026-12-21
/// "항상 앱 안", docs/plans/GR.md §9): <see cref="Create"/> makes a <see cref="WebViewSession"/> over a WebView2 control in
/// the app's one environment (<see cref="WebViewEnvironmentProvider"/>), whatever way the connection was stored with. The
/// browser window (A) is the emergency way only: <see cref="CreateBrowserWindow"/> makes an
/// <see cref="ExternalBrowserSession"/> (the automatic browser, D16), all of them registering their window searches in one
/// <see cref="BrowserWindowSearches"/>. The sessions hand their timer ticks to the app's UI thread context, given here once
/// (<see cref="UiThreadContext"/>, review fix A3) — never the context of whoever calls <see cref="Create"/>.
/// <para>
/// Light (D14): nothing here names a WebView2 type. The web control is made in <see cref="NewWebViewControl"/>, which is
/// never inlined, so starting the app, RDP sessions and browser windows never load Microsoft.Web.WebView2.*.
/// </para>
/// </summary>
internal sealed class GoogleRemoteSessionFactory : IAppGoogleRemoteSessionFactory
{
    private readonly IComponentProbe _probe;
    private readonly IExternalWindows _windows;
    private readonly BrowserWindowSearches _searches;
    private readonly TimeProvider _time;
    private readonly ILoggerFactory _loggers;
    private readonly SynchronizationContext? _uiContext;
    private readonly ILogger _logger;

    /// <summary>What in-app sessions are made with.</summary>
    private readonly InAppParts _inApp;

    public GoogleRemoteSessionFactory(
        IComponentProbe probe,
        IExternalWindows windows,
        BrowserWindowSearches searches,
        WebViewEnvironmentProvider webViews,
        ISystemLauncher launcher,
        TimeProvider time,
        ILoggerFactory loggers,
        UiThreadContext ui)
        : this(probe, windows, searches, time, loggers, ui?.Context, InAppFor(webViews, launcher, loggers))
    {
        ArgumentNullException.ThrowIfNull(ui);
    }

    /// <summary>
    /// Tests: in-app sessions over <paramref name="createWebControl"/> (a fake control) and <paramref name="runtimeVersion"/>;
    /// <paramref name="uiContext"/> stands in for the UI thread's context (null: browser windows are not tracked).
    /// </summary>
    internal GoogleRemoteSessionFactory(
        IComponentProbe probe,
        IExternalWindows windows,
        BrowserWindowSearches searches,
        TimeProvider time,
        ILoggerFactory loggers,
        SynchronizationContext? uiContext,
        Func<Guid, IWebViewControl> createWebControl,
        Func<string?> runtimeVersion,
        ISystemLauncher launcher)
        : this(probe, windows, searches, time, loggers, uiContext, new InAppParts(createWebControl, runtimeVersion, launcher))
    {
    }

    private GoogleRemoteSessionFactory(
        IComponentProbe probe,
        IExternalWindows windows,
        BrowserWindowSearches searches,
        TimeProvider time,
        ILoggerFactory loggers,
        SynchronizationContext? uiContext,
        InAppParts inApp)
    {
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(windows);
        ArgumentNullException.ThrowIfNull(searches);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(loggers);
        ArgumentNullException.ThrowIfNull(inApp);
        _probe = probe;
        _windows = windows;
        _searches = searches;
        _time = time;
        _loggers = loggers;
        _uiContext = uiContext;
        _inApp = inApp;
        _logger = loggers.CreateLogger<GoogleRemoteSessionFactory>();
    }

    /// <summary>
    /// The connection in the app (B) — always: a stored "browser window" (<see cref="GoogleRemoteLaunch.Browser"/>, from a
    /// build that offered the choice) opens in the app too. The stored value is left as it is (no migration).
    /// </summary>
    public IGoogleRemoteSession Create(ResolvedConnection connection)
    {
        ThrowUnlessGoogleRemote(connection);

        // UI tests (Debug builds): about:blank instead of Google — every open, also [다시 연결].
        var start = TestSwitches.GoogleStart is null ? null : WebViewPolicy.BlankPage;
        var session = new WebViewSession(
            connection,
            _inApp.CreateControl,
            _inApp.RuntimeVersion,
            _inApp.Launcher,
            start,
            TestSwitches.WebViewDevTools,
            _time,
            _uiContext,
            _loggers.CreateLogger<WebViewSession>());
        _logger.LogInformation("Google Remote session {SessionId} opens in the app", session.Id);
        return session;
    }

    /// <summary>The emergency browser window (A) of "브라우저로 열기" — this time only.</summary>
    public IGoogleRemoteSession CreateBrowserWindow(ResolvedConnection connection)
    {
        ThrowUnlessGoogleRemote(connection);
        var session = new ExternalBrowserSession(
            connection,
            _probe,
            _windows,
            _searches,
            _time,
            _uiContext,
            _loggers.CreateLogger<ExternalBrowserSession>());
        _logger.LogInformation("Google Remote session {SessionId} opens in a browser window this time (the emergency way)", session.Id);
        return session;
    }

    private static void ThrowUnlessGoogleRemote(ResolvedConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.Protocol != ConnectionProtocol.GoogleRemote || connection.GoogleRemote is null)
        {
            throw new ArgumentException("The connection is not a Google Remote connection.", nameof(connection));
        }
    }

    /// <summary>The app's in-app parts: the real web control (made on first use), the runtime check and the launcher.</summary>
    private static InAppParts InAppFor(WebViewEnvironmentProvider webViews, ISystemLauncher launcher, ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(webViews);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(loggers);
        return new InAppParts(id => NewWebViewControl(webViews, id, loggers), webViews.RuntimeVersion, launcher);
    }

    /// <summary>
    /// The real web control of an in-app session (and, for UI tests in Debug builds, the simulated outcomes around it).
    /// Never inlined: only calling it loads Microsoft.Web.WebView2.*.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IWebViewControl NewWebViewControl(WebViewEnvironmentProvider webViews, Guid sessionId, ILoggerFactory loggers)
    {
        IWebViewControl control = new WebViewControl(webViews, sessionId, loggers.CreateLogger<WebViewControl>());
#if DEBUG
        if (TestSwitches.GoogleStart is { } start && start != TestGoogleStart.Blank)
        {
            control = new WebViewTestControl(control, start, loggers.CreateLogger<WebViewTestControl>());
        }
#endif
        return control;
    }

    /// <summary>What in-app sessions are made with: the control (one per session), the runtime check and the launcher for new windows.</summary>
    private sealed record InAppParts(Func<Guid, IWebViewControl> CreateControl, Func<string?> RuntimeVersion, ISystemLauncher Launcher);
}
