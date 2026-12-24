using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

public sealed class InheritanceResolverTests
{
    private static readonly DisplaySettings FixedDisplay = new() { SizeMode = DisplaySizeMode.Fixed, Width = 1280, Height = 720 };
    private static readonly ResourceSettings NoClipboard = ResourceSettings.Default with { Clipboard = false };
    private static readonly SecuritySettings AdminSecurity = SecuritySettings.Default with { AdminSession = true };

    [Fact]
    public void Resolve_NoOverrides_UsesDefaultsForEveryGroup()
    {
        var connection = TestData.Connection();
        var doc = new ConnectionDocument { Nodes = [connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Equal(connection.Id, resolved.ConnectionId);
        Assert.Equal(SettingsSet.Default.Credentials, resolved.Credentials);
        Assert.Equal(SettingsSet.Default.Display, resolved.Display);
        Assert.Equal(SettingsSet.Default.Resources, resolved.Resources);
        Assert.Equal(SettingsSet.Default.Experience, resolved.Experience);
        Assert.Equal(SettingsSet.Default.Security, resolved.Security);
        Assert.Equal(SettingsSet.Default.Gateway, resolved.Gateway);
        Assert.Equal(6, resolved.Origins.Count);
        Assert.All(resolved.Origins.Values, origin => Assert.Equal(SettingOrigin.Defaults, origin));
    }

    [Fact]
    public void Resolve_CopiesNameHostAndPort()
    {
        var connection = TestData.Connection("db-01", host: "192.0.2.10") with { Port = 3390 };
        var doc = new ConnectionDocument { Nodes = [connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Equal("db-01", resolved.Name);
        Assert.Equal("192.0.2.10", resolved.Host);
        Assert.Equal(3390, resolved.Port);
    }

    [Fact]
    public void Resolve_DocumentDefaults_AreUsedInsteadOfBuiltInDefaults()
    {
        var connection = TestData.Connection();
        var defaults = SettingsSet.Default with { Display = FixedDisplay };
        var doc = new ConnectionDocument { Defaults = defaults, Nodes = [connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Equal(FixedDisplay, resolved.Display);
        Assert.Equal(SettingOrigin.Defaults, resolved.Origins[SettingsGroup.Display]);
    }

    [Fact]
    public void Resolve_ConnectionOverride_WinsOverFolderAndDefaults()
    {
        var folder = TestData.Folder("ops", settings: new SettingsOverrides { Resources = NoClipboard });
        var own = ResourceSettings.Default with { Printers = false };
        var connection = TestData.Connection(parentId: folder.Id) with { Settings = new SettingsOverrides { Resources = own } };
        var doc = new ConnectionDocument { Nodes = [folder, connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Same(own, resolved.Resources);
        Assert.Equal(SettingOrigin.Self, resolved.Origins[SettingsGroup.Resources]);
    }

    [Fact]
    public void Resolve_NearestFolder_WinsOverOuterFolder()
    {
        var outer = TestData.Folder("outer", settings: new SettingsOverrides { Display = DisplaySettings.Default with { ColorDepth = ColorDepth.Bpp16 } });
        var inner = TestData.Folder("inner", outer.Id, new SettingsOverrides { Display = FixedDisplay });
        var connection = TestData.Connection(parentId: inner.Id);
        var doc = new ConnectionDocument { Nodes = [outer, inner, connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Same(FixedDisplay, resolved.Display);
        Assert.Equal(SettingOrigin.Folder(inner.Id, "inner"), resolved.Origins[SettingsGroup.Display]);
    }

    [Fact]
    public void Resolve_OuterFolder_UsedWhenNearestFolderInherits()
    {
        var outer = TestData.Folder("outer", settings: new SettingsOverrides { Security = AdminSecurity });
        var inner = TestData.Folder("inner", outer.Id);
        var connection = TestData.Connection(parentId: inner.Id);
        var doc = new ConnectionDocument { Nodes = [connection, inner, outer] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Same(AdminSecurity, resolved.Security);
        var origin = Assert.IsType<SettingOrigin.FolderOrigin>(resolved.Origins[SettingsGroup.Security]);
        Assert.Equal(outer.Id, origin.Id);
        Assert.Equal("outer", origin.Name);
        Assert.Equal(SettingOriginKind.Folder, origin.Kind);
    }

    [Fact]
    public void Resolve_EachGroupResolvedIndependently()
    {
        var credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user" };
        var root = TestData.Folder("root", settings: new SettingsOverrides { Security = AdminSecurity, Credentials = credentials });
        var child = TestData.Folder("child", root.Id, new SettingsOverrides { Resources = NoClipboard });
        var connection = TestData.Connection(parentId: child.Id) with { Settings = new SettingsOverrides { Display = FixedDisplay } };
        var doc = new ConnectionDocument { Nodes = [root, child, connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Equal(SettingOrigin.Self, resolved.Origins[SettingsGroup.Display]);
        Assert.Equal(SettingOrigin.Folder(child.Id, "child"), resolved.Origins[SettingsGroup.Resources]);
        Assert.Equal(SettingOrigin.Folder(root.Id, "root"), resolved.Origins[SettingsGroup.Security]);
        Assert.Equal(SettingOrigin.Folder(root.Id, "root"), resolved.Origins[SettingsGroup.Credentials]);
        Assert.Equal(SettingOrigin.Defaults, resolved.Origins[SettingsGroup.Experience]);
        Assert.Equal(SettingOrigin.Defaults, resolved.Origins[SettingsGroup.Gateway]);
        Assert.Same(FixedDisplay, resolved.Display);
        Assert.Same(NoClipboard, resolved.Resources);
        Assert.Same(AdminSecurity, resolved.Security);
        Assert.Same(credentials, resolved.Credentials);
    }

    [Fact]
    public void Resolve_UnknownId_ThrowsKeyNotFound()
    {
        var doc = new ConnectionDocument { Nodes = [TestData.Connection()] };

        Assert.Throws<KeyNotFoundException>(() => InheritanceResolver.Resolve(doc, Guid.NewGuid()));
    }

    [Fact]
    public void Resolve_FolderId_ThrowsArgumentException()
    {
        var folder = TestData.Folder("ops");
        var doc = new ConnectionDocument { Nodes = [folder] };

        Assert.Throws<ArgumentException>(() => InheritanceResolver.Resolve(doc, folder.Id));
    }

    [Fact]
    public void Resolve_CyclicParents_StopsWalkingAndStillResolves()
    {
        var aId = Guid.NewGuid();
        var bId = Guid.NewGuid();
        var a = new FolderNode { Id = aId, ParentId = bId, Name = "a", Settings = new SettingsOverrides { Display = FixedDisplay } };
        var b = new FolderNode { Id = bId, ParentId = aId, Name = "b" };
        var connection = TestData.Connection(parentId: bId);
        var doc = new ConnectionDocument { Nodes = [a, b, connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Same(FixedDisplay, resolved.Display);
        Assert.Equal(SettingOrigin.Folder(aId, "a"), resolved.Origins[SettingsGroup.Display]);
        Assert.Equal(SettingOrigin.Defaults, resolved.Origins[SettingsGroup.Resources]);
    }

    [Fact]
    public void Resolve_MissingParent_UsesDefaults()
    {
        var connection = TestData.Connection(parentId: Guid.NewGuid());
        var doc = new ConnectionDocument { Nodes = [connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.All(resolved.Origins.Values, origin => Assert.Equal(SettingOrigin.Defaults, origin));
    }

    [Fact]
    public void Resolve_ParentIsConnection_IsNotTreatedAsFolder()
    {
        var other = TestData.Connection("other") with { Settings = new SettingsOverrides { Display = FixedDisplay } };
        var connection = TestData.Connection(parentId: other.Id);
        var doc = new ConnectionDocument { Nodes = [other, connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Equal(SettingOrigin.Defaults, resolved.Origins[SettingsGroup.Display]);
    }

    [Fact]
    public void Resolve_ProfileMode_ExpandsToDirect()
    {
        var secret = new ProtectedSecret("dpapi-user-v1", "QUJDREVGR0hJSktMTU5PUA==");
        var profile = new CredentialProfile { Id = Guid.NewGuid(), Name = "ops", UserName = "dummy-ops", Domain = "EXAMPLE", Password = secret };
        var connection = TestData.Connection() with
        {
            Settings = new SettingsOverrides
            {
                // Fields other than the profile id are ignored in profile mode.
                Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = profile.Id, UserName = "ignored" },
            },
        };
        var doc = new ConnectionDocument { CredentialProfiles = [profile], Nodes = [connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Equal(
            new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-ops", Domain = "EXAMPLE", Password = secret },
            resolved.Credentials);
        Assert.Equal(profile.Id, resolved.CredentialProfileId);
        Assert.Equal(SettingOrigin.Self, resolved.Origins[SettingsGroup.Credentials]);
    }

    [Fact]
    public void Resolve_ProfileWithoutPassword_IsDirectWithoutPassword()
    {
        var profile = new CredentialProfile { Id = Guid.NewGuid(), Name = "ops", UserName = "dummy-ops" };
        var connection = WithProfile(TestData.Connection(), profile.Id);
        var doc = new ConnectionDocument { CredentialProfiles = [profile], Nodes = [connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-ops" }, resolved.Credentials);
    }

    [Fact]
    public void Resolve_ProfileFromFolder_ExpandsAndKeepsFolderOrigin()
    {
        var profile = new CredentialProfile { Id = Guid.NewGuid(), Name = "ops", UserName = "dummy-ops" };
        var outer = TestData.Folder("outer", settings: new SettingsOverrides
        {
            Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = profile.Id },
        });
        var inner = TestData.Folder("inner", outer.Id);
        var connection = TestData.Connection(parentId: inner.Id);
        var doc = new ConnectionDocument { CredentialProfiles = [profile], Nodes = [outer, inner, connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Equal(CredentialMode.Direct, resolved.Credentials.Mode);
        Assert.Equal("dummy-ops", resolved.Credentials.UserName);
        Assert.Equal(profile.Id, resolved.CredentialProfileId);
        Assert.Equal(SettingOrigin.Folder(outer.Id, "outer"), resolved.Origins[SettingsGroup.Credentials]);
    }

    [Fact]
    public void Resolve_MissingProfile_FallsBackToPrompt()
    {
        var missing = Guid.NewGuid();
        var connection = WithProfile(TestData.Connection(), missing);
        var doc = new ConnectionDocument { CredentialProfiles = [new CredentialProfile { Id = Guid.NewGuid(), Name = "other" }], Nodes = [connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Prompt }, resolved.Credentials);
        Assert.Equal(missing, resolved.CredentialProfileId);
        Assert.Equal(SettingOrigin.Self, resolved.Origins[SettingsGroup.Credentials]);
    }

    [Fact]
    public void Resolve_ProfileModeWithoutId_IsPromptWithoutProfileId()
    {
        var connection = TestData.Connection() with
        {
            Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile } },
        };

        var resolved = InheritanceResolver.Resolve(new ConnectionDocument { Nodes = [connection] }, connection.Id);

        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Prompt }, resolved.Credentials);
        Assert.Null(resolved.CredentialProfileId);
    }

    [Fact]
    public void Resolve_WithoutProfileLookup_TreatsProfileAsMissing()
    {
        var profileId = Guid.NewGuid();
        var connection = WithProfile(TestData.Connection(), profileId);

        var resolved = InheritanceResolver.Resolve(connection, SettingsSet.Default, _ => null);

        Assert.Equal(CredentialMode.Prompt, resolved.Credentials.Mode);
        Assert.Equal(profileId, resolved.CredentialProfileId);
    }

    [Fact]
    public void Resolve_ProfileInDefaults_IsExpanded()
    {
        var profile = new CredentialProfile { Id = Guid.NewGuid(), Name = "ops", UserName = "dummy-ops" };
        var defaults = SettingsSet.Default with { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = profile.Id } };
        var connection = TestData.Connection();
        var doc = new ConnectionDocument { Defaults = defaults, CredentialProfiles = [profile], Nodes = [connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Equal(CredentialMode.Direct, resolved.Credentials.Mode);
        Assert.Equal(profile.Id, resolved.CredentialProfileId);
        Assert.Equal(SettingOrigin.Defaults, resolved.Origins[SettingsGroup.Credentials]);
    }

    [Theory]
    [InlineData(CredentialMode.Direct)]
    [InlineData(CredentialMode.Prompt)]
    public void Resolve_NonProfileModes_PassThroughWithoutProfileId(CredentialMode mode)
    {
        // A leftover profile id outside profile mode means nothing.
        var credentials = new CredentialsSettings { Mode = mode, UserName = "dummy-user", ProfileId = Guid.NewGuid() };
        var connection = TestData.Connection() with { Settings = new SettingsOverrides { Credentials = credentials } };

        var resolved = InheritanceResolver.Resolve(new ConnectionDocument { Nodes = [connection] }, connection.Id);

        Assert.Same(credentials, resolved.Credentials);
        Assert.Null(resolved.CredentialProfileId);
    }

    [Fact]
    public void Resolve_DuplicateProfileIdsInDocument_UsesTheFirst()
    {
        var id = Guid.NewGuid();
        var connection = WithProfile(TestData.Connection(), id);
        var doc = new ConnectionDocument
        {
            CredentialProfiles = [new CredentialProfile { Id = id, Name = "first", UserName = "first" }, new CredentialProfile { Id = id, Name = "second", UserName = "second" }],
            Nodes = [connection],
        };

        Assert.Equal("first", InheritanceResolver.Resolve(doc, connection.Id).Credentials.UserName);
    }

    [Fact]
    public void Resolve_DocumentWithNullEntries_IgnoresThem()
    {
        // JSON lists may contain null; the document overload must not fail on them.
        var profile = new CredentialProfile { Id = Guid.NewGuid(), Name = "ops", UserName = "dummy-ops" };
        var connection = WithProfile(TestData.Connection(), profile.Id);
        var doc = new ConnectionDocument { CredentialProfiles = [null!, profile], Nodes = [null!, connection] };

        Assert.Equal("dummy-ops", InheritanceResolver.Resolve(doc, connection.Id).Credentials.UserName);
    }

    [Fact]
    public void ResolveInherited_FolderChain_ReportsOriginFolder()
    {
        var outer = TestData.Folder("outer", settings: new SettingsOverrides { Security = AdminSecurity, Display = FixedDisplay });
        var inner = TestData.Folder("inner", outer.Id, new SettingsOverrides { Resources = NoClipboard, Display = DisplaySettings.Default with { ColorDepth = ColorDepth.Bpp16 } });
        var index = new Dictionary<Guid, Node> { [outer.Id] = outer, [inner.Id] = inner };
        var defaults = SettingsSet.Default with { Experience = ExperienceSettings.Default with { AutoReconnect = false } };

        var inherited = InheritanceResolver.ResolveInherited(inner.Id, defaults, id => index.GetValueOrDefault(id));

        Assert.Same(AdminSecurity, inherited.Values.Security);
        Assert.Same(NoClipboard, inherited.Values.Resources);
        Assert.Equal(ColorDepth.Bpp16, inherited.Values.Display.ColorDepth);
        Assert.Same(defaults.Experience, inherited.Values.Experience);
        Assert.Equal(SettingOrigin.Folder(outer.Id, "outer"), inherited.Origins[SettingsGroup.Security]);
        Assert.Equal(SettingOrigin.Folder(inner.Id, "inner"), inherited.Origins[SettingsGroup.Resources]);
        Assert.Equal(SettingOrigin.Folder(inner.Id, "inner"), inherited.Origins[SettingsGroup.Display]);
        Assert.Equal(SettingOrigin.Defaults, inherited.Origins[SettingsGroup.Experience]);
        Assert.Equal(SettingOrigin.Defaults, inherited.Origins[SettingsGroup.Credentials]);
        Assert.Equal(6, inherited.Origins.Count);
    }

    [Fact]
    public void ResolveInherited_TopLevel_ReturnsDefaults()
    {
        var defaults = SettingsSet.Default with { Display = FixedDisplay };

        var inherited = InheritanceResolver.ResolveInherited(null, defaults, _ => throw new InvalidOperationException("no lookup expected"));

        Assert.Equal(defaults, inherited.Values);
        Assert.All(inherited.Origins.Values, origin => Assert.Equal(SettingOrigin.Defaults, origin));
    }

    [Fact]
    public void ResolveInherited_DoesNotExpandProfiles()
    {
        var group = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = Guid.NewGuid() };
        var folder = TestData.Folder("ops", settings: new SettingsOverrides { Credentials = group });

        var inherited = InheritanceResolver.ResolveInherited(folder.Id, SettingsSet.Default, id => id == folder.Id ? folder : null);

        Assert.Same(group, inherited.Values.Credentials);
        Assert.Equal(SettingOrigin.Folder(folder.Id, "ops"), inherited.Origins[SettingsGroup.Credentials]);
    }

    [Fact]
    public void ResolveInherited_UnknownOrConnectionId_ReturnsDefaults()
    {
        var connection = TestData.Connection() with { Settings = new SettingsOverrides { Display = FixedDisplay } };

        var unknown = InheritanceResolver.ResolveInherited(Guid.NewGuid(), SettingsSet.Default, _ => null);
        var notFolder = InheritanceResolver.ResolveInherited(connection.Id, SettingsSet.Default, id => id == connection.Id ? connection : null);

        Assert.Equal(SettingsSet.Default, unknown.Values);
        Assert.Equal(SettingsSet.Default, notFolder.Values);
        Assert.All(notFolder.Origins.Values, origin => Assert.Equal(SettingOrigin.Defaults, origin));
    }

    [Fact]
    public void ResolveInherited_CyclicFolders_Terminates()
    {
        var aId = Guid.NewGuid();
        var bId = Guid.NewGuid();
        var a = new FolderNode { Id = aId, ParentId = bId, Name = "a", Settings = new SettingsOverrides { Display = FixedDisplay } };
        var b = new FolderNode { Id = bId, ParentId = aId, Name = "b" };
        var index = new Dictionary<Guid, Node> { [aId] = a, [bId] = b };

        var inherited = InheritanceResolver.ResolveInherited(bId, SettingsSet.Default, id => index.GetValueOrDefault(id));

        Assert.Same(FixedDisplay, inherited.Values.Display);
        Assert.Equal(SettingOrigin.Folder(aId, "a"), inherited.Origins[SettingsGroup.Display]);
    }

    [Fact]
    public void ResolveInherited_EqualsWhatAnInheritingConnectionResolves()
    {
        var root = TestData.Folder("root", settings: new SettingsOverrides { Security = AdminSecurity, Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy" } });
        var child = TestData.Folder("child", root.Id, new SettingsOverrides { Display = FixedDisplay });
        var connection = TestData.Connection(parentId: child.Id);
        var doc = new ConnectionDocument { Nodes = [root, child, connection] };
        var index = doc.Nodes.ToDictionary(n => n.Id);

        var inherited = InheritanceResolver.ResolveInherited(child.Id, doc.Defaults, id => index.GetValueOrDefault(id));
        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Equal(
            new SettingsSet
            {
                Credentials = resolved.Credentials,
                Display = resolved.Display,
                Resources = resolved.Resources,
                Experience = resolved.Experience,
                Security = resolved.Security,
                Gateway = resolved.Gateway,
            },
            inherited.Values);
        Assert.Equal(resolved.Origins.OrderBy(p => p.Key), inherited.Origins.OrderBy(p => p.Key));
    }

    [Fact]
    public void ResolveForQuickConnect_UsesDefaultsAndHasNoConnectionId()
    {
        var defaults = SettingsSet.Default with { Resources = NoClipboard };

        var resolved = InheritanceResolver.ResolveForQuickConnect(defaults, " 192.0.2.20 ", 3390);

        Assert.Null(resolved.ConnectionId);
        Assert.Equal("192.0.2.20", resolved.Host);
        Assert.Equal(3390, resolved.Port);
        Assert.Equal("192.0.2.20:3390", resolved.Name);
        Assert.Same(NoClipboard, resolved.Resources);
        Assert.Equal(6, resolved.Origins.Count);
        Assert.All(resolved.Origins.Values, origin => Assert.Equal(SettingOrigin.Defaults, origin));
    }

    [Fact]
    public void ResolveForQuickConnect_DefaultPort_NameIsHostOnly()
    {
        var resolved = InheritanceResolver.ResolveForQuickConnect(SettingsSet.Default, "web-01.example.test", 3389);

        Assert.Equal("web-01.example.test", resolved.Name);
    }

    [Theory]
    [InlineData("", 3389)]
    [InlineData("   ", 3389)]
    public void ResolveForQuickConnect_BlankHost_Throws(string host, int port)
    {
        Assert.Throws<ArgumentException>(() => InheritanceResolver.ResolveForQuickConnect(SettingsSet.Default, host, port));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void ResolveForQuickConnect_PortOutOfRange_Throws(int port)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => InheritanceResolver.ResolveForQuickConnect(SettingsSet.Default, "web-01", port));
    }

    // ---- Google Remote (GR-01, GR-05) ---------------------------------------------------------------------------------

    private const string DeviceLink = "https://remotedesktop.google.com/access/session/Dummy-Device-01";

    [Fact]
    public void Resolve_Rdp_IsRdpWithoutGoogleRemote()
    {
        var resolved = InheritanceResolver.Resolve(TestData.Connection(), SettingsSet.Default, _ => null);

        Assert.Equal(ConnectionProtocol.Rdp, resolved.Protocol);
        Assert.Null(resolved.GoogleRemote);
    }

    [Fact]
    public void Resolve_GoogleRemote_CopiesProtocolAndSettings_AndStillFillsTheRdpGroups()
    {
        var folder = TestData.Folder("ops", settings: new SettingsOverrides { Display = FixedDisplay });
        var settings = new GoogleRemoteSettings { DeviceUrl = DeviceLink, Launch = GoogleRemoteLaunch.InApp };
        var connection = GoogleRemoteNode(settings, folder.Id);
        var doc = new ConnectionDocument { Nodes = [folder, connection] };

        var resolved = InheritanceResolver.Resolve(doc, connection.Id);

        Assert.Equal(ConnectionProtocol.GoogleRemote, resolved.Protocol);
        Assert.Same(settings, resolved.GoogleRemote);
        Assert.Equal((connection.Id, "집 PC", string.Empty, 3389), (resolved.ConnectionId!.Value, resolved.Name, resolved.Host, resolved.Port));
        Assert.Same(FixedDisplay, resolved.Display);
        Assert.Equal(SettingOrigin.Folder(folder.Id, "ops"), resolved.Origins[SettingsGroup.Display]);
    }

    [Fact]
    public void Resolve_InconsistentDrafts_KeepTheInvariant()
    {
        // A Google Remote draft without settings opens the device list; an RDP draft never carries Google Remote settings.
        var google = InheritanceResolver.Resolve(GoogleRemoteNode(null), SettingsSet.Default, _ => null);
        var rdp = InheritanceResolver.Resolve(TestData.Connection() with { GoogleRemote = new GoogleRemoteSettings { DeviceUrl = DeviceLink } }, SettingsSet.Default, _ => null);

        Assert.Equal(new GoogleRemoteSettings(), google.GoogleRemote);
        Assert.Null(rdp.GoogleRemote);
        Assert.Equal(ConnectionProtocol.Rdp, rdp.Protocol);
    }

    [Fact]
    public void ResolveGoogleRemoteQuickConnect_DefaultsAndNoConnectionId()
    {
        var defaults = SettingsSet.Default with { Resources = NoClipboard };

        var resolved = InheritanceResolver.ResolveGoogleRemoteQuickConnect(
            defaults,
            "  Google 원격 · e-Dev-01  ",
            new GoogleRemoteSettings { DeviceUrl = " <" + DeviceLink + "/?code=one-time> ", Launch = GoogleRemoteLaunch.InApp });

        Assert.Null(resolved.ConnectionId);
        Assert.Equal("Google 원격 · e-Dev-01", resolved.Name);
        Assert.Equal((string.Empty, 3389), (resolved.Host, resolved.Port));
        Assert.Equal(ConnectionProtocol.GoogleRemote, resolved.Protocol);
        Assert.Equal(new GoogleRemoteSettings { DeviceUrl = DeviceLink, Launch = GoogleRemoteLaunch.InApp }, resolved.GoogleRemote);
        Assert.Same(NoClipboard, resolved.Resources);
        Assert.Equal(6, resolved.Origins.Count);
        Assert.All(resolved.Origins.Values, origin => Assert.Equal(SettingOrigin.Defaults, origin));
        Assert.Null(resolved.CredentialProfileId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void ResolveGoogleRemoteQuickConnect_WithoutLink_OpensTheDeviceList(string? deviceUrl)
    {
        var resolved = InheritanceResolver.ResolveGoogleRemoteQuickConnect(SettingsSet.Default, "Google 원격", new GoogleRemoteSettings { DeviceUrl = deviceUrl });

        Assert.Equal(new GoogleRemoteSettings(), resolved.GoogleRemote);
        Assert.Equal(GoogleRemoteLink.AccessUrl, GoogleRemoteLink.StartUrl(resolved.GoogleRemote!));
    }

    [Fact]
    public void ResolveGoogleRemoteQuickConnect_InvalidArguments_Throw()
    {
        var settings = new GoogleRemoteSettings();

        Assert.Throws<ArgumentException>(() => InheritanceResolver.ResolveGoogleRemoteQuickConnect(SettingsSet.Default, " ", settings));
        Assert.Throws<ArgumentNullException>(() => InheritanceResolver.ResolveGoogleRemoteQuickConnect(SettingsSet.Default, null!, settings));
        Assert.Throws<ArgumentNullException>(() => InheritanceResolver.ResolveGoogleRemoteQuickConnect(null!, "x", settings));
        Assert.Throws<ArgumentNullException>(() => InheritanceResolver.ResolveGoogleRemoteQuickConnect(SettingsSet.Default, "x", null!));
        var badLink = Assert.Throws<ArgumentException>(() =>
            InheritanceResolver.ResolveGoogleRemoteQuickConnect(SettingsSet.Default, "x", new GoogleRemoteSettings { DeviceUrl = "https://evil.example.test/Dummy-Leak-Marker" }));
        Assert.DoesNotContain("Dummy-Leak-Marker", badLink.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveForQuickConnect_IsRdp()
    {
        var resolved = InheritanceResolver.ResolveForQuickConnect(SettingsSet.Default, "web-01.example.test", 3389);

        Assert.Equal(ConnectionProtocol.Rdp, resolved.Protocol);
        Assert.Null(resolved.GoogleRemote);
    }

    private static ConnectionNode GoogleRemoteNode(GoogleRemoteSettings? settings, Guid? parentId = null) => new()
    {
        Id = Guid.NewGuid(),
        ParentId = parentId,
        Name = "집 PC",
        Host = string.Empty,
        Protocol = ConnectionProtocol.GoogleRemote,
        GoogleRemote = settings,
    };

    private static ConnectionNode WithProfile(ConnectionNode connection, Guid profileId) => connection with
    {
        Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = profileId } },
    };
}
