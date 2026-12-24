using RemoteView.App.Resources;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

public sealed class QuickConnectViewModelTests
{
    [Theory]
    [InlineData("server01", "server01", 3389)]
    [InlineData(" 10.0.0.5:3390 ", "10.0.0.5", 3390)]
    [InlineData("[fe80::1]:3390", "fe80::1", 3390)]
    [InlineData("fe80::1", "fe80::1", 3389)]
    [InlineData("rv-smoke.invalid", "rv-smoke.invalid", 3389)]
    public void CreateConnection_ValidAddress_ParsesHostAndPort(string address, string host, int port)
    {
        var connection = QuickConnectViewModel.CreateConnection(SettingsSet.Default, address, null);

        Assert.NotNull(connection);
        Assert.Null(connection.ConnectionId);
        Assert.Equal(host, connection.Host);
        Assert.Equal(port, connection.Port);
        Assert.Equal(SettingsSet.Default.Credentials, connection.Credentials);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("host:0")]
    [InlineData("host:65536")]
    [InlineData("two words")]
    [InlineData("[fe80::1")]
    public void CreateConnection_InvalidAddress_ReturnsNull(string address)
    {
        Assert.Null(QuickConnectViewModel.CreateConnection(SettingsSet.Default, address, null));
    }

    [Fact]
    public void CreateConnection_UserName_IsPrefilledForTheWindowsPrompt()
    {
        var connection = QuickConnectViewModel.CreateConnection(SettingsSet.Default, "server01", "  admin ");

        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = "admin" }, connection!.Credentials);
    }

    /// <summary>
    /// GR-05, D13: a device link is a Google Remote quick connection, stored as in the app (GR.md §9 — the stored way is
    /// never read: where it opens is the workspace's, <c>SessionWorkspaceGoogleRemoteTests.QuickConnect_DeviceLinkAndDeviceList_OpenInTheApp</c>);
    /// the name shows only the short id. (Review fix n7 of 2026-12-21: named for what it checks.)
    /// </summary>
    [Fact]
    public void CreateConnection_CrdLink_IsAGoogleRemoteQuickConnection()
    {
        var link = TestApp.DeviceLink("rv-test-device-0001abcd");

        var connection = QuickConnectViewModel.CreateConnection(SettingsSet.Default, "  <" + link + "?pli=1#x>  ", "admin");

        Assert.NotNull(connection);
        Assert.Equal(ConnectionProtocol.GoogleRemote, connection.Protocol);
        Assert.Null(connection.ConnectionId);
        Assert.Equal(string.Empty, connection.Host);
        Assert.Equal(new GoogleRemoteSettings { DeviceUrl = link, Launch = GoogleRemoteLaunch.InApp }, connection.GoogleRemote);
        Assert.Equal("Google 원격 · 0001abcd", connection.Name);
        Assert.Equal(SettingsSet.Default.Credentials, connection.Credentials); // The user name is not for Google pages.
    }

    /// <summary>GR-05: host addresses stay RDP (no Google Remote settings).</summary>
    [Theory]
    [InlineData("server01")]
    [InlineData("remotedesktop.google.com")]
    [InlineData("10.0.0.5:3390")]
    public void HostAddress_StaysRdp(string address)
    {
        var connection = QuickConnectViewModel.CreateConnection(SettingsSet.Default, address, null);

        Assert.NotNull(connection);
        Assert.Equal(ConnectionProtocol.Rdp, connection.Protocol);
        Assert.Null(connection.GoogleRemote);
    }

    /// <summary>GR-05: any other web address is refused with its own message (it is not a host address either).</summary>
    [Theory]
    [InlineData("https://remotedesktop.google.com/access")]
    [InlineData("https://remotedesktop.google.com/support/session/abc")]
    [InlineData("http://remotedesktop.google.com/access/session/abc")]
    [InlineData("https://example.com/access/session/abc")]
    [InlineData("javascript://remotedesktop.google.com/access/session/abc")]
    public async Task OtherHttpsLink_IsInvalid(string address)
    {
        var app = new TestApp();
        var quick = app.CreateQuickConnect();
        quick.Address = address;

        await quick.PrimaryCommand.ExecuteAsync(null);

        Assert.False(quick.Result);
        Assert.Empty(app.Workspace.Opened);
        Assert.Equal(Strings.QuickConnect_NotDeviceLink, quick.GetFirstError(nameof(quick.Address)));
    }

    /// <summary>
    /// GR-05, GR.md §9: [연결] with a device link hands the workspace a Google Remote connection stored as in the app — also
    /// when the settings still hold an older build's default "browser window" (never read) — and without the typed user
    /// name (the Google pages ask for everything). This checks the connection handed over (the fake workspace records it);
    /// that it opens in the app is the workspace's, <c>SessionWorkspaceGoogleRemoteTests.QuickConnect_DeviceLinkAndDeviceList_OpenInTheApp</c>
    /// (review fix n7 of 2026-12-21: the former name "…OpensInTheApp" claimed more than this test checks).
    /// </summary>
    [Fact]
    public async Task Connect_CrdLink_HandsTheWorkspaceAGoogleRemoteConnection()
    {
        var app = new TestApp();
        app.SettingsStore.Stored = new AppSettings { GoogleRemoteDefaultLaunch = GoogleRemoteLaunch.Browser, GoogleRemoteBrowser = BrowserPreference.Edge };
        app.Settings.Load();
        var quick = app.CreateQuickConnect();
        quick.ShowUserNameCommand.Execute(null);
        quick.UserName = "smoke";
        quick.Address = TestApp.DeviceLink();

        Assert.True(quick.IsDeviceLink);
        Assert.Equal(Strings.QuickConnect_GoogleHint, quick.Hint);
        await quick.PrimaryCommand.ExecuteAsync(null);

        Assert.True(quick.Result);
        var opened = Assert.Single(app.Workspace.Opened);
        Assert.Equal(ConnectionProtocol.GoogleRemote, opened.Protocol);
        Assert.Equal(GoogleRemoteLaunch.InApp, opened.GoogleRemote!.Launch);
        Assert.Null(opened.Credentials.UserName);
    }

    [Fact]
    public void Hint_FollowsTheKindOfAddress()
    {
        var quick = new TestApp().CreateQuickConnect();

        Assert.False(quick.IsDeviceLink);
        Assert.Equal(Strings.QuickConnect_Hint, quick.Hint);
        quick.Address = TestApp.DeviceLink();
        Assert.True(quick.IsDeviceLink);
        Assert.Equal(Strings.QuickConnect_GoogleHint, quick.Hint);
        quick.Address = "server01";
        Assert.False(quick.IsDeviceLink);
    }

    [Fact]
    public async Task Connect_ValidAddress_OpensQuickSessionAndCloses()
    {
        var app = new TestApp();
        var quick = app.CreateQuickConnect();
        quick.Address = "rv-smoke.invalid:3390";
        quick.UserName = "smoke";

        await quick.PrimaryCommand.ExecuteAsync(null);

        Assert.True(quick.Result);
        var opened = Assert.Single(app.Workspace.Opened);
        Assert.Null(opened.ConnectionId);
        Assert.Equal(ConnectionProtocol.Rdp, opened.Protocol);
        Assert.Equal("rv-smoke.invalid", opened.Host);
        Assert.Equal(3390, opened.Port);
        Assert.Equal("smoke", opened.Credentials.UserName);
    }

    [Fact]
    public async Task Connect_InvalidAddress_ShowsErrorAndStaysOpen()
    {
        var app = new TestApp();
        var quick = app.CreateQuickConnect();
        quick.Address = "host:99999";

        await quick.PrimaryCommand.ExecuteAsync(null);

        Assert.False(quick.Result);
        Assert.Empty(app.Workspace.Opened);
        Assert.Equal(Strings.QuickConnect_AddressInvalid, quick.GetFirstError(nameof(quick.Address)));

        quick.Address = "host";
        Assert.False(quick.HasErrors);
    }

    [Fact]
    public void PrimaryCommand_EnabledOnlyWithAnAddress()
    {
        var app = new TestApp();
        var quick = app.CreateQuickConnect();
        var changes = 0;
        quick.PrimaryCommand.CanExecuteChanged += (_, _) => changes++;

        Assert.False(quick.PrimaryCommand.CanExecute(null));
        quick.Address = "server01";

        Assert.True(quick.PrimaryCommand.CanExecute(null));
        Assert.True(changes > 0);
    }

    [Fact]
    public void ShowUserName_RevealsTheOptionalField()
    {
        var app = new TestApp();
        var quick = app.CreateQuickConnect();

        quick.ShowUserNameCommand.Execute(null);

        Assert.True(quick.IsUserNameVisible);
    }

    /// <summary>
    /// GR-05, D13, GR.md §9: [Google 원격 장치 목록] hands the workspace Google Remote without a link, stored as in the app —
    /// whatever the settings of an older build said — and closes. That it opens in the app is the workspace's
    /// (<c>SessionWorkspaceGoogleRemoteTests.QuickConnect_DeviceLinkAndDeviceList_OpenInTheApp</c>; review fix n7 of
    /// 2026-12-21: the former name "DeviceList_OpensInTheApp" claimed more than this test checks).
    /// </summary>
    [Fact]
    public void DeviceList_HandsTheWorkspaceTheDeviceList_AndCloses()
    {
        var app = new TestApp();
        app.SettingsStore.Stored = new AppSettings { GoogleRemoteDefaultLaunch = GoogleRemoteLaunch.Browser };
        app.Settings.Load();
        var quick = app.CreateQuickConnect();
        quick.Address = "typed but not used";

        quick.OpenDeviceListCommand.Execute(null);

        Assert.True(quick.Result);
        var opened = Assert.Single(app.Workspace.Opened);
        Assert.Equal(ConnectionProtocol.GoogleRemote, opened.Protocol);
        Assert.Null(opened.ConnectionId);
        Assert.Equal("Google 원격", opened.Name);
        Assert.Equal(string.Empty, opened.Host);
        Assert.Equal(new GoogleRemoteSettings { DeviceUrl = null, Launch = GoogleRemoteLaunch.InApp }, opened.GoogleRemote);
        Assert.Equal(opened.GoogleRemote, QuickConnectViewModel.CreateDeviceList(SettingsSet.Default).GoogleRemote);
    }

    /// <summary>
    /// GR-04: the clipboard is read once when the modal opens; only a device link is offered (normalized), and using it
    /// makes it the address.
    /// </summary>
    [Fact]
    public async Task ClipboardLink_IsOffered()
    {
        var app = new TestApp();
        var link = TestApp.DeviceLink("rv-clip-device-0008stuv");
        app.Clipboard.Text = "  " + link + "?pli=1#x  ";

        var quick = app.CreateQuickConnect();

        Assert.Equal(1, app.Clipboard.Reads);
        Assert.Equal(link, quick.ClipboardDeviceUrl);
        Assert.True(quick.ShowsClipboardOffer);

        quick.UseClipboardLinkCommand.Execute(null);

        Assert.Equal(link, quick.Address);
        Assert.True(quick.IsDeviceLink);
        Assert.False(quick.ShowsClipboardOffer); // It is the address now.
        await quick.PrimaryCommand.ExecuteAsync(null);
        Assert.Equal(link, Assert.Single(app.Workspace.Opened).GoogleRemote!.DeviceUrl);
        Assert.Equal(1, app.Clipboard.Reads);
    }

    /// <summary>
    /// Review fix A4: the clipboard is read only after the modal showed (the read may wait for the clipboard's owner):
    /// the modal opens without the offer, and it appears — with a property change for the view — once the read is done.
    /// </summary>
    [Fact]
    public void ClipboardLink_IsOfferedOnceTheLaterReadIsDone()
    {
        var app = new TestApp();
        var link = TestApp.DeviceLink("rv-clip-device-0009wxyz");
        app.Clipboard.Text = link;
        app.Clipboard.HoldReads = true;

        var quick = app.CreateQuickConnect();
        var changed = new List<string?>();
        quick.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal(1, app.Clipboard.PendingReads);
        Assert.Null(quick.ClipboardDeviceUrl);
        Assert.False(quick.ShowsClipboardOffer);

        app.Clipboard.CompleteReads();

        Assert.Equal(link, quick.ClipboardDeviceUrl);
        Assert.True(quick.ShowsClipboardOffer);
        Assert.Contains(nameof(quick.ShowsClipboardOffer), changed);
        Assert.Equal(1, app.Clipboard.Reads);
    }

    /// <summary>
    /// Review fix n4: a device link pasted without "https://" is no host address — the line under the field and the error
    /// say to paste the whole link (whether such a link is accepted is Core's <c>GoogleRemoteLink</c>) — without sending the
    /// user to a browser's address bar (review fix m4 of 2026-12-21: the app never leads to the browser).
    /// </summary>
    [Theory]
    [InlineData("remotedesktop.google.com/access/session/rv-test-device-0001abcd")]
    [InlineData("  REMOTEDESKTOP.GOOGLE.COM/access/session/abc  ")]
    [InlineData("remotedesktop.google.com/access")]
    public async Task DeviceLinkWithoutScheme_SaysToPasteTheWholeLink(string address)
    {
        var app = new TestApp();
        var quick = app.CreateQuickConnect();

        quick.Address = address;

        Assert.True(QuickConnectViewModel.IsDeviceLinkWithoutScheme(address));
        Assert.False(quick.IsDeviceLink);
        Assert.Equal(Strings.QuickConnect_DeviceLinkWithoutScheme, quick.Hint);
        await quick.PrimaryCommand.ExecuteAsync(null);
        Assert.False(quick.Result);
        Assert.Empty(app.Workspace.Opened);
        Assert.Equal(Strings.QuickConnect_DeviceLinkWithoutScheme, quick.GetFirstError(nameof(quick.Address)));

        quick.Address = "https://" + address.Trim();
        Assert.NotEqual(Strings.QuickConnect_DeviceLinkWithoutScheme, quick.Hint);
        Assert.Equal("장치 링크는 https://로 시작합니다. 링크 전체를 그대로 붙여넣으세요.", Strings.QuickConnect_DeviceLinkWithoutScheme);
        Assert.DoesNotContain("브라우저", Strings.QuickConnect_DeviceLinkWithoutScheme, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("server01")]
    [InlineData("remotedesktop.google.com")]
    [InlineData("remotedesktop.google.com:3389")]
    [InlineData("my-remotedesktop.google.com/access")]
    public void HostAddresses_AreNoDeviceLinksWithoutScheme(string address) =>
        Assert.False(QuickConnectViewModel.IsDeviceLinkWithoutScheme(address));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("server01")]
    [InlineData("https://remotedesktop.google.com/access")]
    [InlineData("https://remotedesktop.google.com/support/session/abc")]
    [InlineData("https://example.com/access/session/abc")]
    public void ClipboardText_ThatIsNoDeviceLink_IsNotOffered(string? text)
    {
        var app = new TestApp();
        app.Clipboard.Text = text;

        var quick = app.CreateQuickConnect();

        Assert.Null(quick.ClipboardDeviceUrl);
        Assert.False(quick.ShowsClipboardOffer);
        quick.UseClipboardLinkCommand.Execute(null);
        Assert.Equal(string.Empty, quick.Address);
    }
}
