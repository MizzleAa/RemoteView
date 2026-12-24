using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.Theming;
using RemoteView.App.ViewModels;
using RemoteView.App.Views;
using RemoteView.Infrastructure;

namespace RemoteView.App;

/// <summary>
/// Composition root: paths and logging, dependency injection, data loading, theme, main window, global exception
/// handling (log + error modal; one failing operation must not end the app — NFR-03).
/// </summary>
public partial class App
{
    private static readonly TimeSpan ExitFlushTimeout = TimeSpan.FromSeconds(3);

    private ServiceProvider? _services;
    private ILoggerFactory? _loggerFactory;
    private ILogger? _logger;
    private bool _reportingError;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            Start();
        }
        catch (Exception ex)
        {
            // Nothing usable is on screen yet: log, tell the user with a system message box, and quit.
            _logger?.LogCritical(ex, "Startup failed");
            MessageBox.Show(
                Strings.Error_UnexpectedMessage + Environment.NewLine + Environment.NewLine + ex.Message,
                Strings.App_Title,
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_services is not null)
        {
            // Let background writes finish (they never need the UI thread).
            var pending = new[]
            {
                _services.GetRequiredService<IAppSettingsService>().FlushAsync(ExitFlushTimeout),
                _services.GetRequiredService<ICatalogService>().FlushAsync(ExitFlushTimeout),
            };
            Task.WaitAll(pending, ExitFlushTimeout);
            _services.Dispose();
        }

        _logger?.LogInformation("RemoteView stopped (exit code {ExitCode})", e.ApplicationExitCode);
        _loggerFactory?.Dispose();
        base.OnExit(e);
    }

    private void Start()
    {
        var paths = AppPaths.FromEnvironment();
        paths.EnsureDirectories();
        _loggerFactory = Logging.Create(paths);
        _logger = _loggerFactory.CreateLogger("RemoteView.App");
        HookGlobalExceptions();
        if (TestSwitches.AssemblyLog)
        {
            // UI tests only (Debug builds): which assemblies load when (GR step 3 — WebView2 only with an in-app session).
            _logger.LogWarning("Test switch {Variable} is on: every assembly load is logged", TestSwitches.AssemblyLogVariable);
            LogAssemblyLoads(_loggerFactory.CreateLogger("RemoteView.App.Assemblies"));
        }
        ApplyMotionPreference();
        _logger.LogInformation(
            "RemoteView {Version} starting (data location {Location}, {Runtime}, {Os})",
            AppInfo.Create(paths).Version,
            paths.Location,
            RuntimeInformation.FrameworkDescription,
            Environment.OSVersion.VersionString);
        if (TestSwitches.HostProbe)
        {
            // UI tests only (Debug builds): say so in the log, it changes what every session does.
            _logger.LogWarning(
                "Test switch {Variable} is on: sessions show their idle host panel and never connect",
                TestSwitches.HostProbeVariable);
        }

        if (TestSwitches.FileDialogScript is not null)
        {
            // UI tests only (Debug builds): no file dialog opens, the answers come from the test's script file.
            _logger.LogWarning(
                "Test switch {Variable} is on: file dialogs read their answer from a script file",
                TestSwitches.FileDialogScriptVariable);
        }

        if (TestSwitches.ImportHold is not null)
        {
            // UI tests only (Debug builds): the mRemoteNG import waits at its progress step until the test releases it.
            _logger.LogWarning(
                "Test switch {Variable} is on: the mRemoteNG import holds at its progress step until released",
                TestSwitches.ImportHoldVariable);
        }

        if (TestSwitches.Browser is { } browser)
        {
            // UI tests only (Debug builds): Google Remote browser windows are simulated; no browser process ever starts.
            _logger.LogWarning(
                "Test switch {Variable} is on ({Mode}): Google Remote browser windows are simulated and no browser is started",
                TestSwitches.BrowserVariable,
                browser);
        }

        if (TestSwitches.MissingComponents is { } missing)
        {
            // UI tests only (Debug builds): the component check reports these as not installed.
            _logger.LogWarning(
                "Test switch {Variable} is on: the component check reports {Components} as missing",
                TestSwitches.ComponentsVariable,
                string.Join(", ", missing.Order()));
        }

        if (TestSwitches.Clipboard is not null)
        {
            // UI tests only (Debug builds): the app's own clipboard; the system clipboard is never read or written.
            _logger.LogWarning(
                "Test switch {Variable} is on: the app uses a clipboard of its own, not the system clipboard",
                TestSwitches.ClipboardVariable);
        }

        if (TestSwitches.GoogleStart is { } googleStart)
        {
            // UI tests only (Debug builds): in-app Google Remote sessions open about:blank, never Google.
            _logger.LogWarning(
                "Test switch {Variable} is on ({Mode}): in-app Google Remote sessions open about:blank instead of Google",
                TestSwitches.GoogleStartVariable,
                googleStart);
        }

        if (TestSwitches.WebViewDevTools)
        {
            // Debug builds only: DevTools of the in-app sessions.
            _logger.LogWarning("Test switch {Variable} is on: the in-app sessions have DevTools", TestSwitches.WebViewDevToolsVariable);
        }

        if (TestSwitches.WebViewStartHold is not null)
        {
            // UI tests only (Debug builds): every in-app browser's start holds until the test releases it.
            _logger.LogWarning("Test switch {Variable} is on: the start of every in-app browser holds until it is released", TestSwitches.WebViewStartHoldVariable);
        }

        if (TestSwitches.Tailscale is { } tailscale)
        {
            // UI tests only (Debug builds): this PC's Tailscale is described by the test; no process starts, the real one is never read.
            _logger.LogWarning(
                "Test switch {Variable} is on ({Mode}): this PC's Tailscale is simulated and no Tailscale process is started",
                TestSwitches.TailscaleVariable,
                tailscale.Mode);
        }

        if (TestSwitches.RdpHost is { } rdpHost)
        {
            // UI tests only (Debug builds): whether this PC accepts Remote Desktop is a fixed answer, not the registry.
            _logger.LogWarning(
                "Test switch {Variable} is on ({Mode}): this PC's Remote Desktop check gives a fixed answer",
                TestSwitches.RdpHostVariable,
                rdpHost);
        }

        _services = AppServices.Build(paths, _loggerFactory);

        // "로그인 정보 지우기" left for this start (the in-app browser held its folder then): files only, in the background.
        _services.GetRequiredService<GoogleRemote.WebViewEnvironmentProvider>().StartPendingClear();
        _services.GetRequiredService<IAppSettingsService>().Load();
        var catalog = _services.GetRequiredService<ICatalogService>();
        catalog.Load();

        var window = _services.GetRequiredService<MainWindow>();
        MainWindow = window;
        _services.GetRequiredService<ThemeService>().Attach(window);
        window.Show();

        if (catalog.LoadFailure is not null)
        {
            // The connection file is protected (read-only session): once the window is up, say why and offer a backup (CM-11).
            Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                _services.GetRequiredService<ShellViewModel>().ReportLoadFailureAsync());
        }
    }

    /// <summary>
    /// REMOTEVIEW_TEST_ASSEMBLY_LOG (Debug builds): the WebView2 assemblies loaded so far (none is expected), then every
    /// assembly load by name — a UI test checks that only an in-app session loads Microsoft.Web.WebView2.*.
    /// </summary>
    private static void LogAssemblyLoads(ILogger logger)
    {
        var early = AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetName().Name)
            .Where(name => name?.StartsWith("Microsoft.Web.WebView2", StringComparison.Ordinal) == true)
            .ToList();
        logger.LogInformation("WebView2 assemblies loaded before the app started: {Count}", early.Count);
        AppDomain.CurrentDomain.AssemblyLoad += (_, e) => logger.LogInformation("Assembly loaded: {Assembly}", e.LoadedAssembly.GetName().Name);
    }

    /// <summary>Respects "animation effects" off in Windows: every RV motion token becomes instant.</summary>
    private void ApplyMotionPreference()
    {
        if (SystemParameters.ClientAreaAnimation)
        {
            return;
        }

        foreach (var key in new[] { "RV.Motion.Fast", "RV.Motion.Normal", "RV.Motion.Slow" })
        {
            Resources[key] = new Duration(TimeSpan.Zero);
        }
    }

    private void HookGlobalExceptions()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            _logger?.LogCritical(args.ExceptionObject as Exception, "Unhandled exception (terminating: {Terminating})", args.IsTerminating);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _logger?.LogError(args.Exception, "Unobserved task exception");
            args.SetObserved();
        };
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "Unhandled exception on the UI thread");
        e.Handled = true;
        if (_reportingError || _services is null)
        {
            return;
        }

        _reportingError = true;
        try
        {
            _ = _services.GetRequiredService<IDialogService>().ShowErrorAsync(
                Strings.Error_UnexpectedTitle,
                Strings.Error_UnexpectedMessage,
                e.Exception.Message);
        }
        catch (InvalidOperationException ex)
        {
            // For example while the app is shutting down: the log entry above is all we can do.
            _logger?.LogWarning(ex, "The error could not be shown");
        }
        finally
        {
            _reportingError = false;
        }
    }
}
