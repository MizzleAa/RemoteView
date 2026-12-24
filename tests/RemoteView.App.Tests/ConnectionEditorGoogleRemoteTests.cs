using RemoteView.App.Resources;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

/// <summary>
/// GR-01, GR-04 (docs/plans/GR.md step 2b and §9, DESIGN-SYSTEM '연결 편집 — Google 원격'): the kind of a new connection,
/// the Google Remote form (one section, device link with its error and the clipboard offer, the WebView2 runtime notice, no
/// credentials, and — since 2026-12-21 — no way of opening to choose: it is always saved as in the app), editing one (the
/// kind read-only) and saving a session's connection.
/// </summary>
public sealed class ConnectionEditorGoogleRemoteTests
{
    private const string ClipboardDevice = "rv-clip-device-0007wxyz";

    /// <summary>The host of <see cref="TestApp.Quick"/> (never contacted).</summary>
    private const string SmokeHost = "rv-smoke.invalid";

    private static ConnectionEditorViewModel NewGoogle(TestApp app, Guid? parentId = null)
    {
        var editor = app.CreateEditor();
        editor.InitializeNew(parentId);
        editor.Protocol = ConnectionProtocol.GoogleRemote;
        return editor;
    }

    private static ConnectionNode Saved(TestApp app, Guid id) =>
        Assert.IsType<ConnectionNode>(app.Store.Saved.Nodes.Single(node => node.Id == id));

    [Fact]
    public void New_GoogleRemote_ShowsOnlyTheBasicSection()
    {
        var app = TestApp.WithSample();
        var editor = app.CreateEditor();
        editor.InitializeNew(TestApp.Operations);
        Assert.True(editor.CanChangeProtocol);
        Assert.Equal(ConnectionProtocol.Rdp, editor.Protocol);
        Assert.Equal([EditorSection.Basic, EditorSection.Display, EditorSection.Resources, EditorSection.Security], editor.Sections.Select(section => section.Key));
        Assert.True(editor.ShowsNavigation);
        Assert.False(editor.IsDirty);
        editor.SelectedSection = EditorSection.Display;
        var changed = new List<string?>();
        editor.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        editor.Protocol = ConnectionProtocol.GoogleRemote;

        Assert.True(editor.IsGoogleRemote);
        Assert.Equal([EditorSection.Basic], editor.Sections.Select(section => section.Key));
        Assert.Equal(EditorSection.Basic, editor.SelectedSection);
        Assert.False(editor.ShowsNavigation); // One section: no navigation, the form takes the width.
        Assert.True(editor.CanChangeProtocol); // Still a new connection: the choice stays.
        Assert.False(editor.ShowsProtocolText);
        Assert.Equal(Strings.Editor_GoogleNamePlaceholder, editor.NamePlaceholder);
        Assert.Contains(nameof(editor.Sections), changed);
        Assert.Contains(nameof(editor.ShowsNavigation), changed);
        Assert.True(editor.IsDirty);

        editor.Protocol = ConnectionProtocol.Rdp;

        Assert.Equal(4, editor.Sections.Count);
        Assert.True(editor.ShowsNavigation);
        Assert.Equal(Strings.Editor_NamePlaceholder, editor.NamePlaceholder);
    }

    [Fact]
    public async Task Save_GoogleRemote_BuildsTheNode()
    {
        var app = TestApp.WithSample();
        var editor = NewGoogle(app, TestApp.Operations);
        editor.Name = "  집 PC ";
        editor.DeviceUrlText = "  <" + TestApp.DeviceLink("rv-test-device-0042abcd") + "?pli=1>  ";
        editor.Description = "거실";

        // The node carries the link as typed (trimmed); the catalog normalizes it (D2).
        var built = editor.BuildNode();
        Assert.Equal(ConnectionProtocol.GoogleRemote, built.Protocol);
        Assert.Equal(string.Empty, built.Host);
        Assert.Equal(ConnectionNode.DefaultPort, built.Port);
        Assert.True(built.Settings.IsEmpty);
        Assert.Equal("<" + TestApp.DeviceLink("rv-test-device-0042abcd") + "?pli=1>", built.GoogleRemote!.DeviceUrl);
        Assert.Equal(GoogleRemoteLaunch.InApp, built.GoogleRemote.Launch); // Always in the app (GR.md §9).

        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.True(editor.Result);
        var node = Saved(app, editor.SavedConnectionId!.Value);
        Assert.Equal("집 PC", node.Name);
        Assert.Equal(TestApp.Operations, node.ParentId);
        Assert.Equal("거실", node.Description);
        Assert.Equal(ConnectionProtocol.GoogleRemote, node.Protocol);
        Assert.Equal(new GoogleRemoteSettings { DeviceUrl = TestApp.DeviceLink("rv-test-device-0042abcd"), Launch = GoogleRemoteLaunch.InApp }, node.GoogleRemote);
        Assert.True(node.Settings.IsEmpty); // No RDP settings, nothing inherited from 운영's profile.
        Assert.Equal(0, app.Protector.ProtectCalls);

        // Without a link it opens the device list.
        var deviceList = NewGoogle(app);
        deviceList.Name = "Google 장치 목록";
        await deviceList.PrimaryCommand.ExecuteAsync(null);
        Assert.Null(Saved(app, deviceList.SavedConnectionId!.Value).GoogleRemote!.DeviceUrl);
    }

    [Fact]
    public async Task Edit_ShowsTheProtocolReadOnly()
    {
        var app = TestApp.WithSample();
        var node = app.AddGoogle("집 PC", "rv-test-device-0002efgh", parentId: TestApp.Development);
        var editor = app.CreateEditor();

        editor.InitializeEdit(node.Id);

        Assert.Equal(Strings.Editor_EditTitle, editor.Title);
        Assert.True(editor.IsGoogleRemote);
        Assert.False(editor.CanChangeProtocol);
        Assert.True(editor.ShowsProtocolText);
        Assert.Equal("Google 원격", editor.ProtocolText);
        Assert.Equal([EditorSection.Basic], editor.Sections.Select(section => section.Key));
        Assert.Equal("집 PC", editor.Name);
        Assert.Equal(TestApp.Development, editor.SelectedFolder?.Id);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-0002efgh"), editor.DeviceUrlText);
        Assert.False(editor.IsDirty);

        // The kind cannot change: a new value is ignored.
        editor.Protocol = ConnectionProtocol.Rdp;
        Assert.Equal(ConnectionProtocol.GoogleRemote, editor.Protocol);
        Assert.False(editor.IsDirty);

        editor.Name = "집 PC 2";
        await editor.PrimaryCommand.ExecuteAsync(null);

        var saved = Saved(app, node.Id);
        Assert.Equal("집 PC 2", saved.Name);
        Assert.Equal(node.GoogleRemote, saved.GoogleRemote);
        Assert.Equal(ConnectionProtocol.GoogleRemote, saved.Protocol);

        // An RDP connection keeps its editor: no kind line, no choice.
        var rdp = app.CreateEditor();
        rdp.InitializeEdit(TestApp.Web01);
        Assert.False(rdp.CanChangeProtocol);
        Assert.False(rdp.ShowsProtocolText);
        Assert.Equal(4, rdp.Sections.Count);
    }

    [Fact]
    public async Task BadLink_ShowsAnErrorUnderTheField()
    {
        var app = new TestApp();
        var editor = NewGoogle(app);
        editor.Name = "집 PC";

        editor.DeviceUrlText = "https://example.com/access/session/abc";

        Assert.Equal("Google 원격 장치 링크가 아닙니다.", editor.GetFirstError(nameof(editor.DeviceUrlText)));
        Assert.Null(editor.GetFirstError(nameof(editor.Host))); // RDP fields are not checked for Google 원격.

        await editor.PrimaryCommand.ExecuteAsync(null);

        Assert.False(editor.Result);
        Assert.Equal(EditorSection.Basic, editor.SelectedSection);
        Assert.Equal(0, app.Catalog.Count);
        Assert.Equal(0, app.Store.SaveCount);

        // The support page (someone else's PC) is no device link either; an empty link is fine.
        editor.DeviceUrlText = "https://remotedesktop.google.com/support/session/abc";
        Assert.NotNull(editor.GetFirstError(nameof(editor.DeviceUrlText)));
        editor.DeviceUrlText = string.Empty;
        Assert.Null(editor.GetFirstError(nameof(editor.DeviceUrlText)));
        Assert.False(editor.HasErrors);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("hello", false)]
    [InlineData("https://remotedesktop.google.com/support/session/abc", false)]
    [InlineData("http://remotedesktop.google.com/access/session/abc", false)]
    [InlineData("https://example.com/access/session/abc", false)]
    [InlineData("  https://remotedesktop.google.com/access/session/" + ClipboardDevice + "?pli=1  ", true)]
    public void ClipboardLink_IsOfferedOnlyWhenItIsACrdLink(string? clipboard, bool offered)
    {
        var app = new TestApp();
        app.Clipboard.Text = clipboard;
        var editor = app.CreateEditor();
        editor.InitializeNew(null);

        // The RDP form never reads the clipboard; the Google 원격 form reads it once.
        Assert.Equal(0, app.Clipboard.Reads);
        Assert.False(editor.ShowsClipboardOffer);
        editor.Protocol = ConnectionProtocol.GoogleRemote;
        editor.Protocol = ConnectionProtocol.Rdp;
        Assert.False(editor.ShowsClipboardOffer); // Not on the RDP form.
        editor.Protocol = ConnectionProtocol.GoogleRemote;
        Assert.Equal(1, app.Clipboard.Reads);

        Assert.Equal(offered, editor.ShowsClipboardOffer);
        if (!offered)
        {
            Assert.Null(editor.ClipboardDeviceUrl);
            return;
        }

        // Normalized (no query); using it fills the field, and the offer goes.
        var link = TestApp.DeviceLink(ClipboardDevice);
        Assert.Equal(link, editor.ClipboardDeviceUrl);
        editor.UseClipboardLinkCommand.Execute(null);
        Assert.Equal(link, editor.DeviceUrlText);
        Assert.False(editor.ShowsClipboardOffer);
        Assert.Null(editor.GetFirstError(nameof(editor.DeviceUrlText)));
    }

    /// <summary>Editing a connection that already has the copied device: no offer.</summary>
    [Fact]
    public void ClipboardLink_SameAsTheConnection_IsNotOffered()
    {
        var app = new TestApp();
        var node = app.AddGoogle("집 PC", ClipboardDevice);
        app.Clipboard.Text = TestApp.DeviceLink(ClipboardDevice);

        var editor = app.CreateEditor();
        editor.InitializeEdit(node.Id);

        Assert.Equal(1, app.Clipboard.Reads);
        Assert.NotNull(editor.ClipboardDeviceUrl);
        Assert.False(editor.ShowsClipboardOffer);
        editor.DeviceUrlText = string.Empty;
        Assert.True(editor.ShowsClipboardOffer);
    }

    /// <summary>
    /// GR-04 "연결 저장" of a quick session: the kind is the session's (fixed) and the link is filled in; it is saved as in
    /// the app — also the connection of an emergency browser window session (whatever way that connection carries).
    /// </summary>
    [Fact]
    public async Task SaveSession_GoogleRemote_PrefillsTheKindAndTheLink()
    {
        var app = new TestApp();
        var connection = app.GoogleQuick("rv-test-device-0001abcd") with
        {
            GoogleRemote = new GoogleRemoteSettings { DeviceUrl = TestApp.DeviceLink("rv-test-device-0001abcd"), Launch = GoogleRemoteLaunch.Browser },
        };
        var editor = app.CreateEditor();

        editor.InitializeFromConnection(connection);

        Assert.Equal(Strings.Editor_SaveSessionTitle, editor.Title);
        Assert.True(editor.IsGoogleRemote);
        Assert.False(editor.CanChangeProtocol);
        Assert.True(editor.ShowsProtocolText);
        Assert.Equal(connection.Name, editor.Name);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-0001abcd"), editor.DeviceUrlText);
        Assert.True(editor.IsDirty); // Closing without saving asks first.

        editor.Protocol = ConnectionProtocol.Rdp;
        Assert.True(editor.IsGoogleRemote);

        await editor.PrimaryCommand.ExecuteAsync(null);
        var node = Saved(app, editor.SavedConnectionId!.Value);
        Assert.Equal(ConnectionProtocol.GoogleRemote, node.Protocol);
        Assert.Equal(new GoogleRemoteSettings { DeviceUrl = TestApp.DeviceLink("rv-test-device-0001abcd"), Launch = GoogleRemoteLaunch.InApp }, node.GoogleRemote);
    }

    /// <summary>
    /// Review fix 2b n2: a Google Remote connection that comes without settings is saved as Google Remote with the defaults
    /// (the device list, in the app) — never shown as an RDP form.
    /// </summary>
    [Fact]
    public async Task SaveSession_GoogleRemoteWithoutSettings_IsGoogleRemoteWithTheDefaults()
    {
        var app = new TestApp();
        var connection = app.GoogleQuick(deviceId: null) with { GoogleRemote = null };
        var editor = app.CreateEditor();

        editor.InitializeFromConnection(connection);

        Assert.True(editor.IsGoogleRemote);
        Assert.False(editor.CanChangeProtocol);
        Assert.True(editor.ShowsProtocolText);
        Assert.Equal(connection.Name, editor.Name);
        Assert.Equal(string.Empty, editor.DeviceUrlText);
        Assert.Single(editor.Sections);

        await editor.PrimaryCommand.ExecuteAsync(null);
        var node = Saved(app, editor.SavedConnectionId!.Value);
        Assert.Equal(ConnectionProtocol.GoogleRemote, node.Protocol);
        Assert.Null(node.GoogleRemote!.DeviceUrl);
        Assert.Equal(GoogleRemoteLaunch.InApp, node.GoogleRemote.Launch);
    }

    /// <summary>
    /// Review fix A4: the clipboard is read after the Google 원격 form is on screen (the read may wait for the clipboard's
    /// owner) — the form shows without the offer, which appears once the read is done.
    /// </summary>
    [Fact]
    public void ClipboardLink_IsOfferedOnceTheLaterReadIsDone()
    {
        var app = new TestApp();
        app.Clipboard.Text = TestApp.DeviceLink(ClipboardDevice);
        app.Clipboard.HoldReads = true;
        var editor = app.CreateEditor();
        editor.InitializeNew(null);
        var changed = new List<string?>();
        editor.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        editor.Protocol = ConnectionProtocol.GoogleRemote;

        Assert.Equal(1, app.Clipboard.PendingReads);
        Assert.False(editor.ShowsClipboardOffer);
        Assert.Null(editor.ClipboardDeviceUrl);

        app.Clipboard.CompleteReads();

        Assert.True(editor.ShowsClipboardOffer);
        Assert.Equal(TestApp.DeviceLink(ClipboardDevice), editor.ClipboardDeviceUrl);
        Assert.Contains(nameof(editor.ShowsClipboardOffer), changed);
        editor.Protocol = ConnectionProtocol.Rdp;
        editor.Protocol = ConnectionProtocol.GoogleRemote;
        Assert.Equal(1, app.Clipboard.Reads); // Once.
    }

    /// <summary>An RDP session is saved as RDP: its kind is fixed too (and no kind line is shown, as before).</summary>
    [Fact]
    public void SaveSession_Rdp_KeepsTheKind()
    {
        var app = new TestApp();
        var editor = app.CreateEditor();

        editor.InitializeFromConnection(app.Quick());

        Assert.False(editor.CanChangeProtocol);
        Assert.False(editor.ShowsProtocolText);
        editor.Protocol = ConnectionProtocol.GoogleRemote;
        Assert.False(editor.IsGoogleRemote);
        Assert.Equal(4, editor.Sections.Count);
        Assert.Equal(SmokeHost, editor.Host);
    }

    /// <summary>
    /// The notice under the device link (D9, GR.md §9): the WebView2 runtime every Google Remote connection opens with is
    /// missing — missing browsers say nothing (only the emergency "브라우저로 열기" uses them) — and [구성 요소 확인] opens
    /// the components modal; what it finds updates the notice.
    /// </summary>
    [Fact]
    public async Task MissingComponentNotice_IsTheWebView2Runtime_AndFollowsTheComponentsModal()
    {
        var app = new TestApp();
        Assert.Null(NewGoogle(app).MissingComponentNotice); // The runtime is installed.

        app.Components.Set(RemoteComponent.Edge, false);
        app.Components.Set(RemoteComponent.Chrome, false);
        Assert.Null(NewGoogle(app).MissingComponentNotice); // No browser is needed.

        app.Components.Set(RemoteComponent.WebView2Runtime, false);
        var editor = NewGoogle(app);
        Assert.Equal("이 PC에 WebView2 런타임이 없습니다.", editor.MissingComponentNotice);

        // The user installs the runtime while the components modal is open.
        app.Dialogs.OnShow = (_, type) =>
        {
            if (type == typeof(ComponentsViewModel))
            {
                app.Components.Set(RemoteComponent.WebView2Runtime, true, "160.0.0.1");
            }

            return false;
        };
        await editor.ShowComponentsCommand.ExecuteAsync(null);

        Assert.Equal([typeof(ComponentsViewModel)], app.Dialogs.Requested);
        Assert.Null(editor.MissingComponentNotice);

        // RDP has no such notice.
        app.Components.Set(RemoteComponent.WebView2Runtime, false);
        var rdp = app.CreateEditor();
        rdp.InitializeNew(null);
        Assert.Null(rdp.MissingComponentNotice);
    }

    /// <summary>
    /// GR.md §9 (2026-12-21): there is no way of opening to choose — the view model has no such member and the view no such
    /// control (the former radio's automation ids are gone) — but the rest of the Google 원격 form stays.
    /// </summary>
    [Fact]
    public void Form_HasNoWayToOpen()
    {
        var members = typeof(ConnectionEditorViewModel).GetProperties().Select(property => property.Name).ToList();
        foreach (var removed in new[] { "Launch", "LaunchHint", "ShowsInAppLaunch", "BrowserLaunchLabel", "InAppLaunchLabel" })
        {
            Assert.DoesNotContain(removed, members);
        }

        var view = SourceTree.Xaml("src", "RemoteView.App", "Views", "Modals", "ConnectionEditorView.xaml");
        var ids = view.Descendants()
            .Select(element => (string?)element.Attribute("AutomationProperties.AutomationId"))
            .OfType<string>()
            .ToList();
        Assert.DoesNotContain(ids, id => id.StartsWith("Modal.ConnectionEditor.Launch", StringComparison.Ordinal));
        Assert.Contains("Modal.ConnectionEditor.DeviceUrl", ids);
        Assert.Contains("Modal.ConnectionEditor.DeviceUrlFromClipboard", ids);
        Assert.Contains("Modal.ConnectionEditor.Protocol.GoogleRemote", ids);
        Assert.Contains("Modal.ConnectionEditor.ComponentNotice", ids);
        Assert.Contains("Modal.ConnectionEditor.GoogleNoSecrets", ids);
    }

    /// <summary>
    /// Review fix m4 of 2026-12-21 (DESIGN-SYSTEM §3.2): a new connection's device link hint shows the app's own way to a
    /// link — the device list of quick connect, then "연결 저장" in the session actions — instead of sending the user to a
    /// browser's address bar. Pasting a link still works (the field takes it).
    /// </summary>
    [Fact]
    public void DeviceUrlHint_ShowsTheAppsOwnWayToALink()
    {
        Assert.Equal(
            "비워 두면 장치 목록이 열립니다. 빠른 연결의 [Google 원격 장치 목록]에서 장치를 연 뒤 [세션 작업] → '연결 저장'으로 링크까지 저장할 수 있습니다.",
            NewGoogle(new TestApp()).DeviceUrlHint);
        Assert.DoesNotContain("브라우저", Strings.Editor_DeviceUrlHint, StringComparison.Ordinal);
        Assert.Contains("[" + Strings.QuickConnect_GoogleDeviceList + "]", Strings.Editor_DeviceUrlHint, StringComparison.Ordinal);
        Assert.Contains("[" + Strings.Sidebar_SessionActions + "]", Strings.Editor_DeviceUrlHint, StringComparison.Ordinal);
        Assert.Contains("'" + Strings.SessionActions_Save + "'", Strings.Editor_DeviceUrlHint, StringComparison.Ordinal);

        var view = SourceTree.Xaml("src", "RemoteView.App", "Views", "Modals", "ConnectionEditorView.xaml");
        var field = view.Descendants().Single(element => (string?)element.Attribute("AutomationProperties.AutomationId") == "Modal.ConnectionEditor.DeviceUrl").Parent!;
        Assert.Equal("{Binding DeviceUrlHint}", (string?)field.Attribute("Hint"));
    }

    /// <summary>
    /// Re-review fix N5 of 2026-12-24: editing a connection, or saving a session's, the hint only says what an empty link means
    /// — the new connection's way (quick connect, then "연결 저장") would make a second connection of the same device.
    /// </summary>
    [Fact]
    public void DeviceUrlHint_ExistingConnection_IsShort()
    {
        var app = new TestApp();
        var node = app.AddGoogle("집 PC", deviceId: null);
        var edit = app.CreateEditor();
        var changed = new List<string?>();
        edit.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        edit.InitializeEdit(node.Id);
        var save = app.CreateEditor();
        save.InitializeFromConnection(app.GoogleQuick(deviceId: null));

        Assert.Equal("비워 두면 장치 목록이 열립니다.", edit.DeviceUrlHint);
        Assert.Equal("비워 두면 장치 목록이 열립니다.", save.DeviceUrlHint);
        Assert.Contains(nameof(edit.DeviceUrlHint), changed); // The view follows (the editor is loaded after it was made).
        Assert.StartsWith(edit.DeviceUrlHint, Strings.Editor_DeviceUrlHint, StringComparison.Ordinal); // The same first sentence.
    }

    /// <summary>
    /// The reported fault (2026-12-21, '서버1(구글)'): a connection an older build stored as a browser window is shown like
    /// any other Google 원격 connection (no way of opening) and, saved again, is stored as in the app — its other fields
    /// as they were. Not saving it changes nothing (no migration).
    /// </summary>
    [Fact]
    public async Task Save_StoredAsBrowser_IsSavedInApp()
    {
        var app = TestApp.WithSample();
        var node = app.AddGoogle("서버1(구글)", "rv-test-device-0002efgh", GoogleRemoteLaunch.Browser, TestApp.Operations);

        var editor = app.CreateEditor();
        editor.InitializeEdit(node.Id);
        Assert.False(editor.IsDirty);
        editor.Description = "회의실";
        await editor.PrimaryCommand.ExecuteAsync(null);

        var saved = Saved(app, node.Id);
        Assert.Equal(new GoogleRemoteSettings { DeviceUrl = TestApp.DeviceLink("rv-test-device-0002efgh"), Launch = GoogleRemoteLaunch.InApp }, saved.GoogleRemote);
        Assert.Equal("서버1(구글)", saved.Name);
        Assert.Equal(TestApp.Operations, saved.ParentId);
        Assert.Equal("회의실", saved.Description);
        Assert.Equal(ConnectionProtocol.GoogleRemote, saved.Protocol);

        // Opening the editor and closing it without saving leaves the stored way alone.
        var other = app.AddGoogle("서버2(구글)", "rv-test-device-0003ijkl", GoogleRemoteLaunch.Browser);
        app.CreateEditor().InitializeEdit(other.Id);
        Assert.Equal(GoogleRemoteLaunch.Browser, ((ConnectionNode)app.Catalog.Find(other.Id)!).GoogleRemote!.Launch);
    }

    /// <summary>Switching the kind of a new connection keeps the shared fields; errors are those of the form on screen.</summary>
    [Fact]
    public void SwitchingKinds_KeepsTheSharedFields_AndValidatesTheShownForm()
    {
        var app = TestApp.WithSample();
        var editor = app.CreateEditor();
        editor.InitializeNew(TestApp.Development);
        editor.Name = "x";
        editor.Description = "d";
        editor.Host = "bad host";
        Assert.Equal(Strings.Validation_HostInvalid, editor.GetFirstError(nameof(editor.Host)));

        editor.Protocol = ConnectionProtocol.GoogleRemote;

        Assert.Null(editor.GetFirstError(nameof(editor.Host)));
        Assert.Equal("x", editor.Name);
        Assert.Equal("d", editor.Description);
        Assert.Equal(TestApp.Development, editor.SelectedFolder?.Id);

        editor.Protocol = ConnectionProtocol.Rdp;
        Assert.Equal(Strings.Validation_HostInvalid, editor.GetFirstError(nameof(editor.Host)));
    }

    /// <summary>2a handover: the session's "연결 저장" now opens the Google 원격 editor with the device the session shows.</summary>
    [Fact]
    public async Task SessionSave_OpensTheGoogleRemoteEditor_AndTheSessionBelongsToTheNewConnection()
    {
        var app = new TestApp();
        app.UseRealModals();
        ConnectionEditorViewModel? editor = null;
        app.Dialogs.OnShowAsync = async (viewModel, _) =>
        {
            editor = Assert.IsType<ConnectionEditorViewModel>(viewModel);
            await editor.PrimaryCommand.ExecuteAsync(null);
            return editor.Result;
        };
        app.Sessions.Open(app.GoogleQuick(deviceId: null));
        var session = app.Sessions.Sessions[0];
        app.Google(session).ShowDevice(TestApp.DeviceLink("rv-test-device-3333qrst"));

        await app.Sessions.SaveConnectionAsync(session);

        Assert.NotNull(editor);
        Assert.True(editor.IsGoogleRemote);
        Assert.False(editor.CanChangeProtocol);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-3333qrst"), editor.DeviceUrlText);
        var node = Assert.IsType<ConnectionNode>(app.Catalog.Find(session.ConnectionId!.Value));
        Assert.Equal(ConnectionProtocol.GoogleRemote, node.Protocol);
        Assert.Equal(TestApp.DeviceLink("rv-test-device-3333qrst"), node.GoogleRemote!.DeviceUrl);
        Assert.Equal(GoogleRemoteLaunch.InApp, node.GoogleRemote.Launch);
    }

    /// <summary>2a handover: "연결 편집" of a Google Remote session opens the Google 원격 editor.</summary>
    [Fact]
    public async Task SessionEdit_OpensTheGoogleRemoteEditor()
    {
        var app = new TestApp();
        app.UseRealModals();
        var node = app.AddGoogle("집 PC");
        ConnectionEditorViewModel? editor = null;
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            editor = viewModel as ConnectionEditorViewModel;
            return false;
        };
        app.Sessions.Open(app.Catalog.Resolve(node.Id));

        await app.Sessions.EditAsync(app.Sessions.Sessions[0]);

        Assert.NotNull(editor);
        Assert.True(editor.IsGoogleRemote);
        Assert.True(editor.ShowsProtocolText);
        Assert.Equal(node.GoogleRemote!.DeviceUrl, editor.DeviceUrlText);
        Assert.False(editor.IsNew);
    }
}
