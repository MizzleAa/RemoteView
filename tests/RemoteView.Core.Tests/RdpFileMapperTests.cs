using System.Globalization;
using RemoteView.Core.Formats;
using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

/// <summary>CM-10: .rdp ↔ model (docs/plans/M4.md §4.7). Every row of the table has a case here.</summary>
public sealed class RdpFileMapperTests
{
    private const string Host = "web-01.example.test";
    private const string DummySecretData = "QUJDREVGR0hJSktMTU5PUA==";

    private static readonly InheritedSettings Defaults = InheritanceResolver.ResolveInherited(null, SettingsSet.Default, _ => null);

    // ---- Import: key table (§4.7, left column) ----------------------------------------------------------------------

    [Theory]
    // Address
    [InlineData("full address:s:web-01.example.test", "Address", "web-01.example.test:3389")]
    [InlineData("full address:s:web-01.example.test:3390", "Address", "web-01.example.test:3390")]
    [InlineData("full address:s:[2001:db8::1]:3390", "Address", "2001:db8::1:3390")]
    [InlineData("full address:s:[2001:db8::1]", "Address", "2001:db8::1:3389")]
    [InlineData("full address:s:2001:db8::1", "Address", "2001:db8::1:3389")]
    [InlineData("full address:s:  192.0.2.1  ", "Address", "192.0.2.1:3389")]
    [InlineData("alternate full address:s:alt.example.test", "Address", "alt.example.test:3389")]
    [InlineData("full address:s:|alternate full address:s:alt.example.test", "Address", "alt.example.test:3389")]
    [InlineData("full address:s:a.example.test:3390|alternate full address:s:alt.example.test", "Address", "a.example.test:3390")]
    [InlineData("full address:s:a.example.test|server port:i:3391", "Address", "a.example.test:3391")]
    [InlineData("full address:s:a.example.test:3390|server port:i:3391", "Address", "a.example.test:3390")]
    [InlineData("full address:s:2001:db8::1|server port:i:3391", "Address", "2001:db8::1:3391")]
    [InlineData("full address:s:a.example.test|server port:i:70000", "Address", "a.example.test:3389")]
    // Credentials
    [InlineData("username:s:dummy-user|domain:s:EXAMPLE", "Credentials", "Direct/dummy-user/EXAMPLE")]
    [InlineData("username:s:  dummy-user  |domain:s:   ", "Credentials", "Direct/dummy-user/")]
    [InlineData("username:s:EXAMPLE\\dummy-user|prompt for credentials:i:1", "Credentials", "Prompt/EXAMPLE\\dummy-user/")]
    [InlineData("prompt for credentials:i:0", "Credentials", "Direct//")]
    [InlineData("", "Credentials", "Direct//")]
    [InlineData("password 51:b:0102|username:s:dummy-user", "Credentials", "Direct/dummy-user/")]
    // Display
    [InlineData("", "Display", "FitToPane/1920x1080/Dynamic/32")]
    [InlineData("screen mode id:i:2", "Display", "FitToPane/1920x1080/Dynamic/32")]
    [InlineData("dynamic resolution:i:1|desktopwidth:i:1280|desktopheight:i:720", "Display", "FitToPane/1920x1080/Dynamic/32")]
    [InlineData("dynamic resolution:i:0|desktopwidth:i:1280|desktopheight:i:720", "Display", "Fixed/1280x720/None/32")]
    [InlineData("smart sizing:i:1|desktopwidth:i:1280|desktopheight:i:720", "Display", "Fixed/1280x720/SmartSizing/32")]
    [InlineData("smart sizing:i:1|dynamic resolution:i:1|desktopwidth:i:1280|desktopheight:i:720", "Display", "Fixed/1280x720/SmartSizing/32")]
    [InlineData("dynamic resolution:i:0", "Display", "FitToPane/1920x1080/None/32")]
    [InlineData("smart sizing:i:1|desktopwidth:i:1280", "Display", "FitToPane/1920x1080/SmartSizing/32")]
    [InlineData("dynamic resolution:i:0|desktopwidth:i:100|desktopheight:i:9000", "Display", "Fixed/200x8192/None/32")]
    [InlineData("session bpp:i:15", "Display", "FitToPane/1920x1080/Dynamic/15")]
    [InlineData("session bpp:i:16", "Display", "FitToPane/1920x1080/Dynamic/16")]
    [InlineData("session bpp:i:24", "Display", "FitToPane/1920x1080/Dynamic/24")]
    [InlineData("session bpp:i:32", "Display", "FitToPane/1920x1080/Dynamic/32")]
    [InlineData("session bpp:i:8", "Display", "FitToPane/1920x1080/Dynamic/32")]
    // Resources: clipboard/drives/printers/smart cards/ports/audio/microphone/keyboard
    [InlineData("", "Resources", "True/None/True/True/False/Local/False/FullScreenOnly")]
    [InlineData("redirectclipboard:i:0", "Resources", "False/None/True/True/False/Local/False/FullScreenOnly")]
    [InlineData("drivestoredirect:s:*", "Resources", "True/All/True/True/False/Local/False/FullScreenOnly")]
    [InlineData("drivestoredirect:s:*;DynamicDrives", "Resources", "True/All/True/True/False/Local/False/FullScreenOnly")]
    [InlineData("drivestoredirect:s:", "Resources", "True/None/True/True/False/Local/False/FullScreenOnly")]
    [InlineData("drivestoredirect:s:C:\\;DynamicDrives", "Resources", "True/None/True/True/False/Local/False/FullScreenOnly")]
    [InlineData("redirectdrives:i:1", "Resources", "True/All/True/True/False/Local/False/FullScreenOnly")]
    [InlineData("redirectdrives:i:1|drivestoredirect:s:", "Resources", "True/None/True/True/False/Local/False/FullScreenOnly")]
    [InlineData("redirectprinters:i:0", "Resources", "True/None/False/True/False/Local/False/FullScreenOnly")]
    [InlineData("redirectsmartcards:i:0", "Resources", "True/None/True/False/False/Local/False/FullScreenOnly")]
    [InlineData("redirectcomports:i:1", "Resources", "True/None/True/True/True/Local/False/FullScreenOnly")]
    [InlineData("audiomode:i:0", "Resources", "True/None/True/True/False/Local/False/FullScreenOnly")]
    [InlineData("audiomode:i:1", "Resources", "True/None/True/True/False/Remote/False/FullScreenOnly")]
    [InlineData("audiomode:i:2", "Resources", "True/None/True/True/False/None/False/FullScreenOnly")]
    [InlineData("audiomode:i:7", "Resources", "True/None/True/True/False/Local/False/FullScreenOnly")]
    [InlineData("audiocapturemode:i:1", "Resources", "True/None/True/True/False/Local/True/FullScreenOnly")]
    [InlineData("keyboardhook:i:0", "Resources", "True/None/True/True/False/Local/False/Local")]
    [InlineData("keyboardhook:i:1", "Resources", "True/None/True/True/False/Local/False/Remote")]
    [InlineData("keyboardhook:i:2", "Resources", "True/None/True/True/False/Local/False/FullScreenOnly")]
    [InlineData("keyboardhook:i:3", "Resources", "True/None/True/True/False/Local/False/FullScreenOnly")]
    // Experience: type/bitmap caching/auto reconnect/max attempts
    [InlineData("", "Experience", "AutoDetect/True/True/20")]
    [InlineData("connection type:i:6", "Experience", "Lan/True/True/20")]
    [InlineData("connection type:i:6|networkautodetect:i:0", "Experience", "Lan/True/True/20")]
    [InlineData("connection type:i:6|networkautodetect:i:1", "Experience", "AutoDetect/True/True/20")]
    [InlineData("connection type:i:1", "Experience", "Modem/True/True/20")]
    [InlineData("connection type:i:9", "Experience", "AutoDetect/True/True/20")]
    [InlineData("bitmapcachepersistenable:i:0", "Experience", "AutoDetect/False/True/20")]
    [InlineData("autoreconnection enabled:i:0", "Experience", "AutoDetect/True/False/20")]
    [InlineData("autoreconnect max retries:i:5", "Experience", "AutoDetect/True/True/5")]
    [InlineData("autoreconnect max retries:i:500", "Experience", "AutoDetect/True/True/200")]
    [InlineData("autoreconnect max retries:i:-1", "Experience", "AutoDetect/True/True/0")]
    // Security: server auth/NLA/admin
    [InlineData("", "Security", "Warn/True/False")]
    [InlineData("authentication level:i:0", "Security", "Connect/True/False")]
    [InlineData("authentication level:i:1", "Security", "DoNotConnect/True/False")]
    [InlineData("authentication level:i:2", "Security", "Warn/True/False")]
    [InlineData("authentication level:i:3", "Security", "Warn/True/False")]
    [InlineData("enablecredsspsupport:i:0", "Security", "Warn/False/False")]
    [InlineData("administrative session:i:1", "Security", "Warn/True/True")]
    // Gateway: usage/host/credentials
    [InlineData("", "Gateway", "None//SameAsRemote")]
    [InlineData("gatewayusagemethod:i:1|gatewayhostname:s:gw.example.test", "Gateway", "Always/gw.example.test/SameAsRemote")]
    [InlineData("gatewayusagemethod:i:2|gatewayhostname:s:gw.example.test|promptcredentialonce:i:0", "Gateway", "Detect/gw.example.test/Prompt")]
    [InlineData("gatewayusagemethod:i:2|gatewayhostname:s:gw.example.test|promptcredentialonce:i:1", "Gateway", "Detect/gw.example.test/SameAsRemote")]
    [InlineData("gatewayusagemethod:i:0|gatewayhostname:s:gw.example.test", "Gateway", "None//SameAsRemote")]
    [InlineData("gatewayusagemethod:i:3|gatewayhostname:s:gw.example.test", "Gateway", "None//SameAsRemote")]
    [InlineData("gatewayusagemethod:i:4|gatewayhostname:s:gw.example.test", "Gateway", "None//SameAsRemote")]
    [InlineData("gatewayusagemethod:i:1", "Gateway", "None//SameAsRemote")]
    public void FromRdp_KeyTable(string lines, string field, string expected)
    {
        var import = Import(lines);

        Assert.NotNull(import.Connection);
        Assert.Equal(expected, Field(Resolve(import.Connection), field));
    }

    // ---- Import: warnings and skipped files -------------------------------------------------------------------------

    [Theory]
    [InlineData("", "")]
    [InlineData("screen mode id:i:1", "")]
    [InlineData("screen mode id:i:2", "FullScreenStartIgnored")]
    [InlineData("session bpp:i:8", "ColorDepthAdjusted")]
    [InlineData("dynamic resolution:i:0|desktopwidth:i:100|desktopheight:i:720", "SizeAdjusted")]
    [InlineData("dynamic resolution:i:1|desktopwidth:i:100|desktopheight:i:720", "")]
    [InlineData("drivestoredirect:s:C:\\;DynamicDrives", "DriveSelectionNotSupported")]
    [InlineData("drivestoredirect:s:DynamicDrives", "DriveSelectionNotSupported")]
    [InlineData("drivestoredirect:s:*", "")]
    [InlineData("keyboardhook:i:3", "OptionNotSupported:keyboardhook")]
    [InlineData("gatewayusagemethod:i:3", "OptionNotSupported:gatewayusagemethod")]
    [InlineData("alternate shell:s:C:\\Windows\\notepad.exe", "OptionNotSupported:alternate shell")]
    [InlineData("shell working directory:s:C:\\Temp", "OptionNotSupported:shell working directory")]
    [InlineData("loadbalanceinfo:s:tsv://MS Terminal Services Plugin.1.Pool", "OptionNotSupported:loadbalanceinfo")]
    [InlineData("alternate shell:s:|shell working directory:s:  |loadbalanceinfo:s:", "")]
    [InlineData("password 51:b:01000000D08C9DDF0115D111", "PasswordNotImported")]
    [InlineData("password 51:b:", "")]
    [InlineData("gatewaypassword:s:dummy", "PasswordNotImported")]
    [InlineData("full address:s:a.example.test|server port:i:70000", "PortReset")]
    [InlineData("full address:s:a.example.test|server port:i:0", "PortReset")]
    [InlineData("screen mode id:i:2|session bpp:i:8|keyboardhook:i:3", "FullScreenStartIgnored,ColorDepthAdjusted,OptionNotSupported:keyboardhook")]
    public void FromRdp_Warnings(string lines, string expected)
    {
        var import = Import(lines);

        Assert.NotNull(import.Connection);
        Assert.All(import.Issues, issue => Assert.Equal(ImportIssueSeverity.Warning, issue.Severity));
        Assert.All(import.Issues, issue => Assert.Equal("web-01", issue.Path));
        Assert.Equal(expected, string.Join(",", import.Issues.Select(i => i.Detail is null ? i.Kind.ToString() : $"{i.Kind}:{i.Detail}")));
    }

    [Theory]
    [InlineData("screen mode id:i:1")]
    [InlineData("full address:s:|alternate full address:s:  ")]
    [InlineData("full address:i:1")]
    public void FromRdp_MissingFullAddress_IsSkipped(string text)
    {
        var import = RdpFileMapper.FromRdp(RdpFile.Parse(text.Replace("|", "\r\n", StringComparison.Ordinal)), "no-address", Defaults);

        Assert.Null(import.Connection);
        Assert.Equal([new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.MissingHost, "no-address")], import.Issues);
    }

    [Theory]
    [InlineData("full address:s:bad host!")]
    [InlineData("full address:s:web-01:0")]
    [InlineData("full address:s:web-01:99999")]
    [InlineData("full address:s:[not-ipv6]:3390")]
    public void FromRdp_InvalidHost_IsSkipped(string text)
    {
        var import = RdpFileMapper.FromRdp(RdpFile.Parse(text), "bad", Defaults);

        Assert.Null(import.Connection);
        Assert.Equal([new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.InvalidHost, "bad")], import.Issues);
    }

    [Theory]
    [InlineData("  web-01  ", "web-01")]
    [InlineData("", "web-01.example.test:3390")]
    [InlineData("   ", "web-01.example.test:3390")]
    public void FromRdp_Name_IsTrimmed_BlankUsesTheAddress(string name, string expected)
    {
        var import = RdpFileMapper.FromRdp(RdpFile.Parse("full address:s:web-01.example.test:3390"), name, Defaults);

        Assert.Equal(expected, import.Connection!.Name);
        Assert.Null(import.Connection.ParentId);
        Assert.NotEqual(Guid.Empty, import.Connection.Id);
        Assert.Empty(ConnectionValidator.Validate(import.Connection));
    }

    // ---- Import: folding against what the connection inherits (D5b) ------------------------------------------------

    [Fact]
    public void FromRdp_OnlyAnAddress_InheritsEveryGroup()
    {
        var import = RdpFileMapper.FromRdp(RdpFile.Parse("full address:s:web-01.example.test\r\nprompt for credentials:i:1"), "web-01", Defaults);

        Assert.True(import.Connection!.Settings.IsEmpty);
        Assert.Empty(import.Issues);
    }

    [Fact]
    public void FromRdp_MstscSavedFile_KeepsOnlyWhatDiffers()
    {
        // The shape of a file saved by mstsc (Default.rdp) with one user name typed in.
        const string Text = """
            screen mode id:i:2
            use multimon:i:0
            desktopwidth:i:2560
            desktopheight:i:1440
            session bpp:i:32
            winposstr:s:0,3,0,0,800,600
            compression:i:1
            keyboardhook:i:2
            audiocapturemode:i:0
            videoplaybackmode:i:1
            connection type:i:7
            networkautodetect:i:1
            bandwidthautodetect:i:1
            displayconnectionbar:i:1
            enableworkspacereconnect:i:0
            disable wallpaper:i:0
            allow font smoothing:i:0
            allow desktop composition:i:0
            disable full window drag:i:1
            disable menu anims:i:1
            disable themes:i:0
            disable cursor setting:i:0
            bitmapcachepersistenable:i:1
            full address:s:web-01.example.test
            audiomode:i:0
            redirectprinters:i:1
            redirectcomports:i:0
            redirectsmartcards:i:1
            redirectclipboard:i:1
            redirectposdevices:i:0
            autoreconnection enabled:i:1
            authentication level:i:2
            prompt for credentials:i:0
            negotiate security layer:i:1
            remoteapplicationmode:i:0
            alternate shell:s:
            shell working directory:s:
            gatewayhostname:s:
            gatewayusagemethod:i:4
            gatewaycredentialssource:i:4
            gatewayprofileusagemethod:i:0
            promptcredentialonce:i:0
            gatewaybrokeringtype:i:0
            use redirection server name:i:0
            rdgiskdcproxy:i:0
            kdcproxyname:s:
            drivestoredirect:s:
            username:s:EXAMPLE\dummy-user
            """;

        var import = RdpFileMapper.FromRdp(RdpFile.Parse(Text), "Default", Defaults);

        var connection = import.Connection!;
        Assert.Equal("Default", connection.Name);
        Assert.Equal(Host, connection.Host);
        Assert.Equal(new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "EXAMPLE\\dummy-user" } }, connection.Settings);
        Assert.Equal([ImportIssueKind.FullScreenStartIgnored], import.Issues.Select(i => i.Kind));
    }

    [Fact]
    public void FromRdp_GroupsEqualToInherited_AreCollapsed_OthersAreKept()
    {
        var fixedDisplay = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1280, Height = 720, ResizeMode = ResizeMode.None };
        var noClipboard = ResourceSettings.Default with { Clipboard = false };
        var inherited = Inherited(SettingsSet.Default with { Display = fixedDisplay, Resources = noClipboard });

        var import = RdpFileMapper.FromRdp(
            RdpFile.Parse("full address:s:web-01.example.test\r\ndynamic resolution:i:0\r\ndesktopwidth:i:1280\r\ndesktopheight:i:720"),
            "web-01",
            inherited);

        var settings = import.Connection!.Settings;
        Assert.Null(settings.Display);
        Assert.Equal(ResourceSettings.Default, settings.Resources);
        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Direct }, settings.Credentials);
        Assert.Null(settings.Experience);
        Assert.Null(settings.Security);
        Assert.Null(settings.Gateway);
    }

    [Fact]
    public void FromRdp_FitToPane_FollowsTheInheritedSize()
    {
        var inherited = Inherited(SettingsSet.Default with { Display = new DisplaySettings { Width = 1600, Height = 900, ColorDepth = ColorDepth.Bpp16 } });

        var same = RdpFileMapper.FromRdp(RdpFile.Parse("full address:s:a.example.test\r\nsession bpp:i:16\r\ndesktopwidth:i:2560\r\ndesktopheight:i:1440"), "a", inherited);
        var different = RdpFileMapper.FromRdp(RdpFile.Parse("full address:s:a.example.test\r\nsession bpp:i:24"), "a", inherited);

        Assert.Null(same.Connection!.Settings.Display);
        Assert.Equal(new DisplaySettings { Width = 1600, Height = 900, ColorDepth = ColorDepth.Bpp24 }, different.Connection!.Settings.Display);
    }

    [Fact]
    public void FromRdp_InheritedSecrets_AreNeverCopied()
    {
        var secret = new ProtectedSecret("dpapi-user-v1", DummySecretData);
        var inherited = Inherited(SettingsSet.Default with
        {
            Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user", Password = secret },
            Gateway = new GatewaySettings { Usage = GatewayUsage.Always, Host = "gw.example.test", Credentials = GatewayCredentials.Separate, UserName = "dummy-gw", Password = secret },
        });

        var import = RdpFileMapper.FromRdp(RdpFile.Parse("full address:s:a.example.test\r\nusername:s:dummy-user\r\ngatewayusagemethod:i:0"), "a", inherited);

        var settings = import.Connection!.Settings;
        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user" }, settings.Credentials);
        Assert.Equal(GatewaySettings.Default, settings.Gateway);
        Assert.DoesNotContain(DummySecretData, settings.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void FromRdp_GatewayNone_WhenInheritedIsNone_IsCollapsed()
    {
        var inherited = Inherited(SettingsSet.Default with { Gateway = new GatewaySettings { Usage = GatewayUsage.None, Host = "old.example.test" } });

        var import = RdpFileMapper.FromRdp(RdpFile.Parse("full address:s:a.example.test\r\ngatewayusagemethod:i:0\r\ngatewayhostname:s:gw.example.test"), "a", inherited);

        Assert.Null(import.Connection!.Settings.Gateway);
    }

    // ---- Export: key table (§4.7, right column) ---------------------------------------------------------------------

    [Fact]
    public void ToRdp_Defaults_WritesEveryKeyExplicitly()
    {
        var file = RdpFileMapper.ToRdp(Resolved(TestData.Connection(host: Host)));

        Assert.Equal(
            """
            full address:s:web-01.example.test
            prompt for credentials:i:1
            screen mode id:i:1
            desktopwidth:i:1920
            desktopheight:i:1080
            session bpp:i:32
            dynamic resolution:i:1
            smart sizing:i:0
            redirectclipboard:i:1
            drivestoredirect:s:
            redirectprinters:i:1
            redirectsmartcards:i:1
            redirectcomports:i:0
            audiomode:i:0
            audiocapturemode:i:0
            keyboardhook:i:2
            connection type:i:7
            networkautodetect:i:1
            bandwidthautodetect:i:1
            bitmapcachepersistenable:i:1
            autoreconnection enabled:i:1
            autoreconnect max retries:i:20
            authentication level:i:2
            enablecredsspsupport:i:1
            administrative session:i:0
            gatewayusagemethod:i:0
            gatewayprofileusagemethod:i:1

            """.ReplaceLineEndings("\r\n"),
            file.ToText());
    }

    [Theory]
    [InlineData("port", "full address", "web-01.example.test:3390")]
    [InlineData("ipv6", "full address", "[2001:db8::1]")]
    [InlineData("ipv6-port", "full address", "[2001:db8::1]:3390")]
    [InlineData("direct", "username", "dummy-user")]
    [InlineData("direct", "domain", "EXAMPLE")]
    [InlineData("direct", "prompt for credentials", "0")]
    [InlineData("prompt-user", "prompt for credentials", "1")]
    [InlineData("prompt-user", "username", "dummy-user")]
    [InlineData("profile-unexpanded", "prompt for credentials", "0")]
    [InlineData("fixed", "desktopwidth", "1280")]
    [InlineData("fixed", "desktopheight", "720")]
    [InlineData("fixed", "dynamic resolution", "0")]
    [InlineData("fixed", "smart sizing", "0")]
    [InlineData("fixed-dynamic", "dynamic resolution", "0")]
    [InlineData("smart", "smart sizing", "1")]
    [InlineData("smart", "dynamic resolution", "0")]
    [InlineData("fit-none", "dynamic resolution", "0")]
    [InlineData("bpp16", "session bpp", "16")]
    [InlineData("tiny", "desktopwidth", "200")]
    [InlineData("tiny", "desktopheight", "8192")]
    [InlineData("resources", "redirectclipboard", "0")]
    [InlineData("resources", "drivestoredirect", "*")]
    [InlineData("resources", "redirectprinters", "0")]
    [InlineData("resources", "redirectsmartcards", "0")]
    [InlineData("resources", "redirectcomports", "1")]
    [InlineData("resources", "audiomode", "2")]
    [InlineData("resources", "audiocapturemode", "1")]
    [InlineData("resources", "keyboardhook", "1")]
    [InlineData("audio-remote", "audiomode", "1")]
    [InlineData("keyboard-local", "keyboardhook", "0")]
    [InlineData("lan", "connection type", "6")]
    [InlineData("lan", "networkautodetect", "0")]
    [InlineData("lan", "bandwidthautodetect", "0")]
    [InlineData("experience", "bitmapcachepersistenable", "0")]
    [InlineData("experience", "autoreconnection enabled", "0")]
    [InlineData("experience", "autoreconnect max retries", "200")]
    [InlineData("auth-connect", "authentication level", "0")]
    [InlineData("auth-donot", "authentication level", "1")]
    [InlineData("security", "enablecredsspsupport", "0")]
    [InlineData("security", "administrative session", "1")]
    [InlineData("gateway-always", "gatewayhostname", "gw.example.test")]
    [InlineData("gateway-always", "gatewayusagemethod", "1")]
    [InlineData("gateway-always", "gatewayprofileusagemethod", "1")]
    [InlineData("gateway-always", "gatewaycredentialssource", "4")]
    [InlineData("gateway-always", "promptcredentialonce", "1")]
    [InlineData("gateway-detect-separate", "gatewayusagemethod", "2")]
    [InlineData("gateway-detect-separate", "promptcredentialonce", "0")]
    [InlineData("gateway-no-host", "gatewayusagemethod", "0")]
    [InlineData("gateway-no-host", "gatewayprofileusagemethod", "1")]
    [InlineData("multiline", "username", "dummy user")]
    public void ToRdp_KeyTable(string variant, string key, string expected)
    {
        var file = RdpFileMapper.ToRdp(Variant(variant));

        var entry = Assert.Single(file.Entries, e => e.Key == key);
        Assert.Equal(expected, entry.Value);
    }

    [Theory]
    [InlineData("defaults", "username")]
    [InlineData("defaults", "domain")]
    [InlineData("defaults", "gatewayhostname")]
    [InlineData("gateway-no-host", "gatewayhostname")]
    [InlineData("gateway-no-host", "promptcredentialonce")]
    public void ToRdp_KeysThatAreLeftOut(string variant, string key)
    {
        Assert.DoesNotContain(RdpFileMapper.ToRdp(Variant(variant)).Entries, e => e.Key == key);
    }

    [Fact]
    public void ToRdp_StoredPassword_WritesNoPasswordKey()
    {
        var secret = new ProtectedSecret("dpapi-user-v1", DummySecretData);
        var connection = Resolved(TestData.Connection(host: Host) with
        {
            Settings = new SettingsOverrides
            {
                Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user", Password = secret },
                Gateway = new GatewaySettings { Usage = GatewayUsage.Always, Host = "gw.example.test", Credentials = GatewayCredentials.Separate, UserName = "dummy-gw", Password = secret },
            },
        });

        var text = RdpFileMapper.ToRdp(connection).ToText();

        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password 51", text, StringComparison.Ordinal);
        Assert.DoesNotContain(DummySecretData, text, StringComparison.Ordinal);
        Assert.DoesNotContain("dummy-gw", text, StringComparison.Ordinal);
        Assert.All(RdpFile.Parse(text).Entries, entry => Assert.NotEqual('b', entry.Type));
    }

    [Fact]
    public void ToRdp_GoogleRemote_Throws()
    {
        // GR-01: Google Remote has no .rdp form; the App leaves it out of the export before it gets here.
        var connection = Resolved(new ConnectionNode
        {
            Id = Guid.NewGuid(),
            Name = "집 PC",
            Host = string.Empty,
            Protocol = ConnectionProtocol.GoogleRemote,
            GoogleRemote = new GoogleRemoteSettings(),
        });

        var ex = Assert.Throws<ArgumentException>(() => RdpFileMapper.ToRdp(connection));

        Assert.Equal("connection", ex.ParamName);
        Assert.Equal(ConnectionProtocol.Rdp, Resolved(TestData.Connection(host: Host)).Protocol);
        Assert.NotEmpty(RdpFileMapper.ToRdp(Resolved(TestData.Connection(host: Host))).Entries);
    }

    // ---- Round trip -------------------------------------------------------------------------------------------------

    public static TheoryData<int> RoundTripCases => new(Enumerable.Range(0, 14));

    [Theory]
    [MemberData(nameof(RoundTripCases))]
    public void RoundTrip_KeepsMappedSettings(int index)
    {
        var original = Resolved(RoundTripConnection(index));

        var text = RdpFileMapper.ToRdp(original).ToText();
        var import = RdpFileMapper.FromRdp(RdpFile.Parse(text), original.Name, Defaults);
        var again = Resolve(import.Connection!);

        Assert.Equal(original.Name, again.Name);
        Assert.Equal(original.Host, again.Host);
        Assert.Equal(original.Port, again.Port);
        Assert.Equal(original.Credentials, again.Credentials);
        Assert.Equal(original.Display, again.Display);
        Assert.Equal(original.Resources, again.Resources);
        Assert.Equal(original.Experience, again.Experience);
        Assert.Equal(original.Security, again.Security);
        Assert.Equal(original.Gateway, again.Gateway);
        Assert.Empty(import.Issues);
    }

    // ---- Helpers ----------------------------------------------------------------------------------------------------

    private static RdpFileImport Import(string lines)
    {
        var all = lines.Split('|', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!all.Any(line => line.Contains("full address", StringComparison.OrdinalIgnoreCase)))
        {
            all.Insert(0, "full address:s:" + Host);
        }

        return RdpFileMapper.FromRdp(RdpFile.Parse(string.Join("\r\n", all)), "web-01", Defaults);
    }

    private static ResolvedConnection Resolve(ConnectionNode connection) => InheritanceResolver.Resolve(connection, SettingsSet.Default, _ => null);

    private static ResolvedConnection Resolved(ConnectionNode connection) => Resolve(connection);

    private static InheritedSettings Inherited(SettingsSet values) => InheritanceResolver.ResolveInherited(null, values, _ => null);

    private static string Field(ResolvedConnection c, string field) => field switch
    {
        "Address" => string.Create(CultureInfo.InvariantCulture, $"{c.Host}:{c.Port}"),
        "Credentials" => $"{c.Credentials.Mode}/{c.Credentials.UserName}/{c.Credentials.Domain}",
        "Display" => string.Create(CultureInfo.InvariantCulture, $"{c.Display.SizeMode}/{c.Display.Width}x{c.Display.Height}/{c.Display.ResizeMode}/{(int)c.Display.ColorDepth}"),
        "Resources" => $"{c.Resources.Clipboard}/{c.Resources.Drives}/{c.Resources.Printers}/{c.Resources.SmartCards}/{c.Resources.Ports}/{c.Resources.Audio}/{c.Resources.Microphone}/{c.Resources.Keyboard}",
        "Experience" => string.Create(CultureInfo.InvariantCulture, $"{c.Experience.ConnectionType}/{c.Experience.BitmapCaching}/{c.Experience.AutoReconnect}/{c.Experience.MaxReconnectAttempts}"),
        "Security" => $"{c.Security.ServerAuth}/{c.Security.Nla}/{c.Security.AdminSession}",
        "Gateway" => $"{c.Gateway.Usage}/{c.Gateway.Host}/{c.Gateway.Credentials}",
        _ => throw new ArgumentOutOfRangeException(nameof(field)),
    };

    private static ResolvedConnection Variant(string variant)
    {
        var connection = TestData.Connection(host: Host);
        var defaults = SettingsSet.Default;
        SettingsOverrides settings = variant switch
        {
            "defaults" => SettingsOverrides.Empty,
            "port" => SettingsOverrides.Empty,
            "ipv6" or "ipv6-port" => SettingsOverrides.Empty,
            "direct" => new() { Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user", Domain = "EXAMPLE" } },
            "prompt-user" => new() { Credentials = new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = "dummy-user" } },
            "profile-unexpanded" => new() { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = Guid.NewGuid() } },
            "fixed" => new() { Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1280, Height = 720, ResizeMode = ResizeMode.None } },
            "fixed-dynamic" => new() { Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1280, Height = 720, ResizeMode = ResizeMode.Dynamic } },
            "smart" => new() { Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1280, Height = 720, ResizeMode = ResizeMode.SmartSizing } },
            "fit-none" => new() { Display = new DisplaySettings { ResizeMode = ResizeMode.None } },
            "bpp16" => new() { Display = new DisplaySettings { ColorDepth = ColorDepth.Bpp16 } },
            "tiny" => new() { Display = new DisplaySettings { SizeMode = DisplaySizeMode.FitToPane, Width = 50, Height = 99999 } },
            "resources" => new()
            {
                Resources = new ResourceSettings
                {
                    Clipboard = false,
                    Drives = DriveRedirection.All,
                    Printers = false,
                    SmartCards = false,
                    Ports = true,
                    Audio = AudioPlayback.None,
                    Microphone = true,
                    Keyboard = KeyboardHook.Remote,
                },
            },
            "audio-remote" => new() { Resources = defaults.Resources with { Audio = AudioPlayback.Remote } },
            "keyboard-local" => new() { Resources = defaults.Resources with { Keyboard = KeyboardHook.Local } },
            "lan" => new() { Experience = defaults.Experience with { ConnectionType = NetworkConnectionType.Lan } },
            "experience" => new() { Experience = new ExperienceSettings { BitmapCaching = false, AutoReconnect = false, MaxReconnectAttempts = 999 } },
            "auth-connect" => new() { Security = defaults.Security with { ServerAuth = ServerAuthentication.Connect } },
            "auth-donot" => new() { Security = defaults.Security with { ServerAuth = ServerAuthentication.DoNotConnect } },
            "security" => new() { Security = new SecuritySettings { Nla = false, AdminSession = true } },
            "gateway-always" => new() { Gateway = new GatewaySettings { Usage = GatewayUsage.Always, Host = " gw.example.test " } },
            "gateway-detect-separate" => new() { Gateway = new GatewaySettings { Usage = GatewayUsage.Detect, Host = "gw.example.test", Credentials = GatewayCredentials.Separate } },
            "gateway-no-host" => new() { Gateway = new GatewaySettings { Usage = GatewayUsage.Always, Host = "  " } },
            "multiline" => new() { Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy\nuser" } },
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };

        connection = variant switch
        {
            "port" => connection with { Port = 3390 },
            "ipv6" => connection with { Host = "2001:db8::1" },
            "ipv6-port" => connection with { Host = "2001:db8::1", Port = 3390 },
            _ => connection,
        };

        // An unexpanded profile can only reach the mapper without a profile lookup; build it directly.
        var resolved = Resolved(connection with { Settings = settings });
        return variant == "profile-unexpanded" ? resolved with { Credentials = settings.Credentials! } : resolved;
    }

    /// <summary>Representable settings (what .rdp can carry), varied so every enum value appears in some case.</summary>
    private static ConnectionNode RoundTripConnection(int i)
    {
        ColorDepth[] depths = [ColorDepth.Bpp15, ColorDepth.Bpp16, ColorDepth.Bpp24, ColorDepth.Bpp32];
        (DisplaySizeMode Size, ResizeMode Resize)[] displays =
            [(DisplaySizeMode.FitToPane, ResizeMode.Dynamic), (DisplaySizeMode.Fixed, ResizeMode.None), (DisplaySizeMode.Fixed, ResizeMode.SmartSizing)];
        string[] hosts = ["web-01.example.test", "192.0.2.10", "2001:db8::10"];
        var flag = i % 2 == 0;
        var display = displays[i % 3];
        var gateway = (i % 3) switch
        {
            0 => GatewaySettings.Default,
            1 => new GatewaySettings { Usage = GatewayUsage.Always, Host = "gw.example.test" },
            _ => new GatewaySettings { Usage = GatewayUsage.Detect, Host = "gw2.example.test", Credentials = GatewayCredentials.Prompt },
        };

        return new ConnectionNode
        {
            Id = Guid.NewGuid(),
            Name = $"case-{i}",
            Host = hosts[i % 3],
            Port = flag ? 3389 : 3390 + i,
            Settings = new SettingsOverrides
            {
                Credentials = new CredentialsSettings
                {
                    Mode = flag ? CredentialMode.Direct : CredentialMode.Prompt,
                    UserName = i % 3 == 0 ? null : "dummy-user",
                    Domain = i % 4 == 0 ? "EXAMPLE" : null,
                },
                Display = new DisplaySettings
                {
                    SizeMode = display.Size,
                    Width = display.Size == DisplaySizeMode.Fixed ? 1024 + (i * 16) : DisplaySettings.DefaultWidth,
                    Height = display.Size == DisplaySizeMode.Fixed ? 768 + (i * 8) : DisplaySettings.DefaultHeight,
                    ColorDepth = depths[i % 4],
                    ResizeMode = display.Resize,
                },
                Resources = new ResourceSettings
                {
                    Clipboard = flag,
                    Drives = flag ? DriveRedirection.All : DriveRedirection.None,
                    Printers = !flag,
                    SmartCards = flag,
                    Ports = !flag,
                    Audio = (AudioPlayback)(i % 3),
                    Microphone = flag,
                    Keyboard = (KeyboardHook)((i + 1) % 3),
                },
                Experience = new ExperienceSettings
                {
                    ConnectionType = (NetworkConnectionType)((i % 7) + 1),
                    BitmapCaching = !flag,
                    AutoReconnect = flag,
                    MaxReconnectAttempts = i * 10,
                },
                Security = new SecuritySettings
                {
                    ServerAuth = (ServerAuthentication)((i + 2) % 3),
                    Nla = !flag,
                    AdminSession = flag,
                },
                Gateway = gateway,
            },
        };
    }
}
