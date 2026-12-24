using RemoteView.Core.Formats;
using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

/// <summary>
/// CM-09 mapping (docs/plans/M4.md §4.6, D5, D12, R5, R6). Every row of the §4.6 table has a case here. Nodes are built
/// in memory; "encrypted" values are opaque test tokens resolved by <see cref="FindSecret"/> (dummy passwords only).
/// </summary>
public sealed class MremoteNgMapperTests
{
    private const string Host = "web-01.example.test";

    private static readonly InheritedSettings Defaults = InheritanceResolver.ResolveInherited(null, SettingsSet.Default, _ => null);

    /// <summary>Test "ciphertexts" → dummy plaintexts. ENC-A2 encrypts the same password as ENC-A (another salt).</summary>
    private static readonly Dictionary<string, string> Plaintexts = new(StringComparer.Ordinal)
    {
        ["ENC-A"] = "Dummy-A-Pa55",
        ["ENC-A2"] = "Dummy-A-Pa55",
        ["ENC-B"] = "Dummy-B-Pa55",
        ["ENC-GW"] = "Dummy-Gw-Pa55",
        ["ENC-EMPTY"] = string.Empty,
    };

    // ---- Structure (§4.6 노드 종류, D5d) -------------------------------------------------------------------------

    [Fact]
    public void Map_ContainersAndRdpConnections_KeepTreeAndOrder()
    {
        var roots = new[]
        {
            Folder("A", [Rdp("a1"), Folder("B", [Rdp("b1"), Rdp("b2")]), Rdp("a2")]),
            Rdp("top"),
            Folder("C", [Rdp("c1")]),
        };

        var plan = Map(roots);

        Assert.Equal(ImportSource.MremoteNg, plan.Source);
        Assert.Equal(["A", "a1", "B", "b1", "b2", "a2", "top", "C", "c1"], plan.Nodes.Select(n => n.Name));
        var byName = plan.Nodes.ToDictionary(n => n.Name);
        Assert.Null(byName["A"].ParentId);
        Assert.Equal(byName["A"].Id, byName["a1"].ParentId);
        Assert.Equal(byName["A"].Id, byName["B"].ParentId);
        Assert.Equal(byName["B"].Id, byName["b2"].ParentId);
        Assert.Equal(byName["A"].Id, byName["a2"].ParentId);
        Assert.Null(byName["top"].ParentId);
        Assert.Equal(byName["C"].Id, byName["c1"].ParentId);
        Assert.Equal([0, 0, 1, 0, 1, 2, 1, 2, 0], plan.Nodes.Select(n => n.Order));
        Assert.Equal(plan.Nodes.Count, plan.Nodes.Select(n => n.Id).Distinct().Count());
        Assert.DoesNotContain(Guid.Empty, plan.Nodes.Select(n => n.Id));
        Assert.Equal(3, plan.Folders);
        Assert.Equal(6, plan.Connections);
        Assert.Empty(plan.Issues);
    }

    [Theory]
    [InlineData("SSH2")]
    [InlineData("VNC")]
    [InlineData("ICA")]
    [InlineData("Telnet")]
    [InlineData("HTTPS")]
    [InlineData("PowerShell")]
    [InlineData("1")]
    public void Map_NonRdpProtocol_IsSkippedWithItsName(string protocol)
    {
        var plan = Map([Folder("F", [Rdp("keep"), Connection("other", ("Hostname", Host), ("Protocol", protocol))])]);

        Assert.Equal(["F", "keep"], plan.Nodes.Select(n => n.Name));
        Assert.Equal([new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.NotRdp, "F / other", protocol)], plan.Issues);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("RDP")]
    [InlineData("rdp")]
    [InlineData(" RDP ")]
    [InlineData("0")]
    public void Map_RdpProtocol_IsImported(string? protocol)
    {
        var attributes = protocol is null ? new[] { ("Hostname", Host) } : [("Hostname", Host), ("Protocol", protocol)];

        var plan = Map([Connection("c", attributes)]);

        Assert.Equal(1, plan.Connections);
        Assert.Empty(plan.Issues);
    }

    [Fact]
    public void Map_NonRdpProtocol_LongName_IsShortenedInDetail()
    {
        var protocol = new string('X', 40);

        var plan = Map([Connection("c", ("Hostname", Host), ("Protocol", protocol))]);

        Assert.Equal(new string('X', 32), Assert.Single(plan.Issues).Detail);
    }

    [Fact]
    public void Map_FolderWithoutRdpConnections_IsOmitted()
    {
        var roots = new[]
        {
            Folder("ssh only", [Connection("s1", ("Hostname", Host), ("Protocol", "SSH2")), Folder("inner", [Connection("v1", ("Hostname", Host), ("Protocol", "VNC"))])]),
            Folder("kept", [Rdp("r1"), Folder("empty", []), Folder("no host", [Connection("n1", ("Protocol", "RDP"))])]),
        };

        var plan = Map(roots);

        Assert.Equal(["kept", "r1"], plan.Nodes.Select(n => n.Name));
        Assert.Equal(
            [
                Skipped(ImportIssueKind.EmptyFolderOmitted, "ssh only"),
                Skipped(ImportIssueKind.NotRdp, "ssh only / s1", "SSH2"),
                Skipped(ImportIssueKind.NotRdp, "ssh only / inner / v1", "VNC"),
                Skipped(ImportIssueKind.EmptyFolderOmitted, "kept / empty"),
                Skipped(ImportIssueKind.EmptyFolderOmitted, "kept / no host"),
                Skipped(ImportIssueKind.MissingHost, "kept / no host / n1"),
            ],
            plan.Issues);
        Assert.Equal(6, plan.Skipped);
    }

    [Fact]
    public void Map_InheritedProtocolAndPort_FollowParent()
    {
        var roots = new[]
        {
            Folder(
                "F",
                [
                    Connection("inherits ssh", ("Hostname", Host), ("Protocol", "RDP"), ("InheritProtocol", "true")),
                    Connection("own rdp", ("Hostname", Host), ("Protocol", "RDP"), ("InheritPort", "True"), ("Port", "3389")),
                ],
                ("Protocol", "SSH2"),
                ("Port", "3390")),
        };

        var plan = Map(roots);

        var connection = Assert.IsType<ConnectionNode>(plan.Nodes.Single(n => n.Name == "own rdp"));
        Assert.Equal(3390, connection.Port);
        Assert.Equal([Skipped(ImportIssueKind.NotRdp, "F / inherits ssh", "SSH2")], plan.Issues);
    }

    [Fact]
    public void Map_TopLevelNode_IgnoresInheritFlags()
    {
        // mRemoteNG: InheritanceActive is false for nodes whose parent is the root.
        var plan = Map([Connection("top", ("Hostname", Host), ("Protocol", "RDP"), ("Port", "3391"), ("InheritPort", "true"), ("Username", "dummy-own"), ("InheritUsername", "true"))]);

        var connection = Assert.IsType<ConnectionNode>(Assert.Single(plan.Nodes));
        Assert.Equal(3391, connection.Port);
        Assert.Equal("dummy-own", connection.Settings.Credentials!.UserName);
        Assert.Empty(plan.Issues);
    }

    // ---- Name, address, description (§4.6 이름·주소·설명) ---------------------------------------------------------

    [Theory]
    [InlineData("", Host, "", Host, 3389)]
    [InlineData("  ", Host, "3390", Host + ":3390", 3390)]
    [InlineData("", "2001:db8::1", "3390", "[2001:db8::1]:3390", 3390)]
    [InlineData(" named ", Host, "", "named", 3389)]
    public void Map_BlankName_UsesTheAddress(string name, string host, string port, string expectedName, int expectedPort)
    {
        var plan = Map([Connection(name, ("Hostname", host), ("Port", port))]);

        var connection = Assert.IsType<ConnectionNode>(Assert.Single(plan.Nodes));
        Assert.Equal(expectedName, connection.Name);
        Assert.Equal(expectedPort, connection.Port);
    }

    [Fact]
    public void Map_BlankFolderName_UsesPlaceholder()
    {
        var plan = Map([Folder(" ", [Rdp("c")])]);

        Assert.Equal(MremoteNgMapper.UnnamedName, plan.Nodes[0].Name);
    }

    [Theory]
    [InlineData("web-01.example.test:3390", "", "web-01.example.test", 3390)]
    [InlineData("web-01.example.test:3390", "3399", "web-01.example.test", 3390)]
    [InlineData("[2001:db8::1]:3391", "", "2001:db8::1", 3391)]
    [InlineData("[2001:db8::1]", "3392", "2001:db8::1", 3392)]
    [InlineData("2001:db8::1", "3393", "2001:db8::1", 3393)]
    [InlineData("  192.0.2.1  ", "", "192.0.2.1", 3389)]
    public void Map_HostAndPort_AreSplitWhenCombined(string hostname, string port, string expectedHost, int expectedPort)
    {
        var plan = Map([Connection("c", ("Hostname", hostname), ("Port", port))]);

        var connection = Assert.IsType<ConnectionNode>(Assert.Single(plan.Nodes));
        Assert.Equal((expectedHost, expectedPort), (connection.Host, connection.Port));
        Assert.Empty(plan.Issues);
    }

    [Theory]
    [InlineData(null, ImportIssueKind.MissingHost)]
    [InlineData("   ", ImportIssueKind.MissingHost)]
    [InlineData("bad host", ImportIssueKind.InvalidHost)]
    [InlineData("rdp://host.example.test", ImportIssueKind.InvalidHost)]
    [InlineData("web-01.example.test:99999", ImportIssueKind.InvalidHost)]
    public void Map_MissingOrInvalidHost_IsSkipped(string? hostname, ImportIssueKind kind)
    {
        var attributes = hostname is null ? Array.Empty<(string, string)>() : [("Hostname", hostname)];

        var plan = Map([Folder("F", [Connection("c", attributes), Rdp("ok")])]);

        Assert.Equal(["F", "ok"], plan.Nodes.Select(n => n.Name));
        Assert.Equal([Skipped(kind, "F / c")], plan.Issues);
    }

    [Theory]
    [InlineData(null, 3389, false)]
    [InlineData("0", 3389, false)]
    [InlineData("abc", 3389, false)]
    [InlineData("3390", 3390, false)]
    [InlineData("65535", 65535, false)]
    [InlineData("65536", 3389, true)]
    [InlineData("-1", 3389, true)]
    public void Map_Port_DefaultsAndResets(string? port, int expected, bool reset)
    {
        var attributes = port is null ? new[] { ("Hostname", Host) } : [("Hostname", Host), ("Port", port)];

        var plan = Map([Connection("c", attributes)]);

        Assert.Equal(expected, Assert.IsType<ConnectionNode>(Assert.Single(plan.Nodes)).Port);
        Assert.Equal(reset ? [Warning(ImportIssueKind.PortReset, "c")] : [], plan.Issues);
    }

    [Fact]
    public void Map_Description_IsTrimmedAndInheritable()
    {
        var plan = Map([Folder("F", [Rdp("own", ("Descr", "  own text  ")), Rdp("inherits", ("Descr", "x"), ("InheritDescription", "true")), Rdp("blank", ("Descr", " "))], ("Descr", "folder text"))]);

        var connections = plan.Nodes.OfType<ConnectionNode>().ToDictionary(c => c.Name);
        Assert.Equal("own text", connections["own"].Description);
        Assert.Equal("folder text", connections["inherits"].Description);
        Assert.Null(connections["blank"].Description);
    }

    // ---- Credentials (§4.6 Credentials) --------------------------------------------------------------------------

    [Fact]
    public void Map_Password_IsDirectWithProtectedSecret()
    {
        var plan = Map([Rdp("c", ("Username", " dummy-user "), ("Domain", "EXAMPLE"), ("Password", "ENC-A"))]);

        var credentials = Connections(plan)["c"].Settings.Credentials;
        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user", Domain = "EXAMPLE", Password = Sealed("Dummy-A-Pa55") }, credentials);
        Assert.Equal(1, plan.SecretsImported);
        Assert.Empty(plan.Issues);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ENC-EMPTY")]
    public void Map_NoPassword_IsPromptKeepingUserAndDomain(string? password)
    {
        var attributes = new List<(string, string)> { ("Username", "dummy-user"), ("Domain", "EXAMPLE") };
        if (password is not null)
        {
            attributes.Add(("Password", password));
        }

        var plan = Map([Rdp("c", [.. attributes])]);

        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = "dummy-user", Domain = "EXAMPLE" }, Connections(plan)["c"].Settings.Credentials);
        Assert.Equal(0, plan.SecretsImported);
        Assert.Empty(plan.Issues);
    }

    [Fact]
    public void Map_UndecryptablePassword_WarnsAndPrompts()
    {
        var plan = Map([Rdp("c", ("Username", "dummy-user"), ("Password", "ENC-UNKNOWN"))]);

        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = "dummy-user" }, Connections(plan)["c"].Settings.Credentials);
        Assert.Equal([Warning(ImportIssueKind.PasswordNotImported, "c", "Password")], plan.Issues);
    }

    [Theory]
    [InlineData("DelineaSecretServer", true)]
    [InlineData("OnePassword", true)]
    [InlineData("None", false)]
    [InlineData("0", false)]
    [InlineData("", false)]
    public void Map_ExternalCredentialProvider_ImportsNoPassword(string provider, bool external)
    {
        var lookups = new List<string>();
        var plan = Map([Rdp("c", ("Username", "dummy-user"), ("Password", "ENC-A"), ("ExternalCredentialProvider", provider))], lookups: lookups);

        var credentials = Connections(plan)["c"].Settings.Credentials!;
        Assert.Equal(external ? CredentialMode.Prompt : CredentialMode.Direct, credentials.Mode);
        Assert.Equal(external ? [Warning(ImportIssueKind.PasswordNotImported, "c", "ExternalCredentialProvider")] : [], plan.Issues);
        Assert.Equal(external ? [] : ["ENC-A"], lookups);
    }

    [Fact]
    public void Map_InheritedCredentials_FoldIntoTheFolder()
    {
        var plan = Map(
        [
            Folder(
                "F",
                [
                    Rdp("inherits", ("InheritUsername", "true"), ("InheritDomain", "true"), ("InheritPassword", "true")),
                    Rdp("same values", ("Username", "dummy-admin"), ("Domain", "EXAMPLE"), ("Password", "ENC-A2")),
                    Rdp("other", ("Username", "dummy-admin"), ("Domain", "EXAMPLE"), ("Password", "ENC-B")),
                ],
                ("Username", "dummy-admin"),
                ("Domain", "EXAMPLE"),
                ("Password", "ENC-A")),
        ]);

        var folder = Assert.IsType<FolderNode>(plan.Nodes[0]);
        Assert.Equal(Sealed("Dummy-A-Pa55"), folder.Settings.Credentials!.Password);
        var connections = Connections(plan);
        Assert.Null(connections["inherits"].Settings.Credentials);
        Assert.Null(connections["same values"].Settings.Credentials);
        Assert.Equal(Sealed("Dummy-B-Pa55"), connections["other"].Settings.Credentials!.Password);
        Assert.Equal(2, plan.SecretsImported);
        Assert.Empty(plan.Issues);
    }

    [Fact]
    public void Map_StalePasswordWithInheritPassword_IsNotUsed()
    {
        // R6: old files keep a Password next to InheritPassword="True"; the parent's value wins and the stale one is never decrypted.
        var lookups = new List<string>();
        var roots = new[] { Folder("F", [Rdp("c", ("Password", "ENC-B"), ("InheritPassword", "True"), ("InheritUsername", "True"), ("InheritDomain", "True"))], ("Password", "ENC-A")) };

        var plan = Map(roots, lookups: lookups);

        Assert.Null(Connections(plan)["c"].Settings.Credentials);
        Assert.DoesNotContain("ENC-B", lookups);
        Assert.DoesNotContain("ENC-B", MremoteNgMapper.RequiredSecrets(roots));
    }

    // ---- Display (§4.6 Display) ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("FitToWindow", "true", "2.6", "FitToPane/Dynamic/1920x1080", null)]
    [InlineData("FitToWindow", "false", "2.6", "FitToPane/None/1920x1080", null)]
    [InlineData("fittowindow", "True", "2.6", "FitToPane/Dynamic/1920x1080", null)]
    [InlineData("SmartSize", "true", "2.6", "FitToPane/SmartSizing/1920x1080", null)]
    [InlineData("Fullscreen", "false", "2.6", "FitToPane/Dynamic/1920x1080", ImportIssueKind.FullScreenStartIgnored)]
    [InlineData("Res1280x720", "true", "2.6", "Fixed/None/1280x720", null)]
    [InlineData("Res3840x2160", "false", "2.6", "Fixed/None/3840x2160", null)]
    [InlineData("Res100x9000", "false", "2.6", "Fixed/None/200x8192", ImportIssueKind.SizeAdjusted)]
    [InlineData(null, "true", "2.6", "FitToPane/Dynamic/1920x1080", null)]
    [InlineData(null, null, "2.6", "FitToPane/None/1920x1080", null)]
    [InlineData(null, null, "2.4", "FitToPane/Dynamic/1920x1080", null)]
    [InlineData("Unknown", "false", "2.6", "FitToPane/None/1920x1080", null)]
    [InlineData("1", "true", "2.6", "FitToPane/Dynamic/1920x1080", null)]
    public void Map_Resolution_MapsSizeAndResize(string? resolution, string? automaticResize, string version, string expected, ImportIssueKind? warning)
    {
        var attributes = new List<(string, string)>();
        AddIf(attributes, "Resolution", resolution);
        AddIf(attributes, "AutomaticResize", automaticResize);

        var plan = Map([Rdp("c", [.. attributes])], confVersion: Version(version));

        var display = Resolved(plan, "c").Display;
        Assert.Equal(expected, $"{display.SizeMode}/{display.ResizeMode}/{display.Width}x{display.Height}");
        Assert.Equal(warning is { } kind ? [Warning(kind, "c")] : [], plan.Issues);
    }

    [Theory]
    [InlineData("Colors15Bit", ColorDepth.Bpp15, false)]
    [InlineData("Colors16Bit", ColorDepth.Bpp16, false)]
    [InlineData("Colors24Bit", ColorDepth.Bpp24, false)]
    [InlineData("Colors32Bit", ColorDepth.Bpp32, false)]
    [InlineData("colors24bit", ColorDepth.Bpp24, false)]
    [InlineData("24", ColorDepth.Bpp24, false)]
    [InlineData("Colors256", ColorDepth.Bpp16, true)]
    [InlineData("8", ColorDepth.Bpp16, true)]
    [InlineData(null, ColorDepth.Bpp32, false)]
    [InlineData("Millions", ColorDepth.Bpp32, false)]
    public void Map_Colors_MapsColorDepth(string? colors, ColorDepth expected, bool adjusted)
    {
        var attributes = new List<(string, string)> { ("Resolution", "FitToWindow"), ("AutomaticResize", "true") };
        AddIf(attributes, "Colors", colors);

        var plan = Map([Rdp("c", [.. attributes])]);

        Assert.Equal(expected, Resolved(plan, "c").Display.ColorDepth);
        Assert.Equal(adjusted ? [Warning(ImportIssueKind.ColorDepthAdjusted, "c")] : [], plan.Issues);
    }

    [Fact]
    public void Map_FitToPane_KeepsTheInheritedFixedSize()
    {
        // Width and height do not matter when fitting the pane: they follow the inherited group so it can fold.
        var inherited = WithDefaults(SettingsSet.Default with { Display = DisplaySettings.Default with { Width = 1600, Height = 900 } });

        var plan = Map([Rdp("c", ("Resolution", "FitToWindow"), ("AutomaticResize", "true"), ("Colors", "Colors32Bit"))], inherited: inherited);

        Assert.Null(Connections(plan)["c"].Settings.Display);
    }

    // ---- Resources (§4.6 Resources, D12) ---------------------------------------------------------------------------

    [Theory]
    [InlineData(null, "2.6", true)]
    [InlineData(null, "2.7", false)]
    [InlineData("true", "2.9", true)]
    [InlineData("False", "2.5", false)]
    [InlineData("junk", "2.8", false)]
    public void Map_RedirectClipboard_DefaultsByVersion(string? value, string version, bool expected)
    {
        var attributes = new List<(string, string)>();
        AddIf(attributes, "RedirectClipboard", value);

        var plan = Map([Rdp("c", [.. attributes])], confVersion: Version(version));

        Assert.Equal(expected, Resolved(plan, "c").Resources.Clipboard);
    }

    [Theory]
    [InlineData("true", DriveRedirection.All, false)]
    [InlineData("True", DriveRedirection.All, false)]
    [InlineData("Local", DriveRedirection.All, false)]
    [InlineData("All", DriveRedirection.All, false)]
    [InlineData("2", DriveRedirection.All, false)]
    [InlineData("Custom", DriveRedirection.None, true)]
    [InlineData("false", DriveRedirection.None, false)]
    [InlineData("None", DriveRedirection.None, false)]
    [InlineData(null, DriveRedirection.None, false)]
    public void Map_RedirectDiskDrives_BoolOrEnum(string? value, DriveRedirection expected, bool selection)
    {
        var attributes = new List<(string, string)> { ("RedirectDiskDrivesCustom", "C:") };
        AddIf(attributes, "RedirectDiskDrives", value);

        var plan = Map([Rdp("c", [.. attributes])]);

        Assert.Equal(expected, Resolved(plan, "c").Resources.Drives);
        Assert.Equal(selection ? [Warning(ImportIssueKind.DriveSelectionNotSupported, "c")] : [], plan.Issues);
    }

    [Theory]
    [InlineData("BringToThisComputer", AudioPlayback.Local)]
    [InlineData("LeaveAtRemoteComputer", AudioPlayback.Remote)]
    [InlineData("DoNotPlay", AudioPlayback.None)]
    [InlineData("1", AudioPlayback.Remote)]
    [InlineData(null, AudioPlayback.Local)]
    [InlineData("Loud", AudioPlayback.Local)]
    public void Map_RedirectSound_MapsAudio(string? value, AudioPlayback expected)
    {
        var attributes = new List<(string, string)>();
        AddIf(attributes, "RedirectSound", value);

        Assert.Equal(expected, Resolved(Map([Rdp("c", [.. attributes])]), "c").Resources.Audio);
    }

    [Theory]
    [InlineData("true", KeyboardHook.Remote)]
    [InlineData("True", KeyboardHook.Remote)]
    [InlineData("false", KeyboardHook.FullScreenOnly)]
    [InlineData(null, KeyboardHook.FullScreenOnly)]
    public void Map_RedirectKeys_D12(string? value, KeyboardHook expected)
    {
        var attributes = new List<(string, string)>();
        AddIf(attributes, "RedirectKeys", value);

        Assert.Equal(expected, Resolved(Map([Rdp("c", [.. attributes])]), "c").Resources.Keyboard);
    }

    [Fact]
    public void Map_RedirectFlags_MapPrintersSmartCardsPortsAndMicrophone()
    {
        var on = Resolved(Map([Rdp("c", ("RedirectPrinters", "true"), ("RedirectSmartCards", "True"), ("RedirectPorts", "true"), ("RedirectAudioCapture", "true"))]), "c").Resources;
        var off = Resolved(Map([Rdp("c")]), "c").Resources;

        Assert.Equal((true, true, true, true), (on.Printers, on.SmartCards, on.Ports, on.Microphone));
        Assert.Equal((false, false, false, false), (off.Printers, off.SmartCards, off.Ports, off.Microphone));
    }

    // ---- Experience (§4.6 Experience) ------------------------------------------------------------------------------

    [Theory]
    [InlineData("Modem", NetworkConnectionType.Modem)]
    [InlineData("BroadbandLow", NetworkConnectionType.LowSpeedBroadband)]
    [InlineData("Satellite", NetworkConnectionType.Satellite)]
    [InlineData("BroadbandHigh", NetworkConnectionType.HighSpeedBroadband)]
    [InlineData("Wan", NetworkConnectionType.Wan)]
    [InlineData("LAN", NetworkConnectionType.Lan)]
    [InlineData("AutoDetect", NetworkConnectionType.AutoDetect)]
    [InlineData("6", NetworkConnectionType.Lan)]
    [InlineData(null, NetworkConnectionType.AutoDetect)]
    [InlineData("Fiber", NetworkConnectionType.AutoDetect)]
    public void Map_NetworkConnectionType_MapsConnectionType(string? value, NetworkConnectionType expected)
    {
        var attributes = new List<(string, string)>();
        AddIf(attributes, "NetworkConnectionType", value);

        Assert.Equal(expected, Resolved(Map([Rdp("c", [.. attributes])]), "c").Experience.ConnectionType);
    }

    [Fact]
    public void Map_Experience_CacheBitmapsAndInheritedReconnect()
    {
        var inherited = WithDefaults(SettingsSet.Default with { Experience = ExperienceSettings.Default with { AutoReconnect = false, MaxReconnectAttempts = 3 } });

        var plan = Map([Rdp("cache", ("CacheBitmaps", "true")), Rdp("no cache", ("CacheBitmaps", "false"))], inherited: inherited);

        var connections = Connections(plan);
        Assert.Null(connections["cache"].Settings.Experience);
        Assert.Equal(new ExperienceSettings { BitmapCaching = false, AutoReconnect = false, MaxReconnectAttempts = 3 }, connections["no cache"].Settings.Experience);
    }

    // ---- Security (§4.6 Security) ----------------------------------------------------------------------------------

    [Theory]
    [InlineData("NoAuth", ServerAuthentication.Connect)]
    [InlineData("AuthRequired", ServerAuthentication.DoNotConnect)]
    [InlineData("WarnOnFailedAuth", ServerAuthentication.Warn)]
    [InlineData("2", ServerAuthentication.Warn)]
    [InlineData(null, ServerAuthentication.Connect)]
    public void Map_AuthenticationLevel_MapsServerAuth(string? value, ServerAuthentication expected)
    {
        var attributes = new List<(string, string)>();
        AddIf(attributes, "RDPAuthenticationLevel", value);

        Assert.Equal(expected, Resolved(Map([Rdp("c", [.. attributes])]), "c").Security.ServerAuth);
    }

    [Theory]
    [InlineData("true", "2.6", true)]
    [InlineData("false", "2.6", false)]
    [InlineData(null, "2.6", false)]
    [InlineData(null, "2.3", true)]
    public void Map_UseCredSsp_MapsNla(string? value, string version, bool expected)
    {
        var attributes = new List<(string, string)>();
        AddIf(attributes, "UseCredSsp", value);

        Assert.Equal(expected, Resolved(Map([Rdp("c", [.. attributes])], confVersion: Version(version)), "c").Security.Nla);
    }

    [Fact]
    public void Map_ConnectToConsole_UsesInheritUseConsoleSession()
    {
        var plan = Map([Folder("F", [Rdp("own", ("ConnectToConsole", "false")), Rdp("inherits", ("ConnectToConsole", "false"), ("InheritUseConsoleSession", "true"))], ("ConnectToConsole", "true"))]);

        Assert.False(Resolved(plan, "own").Security.AdminSession);
        Assert.True(Resolved(plan, "inherits").Security.AdminSession);
    }

    // ---- Gateway (§4.6 Gateway) ------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Never", "gw.example.test")]
    [InlineData(null, "gw.example.test")]
    [InlineData("Always", "")]
    [InlineData("Detect", null)]
    public void Map_GatewayNotUsed_FoldsAndNeedsNoPassword(string? usage, string? host)
    {
        var attributes = new List<(string, string)> { ("RDGatewayUseConnectionCredentials", "No"), ("RDGatewayPassword", "ENC-GW") };
        AddIf(attributes, "RDGatewayUsageMethod", usage);
        AddIf(attributes, "RDGatewayHostname", host);
        var roots = new[] { Rdp("c", [.. attributes]) };

        var plan = Map(roots);

        Assert.Null(Connections(plan)["c"].Settings.Gateway);
        Assert.Empty(MremoteNgMapper.RequiredSecrets(roots));
    }

    [Theory]
    [InlineData("Always", "Yes", GatewayUsage.Always, GatewayCredentials.SameAsRemote, false)]
    [InlineData("Detect", "1", GatewayUsage.Detect, GatewayCredentials.SameAsRemote, false)]
    [InlineData("Always", "SmartCard", GatewayUsage.Always, GatewayCredentials.Prompt, true)]
    [InlineData("Always", "ExternalCredentialProvider", GatewayUsage.Always, GatewayCredentials.Prompt, true)]
    [InlineData("1", "AccessToken", GatewayUsage.Always, GatewayCredentials.Prompt, true)]
    public void Map_GatewayCredentials_SameOrPrompt(string usage, string credentials, GatewayUsage expectedUsage, GatewayCredentials expected, bool adjusted)
    {
        var plan = Map([Rdp("c", ("RDGatewayUsageMethod", usage), ("RDGatewayHostname", "gw.example.test"), ("RDGatewayUseConnectionCredentials", credentials), ("RDGatewayUsername", "dummy-gw"), ("RDGatewayPassword", "ENC-GW"))]);

        Assert.Equal(new GatewaySettings { Usage = expectedUsage, Host = "gw.example.test", Credentials = expected }, Connections(plan)["c"].Settings.Gateway);
        Assert.Equal(adjusted ? [Warning(ImportIssueKind.GatewayCredentialsAdjusted, "c")] : [], plan.Issues);
        Assert.Equal(0, plan.SecretsImported);
    }

    [Theory]
    [InlineData("No")]
    [InlineData(null)]
    [InlineData("0")]
    public void Map_GatewaySeparateCredentials_ProtectsThePassword(string? credentials)
    {
        var attributes = new List<(string, string)> { ("RDGatewayUsageMethod", "Always"), ("RDGatewayHostname", " gw.example.test "), ("RDGatewayUsername", "dummy-gw"), ("RDGatewayDomain", "EXAMPLE"), ("RDGatewayPassword", "ENC-GW") };
        AddIf(attributes, "RDGatewayUseConnectionCredentials", credentials);

        var plan = Map([Rdp("c", [.. attributes])]);

        Assert.Equal(
            new GatewaySettings
            {
                Usage = GatewayUsage.Always,
                Host = "gw.example.test",
                Credentials = GatewayCredentials.Separate,
                UserName = "dummy-gw",
                Domain = "EXAMPLE",
                Password = Sealed("Dummy-Gw-Pa55"),
            },
            Connections(plan)["c"].Settings.Gateway);
        Assert.Equal(1, plan.SecretsImported);
    }

    [Fact]
    public void Map_UndecryptableGatewayPassword_Warns()
    {
        var plan = Map([Rdp("c", ("RDGatewayUsageMethod", "Always"), ("RDGatewayHostname", "gw.example.test"), ("RDGatewayUseConnectionCredentials", "No"), ("RDGatewayPassword", "ENC-UNKNOWN"))]);

        Assert.Null(Connections(plan)["c"].Settings.Gateway!.Password);
        Assert.Equal([Warning(ImportIssueKind.PasswordNotImported, "c", "RDGatewayPassword")], plan.Issues);
    }

    // ---- Warning-only attributes (§4.6 경고만) --------------------------------------------------------------------

    [Theory]
    [InlineData("StartProgram", "notepad.exe", true)]
    [InlineData("StartProgramWorkDir", "C:\\", true)]
    [InlineData("LoadBalanceInfo", "tsv://x", true)]
    [InlineData("UseRestrictedAdmin", "true", true)]
    [InlineData("UseRCG", "True", true)]
    [InlineData("PreExtApp", "Ping", true)]
    [InlineData("PostExtApp", "Trace", true)]
    [InlineData("SoundQuality", "High", true)]
    [InlineData("SoundQuality", "Medium", true)]
    [InlineData("RDPMinutesToIdleTimeout", "15", true)]
    [InlineData("StartProgram", "  ", false)]
    [InlineData("UseRestrictedAdmin", "false", false)]
    [InlineData("UseRCG", "junk", false)]
    [InlineData("SoundQuality", "Dynamic", false)]
    [InlineData("RDPMinutesToIdleTimeout", "0", false)]
    [InlineData("RDPMinutesToIdleTimeout", "-3", false)]
    public void Map_UnsupportedOption_WarnsWithItsName(string attribute, string value, bool warns)
    {
        var plan = Map([Rdp("c", (attribute, value))]);

        Assert.Equal(warns ? [Warning(ImportIssueKind.OptionNotSupported, "c", attribute)] : [], plan.Issues);
        Assert.Equal(1, plan.Connections);
    }

    [Fact]
    public void Map_UnsupportedOption_InheritedFromTheFolder_Warns()
    {
        var plan = Map([Folder("F", [Rdp("c", ("InheritLoadBalanceInfo", "true"))], ("LoadBalanceInfo", "tsv://x"))]);

        Assert.Equal([Warning(ImportIssueKind.OptionNotSupported, "F / c", "LoadBalanceInfo")], plan.Issues);
    }

    // ---- D5: folding and partial inheritance -----------------------------------------------------------------------

    [Fact]
    public void Map_AllGroupPropertiesInherited_LeavesGroupNull()
    {
        var plan = Map(
        [
            Folder(
                "F",
                [Rdp("c", ("Resolution", "FitToWindow"), ("Colors", "Colors32Bit"), ("InheritResolution", "true"), ("InheritAutomaticResize", "true"), ("InheritColors", "true"))],
                ("Resolution", "SmartSize"),
                ("AutomaticResize", "false"),
                ("Colors", "Colors16Bit")),
        ]);

        Assert.Equal(new DisplaySettings { ResizeMode = ResizeMode.SmartSizing, ColorDepth = ColorDepth.Bpp16 }, Assert.IsType<FolderNode>(plan.Nodes[0]).Settings.Display);
        Assert.Null(Connections(plan)["c"].Settings.Display);
        Assert.Empty(plan.Issues);
    }

    [Fact]
    public void Map_PartiallyInheritedGroup_PinsValuesAndWarns()
    {
        var plan = Map(
        [
            Folder(
                "F",
                [Rdp("c", ("Colors", "Colors24Bit"), ("InheritResolution", "true"), ("InheritAutomaticResize", "true"))],
                ("Resolution", "SmartSize"),
                ("Colors", "Colors16Bit")),
        ]);

        Assert.Equal(new DisplaySettings { ResizeMode = ResizeMode.SmartSizing, ColorDepth = ColorDepth.Bpp24 }, Connections(plan)["c"].Settings.Display);
        Assert.Equal([Warning(ImportIssueKind.PartialInheritancePinned, "F / c", nameof(SettingsGroup.Display))], plan.Issues);
    }

    [Fact]
    public void Map_PartiallyInheritedFolder_Warns()
    {
        var plan = Map([Folder("Outer", [Folder("Inner", [Rdp("c", ("InheritUsername", "true"), ("InheritDomain", "true"), ("InheritPassword", "true"))], ("InheritUsername", "true"), ("Password", "ENC-B"))], ("Username", "dummy-admin"), ("Password", "ENC-A"))]);

        var inner = Assert.IsType<FolderNode>(plan.Nodes[1]);
        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-admin", Password = Sealed("Dummy-B-Pa55") }, inner.Settings.Credentials);
        Assert.Null(Connections(plan)["c"].Settings.Credentials);
        Assert.Equal([Warning(ImportIssueKind.PartialInheritancePinned, "Outer / Inner", nameof(SettingsGroup.Credentials))], plan.Issues);
    }

    [Fact]
    public void Map_PartiallyInheritedGroupEqualToInherited_FoldsWithoutWarning()
    {
        var plan = Map([Folder("F", [Rdp("c", ("Colors", "Colors16Bit"), ("InheritResolution", "true"))], ("Resolution", "SmartSize"), ("Colors", "Colors16Bit"), ("AutomaticResize", "false"))]);

        Assert.Null(Connections(plan)["c"].Settings.Display);
        Assert.Empty(plan.Issues);
    }

    [Fact]
    public void Map_GroupEqualToInherited_IsCollapsed()
    {
        // mRemoteNG values equal to the RemoteView defaults (what top-level nodes inherit) leave every group null.
        var plan = Map(
        [
            Rdp(
                "c",
                ("Resolution", "FitToWindow"),
                ("AutomaticResize", "true"),
                ("Colors", "Colors32Bit"),
                ("RedirectClipboard", "true"),
                ("RedirectPrinters", "true"),
                ("RedirectSmartCards", "true"),
                ("RedirectSound", "BringToThisComputer"),
                ("CacheBitmaps", "true"),
                ("NetworkConnectionType", "AutoDetect"),
                ("RDPAuthenticationLevel", "WarnOnFailedAuth"),
                ("UseCredSsp", "true"),
                ("RDGatewayUsageMethod", "Never")),
        ]);

        Assert.True(Connections(plan)["c"].Settings.IsEmpty);
    }

    [Fact]
    public void Map_GroupsFoldAgainstTheGivenInheritedSettings()
    {
        var inherited = WithDefaults(SettingsSet.Default with { Display = DisplaySettings.Default with { ColorDepth = ColorDepth.Bpp16 } });

        var plan = Map([Rdp("16", ("Resolution", "FitToWindow"), ("AutomaticResize", "true"), ("Colors", "Colors16Bit")), Rdp("32", ("Resolution", "FitToWindow"), ("AutomaticResize", "true"), ("Colors", "Colors32Bit"))], inherited: inherited);

        Assert.Null(Connections(plan)["16"].Settings.Display);
        Assert.Equal(ColorDepth.Bpp32, Connections(plan)["32"].Settings.Display!.ColorDepth);
    }

    [Fact]
    public void Map_InheritedPasswordOutsideThePlan_IsNeverConsideredEqual()
    {
        // The destination's own protected password cannot be compared with a decrypted one: the group is kept.
        var inherited = WithDefaults(SettingsSet.Default with
        {
            Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user", Password = Sealed("Dummy-A-Pa55") },
        });

        var plan = Map([Rdp("c", ("Username", "dummy-user"), ("Password", "ENC-A"))], inherited: inherited);

        Assert.NotNull(Connections(plan)["c"].Settings.Credentials);
    }

    // ---- The whole table at once -----------------------------------------------------------------------------------

    [Fact]
    public void Map_OptionTable_MapsEveryRow()
    {
        var plan = Map(
        [
            Connection(
                " srv ",
                ("Type", "Connection"),
                ("Protocol", "RDP"),
                ("Hostname", "srv.example.test"),
                ("Port", "3390"),
                ("Descr", "dummy description"),
                ("Username", "dummy-user"),
                ("Domain", "EXAMPLE"),
                ("Password", "ENC-A"),
                ("Resolution", "Res1280x720"),
                ("AutomaticResize", "true"),
                ("Colors", "Colors24Bit"),
                ("RedirectClipboard", "false"),
                ("RedirectDiskDrives", "All"),
                ("RedirectPrinters", "false"),
                ("RedirectSmartCards", "false"),
                ("RedirectPorts", "true"),
                ("RedirectSound", "LeaveAtRemoteComputer"),
                ("RedirectAudioCapture", "true"),
                ("RedirectKeys", "true"),
                ("CacheBitmaps", "false"),
                ("NetworkConnectionType", "Lan"),
                ("RDPAuthenticationLevel", "AuthRequired"),
                ("UseCredSsp", "false"),
                ("ConnectToConsole", "true"),
                ("RDGatewayUsageMethod", "Detect"),
                ("RDGatewayHostname", "gw.example.test"),
                ("RDGatewayUseConnectionCredentials", "No"),
                ("RDGatewayUsername", "dummy-gw"),
                ("RDGatewayDomain", "EXAMPLE"),
                ("RDGatewayPassword", "ENC-GW"),
                ("StartProgram", "app.exe"),
                ("StartProgramWorkDir", "C:\\app"),
                ("LoadBalanceInfo", "tsv://x"),
                ("UseRestrictedAdmin", "true"),
                ("UseRCG", "true"),
                ("PreExtApp", "Ping"),
                ("PostExtApp", "Trace"),
                ("SoundQuality", "High"),
                ("RDPMinutesToIdleTimeout", "10"),
                ("DisplayWallpaper", "true"),
                ("Icon", "Linux"),
                ("RedirectWebAuthn", "true")),
        ]);

        var connection = Assert.IsType<ConnectionNode>(Assert.Single(plan.Nodes));
        Assert.Equal(("srv", "srv.example.test", 3390, "dummy description"), (connection.Name, connection.Host, connection.Port, connection.Description));
        Assert.Equal(
            new SettingsOverrides
            {
                Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user", Domain = "EXAMPLE", Password = Sealed("Dummy-A-Pa55") },
                Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1280, Height = 720, ColorDepth = ColorDepth.Bpp24, ResizeMode = ResizeMode.None },
                Resources = new ResourceSettings
                {
                    Clipboard = false,
                    Drives = DriveRedirection.All,
                    Printers = false,
                    SmartCards = false,
                    Ports = true,
                    Audio = AudioPlayback.Remote,
                    Microphone = true,
                    Keyboard = KeyboardHook.Remote,
                },
                Experience = new ExperienceSettings { ConnectionType = NetworkConnectionType.Lan, BitmapCaching = false },
                Security = new SecuritySettings { ServerAuth = ServerAuthentication.DoNotConnect, Nla = false, AdminSession = true },
                Gateway = new GatewaySettings
                {
                    Usage = GatewayUsage.Detect,
                    Host = "gw.example.test",
                    Credentials = GatewayCredentials.Separate,
                    UserName = "dummy-gw",
                    Domain = "EXAMPLE",
                    Password = Sealed("Dummy-Gw-Pa55"),
                },
            },
            connection.Settings);
        Assert.Equal(
            ["StartProgram", "StartProgramWorkDir", "LoadBalanceInfo", "UseRestrictedAdmin", "UseRCG", "PreExtApp", "PostExtApp", "SoundQuality", "RDPMinutesToIdleTimeout"],
            plan.Issues.Select(issue => issue.Kind == ImportIssueKind.OptionNotSupported ? issue.Detail ?? string.Empty : issue.Kind.ToString()));
        Assert.Equal(2, plan.SecretsImported);
    }

    // ---- Version and secrets ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("3.0", true)]
    [InlineData("2.91", true)]
    [InlineData("2.9", false)]
    [InlineData("2.0", false)]
    public void Map_NewerThan29_WarnsFirst(string version, bool newer)
    {
        var plan = Map([Connection("c", ("Hostname", Host), ("Port", "70000"))], confVersion: Version(version));

        Assert.Equal(newer, plan.Issues[0] == new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.NewerFormat, string.Empty));
        Assert.Equal(newer ? 2 : 1, plan.Issues.Count);
    }

    [Fact]
    public void RequiredSecrets_AreExactlyTheValuesMapLooksUp()
    {
        var roots = new[]
        {
            Folder(
                "F",
                [
                    Rdp("own", ("Password", "ENC-B")),
                    Rdp("inherits", ("InheritPassword", "true"), ("Password", "ENC-STALE")),
                    Connection("ssh", ("Hostname", Host), ("Protocol", "SSH2"), ("Password", "ENC-SSH")),
                    Rdp("external", ("Password", "ENC-EXT"), ("ExternalCredentialProvider", "OnePassword")),
                    Rdp("gateway", ("RDGatewayUsageMethod", "Always"), ("RDGatewayHostname", "gw.example.test"), ("RDGatewayPassword", "ENC-GW")),
                    Rdp("gateway same", ("RDGatewayUsageMethod", "Always"), ("RDGatewayHostname", "gw.example.test"), ("RDGatewayUseConnectionCredentials", "Yes"), ("RDGatewayPassword", "ENC-GW-SAME")),
                    Rdp("empty", ("Password", " ")),
                ],
                ("Password", "ENC-A")),
            Folder("omitted", [Connection("vnc", ("Hostname", Host), ("Protocol", "VNC"))], ("Password", "ENC-OMITTED")),
        };
        var lookups = new List<string>();

        var required = MremoteNgMapper.RequiredSecrets(roots);
        Map(roots, lookups: lookups);

        Assert.Equal(["ENC-A", "ENC-B", "ENC-GW"], required.Order(StringComparer.Ordinal));
        Assert.Equal(required.Order(StringComparer.Ordinal), lookups.Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void SecretAttributes_ArePasswordAndGatewayPassword()
    {
        Assert.Equal(["Password", "RDGatewayPassword"], MremoteNgMapper.SecretAttributes);
    }

    [Fact]
    public void MremoteNgSecret_ToString_HidesEverything()
    {
        var secret = new MremoteNgSecret(Sealed("Dummy-A-Pa55"), "fingerprint-value");

        Assert.DoesNotContain("fingerprint", secret.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("Dummy", secret.ToString(), StringComparison.Ordinal);
        Assert.True(MremoteNgSecret.Empty.IsEmpty);
    }

    [Fact]
    public void Map_Plan_IsAcceptedByTheCatalog()
    {
        var roots = new[]
        {
            Folder("A", [Rdp("a1", ("Password", "ENC-A"), ("Resolution", "Res1024x768")), Folder("B", [Rdp("b1", ("InheritPassword", "true"))], ("Password", "ENC-B"))]),
            Connection(string.Empty, ("Hostname", "192.0.2.5"), ("Port", "3390")),
            Folder(" ", [Rdp("x")]),
        };
        var plan = Map(roots).WithRootFolder("mRemoteNG 가져오기");
        var catalog = new ConnectionCatalog(new InMemoryConnectionStore());
        catalog.Load();

        var commit = catalog.AddImported(plan, null);

        Assert.Equal(4, commit.Connections);
        Assert.Equal(4, commit.Folders);
    }

    // ---- Helpers ---------------------------------------------------------------------------------------------------

    private static ImportPlan Map(
        IReadOnlyList<MremoteNgNode> roots,
        decimal confVersion = 2.9m,
        InheritedSettings? inherited = null,
        List<string>? lookups = null) =>
        MremoteNgMapper.Map(roots, new MremoteNgMapOptions(inherited ?? Defaults, confVersion, value =>
        {
            lookups?.Add(value);
            return FindSecret(value);
        }));

    private static MremoteNgSecret? FindSecret(string value) =>
        Plaintexts.TryGetValue(value, out var plain)
            ? plain.Length == 0 ? MremoteNgSecret.Empty : new MremoteNgSecret(Sealed(plain), "fp:" + plain)
            : null;

    /// <summary>A stand-in for ICredentialProtector.Protect in these pure tests.</summary>
    private static ProtectedSecret Sealed(string plain) => new("test-v1", "sealed:" + plain.Length + ":" + plain.GetHashCode(StringComparison.Ordinal));

    private static MremoteNgNode Connection(string name, params (string Name, string Value)[] attributes) =>
        new() { Name = name, IsContainer = false, Attributes = Dictionary(attributes) };

    private static MremoteNgNode Rdp(string name, params (string Name, string Value)[] attributes) =>
        Connection(name, [("Hostname", Host), ("Protocol", "RDP"), .. attributes]);

    private static MremoteNgNode Folder(string name, MremoteNgNode[] children, params (string Name, string Value)[] attributes) =>
        new() { Name = name, IsContainer = true, Attributes = Dictionary(attributes), Children = children };

    private static Dictionary<string, string> Dictionary((string Name, string Value)[] attributes)
    {
        var dictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in attributes)
        {
            dictionary[name] = value;
        }

        return dictionary;
    }

    private static void AddIf(List<(string, string)> attributes, string name, string? value)
    {
        if (value is not null)
        {
            attributes.Add((name, value));
        }
    }

    private static decimal Version(string value) => decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);

    private static InheritedSettings WithDefaults(SettingsSet defaults) => InheritanceResolver.ResolveInherited(null, defaults, _ => null);

    private static Dictionary<string, ConnectionNode> Connections(ImportPlan plan) => plan.Nodes.OfType<ConnectionNode>().ToDictionary(c => c.Name);

    /// <summary>The effective values of a top-level connection of the plan (its groups over the defaults).</summary>
    private static ResolvedConnection Resolved(ImportPlan plan, string name)
    {
        var nodes = plan.Nodes.ToDictionary(n => n.Id);
        return InheritanceResolver.Resolve(Connections(plan)[name], SettingsSet.Default, id => nodes.GetValueOrDefault(id));
    }

    private static ImportIssue Skipped(ImportIssueKind kind, string path, string? detail = null) => new(ImportIssueSeverity.Skipped, kind, path, detail);

    private static ImportIssue Warning(ImportIssueKind kind, string path, string? detail = null) => new(ImportIssueSeverity.Warning, kind, path, detail);
}
