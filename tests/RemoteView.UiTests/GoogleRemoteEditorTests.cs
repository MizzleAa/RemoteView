using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using RemoteView.Core.Model;
using RemoteView.Infrastructure.Storage;

namespace RemoteView.UiTests;

/// <summary>
/// GR-01, GR-04, GR-05, GR-07 in the app (docs/plans/GR.md step 2b and §9): the connection list with Google Remote rows,
/// the Google 원격 editor (edit and new, with the clipboard offer — no way of opening to choose since the user decision of
/// 2026-12-21 "항상 앱 안"), the settings section (no way of opening, no browser), and quick connect's device list and
/// clipboard link, which open in the app. In-app sessions open about:blank instead of Google (REMOTEVIEW_TEST_GOOGLE_START,
/// on by default in <see cref="AppSession.Launch"/>), the emergency browser is simulated (REMOTEVIEW_TEST_BROWSER — no
/// browser starts, no Google page opens) and the app gets a clipboard of its own (REMOTEVIEW_TEST_CLIPBOARD — the system
/// clipboard is never read or written); every test first waits for the app's warnings that its switches are on. The list
/// and editor test reports the WebView2 runtime missing (REMOTEVIEW_TEST_COMPONENTS) so the editor shows its components
/// notice. Device links are made up. Snapshots: empty-state-google, connection-list-google, connection-editor-google(-new),
/// settings-google — light and dark.
/// </summary>
[Trait("Category", "UI")]
public sealed class GoogleRemoteEditorTests
{
    /// <summary>The device of the seeded connection "집 PC" (made up).</summary>
    private const string StoredLink = "https://remotedesktop.google.com/access/session/rv-ui-test-device-0000beef";

    /// <summary>What the app's own clipboard holds: another made-up device.</summary>
    private const string ClipboardLink = "https://remotedesktop.google.com/access/session/rv-ui-clip-device-0000c1ab";

    private static readonly Guid Home = new("0f6b1c2a-0000-4000-8000-0000000000b1");
    private static readonly Guid HomePc = new("0f6b1c2a-0000-4000-8000-0000000000b2");
    private static readonly Guid Laptop = new("0f6b1c2a-0000-4000-8000-0000000000b3");
    private static readonly Guid Office = new("0f6b1c2a-0000-4000-8000-0000000000b4");
    private static readonly Guid Web01 = new("0f6b1c2a-0000-4000-8000-0000000000b5");
    private static readonly Guid Db01 = new("0f6b1c2a-0000-4000-8000-0000000000b6");

    /// <summary>
    /// The empty state's recent connections with Google Remote ones → the list (their rows; the .rdp export is off for
    /// them) → the editor of "집 PC" (kind read-only, its link, the clipboard offer, the WebView2 notice, no RDP fields and
    /// no way of opening) → a new Google 원격 connection made with the clipboard link, saved to open in the app → the
    /// settings' Google 원격 section ([구성 요소 점검…] and the sign-in only; the components modal: WebView2 first).
    /// </summary>
    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void ListEditorAndSettings_GoogleRemote(ThemeMode theme)
    {
        var name = theme.ToString().ToLowerInvariant();
        var data = AppSession.NewDataDirectory();
        try
        {
            Seed(data, theme);
            using var app = AppSession.Launch(data, Switches(webView2Missing: true));
            WaitForSwitches(app);
            app.WaitUntil(() => app.Visible("EmptyState.Recent.Item").Count == 3, "the three recent connections");
            Assert.NotNull(AppSession.WaitForName(app.Find("EmptyState.Recent"), "집 PC"));
            app.Capture($"empty-state-google-{name}");

            // The list: Google 원격 rows like the others; with only them selected there is nothing to export.
            var list = app.OpenFromSidebar("Sidebar.Connections", "Modal.ConnectionList");
            AppSession.Select(TreeItem(app, list, "집 PC"));
            app.WaitUntil(() => app.FindIn(list, "Modal.Primary").IsEnabled, "the connect button");
            AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.More"));
            Assert.False(app.FindMenuItem("Modal.ConnectionList.More.ExportRdp").IsEnabled);
            app.Press(FlaUI.Core.WindowsAPI.VirtualKeyShort.ESCAPE);
            app.WaitUntil(() => !app.IsMenuItemShown("Modal.ConnectionList.More.ExportRdp"), "the ⋯ menu to close");
            app.Capture($"connection-list-google-{name}");

            // The editor of "집 PC" (stored as 'browser' by an older build's default): the Google 원격 form, no way of
            // opening to choose (GR.md §9) — and, the WebView2 runtime missing, the components notice.
            AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.Edit"));
            var editor = app.WaitForModal("Modal.ConnectionEditor");
            Assert.Equal("Google 원격", app.FindIn(editor, "Modal.ConnectionEditor.ProtocolText").Name);
            Assert.Equal(StoredLink, Value(app.FindIn(editor, "Modal.ConnectionEditor.DeviceUrl")));
            Assert.Null(app.TryFind(editor, "Modal.ConnectionEditor.Launch.Browser"));
            Assert.Null(app.TryFind(editor, "Modal.ConnectionEditor.Launch.InApp"));
            Assert.Empty(AppSession.Visible(editor, "Modal.ConnectionEditor.Host"));
            Assert.Empty(AppSession.Visible(editor, "Modal.ConnectionEditor.Credentials.Mode"));
            Assert.Empty(AppSession.Visible(editor, "Modal.ConnectionEditor.Nav"));
            Assert.Empty(AppSession.Visible(editor, "Modal.ConnectionEditor.Protocol.Rdp")); // The kind cannot change.
            app.WaitUntil(() => AppSession.Visible(editor, "Modal.ConnectionEditor.ComponentNotice").Count == 1, "the WebView2 notice");
            var offer = app.FindIn(editor, "Modal.ConnectionEditor.DeviceUrlFromClipboard");
            Assert.False(offer.IsOffscreen); // Shown (not hidden).

            // The whole Google 원격 form fits at 100% without scrolling.
            app.AssertFitsWithoutScrolling(
                editor,
                SnapshotTests.BasicScroll,
                SnapshotTests.EditorFields("Name", "DeviceUrlFromClipboard", "DeviceUrl", "ComponentNotice", "ComponentNotice.Open", "Folder", "Description", "GoogleNoSecrets"),
                "Editing 집 PC (Google 원격)");

            app.Capture($"connection-editor-google-{name}");
            app.CloseModal(editor);

            // A new Google 원격 connection with the clipboard's link.
            AppSession.Invoke(app.FindIn(list, "Modal.ConnectionList.NewConnection"));
            editor = app.WaitForModal("Modal.ConnectionEditor");
            Assert.True(app.FindIn(editor, "Modal.ConnectionEditor.Protocol.Rdp").AsRadioButton().IsChecked);
            AppSession.Select(app.FindIn(editor, "Modal.ConnectionEditor.Protocol.GoogleRemote"));
            var link = app.FindIn(editor, "Modal.ConnectionEditor.DeviceUrl");
            app.WaitUntil(() => !link.IsOffscreen, "the Google 원격 form");
            Assert.Empty(AppSession.Visible(editor, "Modal.ConnectionEditor.Host"));
            AppSession.SetText(app.FindIn(editor, "Modal.ConnectionEditor.Name"), "회의실 PC");
            AppSession.Invoke(app.FindIn(editor, "Modal.ConnectionEditor.DeviceUrlFromClipboard"));
            app.WaitUntil(() => Value(link) == ClipboardLink, "the clipboard link in the field");

            // The offer goes (collapsed: it leaves the automation tree) and the keyboard focus moves to the link (m2).
            app.WaitUntil(() => AppSession.Visible(editor, "Modal.ConnectionEditor.DeviceUrlFromClipboard").Count == 0, "the offer to go");
            app.WaitForFocus("Modal.ConnectionEditor.DeviceUrl");
            app.Capture($"connection-editor-google-new-{name}");

            // The tallest Google 원격 form — a new connection (the kind selector on top) with the components notice — still
            // fits at 100% without scrolling. Saved as it is: it opens in the app (GR.md §9).
            Assert.Single(AppSession.Visible(editor, "Modal.ConnectionEditor.ComponentNotice"));
            app.AssertFitsWithoutScrolling(
                editor,
                SnapshotTests.BasicScroll,
                SnapshotTests.EditorFields("Name", "DeviceUrl", "ComponentNotice", "ComponentNotice.Open", "Folder", "Description", "GoogleNoSecrets"),
                "New Google 원격 connection with the components notice");
            AppSession.Invoke(app.FindIn(editor, "Modal.Primary"));
            app.WaitForClosed("Modal.ConnectionEditor");
            Assert.NotNull(TreeItem(app, list, "회의실 PC"));
            app.CloseModal(list);
            app.WaitUntil(() => FileContains(Path.Combine(data, "connections.json"), "rv-ui-clip-device-0000c1ab"), "the new connection to be saved");
            Assert.True(FileContains(Path.Combine(data, "connections.json"), "\"launch\": \"inApp\""), "A new connection is saved to open in the app.");

            // Settings → Google 원격: [구성 요소 점검…] and the in-app sign-in; no way of opening, no browser (GR.md §9).
            var settings = app.OpenFromSidebar("Sidebar.Settings", "Modal.Settings");
            AppSession.Select(app.FindIn(settings, "Modal.Settings.Section.GoogleRemote"));
            var check = app.FindIn(settings, "Modal.Settings.GoogleRemote.CheckComponents");
            app.WaitUntil(() => !check.IsOffscreen, "the Google 원격 section");
            foreach (var removed in new[] { "Launch.Browser", "Launch.InApp", "Browser.Auto", "Browser.Edge", "Browser.Chrome" })
            {
                Assert.Null(app.TryFind(settings, "Modal.Settings.GoogleRemote." + removed));
            }

            Assert.True(app.FindIn(settings, "Modal.Settings.GoogleRemote.ClearSignIn").IsEnabled); // No in-app session is open.
            Assert.Empty(AppSession.Visible(settings, "Modal.Settings.GoogleRemote.ClearSignInBusy"));
            app.Capture($"settings-google-{name}");

            // The components: WebView2 first and needed (reported missing here), then the browsers (only the emergency
            // '브라우저로 열기' uses them: the simulated PC has Edge) and this PC's host — the footer says what it means.
            AppSession.Invoke(check);
            var components = app.WaitForModal("Modal.Components");
            var webView2 = app.FindIn(components, "Modal.Components.Row.WebView2Runtime");
            var edge = app.FindIn(components, "Modal.Components.Row.Edge");
            Assert.True(webView2.BoundingRectangle.Top < edge.BoundingRectangle.Top, "The WebView2 row comes first.");
            Assert.Equal("없음", webView2.Properties.ItemStatus.Value);
            Assert.False(app.FindIn(components, "Modal.Components.Download.WebView2Runtime").IsOffscreen);
            Assert.Equal("100.0.0.0", edge.Properties.ItemStatus.Value);
            Assert.Equal("없음", app.FindIn(components, "Modal.Components.Row.Chrome").Properties.ItemStatus.Value);
            Assert.Equal("앱 안에서 열 수 없습니다", app.FindIn(components, "Modal.FooterNote").Name);
            AppSession.Invoke(app.FindIn(components, "Modal.Primary")); // [닫기]
            app.WaitForClosed("Modal.Components");
            app.CloseModal(settings);

            Assert.DoesNotContain("rv-ui-clip-device", app.ReadLog(), StringComparison.Ordinal);
            Assert.DoesNotContain("rv-ui-test-device", app.ReadLog(), StringComparison.Ordinal);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>
    /// GR-04, GR-05: quick connect offers the clipboard's device link and opens the device list without a link (a tab
    /// named "Google 원격"); the clipboard link opens its device. Both open in the app (about:blank stands for Google), no
    /// browser starts. The log has only the short ids.
    /// </summary>
    [Fact]
    public void QuickConnect_DeviceListAndClipboardLink_OpenInTheApp()
    {
        var data = AppSession.NewDataDirectory();
        try
        {
            TestData.SeedSettings(data, ThemeMode.Light);
            using var app = AppSession.Launch(data, Switches(webView2Missing: false));
            WaitForSwitches(app);
            app.WaitUntil(() => app.CountInLog("Test switch " + AppSession.GoogleStartVariable + " is on") == 1, "the about:blank start page (a Debug build of the app)");

            var quick = app.OpenFromSidebar("Sidebar.QuickConnect", "Modal.QuickConnect");
            Assert.False(app.FindIn(quick, "Modal.QuickConnect.FromClipboard").IsOffscreen);
            AppSession.Invoke(app.FindIn(quick, "Modal.QuickConnect.GoogleDeviceList"));
            app.WaitForClosed("Modal.QuickConnect");
            app.WaitUntil(() => SessionLayoutTests.TabNames(app).SequenceEqual(["Google 원격"]), "the device list tab");
            app.WaitUntil(() => app.CountInLog("WebView2 browser ready") == 1, "the device list to open in the app");
            WaitForWebHost(app);

            quick = app.OpenFromSidebar("Sidebar.QuickConnect", "Modal.QuickConnect");
            AppSession.Invoke(app.FindIn(quick, "Modal.QuickConnect.FromClipboard"));
            app.WaitUntil(() => Value(app.FindIn(quick, "Modal.QuickConnect.Address")) == ClipboardLink, "the clipboard link as the address");
            app.WaitUntil(() => AppSession.Visible(quick, "Modal.QuickConnect.FromClipboard").Count == 0, "the offer to go");
            app.WaitForFocus("Modal.QuickConnect.Address"); // Review fix m2: not on the button that went away.
            Assert.Empty(AppSession.Visible(quick, "Modal.QuickConnect.AddUserName")); // A device link has no user name.
            AppSession.Invoke(app.FindIn(quick, "Modal.Primary"));
            app.WaitForClosed("Modal.QuickConnect");
            app.WaitUntil(() => SessionLayoutTests.TabNames(app).Contains("Google 원격 · 0000c1ab"), "the clipboard device's tab");
            app.WaitUntil(() => app.CountInLog("WebView2 browser ready") == 2, "the device to open in the app");
            WaitForWebHost(app);
            Assert.Equal(2, app.CountInLog("opens in the app"));
            Assert.Equal(0, app.CountInLog("Test browser: started without a process"));

            var log = app.ReadLog();
            Assert.Contains("0000c1ab", log, StringComparison.Ordinal);
            Assert.DoesNotContain("rv-ui-clip-device", log, StringComparison.Ordinal);
            Assert.DoesNotContain("/access/session/", log, StringComparison.Ordinal);
        }
        finally
        {
            AppSession.DeleteDirectory(data);
        }
    }

    /// <summary>
    /// The simulated browser (Edge only), the app's own clipboard and — <paramref name="webView2Missing"/> — no WebView2
    /// runtime (the editor's notice; in-app sessions would then show its error screen and start no browser). In-app sessions
    /// open about:blank (the default of <see cref="AppSession.Launch"/>).
    /// </summary>
    private static Dictionary<string, string> Switches(bool webView2Missing)
    {
        var switches = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["REMOTEVIEW_TEST_BROWSER"] = "fake",
            ["REMOTEVIEW_TEST_CLIPBOARD"] = ClipboardLink,
        };
        if (webView2Missing)
        {
            switches["REMOTEVIEW_TEST_COMPONENTS"] = "missing:WebView2Runtime";
        }

        return switches;
    }

    /// <summary>A build that ignores the switches (Release) would use the real clipboard: stop before anything reads it.</summary>
    private static void WaitForSwitches(AppSession app)
    {
        app.WaitUntil(() => app.CountInLog("Test switch REMOTEVIEW_TEST_BROWSER is on") == 1, "the simulated browser (a Debug build of the app)");
        app.WaitUntil(() => app.CountInLog("Test switch REMOTEVIEW_TEST_CLIPBOARD is on") == 1, "the app's own clipboard (a Debug build of the app)");
    }

    /// <summary>
    /// 집 (집 PC: a device link; 노트북: the device list) · 회사 (web-01, db-01:3390); recent: 집 PC, web-01, 노트북.
    /// </summary>
    private static void Seed(string data, ThemeMode theme)
    {
        new JsonConnectionStore(Path.Combine(data, "connections.json")).Save(new ConnectionDocument
        {
            Nodes =
            [
                new FolderNode { Id = Home, Name = "집", Order = 0 },
                new ConnectionNode
                {
                    Id = HomePc,
                    ParentId = Home,
                    Name = "집 PC",
                    Host = string.Empty,
                    Description = "거실 데스크톱",
                    Order = 0,
                    Protocol = ConnectionProtocol.GoogleRemote,
                    GoogleRemote = new GoogleRemoteSettings { DeviceUrl = StoredLink },
                },
                new ConnectionNode
                {
                    Id = Laptop,
                    ParentId = Home,
                    Name = "노트북",
                    Host = string.Empty,
                    Order = 1,
                    Protocol = ConnectionProtocol.GoogleRemote,
                    GoogleRemote = new GoogleRemoteSettings(),
                },
                new FolderNode { Id = Office, Name = "회사", Order = 1 },
                new ConnectionNode { Id = Web01, ParentId = Office, Name = "web-01", Host = "web-01.contoso.test", Order = 0 },
                new ConnectionNode { Id = Db01, ParentId = Office, Name = "db-01", Host = "10.0.0.12", Port = 3390, Order = 1 },
            ],
        });
        new JsonAppSettingsStore(Path.Combine(data, "settings.json")).Save(new AppSettings
        {
            Theme = theme,
            RecentConnectionIds = [HomePc, Web01, Laptop],
        });
    }

    private static string? Value(AutomationElement element) => element.Patterns.Value.Pattern.Value.ValueOrDefault;

    /// <summary>The active tab shows its in-app page (the status screen gone: about:blank is "connected").</summary>
    private static void WaitForWebHost(AppSession app) =>
        app.WaitUntil(() => app.Visible("Session.WebHost").Any(host => host.BoundingRectangle.Width > 100), "the in-app page to show");

    /// <summary>The app writes its files in the background (an atomic replace): a read that meets the replace tries again.</summary>
    private static bool FileContains(string path, string text)
    {
        try
        {
            return File.ReadAllText(path).Contains(text, StringComparison.Ordinal);
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static AutomationElement TreeItem(AppSession app, Window list, string name)
    {
        var tree = app.FindIn(list, "Modal.ConnectionList.Tree");
        return Retry.WhileNull(
            () => tree.FindFirstDescendant(cf => cf.ByName(name).And(cf.ByControlType(ControlType.TreeItem))),
            AppSession.Timeout,
            throwOnTimeout: true,
            timeoutMessage: $"Tree item '{name}' was not found.").Result!;
    }
}
