using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

public sealed class ModelTests
{
    private const string DummySecretData = "QUJDREVGR0hJSktMTU5PUA==";

    [Fact]
    public void SettingsSetDefault_MatchesMstscDefaults()
    {
        var d = SettingsSet.Default;

        Assert.Equal(CredentialMode.Prompt, d.Credentials.Mode);
        Assert.Null(d.Credentials.UserName);
        Assert.Null(d.Credentials.Domain);
        Assert.Null(d.Credentials.Password);

        Assert.Equal(DisplaySizeMode.FitToPane, d.Display.SizeMode);
        Assert.Equal(1920, d.Display.Width);
        Assert.Equal(1080, d.Display.Height);
        Assert.Equal(ColorDepth.Bpp32, d.Display.ColorDepth);
        Assert.Equal(32, (int)d.Display.ColorDepth);
        Assert.Equal(ResizeMode.Dynamic, d.Display.ResizeMode);

        Assert.True(d.Resources.Clipboard);
        Assert.Equal(DriveRedirection.None, d.Resources.Drives);
        Assert.True(d.Resources.Printers);
        Assert.True(d.Resources.SmartCards);
        Assert.False(d.Resources.Ports);
        Assert.Equal(AudioPlayback.Local, d.Resources.Audio);
        Assert.False(d.Resources.Microphone);
        Assert.Equal(KeyboardHook.FullScreenOnly, d.Resources.Keyboard);

        Assert.Equal(NetworkConnectionType.AutoDetect, d.Experience.ConnectionType);
        Assert.True(d.Experience.BitmapCaching);
        Assert.True(d.Experience.AutoReconnect);
        Assert.Equal(20, d.Experience.MaxReconnectAttempts);

        Assert.Equal(ServerAuthentication.Warn, d.Security.ServerAuth);
        Assert.True(d.Security.Nla);
        Assert.False(d.Security.AdminSession);

        Assert.Equal(GatewayUsage.None, d.Gateway.Usage);
        Assert.Null(d.Gateway.Host);
        Assert.Equal(GatewayCredentials.SameAsRemote, d.Gateway.Credentials);
        Assert.Null(d.Gateway.Password);
    }

    [Fact]
    public void CredentialMode_ProfileIsAddedWithoutRenumbering()
    {
        // Schema 2 stores the names; the numbers stay stable for code that switches on them.
        Assert.Equal([0, 1, 2], new[] { CredentialMode.Direct, CredentialMode.Prompt, CredentialMode.Profile }.Select(v => (int)v));
        Assert.Null(CredentialsSettings.Default.ProfileId);

        // Schema 2 (M4) brought profiles; schema 3 (M7, GR D3) the connection protocol. A new document is written as 3.
        Assert.Equal(3, ConnectionDocument.CurrentSchemaVersion);
        Assert.Equal(3, new ConnectionDocument().SchemaVersion);
    }

    [Fact]
    public void ResolvedConnection_HasNoProfileIdUnlessSet()
    {
        var resolved = Core.Services.InheritanceResolver.ResolveForQuickConnect(SettingsSet.Default, "rv-smoke.invalid", 3389);
        var id = Guid.NewGuid();

        Assert.Null(resolved.CredentialProfileId);
        Assert.Equal(id, (resolved with { CredentialProfileId = id }).CredentialProfileId);
        Assert.NotEqual(resolved, resolved with { CredentialProfileId = id });
    }

    [Fact]
    public void EnumValues_MatchActiveXAndRdpFileValues()
    {
        Assert.Equal([0, 1, 2], new[] { AudioPlayback.Local, AudioPlayback.Remote, AudioPlayback.None }.Select(v => (int)v));
        Assert.Equal([0, 1, 2], new[] { KeyboardHook.Local, KeyboardHook.Remote, KeyboardHook.FullScreenOnly }.Select(v => (int)v));
        Assert.Equal([0, 1, 2], new[] { ServerAuthentication.Connect, ServerAuthentication.DoNotConnect, ServerAuthentication.Warn }.Select(v => (int)v));
        Assert.Equal([15, 16, 24, 32], Enum.GetValues<ColorDepth>().Select(v => (int)v));
        Assert.Equal(7, (int)NetworkConnectionType.AutoDetect);
    }

    [Fact]
    public void SettingsOverridesEmpty_InheritsEveryGroup()
    {
        Assert.True(SettingsOverrides.Empty.IsEmpty);
        Assert.False(new SettingsOverrides { Gateway = GatewaySettings.Default }.IsEmpty);
    }

    [Fact]
    public void NewConnection_DefaultsToPort3389AndEmptyOverrides()
    {
        var connection = new ConnectionNode { Id = Guid.NewGuid(), Name = "n", Host = "h" };

        Assert.Equal(3389, connection.Port);
        Assert.Same(SettingsOverrides.Empty, connection.Settings);
        Assert.Null(connection.ParentId);
    }

    [Fact]
    public void ProtectedSecretToString_DoesNotRevealData()
    {
        var secret = new ProtectedSecret("dpapi-user-v1", DummySecretData);

        var text = secret.ToString();

        Assert.DoesNotContain(DummySecretData, text, StringComparison.Ordinal);
        Assert.Contains(ProtectedSecret.Mask, text, StringComparison.Ordinal);
        Assert.Contains("dpapi-user-v1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void RecordsContainingSecrets_ToStringDoesNotRevealData()
    {
        var secret = new ProtectedSecret("dpapi-user-v1", DummySecretData);
        var credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user", Password = secret };
        var connection = new ConnectionNode
        {
            Id = Guid.NewGuid(),
            Name = "n",
            Host = "h",
            Settings = new SettingsOverrides { Credentials = credentials, Gateway = GatewaySettings.Default with { Password = secret } },
        };
        var profile = new CredentialProfile { Id = Guid.NewGuid(), Name = "p", Password = secret };
        var inherited = new InheritedSettings(
            SettingsSet.Default with { Credentials = credentials },
            new Dictionary<SettingsGroup, SettingOrigin> { [SettingsGroup.Credentials] = SettingOrigin.Defaults });
        var plan = new Import.ImportPlan(Import.ImportSource.MremoteNg, [connection], [], 1);

        Assert.DoesNotContain(DummySecretData, credentials.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(DummySecretData, connection.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(DummySecretData, profile.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(DummySecretData, inherited.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(DummySecretData, plan.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void SettingOrigin_FactoriesCompareByValue()
    {
        var id = Guid.NewGuid();

        Assert.Equal(SettingOrigin.Folder(id, "ops"), SettingOrigin.Folder(id, "ops"));
        Assert.NotEqual(SettingOrigin.Folder(id, "ops"), SettingOrigin.Folder(Guid.NewGuid(), "ops"));
        Assert.Equal(SettingOriginKind.Self, SettingOrigin.Self.Kind);
        Assert.Equal(SettingOriginKind.Defaults, SettingOrigin.Defaults.Kind);
        Assert.NotEqual(SettingOrigin.Self, SettingOrigin.Defaults);
    }

    [Fact]
    public void AddRecentConnection_MovesToFrontWithoutDuplicates()
    {
        var settings = new AppSettings();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        settings.AddRecentConnection(a);
        settings.AddRecentConnection(b);
        settings.AddRecentConnection(a);

        Assert.Equal([a, b], settings.RecentConnectionIds);
    }

    [Fact]
    public void AddRecentConnection_KeepsAtMostTen()
    {
        var settings = new AppSettings();
        var ids = Enumerable.Range(0, 12).Select(_ => Guid.NewGuid()).ToArray();

        foreach (var id in ids)
        {
            settings.AddRecentConnection(id);
        }

        Assert.Equal(AppSettings.MaxRecentConnections, settings.RecentConnectionIds.Count);
        Assert.Equal(Enumerable.Reverse(ids).Take(10), settings.RecentConnectionIds);
    }

    [Fact]
    public void AddRecentConnection_EmptyId_Throws()
    {
        Assert.Throws<ArgumentException>(() => new AppSettings().AddRecentConnection(Guid.Empty));
    }

    [Fact]
    public void TrimRecentConnections_RemovesEmptyAndDuplicateIds()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var settings = new AppSettings { RecentConnectionIds = [a, Guid.Empty, a, b] };
        var list = settings.RecentConnectionIds;

        settings.TrimRecentConnections();

        Assert.Equal([a, b], settings.RecentConnectionIds);
        Assert.Same(list, settings.RecentConnectionIds);
        Assert.True(settings.RemoveRecentConnection(a));
        Assert.Equal([b], settings.RecentConnectionIds);
    }

    [Fact]
    public void AppSettings_DefaultsToSystemTheme()
    {
        var settings = new AppSettings();

        Assert.Equal(ThemeMode.System, settings.Theme);
        Assert.Empty(settings.RecentConnectionIds);
    }

    [Fact]
    public void AppSettings_GoogleRemoteDefaults_BrowserWindowAndAutomaticBrowser()
    {
        var settings = new AppSettings();

        Assert.Equal(GoogleRemoteLaunch.Browser, settings.GoogleRemoteDefaultLaunch);
        Assert.Equal(BrowserPreference.Auto, settings.GoogleRemoteBrowser);
    }

    [Fact]
    public void AppSettings_Clone_CopiesEverySetting()
    {
        var id = Guid.NewGuid();
        var settings = new AppSettings
        {
            Theme = ThemeMode.Dark,
            RecentConnectionIds = [id],
            GoogleRemoteDefaultLaunch = GoogleRemoteLaunch.InApp,
            GoogleRemoteBrowser = BrowserPreference.Edge,
        };

        var copy = settings.Clone();

        // Every settable property must differ from a new instance here, so a property added later without Clone fails.
        var defaults = new AppSettings();
        foreach (var property in typeof(AppSettings).GetProperties().Where(p => p.CanWrite))
        {
            Assert.NotEqual(Describe(property.GetValue(defaults)), Describe(property.GetValue(settings)));
            Assert.Equal(Describe(property.GetValue(settings)), Describe(property.GetValue(copy)));
        }

        Assert.NotSame(settings.RecentConnectionIds, copy.RecentConnectionIds);
        copy.RecentConnectionIds.Clear();
        Assert.Equal([id], settings.RecentConnectionIds);

        static string Describe(object? value) => value is IEnumerable<Guid> ids ? string.Join(",", ids) : $"{value}";
    }

    [Fact]
    public void GoogleRemoteEnums_KeepTheirNumbers()
    {
        // JSON stores the names; the numbers stay stable for code that switches on them (docs/plans/GR.md §5.1).
        Assert.Equal([0, 1], Enum.GetValues<ConnectionProtocol>().Select(v => (int)v));
        Assert.Equal(["Rdp", "GoogleRemote"], Enum.GetNames<ConnectionProtocol>());
        Assert.Equal([0, 1], Enum.GetValues<GoogleRemoteLaunch>().Select(v => (int)v));
        Assert.Equal(["Browser", "InApp"], Enum.GetNames<GoogleRemoteLaunch>());
        Assert.Equal([0, 1, 2], Enum.GetValues<BrowserPreference>().Select(v => (int)v));
        Assert.Equal(["Auto", "Edge", "Chrome"], Enum.GetNames<BrowserPreference>());
    }

    [Fact]
    public void ConnectionNode_IsRdpByDefault()
    {
        var connection = TestData.Connection();
        var resolved = InheritanceResolverDefaults(connection);

        Assert.Equal(ConnectionProtocol.Rdp, connection.Protocol);
        Assert.Null(connection.GoogleRemote);
        Assert.Equal(ConnectionProtocol.Rdp, resolved.Protocol);
        Assert.Null(resolved.GoogleRemote);
    }

    [Fact]
    public void GoogleRemoteSettings_DefaultsToTheDeviceListInABrowserWindow()
    {
        var settings = new GoogleRemoteSettings();

        Assert.Null(settings.DeviceUrl);
        Assert.Equal(GoogleRemoteLaunch.Browser, settings.Launch);
        Assert.Equal(new GoogleRemoteSettings(), settings);
        Assert.NotEqual(settings, settings with { Launch = GoogleRemoteLaunch.InApp });
    }

    private static ResolvedConnection InheritanceResolverDefaults(ConnectionNode connection) =>
        InheritanceResolver.Resolve(connection, SettingsSet.Default, _ => null);
}
