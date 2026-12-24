using Microsoft.Extensions.Logging;
using RemoteView.App.GoogleRemote;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.App.Tests;

/// <summary>Collects what every logger it made writes (message, and the exception text when there is one).</summary>
internal sealed class CollectingLoggerFactory : ILoggerFactory
{
    private readonly Lock _gate = new();
    private readonly List<(string Category, LogLevel Level, string Text)> _entries = [];

    public IReadOnlyList<(string Category, LogLevel Level, string Text)> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public ILogger CreateLogger(string categoryName) => new CollectingLogger(this, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    private void Add(string category, LogLevel level, string text)
    {
        lock (_gate)
        {
            _entries.Add((category, level, text));
        }
    }

    private sealed class CollectingLogger(CollectingLoggerFactory owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            owner.Add(category, logLevel, formatter(state, exception) + (exception is null ? string.Empty : " | " + exception));
    }
}

/// <summary>
/// GR-08, D10, ARCHITECTURE §5A '로그 규칙': the log of Google Remote never holds a whole device link or id, a URL query or
/// fragment — only the short id (last 8 characters) — nor anything the clipboard held (GR step 2b). Covers quick connect
/// (typed link, clipboard link, device list), the editor's clipboard offer through "연결 저장", the workspace, the session
/// factory and every path of a browser window session (found, front, closed, reopened, missing browser, failed start,
/// closed tab).
/// </summary>
public sealed class GoogleRemoteLoggingTests
{
    private const string SecretId = "rv-secret-device-id-0123456789abcdef";
    private const string ShortId = "89abcdef";
    private const string QueryValue = "secret-query-value";

    /// <summary>Text on the clipboard that is no device link (a copied secret): read, dropped, never logged.</summary>
    private const string ClipboardSecret = "Dummy-clipboard-secret-RV";

    /// <summary>A device link on the clipboard: its id and query must not reach the log either (only its short id).</summary>
    private const string ClipboardId = "rv-clipboard-device-fedcba9876543210";

    private const string ClipboardQuery = "clipboard-query-value";

    [Fact]
    public async Task Logs_HaveNoFullDeviceIdQueryOrClipboardText()
    {
        var loggers = new CollectingLoggerFactory();
        var link = TestApp.DeviceLink(SecretId);

        // Quick connect through the real workspace: the link comes with a query and a fragment.
        var app = new TestApp();
        var quick = new QuickConnectViewModel(app.CatalogService, app.Sessions, app.Clipboard, app.Dialogs) { Address = link + "?token=" + QueryValue + "#frag" };
        await quick.PrimaryCommand.ExecuteAsync(null);
        Assert.True(quick.Result);
        var opened = Assert.Single(app.Sessions.Sessions);
        Assert.Equal("Google 원격 · " + ShortId, opened.Title);

        // The clipboard (GR-04): first a copied secret (no device link: never offered), then a device link with a query
        // and a fragment. Quick connect reads it when it opens and connects with it (and opens the device list); the editor
        // of "연결 저장" reads it too and saves the connection with it.
        app.Clipboard.Text = ClipboardSecret;
        var noOffer = new QuickConnectViewModel(app.CatalogService, app.Sessions, app.Clipboard, app.Dialogs);
        Assert.False(noOffer.ShowsClipboardOffer);
        noOffer.OpenDeviceListCommand.Execute(null);
        app.Clipboard.Text = TestApp.DeviceLink(ClipboardId) + "?q=" + ClipboardQuery + "#clipfrag";
        var fromClipboard = new QuickConnectViewModel(app.CatalogService, app.Sessions, app.Clipboard, app.Dialogs);
        fromClipboard.UseClipboardLinkCommand.Execute(null);
        await fromClipboard.PrimaryCommand.ExecuteAsync(null);
        Assert.True(fromClipboard.Result);
        var clipboardSession = app.Sessions.Sessions[^1];
        app.UseRealModals();
        app.Dialogs.OnShowAsync = async (viewModel, _) =>
        {
            var editor = Assert.IsType<ConnectionEditorViewModel>(viewModel);
            editor.DeviceUrlText = string.Empty;
            editor.UseClipboardLinkCommand.Execute(null);
            await editor.PrimaryCommand.ExecuteAsync(null);
            return editor.Result;
        };
        await app.Sessions.SaveConnectionAsync(clipboardSession);
        Assert.NotNull(clipboardSession.ConnectionId);
        Assert.Equal(4, app.Clipboard.Reads); // Each modal read it once: three quick connects and the editor.

        // A browser window session made by the real factory, through every path it logs.
        var windows = new FakeExternalWindows();
        windows.OnStart = () => windows.Show("chrome.exe", 0x1001);
        var time = new ManualTimeProvider();
        var probe = new FakeComponentProbe();
        var connection = opened.Connection;
        var session = Session(connection, probe, windows, time, loggers);
        session.Connect();
        time.Advance(ExternalBrowserSession.FindInterval);
        Assert.True(session.BringToFront());
        windows.Close(0x1001);
        time.Advance(ExternalBrowserSession.AliveInterval);
        session.Reconnect();
        windows.Show("chrome.exe", 0x1002);
        windows.Show("chrome.exe", 0x1003);
        time.Advance(ExternalBrowserSession.FindInterval); // Two new windows: not tracked.
        session.Disconnect();
        await session.CloseAsync(TimeSpan.FromSeconds(5));

        windows.StartSucceeds = false;
        Session(connection, probe, windows, time, loggers).Connect();
        probe.Set(RemoteComponent.Edge, false);
        probe.Set(RemoteComponent.Chrome, false);
        Session(connection, probe, windows, time, loggers).Connect();

        // The factory: in the app (whatever way the connection was stored with), and the emergency browser window; the
        // workspace's [브라우저로 열기] and [앱 안에서 다시 열기] of the quick session.
        var factory = Factory(probe, windows, time, loggers);
        _ = factory.Create(connection with { GoogleRemote = connection.GoogleRemote! with { Launch = GoogleRemoteLaunch.Browser } });
        _ = factory.CreateBrowserWindow(connection);
        app.Sessions.OpenInBrowser(app.Sessions.Sessions[0]);
        app.Sessions.ReopenInApp(app.Sessions.Sessions.Single(session => session.IsExternal));

        var texts = loggers.Entries.Select(entry => entry.Text)
            .Concat(app.WorkspaceLog.Entries.Select(entry => entry.Message + entry.Exception))
            .ToList();
        Assert.True(texts.Count >= 10, "Every path should have logged something.");
        Assert.Contains(texts, text => text.Contains("…" + ShortId, StringComparison.Ordinal));
        Assert.Contains(texts, text => text.Contains("Google 원격 · 76543210", StringComparison.Ordinal)); // The clipboard link's session.
        Assert.Contains(texts, text => text.Contains("saved as connection", StringComparison.Ordinal));
        Assert.Contains(texts, text => text.Contains("opening in a browser window this time", StringComparison.Ordinal));
        Assert.Contains(texts, text => text.Contains("reopening in the app", StringComparison.Ordinal));
        foreach (var text in texts)
        {
            Assert.DoesNotContain(SecretId, text, StringComparison.Ordinal);
            Assert.DoesNotContain("0123456789", text, StringComparison.Ordinal);
            Assert.DoesNotContain("/access/session", text, StringComparison.Ordinal);
            Assert.DoesNotContain(QueryValue, text, StringComparison.Ordinal);
            Assert.DoesNotContain("token=", text, StringComparison.Ordinal);
            Assert.DoesNotContain("#frag", text, StringComparison.Ordinal);

            // Nothing the clipboard held: neither the copied secret nor the copied link's id, query or fragment.
            Assert.DoesNotContain(ClipboardSecret, text, StringComparison.Ordinal);
            Assert.DoesNotContain(ClipboardId, text, StringComparison.Ordinal);
            Assert.DoesNotContain("fedcba98", text, StringComparison.Ordinal);
            Assert.DoesNotContain(ClipboardQuery, text, StringComparison.Ordinal);
            Assert.DoesNotContain("#clipfrag", text, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// GR.md §9: the factory says which way each session opens — in the app (also a connection stored as a browser window
    /// by an older build), or the emergency browser window — by session id only.
    /// </summary>
    [Fact]
    public void Factory_SaysWhichWayEachSessionOpens_BySessionIdOnly()
    {
        var loggers = new CollectingLoggerFactory();
        var app = new TestApp();
        var factory = Factory(new FakeComponentProbe(), new FakeExternalWindows(), new ManualTimeProvider(), loggers);
        var stored = app.GoogleQuick(SecretId) with { GoogleRemote = new GoogleRemoteSettings { DeviceUrl = TestApp.DeviceLink(SecretId), Launch = GoogleRemoteLaunch.Browser } };

        var inApp = factory.Create(stored);
        var browser = factory.CreateBrowserWindow(stored);

        var lines = loggers.Entries
            .Where(entry => entry.Level == LogLevel.Information && entry.Category == typeof(GoogleRemoteSessionFactory).FullName)
            .Select(entry => entry.Text)
            .ToList();
        Assert.Equal(2, lines.Count);
        Assert.Contains(inApp.Id.ToString(), lines[0], StringComparison.Ordinal);
        Assert.EndsWith("opens in the app", lines[0], StringComparison.Ordinal);
        Assert.Contains(browser.Id.ToString(), lines[1], StringComparison.Ordinal);
        Assert.Contains("opens in a browser window this time", lines[1], StringComparison.Ordinal);
        Assert.All(lines, line => Assert.DoesNotContain("0123456789", line, StringComparison.Ordinal));
    }

    [Fact]
    public void Factory_RdpConnection_Throws()
    {
        var app = new TestApp();
        var factory = Factory(new FakeComponentProbe(), new FakeExternalWindows(), new ManualTimeProvider(), new CollectingLoggerFactory());

        Assert.Throws<ArgumentException>(() => factory.Create(app.Quick()));
        Assert.Throws<ArgumentException>(() => factory.CreateBrowserWindow(app.Quick()));
    }

    /// <summary>
    /// GR.md §9: the browser setting an older build stored ("edge") is never read — the emergency browser window always
    /// picks the browser automatically (D16: the default browser, Chrome on this PC), at every start.
    /// </summary>
    [Fact]
    public void Factory_BrowserWindow_NeverReadsTheStoredBrowserSetting()
    {
        var app = new TestApp();
        app.SettingsStore.Stored = new AppSettings { GoogleRemoteBrowser = BrowserPreference.Edge };
        app.Settings.Load();
        var probe = new FakeComponentProbe();
        var windows = new FakeExternalWindows();
        var factory = Factory(probe, windows, new ManualTimeProvider(), new CollectingLoggerFactory());
        var session = factory.CreateBrowserWindow(app.GoogleQuick());

        session.Connect();
        probe.SetDefault(BrowserKind.Edge); // The default browser changed: the next start follows it.
        session.Reconnect();

        Assert.Equal([FakeComponentProbe.ChromePath, FakeComponentProbe.EdgePath], windows.Started.Select(start => start.Executable));
    }

    private static GoogleRemoteSessionFactory Factory(
        IComponentProbe probe,
        FakeExternalWindows windows,
        ManualTimeProvider time,
        CollectingLoggerFactory loggers) =>
        new(probe, windows, new BrowserWindowSearches(), time, loggers, new ImmediateSynchronizationContext(), _ => new FakeWebViewControl(), () => "159.0.4402.55", new FakeSystemLauncher());

    private static ExternalBrowserSession Session(
        ResolvedConnection connection,
        IComponentProbe probe,
        FakeExternalWindows windows,
        ManualTimeProvider time,
        CollectingLoggerFactory loggers) =>
        new(connection, probe, windows, new BrowserWindowSearches(), time, new ImmediateSynchronizationContext(), loggers.CreateLogger<ExternalBrowserSession>());
}
