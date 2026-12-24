using System.IO;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.ViewModels;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Core.Sessions;
using RemoteView.Infrastructure;

namespace RemoteView.App.Tests;

public sealed class CatalogServiceTests
{
    [Fact]
    public async Task Load_UnreadableFile_SwitchesToReadOnlyAndNeverSaves()
    {
        var app = new TestApp(loadFailure: new DataStoreException(DataStoreErrorKind.UnsupportedSchemaVersion, "newer", @"C:\data\connections.json"));

        Assert.True(app.CatalogService.IsReadOnly);
        Assert.Equal(@"C:\data\connections.json", app.CatalogService.LoadFailure?.FilePath);

        app.Catalog.AddFolder("ignored", null);
        Assert.False(await app.CatalogService.SaveAsync());

        Assert.Equal(0, app.Store.SaveCount);
        Assert.Equal(Strings.Error_CatalogSaveTitle, Assert.Single(app.Dialogs.Errors).Title);
    }

    /// <summary>The startup message says why the file is read-only; a locked file is never called corrupt (review fix U5).</summary>
    [Theory]
    [InlineData(DataStoreErrorKind.InvalidFormat, nameof(Strings.Error_CatalogLoadCorrupt))]
    [InlineData(DataStoreErrorKind.UnsupportedSchemaVersion, nameof(Strings.Error_CatalogLoadNewerVersion))]
    [InlineData(DataStoreErrorKind.Inaccessible, nameof(Strings.Error_CatalogLoadInaccessible))]
    public void Load_StoreFailure_KeepsTheKindAndExplainsIt(DataStoreErrorKind kind, string messageKey)
    {
        var app = new TestApp(loadFailure: new DataStoreException(kind, "technical", @"C:\data\connections.json"));

        var failure = app.CatalogService.LoadFailure!;

        Assert.True(app.CatalogService.IsReadOnly);
        Assert.Equal(kind, failure.Kind);
        Assert.Equal(@"C:\data\connections.json", failure.FilePath);
        Assert.Equal(Strings.ResourceManager.GetString(messageKey, Strings.Culture), failure.UserMessage);
    }

    /// <summary>A store that does not wrap file access errors (IOException: locked, UnauthorizedAccessException: no permission).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Load_FileAccessErrorFromTheStore_IsInaccessibleNotCorrupt(bool permission)
    {
        Exception error = permission
            ? new UnauthorizedAccessException("Access to the path is denied.")
            : new IOException("The process cannot access the file because it is being used by another process.");
        var app = new TestApp(loadFailure: error);

        var failure = app.CatalogService.LoadFailure!;

        Assert.True(app.CatalogService.IsReadOnly);
        Assert.Equal(DataStoreErrorKind.Inaccessible, failure.Kind);
        Assert.Equal(Strings.Error_CatalogLoadInaccessible, failure.UserMessage);
        Assert.NotEqual(Strings.Error_CatalogLoadCorrupt, failure.UserMessage);
    }

    /// <summary>
    /// Core/Infra review fix m2 (App side): device links that <c>Load</c> dropped (no device link) are logged as one
    /// warning with their number and connection ids — never the dropped text, which a hand-edited file may fill with
    /// anything. A blank link is no link and says nothing.
    /// </summary>
    [Fact]
    public void Load_DroppedDeviceLinks_AreLoggedByCountAndIdOnly()
    {
        var bad = Guid.NewGuid();
        var blank = Guid.NewGuid();
        var good = Guid.NewGuid();
        ConnectionNode Google(Guid id, string? link) => new()
        {
            Id = id,
            Name = "PC " + id.ToString("N")[..4],
            Host = string.Empty,
            Protocol = ConnectionProtocol.GoogleRemote,
            GoogleRemote = new GoogleRemoteSettings { DeviceUrl = link },
        };
        var app = new TestApp(new ConnectionDocument
        {
            Nodes =
            [
                Google(bad, "https://evil.example/access/session/rv-dropped-device?token=rv-dropped-query"),
                Google(blank, "   "),
                Google(good, TestApp.DeviceLink()),
            ],
        });

        var warning = Assert.Single(app.CatalogLog.At(Microsoft.Extensions.Logging.LogLevel.Warning));

        Assert.Contains("1 stored Google Remote device links", warning.Message, StringComparison.Ordinal);
        Assert.Contains(bad.ToString(), warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(blank.ToString(), warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(good.ToString(), warning.Message, StringComparison.Ordinal);
        Assert.Null(warning.Exception);
        foreach (var entry in app.CatalogLog.Entries)
        {
            Assert.DoesNotContain("evil.example", entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("rv-dropped", entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("token=", entry.Message, StringComparison.Ordinal);
        }

        Assert.Null(((ConnectionNode)app.Catalog.Find(bad)!).GoogleRemote!.DeviceUrl);
        Assert.False(app.CatalogService.IsReadOnly);
    }

    /// <summary>Nothing dropped (a device link, no link, a blank one): no warning.</summary>
    [Fact]
    public void Load_NothingDropped_LogsNoWarning()
    {
        var app = new TestApp(new ConnectionDocument
        {
            Nodes =
            [
                new ConnectionNode { Id = Guid.NewGuid(), Name = "집 PC", Host = string.Empty, Protocol = ConnectionProtocol.GoogleRemote, GoogleRemote = new GoogleRemoteSettings { DeviceUrl = TestApp.DeviceLink() } },
                new ConnectionNode { Id = Guid.NewGuid(), Name = "노트북", Host = string.Empty, Protocol = ConnectionProtocol.GoogleRemote, GoogleRemote = new GoogleRemoteSettings { DeviceUrl = " " } },
                new ConnectionNode { Id = Guid.NewGuid(), Name = "web-01", Host = "web-01.contoso.test" },
            ],
        });

        Assert.Empty(app.CatalogLog.At(Microsoft.Extensions.Logging.LogLevel.Warning));
        Assert.Equal(3, app.Catalog.Count);
    }

    [Fact]
    public async Task SaveAsync_StoreFails_ReportsTheErrorAndReturnsFalse()
    {
        var store = new ThrowingStore();
        var dialogs = new FakeDialogService();
        var service = new CatalogService(new ConnectionCatalog(store), new InMemoryConnectionStore(), dialogs, NullLogger<CatalogService>.Instance);
        service.Load();

        Assert.False(await service.SaveAsync());

        Assert.Equal(Strings.Error_CatalogSaveMessage, Assert.Single(dialogs.Errors).Message);
        await service.FlushAsync(TimeSpan.FromSeconds(1));
    }

    private sealed class ThrowingStore : IConnectionStore
    {
        public ConnectionDocument Load() => new();

        public void Save(ConnectionDocument doc) => throw new IOException("disk full");
    }
}

public sealed class AppSettingsServiceTests
{
    [Fact]
    public async Task Changes_AreWrittenInTheBackground()
    {
        var store = new InMemoryAppSettingsStore();
        var service = new AppSettingsService(store, NullLogger<AppSettingsService>.Instance);
        service.Load();
        var id = Guid.NewGuid();
        var changes = 0;
        service.Changed += (_, _) => changes++;

        service.SetTheme(ThemeMode.Dark);
        service.AddRecentConnection(id);
        service.AddRecentConnection(id);
        await service.FlushAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, changes);
        Assert.Equal(ThemeMode.Dark, store.Stored.Theme);
        Assert.Equal([id], store.Stored.RecentConnectionIds);
    }

    /// <summary>
    /// GR-07 (1st step handover), GR.md §9: the background write copies every setting, so changing the theme or the recent
    /// list never saves defaults over what the file holds — the Google Remote values stay for older builds, although this
    /// build no longer uses (or changes) them.
    /// </summary>
    [Fact]
    public async Task Changes_KeepTheGoogleRemoteSettings()
    {
        var store = new InMemoryAppSettingsStore
        {
            Stored = new AppSettings { GoogleRemoteDefaultLaunch = GoogleRemoteLaunch.InApp, GoogleRemoteBrowser = BrowserPreference.Edge },
        };
        var service = new AppSettingsService(store, NullLogger<AppSettingsService>.Instance);
        service.Load();

        service.SetTheme(ThemeMode.Dark);
        service.AddRecentConnection(Guid.NewGuid());
        await service.FlushAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(2, store.SaveCount);
        Assert.Equal(GoogleRemoteLaunch.InApp, store.Stored.GoogleRemoteDefaultLaunch);
        Assert.Equal(BrowserPreference.Edge, store.Stored.GoogleRemoteBrowser);
        Assert.Equal(ThemeMode.Dark, store.Stored.Theme);
    }

    /// <summary>
    /// GR.md §9 (2026-12-21, always in the app): nothing sets the Google Remote values any more — the service has no
    /// member for them, so the settings modal cannot write them over the stored ones.
    /// </summary>
    [Fact]
    public void Service_HasNoGoogleRemoteSetters()
    {
        var members = typeof(IAppSettingsService).GetMembers().Select(member => member.Name).ToList();

        Assert.DoesNotContain(members, name => name.Contains("GoogleRemote", StringComparison.Ordinal));
        Assert.Contains(nameof(IAppSettingsService.SetTheme), members);
    }

    [Fact]
    public async Task Load_UnreadableFile_UsesDefaultsAndDoesNotOverwrite()
    {
        var store = new BrokenSettingsStore();
        var service = new AppSettingsService(store, NullLogger<AppSettingsService>.Instance);

        service.Load();
        service.SetTheme(ThemeMode.Light);
        await service.FlushAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ThemeMode.Light, service.Current.Theme);
        Assert.Equal(0, store.SaveCount);
    }

    private sealed class BrokenSettingsStore : IAppSettingsStore
    {
        public int SaveCount { get; private set; }

        public AppSettings Load() => throw new DataStoreException(DataStoreErrorKind.InvalidFormat, "broken", null);

        public void Save(AppSettings s) => SaveCount++;
    }
}

/// <summary>
/// The app's container (AppServices.Build, ValidateOnBuild): every registration can be made — the Google Remote services
/// (GR step 2a) included — without starting the app. Nothing is opened or probed.
/// </summary>
public sealed class AppServicesCompositionTests
{
    [Fact]
    public void Container_IsValid_AndMakesTheGoogleRemoteServices()
    {
        var root = Path.Combine(Path.GetTempPath(), "RemoteView.Tests", Guid.NewGuid().ToString("N"));
        try
        {
            var paths = new AppPaths(Path.Combine(root, "data"), Path.Combine(root, "data", "logs"), AppDataLocation.EnvironmentOverride);

            using var services = AppServices.Build(paths, NullLoggerFactory.Instance);

            Assert.IsType<GoogleRemote.GoogleRemoteSessionFactory>(services.GetRequiredService<Sessions.IAppGoogleRemoteSessionFactory>());
            Assert.Same(services.GetRequiredService<IComponentProbe>(), services.GetRequiredService<IComponentProbe>());

            // Review fixes A1 and A3: one register of browser window searches and one UI thread context for the app.
            Assert.Same(services.GetRequiredService<GoogleRemote.BrowserWindowSearches>(), services.GetRequiredService<GoogleRemote.BrowserWindowSearches>());
            Assert.Same(services.GetRequiredService<UiThreadContext>(), services.GetRequiredService<UiThreadContext>());
            Assert.Same(services.GetRequiredService<GoogleRemote.IExternalWindows>(), services.GetRequiredService<GoogleRemote.IExternalWindows>());
            if (TestSwitches.Browser is null)
            {
                Assert.IsType<GoogleRemote.ExternalWindows>(services.GetRequiredService<GoogleRemote.IExternalWindows>());
            }

            // GR step 2b: the clipboard (the system one unless a UI test gave the app its own), and the modals that read it.
            Assert.Same(services.GetRequiredService<IClipboardText>(), services.GetRequiredService<IClipboardText>());
            if (TestSwitches.Clipboard is null)
            {
                Assert.IsType<Views.ClipboardText>(services.GetRequiredService<IClipboardText>());
            }

            // GR step 3: one WebView2 environment for every in-app session, which also clears their sign-in — made without
            // creating its folder (the first in-app session does) and without loading WebView2.
            var webViews = services.GetRequiredService<GoogleRemote.WebViewEnvironmentProvider>();
            Assert.Same(webViews, services.GetRequiredService<GoogleRemote.WebViewEnvironmentProvider>());
            Assert.Same(webViews, services.GetRequiredService<IInAppSignIn>());
            Assert.Equal(paths.WebViewDataDirectory, webViews.DataDirectory);
            Assert.False(Directory.Exists(paths.WebViewDataDirectory));
            Assert.Equal(0, webViews.OpenControls);

            // M8 step 2a (docs/plans/VPN.md §5.4): this PC's Tailscale — the real, read-only one unless a UI test describes
            // it —, its one gateway and the Remote Desktop check; making them checks nothing (D4).
            Assert.IsType<TailscaleStatusCache>(services.GetRequiredService<ITailscaleStatus>());
            Assert.Same(services.GetRequiredService<ITailscaleStatus>(), services.GetRequiredService<ITailscaleStatus>());
            Assert.Same(services.GetRequiredService<ITailscale>(), services.GetRequiredService<ITailscale>());
            Assert.Same(services.GetRequiredService<IRemoteDesktopHostProbe>(), services.GetRequiredService<IRemoteDesktopHostProbe>());
            if (TestSwitches.Tailscale is null)
            {
                Assert.IsType<Infrastructure.Tailscale.LocalTailscale>(services.GetRequiredService<ITailscale>());
            }

            if (TestSwitches.RdpHost is null)
            {
                Assert.IsType<Infrastructure.Components.RemoteDesktopHostProbe>(services.GetRequiredService<IRemoteDesktopHostProbe>());
            }

        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }
}

public sealed class SettingsViewModelTests
{
    private static SettingsViewModel Settings(FakeThemeService theme, FakeSystemLauncher launcher, FakeDialogService dialogs)
    {
        var app = new TestApp();
        return new(theme, launcher, dialogs, new AppInfo("0.1.0", @"C:\rv\data", @"C:\rv\data\logs", AppDataLocation.EnvironmentOverride), app.CatalogService, app.Store, app.Files, app.Workspace, app.SignIn, app.Tailscale, app.Components, app.RdpHost, app.Clipboard);
    }

    [Fact]
    public void Theme_Selected_IsAppliedImmediately()
    {
        var theme = new FakeThemeService();
        var settings = Settings(theme, new FakeSystemLauncher(), new FakeDialogService());

        settings.Theme = ThemeMode.Dark;
        settings.Theme = ThemeMode.Dark;

        Assert.Equal([ThemeMode.Dark], theme.Applied);
        Assert.Null(settings.PrimaryText);
        Assert.Equal(Strings.Common_Close, settings.SecondaryText);
    }

    [Fact]
    public async Task OpenFolders_UseTheLauncherAndReportFailures()
    {
        var launcher = new FakeSystemLauncher();
        var dialogs = new FakeDialogService();
        var settings = Settings(new FakeThemeService(), launcher, dialogs);

        await settings.OpenDataFolderCommand.ExecuteAsync(null);
        launcher.Succeeds = false;
        await settings.OpenLogFolderCommand.ExecuteAsync(null);

        Assert.Equal([@"C:\rv\data", @"C:\rv\data\logs"], launcher.Opened);
        Assert.Equal(@"C:\rv\data\logs", Assert.Single(dialogs.Errors).Detail);
        Assert.Equal(Strings.Settings_LocationOverride, settings.DataLocationNote);
    }

    /// <summary>VP-01, VP-04 (docs/plans/VPN.md D9): '외부 접속' sits between 'Google 원격' and '단축키'.</summary>
    [Fact]
    public void Sections_IncludeRemoteAccess_BetweenGoogleRemoteAndShortcuts()
    {
        var settings = Settings(new FakeThemeService(), new FakeSystemLauncher(), new FakeDialogService());

        var keys = settings.Sections.Select(section => section.Key).ToList();
        var index = keys.IndexOf(SettingsSection.RemoteAccess);

        Assert.Equal(SettingsSection.GoogleRemote, keys[index - 1]);
        Assert.Equal(SettingsSection.Shortcuts, keys[index + 1]);
        var item = settings.Sections[index];
        Assert.Equal("외부 접속", item.Label);
        Assert.Equal("Modal.Settings.Section.RemoteAccess", item.AutomationId);
    }

    [Fact]
    public void Shortcuts_ListEverySidebarShortcutAsKeys()
    {
        var settings = Settings(new FakeThemeService(), new FakeSystemLauncher(), new FakeDialogService());

        Assert.Contains(settings.Shortcuts, entry => entry.Action == Strings.Sidebar_Connections && entry.Keys.SequenceEqual(["Ctrl", "K"]));
        Assert.Contains(settings.Shortcuts, entry => entry.Action == Strings.Sidebar_Settings && entry.Keys.SequenceEqual(["Ctrl", ","]));
        Assert.Contains(settings.Shortcuts, entry => entry.Action == Strings.Sidebar_FullScreen && entry.Keys.SequenceEqual(["F11"]));
    }
}

/// <summary>
/// MVVM boundary (CLAUDE.md rule 7): view models and the session layer never touch WPF, WinForms, WPF-UI, MSTSCLib or
/// WebView2 (GR, ARCHITECTURE §5A); they know Google Remote sessions only through Core's contracts, not the App's
/// GoogleRemote types; and the browser window session (A) is Win32 behind IExternalWindows only, no UI framework.
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly string[] ForbiddenAssemblies =
    [
        "PresentationFramework", "PresentationCore", "WindowsBase", "System.Windows.Forms", "Wpf.Ui", "MSTSCLib",
        "Microsoft.Web.WebView2.Core", "Microsoft.Web.WebView2.Wpf", "Microsoft.Web.WebView2.WinForms",
    ];

    [Fact]
    public void ViewModels_DoNotReferenceUiFrameworkTypes()
    {
        // The session layer (workspace, layout, session and pane view models) is view-model code too.
        var viewModels = ViewModelTypes();
        Assert.Contains(viewModels, type => type.Name == "SessionWorkspace");
        Assert.Contains(viewModels, type => type.Name == "ComponentsViewModel");
        Assert.Empty(Violations(viewModels, used => ForbiddenAssemblies.Contains(used.Assembly.GetName().Name)));
    }

    /// <summary>The view models know Core's IGoogleRemoteSession (and the App's IBrowserWindowSession), never the sessions themselves.</summary>
    [Fact]
    public void ViewModels_DoNotReferenceTheGoogleRemoteImplementation()
    {
        Assert.Empty(Violations(ViewModelTypes(), used => used.Namespace == "RemoteView.App.GoogleRemote"));
    }

    /// <summary>
    /// The browser window session, its factory and its Win32 boundary use no UI framework. The in-app family (GR step 3:
    /// <c>WebView*</c> and its view contracts <c>IWeb*</c>, nested types included) hosts WPF controls and is the only one.
    /// </summary>
    [Fact]
    public void GoogleRemoteSessions_DoNotReferenceUiFrameworkTypes()
    {
        var sessions = typeof(ShellViewModel).Assembly.GetTypes()
            .Where(type => type.Namespace == "RemoteView.App.GoogleRemote" && !IsWebViewFamily(type))
            .ToList();
        Assert.Contains(sessions, type => type.Name == "ExternalBrowserSession");
        Assert.Contains(sessions, type => type.Name == "GoogleRemoteSessionFactory");
        Assert.Empty(Violations(sessions, used => ForbiddenAssemblies.Contains(used.Assembly.GetName().Name)));
    }

    /// <summary>
    /// D14 / CLAUDE.md tech stack: WebView2 types never leave <c>RemoteView.App.GoogleRemote</c> — no other App type
    /// (views and view models included) names one in a field, property, method or base type. So nothing but an in-app
    /// session reaches the WebView2 assemblies.
    /// </summary>
    [Fact]
    public void WebView2Types_StayInsideTheGoogleRemoteNamespace()
    {
        string[] webView2 = ["Microsoft.Web.WebView2.Core", "Microsoft.Web.WebView2.Wpf", "Microsoft.Web.WebView2.WinForms"];
        var outside = typeof(ShellViewModel).Assembly.GetTypes()
            .Where(type => type.Namespace != "RemoteView.App.GoogleRemote")
            .ToList();
        Assert.Contains(outside, type => type.Name == "SessionView");
        Assert.Empty(Violations(outside, used => webView2.Contains(used.Assembly.GetName().Name)));

        // …and inside it, only the in-app family names them.
        var family = typeof(ShellViewModel).Assembly.GetTypes()
            .Where(type => type.Namespace == "RemoteView.App.GoogleRemote" && !IsWebViewFamily(type))
            .ToList();
        Assert.Empty(Violations(family, used => webView2.Contains(used.Assembly.GetName().Name)));
    }

    /// <summary>The in-app (WebView2) family of the GoogleRemote namespace, judged by the outermost declaring type.</summary>
    private static bool IsWebViewFamily(Type type)
    {
        var outer = type;
        while (outer.DeclaringType is { } declaring)
        {
            outer = declaring;
        }

        return outer.Name.StartsWith("WebView", StringComparison.Ordinal) || outer.Name.StartsWith("IWeb", StringComparison.Ordinal);
    }

    private static List<Type> ViewModelTypes() =>
        [.. typeof(ShellViewModel).Assembly.GetTypes()
            .Where(type => type.Namespace?.StartsWith("RemoteView.App.ViewModels", StringComparison.Ordinal) == true
                || type.Namespace == "RemoteView.App.Sessions")];

    private static List<string> Violations(IEnumerable<Type> types, Func<Type, bool> forbidden)
    {
        var violations = new List<string>();
        foreach (var type in types)
        {
            foreach (var used in UsedTypes(type))
            {
                if (forbidden(used))
                {
                    violations.Add($"{type.FullName} uses {used.FullName} ({used.Assembly.GetName().Name})");
                }
            }
        }

        return violations;
    }

    /// <summary>
    /// Every type <paramref name="type"/> names in its base type, interfaces, fields, properties, events and method or
    /// constructor signatures — with what is inside them (review fix n4): generic arguments (<c>Task&lt;X&gt;</c>,
    /// <c>Func&lt;Guid, X&gt;</c>), array, pointer and by-ref element types.
    /// </summary>
    private static IEnumerable<Type> UsedTypes(Type type) => DeclaredTypes(type).SelectMany(Expand).Distinct();

    private static IEnumerable<Type> DeclaredTypes(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        if (type.BaseType is { } baseType)
        {
            yield return baseType;
        }

        foreach (var contract in type.GetInterfaces())
        {
            yield return contract;
        }

        foreach (var field in type.GetFields(all))
        {
            yield return field.FieldType;
        }

        foreach (var property in type.GetProperties(all))
        {
            yield return property.PropertyType;
        }

        foreach (var @event in type.GetEvents(all))
        {
            if (@event.EventHandlerType is { } handler)
            {
                yield return handler;
            }
        }

        foreach (var method in type.GetMethods(all))
        {
            yield return method.ReturnType;
            foreach (var parameter in method.GetParameters())
            {
                yield return parameter.ParameterType;
            }
        }

        foreach (var constructor in type.GetConstructors(all))
        {
            foreach (var parameter in constructor.GetParameters())
            {
                yield return parameter.ParameterType;
            }
        }
    }

    /// <summary>A type with everything it is made of: element types and generic arguments, all the way down.</summary>
    private static IEnumerable<Type> Expand(Type type)
    {
        yield return type;
        if (type.HasElementType && type.GetElementType() is { } element)
        {
            foreach (var inner in Expand(element))
            {
                yield return inner;
            }
        }

        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                foreach (var inner in Expand(argument))
                {
                    yield return inner;
                }
            }
        }
    }

    /// <summary>n4: the check sees through generics — a WebView2 type inside Task&lt;…&gt; or Func&lt;…&gt; is found.</summary>
    [Fact]
    public void UsedTypes_SeeGenericArgumentsAndElementTypes()
    {
        var used = UsedTypes(typeof(GoogleRemote.WebViewEnvironmentProvider)).ToList();

        Assert.Contains(typeof(Microsoft.Web.WebView2.Core.CoreWebView2Environment), used); // Task<CoreWebView2Environment> GetAsync()
        Assert.Contains(typeof(Microsoft.Web.WebView2.Core.CoreWebView2Environment), Expand(typeof(Func<Guid, Microsoft.Web.WebView2.Core.CoreWebView2Environment[]>)));
        Assert.Contains(typeof(Guid), Expand(typeof(Func<Guid, string>)));
    }
}
