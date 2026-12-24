using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RemoteView.App.GoogleRemote;
using RemoteView.App.Services;
using RemoteView.App.Sessions;
using RemoteView.App.Theming;
using RemoteView.App.ViewModels;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.App.ViewModels.Modals.List;
using RemoteView.App.Views;
using RemoteView.App.Views.Modals;
using RemoteView.App.Views.Sessions;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Services;
using RemoteView.Core.Sessions;
using RemoteView.Infrastructure;
using RemoteView.Infrastructure.Components;
using RemoteView.Infrastructure.Import;
using RemoteView.Infrastructure.Import.MremoteNg;
using RemoteView.Infrastructure.Security;
using RemoteView.Infrastructure.Storage;
using RemoteView.Rdp;

namespace RemoteView.App;

/// <summary>Dependency injection composition (no Generic Host, docs/plans/MVP.md §4.5).</summary>
internal static class AppServices
{
    /// <summary>Builds the container. Call it on the UI thread: the app's UI thread context is made from its dispatcher.</summary>
    public static ServiceProvider Build(AppPaths paths, ILoggerFactory loggerFactory)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(loggerFactory);
        var services = new ServiceCollection();
        var dispatcher = Dispatcher.FromThread(Thread.CurrentThread);

        services.AddSingleton(paths);
        services.AddSingleton(loggerFactory);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>));
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(AppInfo.Create(paths));

        // The one UI thread context (review fix A3): batch connect turns and browser window checks are posted to it.
        services.AddSingleton(CreateUiContext(dispatcher, loggerFactory.CreateLogger(typeof(AppServices).FullName!)));

        // Core and Infrastructure. One JSON store saves the connections and lists/restores their backups (CM-11); its
        // logger gets the warnings of the backup clean-up.
        services.AddSingleton(sp => new JsonConnectionStore(
            paths.ConnectionsFile,
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<JsonConnectionStore>>()));
        services.AddSingleton<IConnectionStore>(sp => sp.GetRequiredService<JsonConnectionStore>());
        services.AddSingleton<IConnectionBackupStore>(sp => sp.GetRequiredService<JsonConnectionStore>());
        services.AddSingleton<IAppSettingsStore>(_ => new JsonAppSettingsStore(paths.SettingsFile));
        services.AddSingleton<ICredentialProtector, DpapiCredentialProtector>();
        services.AddSingleton<ConnectionCatalog>();

        // Import and export (CM-09, CM-10): stateless file services, used off the UI thread by the import modal.
        services.AddSingleton<IMremoteNgImporter>(sp => WithImportHold(
            sp,
            new MremoteNgImporter(sp.GetRequiredService<ICredentialProtector>(), sp.GetService<ILogger<MremoteNgImporter>>())));
        services.AddSingleton<IRdpFileService, RdpFileService>();

        // RDP sessions (created by the session workspace on the UI thread).
        services.AddSingleton<IRdpSessionFactory>(sp =>
            new RdpSessionFactory(sp.GetRequiredService<ICredentialProtector>(), loggerFactory, sp.GetRequiredService<TimeProvider>()));

        // Google Remote (GR): component detection (registry and files only), the emergency browser windows (A) and the
        // register of their searches (one for the app, review fix A1), the one WebView2 environment of in-app sessions (B —
        // made on first use: nothing here loads WebView2) with its sign-in data, the session factory (always in the app,
        // GR.md §9).
        services.AddSingleton<IComponentProbe>(_ => WithTestComponents(new ComponentProbe()));
        services.AddSingleton<IExternalWindows>(CreateExternalWindows);
        services.AddSingleton<BrowserWindowSearches>();
        services.AddSingleton<WebViewEnvironmentProvider>();
        services.AddSingleton<IInAppSignIn>(sp => sp.GetRequiredService<WebViewEnvironmentProvider>());
        services.AddSingleton<IAppGoogleRemoteSessionFactory, GoogleRemoteSessionFactory>();

        // External access (M8, docs/plans/VPN.md §5.4): this PC's Tailscale — read only, never checked here (D4: the
        // settings section, the device modal and the session hints ask its one gateway when they need it) — and whether
        // this PC accepts Remote Desktop connections (registry only).
        services.AddSingleton<ITailscale>(CreateTailscale);
        services.AddSingleton<ITailscaleStatus, TailscaleStatusCache>();
        services.AddSingleton<IRemoteDesktopHostProbe>(_ => CreateRemoteDesktopHostProbe());

        // App services.
        services.AddSingleton<IAppSettingsService, AppSettingsService>();
        services.AddSingleton<ICatalogService, CatalogService>();
        services.AddSingleton<ThemeService>();
        services.AddSingleton<IThemeService>(sp => sp.GetRequiredService<ThemeService>());
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<ISystemLauncher, SystemLauncher>();
        services.AddSingleton<IClipboardText>(sp => CreateClipboard(sp, dispatcher));
        AddFileDialogs(services);

        // Sessions and layout: the workspace (also the ISessionWorkspace of the connection list and quick connect),
        // one view per session, the layout host, and the focus target after modals (the active session).
        services.AddSingleton<SessionViewRegistry>();
        services.AddSingleton<ISessionViewRegistry>(sp => sp.GetRequiredService<SessionViewRegistry>());
        services.AddSingleton<IKeyboardFocusState, KeyboardFocusState>();
        services.AddSingleton<SessionWorkspace>();
        services.AddSingleton<ISessionWorkspace>(sp => sp.GetRequiredService<SessionWorkspace>());
        services.AddSingleton<IFocusRestorer, SessionFocusRestorer>();
        services.AddSingleton<LayoutHost>();
        services.AddSingleton<FloatingWindowManager>();

        // View models: the shell lives as long as the app, modals are created per opening.
        services.AddSingleton<ShellViewModel>();
        services.AddTransient<ConnectionListViewModel>();
        services.AddTransient<ConnectionEditorViewModel>();
        services.AddTransient<FolderEditorViewModel>();
        services.AddTransient<CredentialProfileEditorViewModel>();
        services.AddTransient<QuickConnectViewModel>();
        services.AddTransient<SettingsViewModel>();
        services.AddTransient<ImportViewModel>();
        services.AddTransient<LayoutViewModel>();
        services.AddTransient<SessionActionsViewModel>();
        services.AddTransient<ComponentsViewModel>();
        services.AddTransient<TailscaleDevicesViewModel>();

        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    /// <summary>The system file dialogs; UI tests (Debug builds) answer them from a script file instead (TestSwitches).</summary>
    private static void AddFileDialogs(ServiceCollection services)
    {
#if DEBUG
        if (TestSwitches.FileDialogScript is { } script)
        {
            services.AddSingleton<IFileDialogService>(sp =>
                new ScriptedFileDialogService(script, sp.GetRequiredService<ILogger<ScriptedFileDialogService>>()));
            return;
        }
#endif
        services.AddSingleton<IFileDialogService, FileDialogService>();
    }

    /// <summary>
    /// The app's UI thread context (review fix A3): a dispatcher context at Normal priority. The context of the startup
    /// code carries Send priority, which runs posted timer work ahead of every waiting operation; at Normal it queues with
    /// the app's other UI work, first in first out — still ahead of data binding, rendering and input (WPF's order is Send
    /// &gt; Normal &gt; DataBind &gt; Render &gt; Input). Without a dispatcher on this thread there is none; that is logged
    /// once, here (batch connect cannot start, browser windows are not tracked).
    /// </summary>
    internal static UiThreadContext CreateUiContext(Dispatcher? dispatcher, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        if (dispatcher is null)
        {
            logger.LogWarning("No UI thread dispatcher: batch connect cannot run and Google Remote browser windows are not tracked");
            return new UiThreadContext(null);
        }

        return new UiThreadContext(new DispatcherSynchronizationContext(dispatcher, DispatcherPriority.Normal));
    }

    /// <summary>
    /// The system clipboard (GR-04), read at Background priority on <paramref name="dispatcher"/> (after the modal that
    /// asks has shown, review fix A4); UI tests (Debug builds) give the app a clipboard of its own instead, so they never
    /// touch the clipboard of the person at the PC (TestSwitches).
    /// </summary>
    private static IClipboardText CreateClipboard(IServiceProvider services, Dispatcher? dispatcher)
    {
#if DEBUG
        if (TestSwitches.Clipboard is { } text)
        {
            return new TestClipboardText(text, services.GetRequiredService<ILogger<TestClipboardText>>());
        }
#endif
        return new ClipboardText(services.GetRequiredService<ILogger<ClipboardText>>(), dispatcher);
    }

    /// <summary>UI tests (Debug builds) can hold the mRemoteNG import at its progress step (TestSwitches).</summary>
    private static IMremoteNgImporter WithImportHold(IServiceProvider services, IMremoteNgImporter importer)
    {
#if DEBUG
        if (TestSwitches.ImportHold is { } release)
        {
            return new HeldMremoteNgImporter(importer, release, services.GetRequiredService<ILogger<HeldMremoteNgImporter>>());
        }
#endif
        _ = services;
        return importer;
    }

    /// <summary>UI tests (Debug builds) can describe the installed components and browsers themselves (TestSwitches).</summary>
    private static IComponentProbe WithTestComponents(IComponentProbe probe)
    {
#if DEBUG
        if (TestSwitches.Browser is not null || TestSwitches.MissingComponents is not null || TestSwitches.Tailscale is not null)
        {
            return new TestComponentProbe(
                probe,
                TestSwitches.Browser,
                TestSwitches.MissingComponents ?? new HashSet<RemoteComponent>(),
                TestSwitches.Tailscale);
        }
#endif
        return probe;
    }

    /// <summary>
    /// This PC's Tailscale (VP-01–03): the real one (Infrastructure, read only), or — for UI tests (Debug builds) — the one
    /// the test describes, which never starts a process nor reads the PC's Tailscale (TestSwitches).
    /// </summary>
    private static ITailscale CreateTailscale(IServiceProvider services)
    {
#if DEBUG
        if (TestSwitches.Tailscale is { } setting)
        {
            return new TestTailscale(setting, services.GetRequiredService<ILogger<TestTailscale>>());
        }
#endif
        return new Infrastructure.Tailscale.LocalTailscale(services.GetRequiredService<ILogger<Infrastructure.Tailscale.LocalTailscale>>());
    }

    /// <summary>Whether this PC accepts Remote Desktop connections (VP-04): the registry, or a fixed answer for UI tests (Debug builds).</summary>
    private static IRemoteDesktopHostProbe CreateRemoteDesktopHostProbe()
    {
#if DEBUG
        if (TestSwitches.RdpHost is { } mode)
        {
            return new TestRemoteDesktopHostProbe(mode);
        }
#endif
        return new RemoteDesktopHostProbe();
    }

    /// <summary>
    /// The browser windows of Google Remote: Win32, or — for UI tests (Debug builds) — simulated windows that never start a
    /// browser (TestSwitches).
    /// </summary>
    private static IExternalWindows CreateExternalWindows(IServiceProvider services)
    {
#if DEBUG
        if (TestSwitches.Browser is { } mode)
        {
            return new TestExternalWindows(mode == TestBrowserMode.Fake, services.GetRequiredService<ILogger<TestExternalWindows>>());
        }
#endif
        return new ExternalWindows(services.GetRequiredService<ILogger<ExternalWindows>>());
    }
}
