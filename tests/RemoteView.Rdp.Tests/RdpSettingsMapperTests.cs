using RemoteView.Core.Model;
using RemoteView.Core.Sessions;
using RemoteView.Rdp.Settings;

namespace RemoteView.Rdp.Tests;

public sealed class RdpSettingsMapperTests
{
    private static readonly SessionDisplay Pane = new(1600, 900, 100);
    private readonly FakeCredentialProtector _protector = new();

    [Fact]
    public void Map_Defaults_MatchMstscDefaultBehavior()
    {
        var plan = Map(TestConnections.Default());

        Assert.Equal(TestConnections.SmokeHost, plan.Server);
        Assert.Equal(3389, plan.Port);
        Assert.Null(plan.UserName);
        Assert.Null(plan.Domain);
        Assert.Null(plan.Password);
        Assert.Equal(RdpPasswordSource.None, plan.PasswordSource);
        Assert.True(plan.AllowPromptingForCredentials);
        Assert.True(plan.PromptForCredentials);

        Assert.Equal(1600, plan.DesktopWidth);
        Assert.Equal(900, plan.DesktopHeight);
        Assert.Equal(32, plan.ColorDepth);
        Assert.False(plan.SmartSizing);
        Assert.Equal(RdpResizeBehavior.Dynamic, plan.ResizeBehavior);
        Assert.Equal(100u, plan.DesktopScaleFactor);
        Assert.Equal(100u, plan.DeviceScaleFactor);

        Assert.True(plan.RedirectClipboard);
        Assert.False(plan.RedirectDrives);
        Assert.False(plan.RedirectDynamicDrives);
        Assert.True(plan.RedirectPrinters);
        Assert.True(plan.RedirectSmartCards);
        Assert.False(plan.RedirectPorts);
        Assert.Equal(0, plan.AudioRedirectionMode);
        Assert.False(plan.AudioCaptureRedirection);
        Assert.Equal(2, plan.KeyboardHookMode);

        Assert.Equal(RdpConstants.ConnectionTypeAutoDetect, plan.NetworkConnectionType);
        Assert.True(plan.BandwidthDetection);
        Assert.Equal(0x180, plan.PerformanceFlags);
        Assert.Equal(1, plan.BitmapPersistence);
        Assert.True(plan.EnableAutoReconnect);
        Assert.Equal(20, plan.MaxReconnectAttempts);

        Assert.Equal(2u, plan.AuthenticationLevel);
        Assert.True(plan.EnableCredSspSupport);
        Assert.False(plan.ConnectToAdministerServer);
        Assert.Null(plan.Gateway);
    }

    [Fact]
    public void Map_SessionBehavior_UsesFixedMstscValues()
    {
        var plan = Map(TestConnections.Default() with { Name = "  web-01  " });

        Assert.True(plan.DisplayConnectionBar);
        Assert.True(plan.PinConnectionBar);
        Assert.True(plan.ConnectionBarShowMinimizeButton);
        Assert.True(plan.ConnectionBarShowRestoreButton);
        Assert.Equal(0x25, plan.HotKeyFocusReleaseLeft);
        Assert.Equal(0x27, plan.HotKeyFocusReleaseRight);
        Assert.True(plan.AllowAxToContainerEvents);
        Assert.Equal(0, plan.ContainerHandledFullScreen);
        Assert.False(plan.ShowRedirectionWarningDialog);
        Assert.Equal("web-01", plan.FullScreenTitle);
    }

    [Theory]
    [InlineData(CredentialMode.Prompt)]
    [InlineData(CredentialMode.Direct)]
    public void Map_GrabFocusOnConnect_IsOff_SoASessionInAHiddenTabNeverTakesTheFocus(CredentialMode mode)
    {
        // Unlike the control's default (true): the App focuses the active session itself (RDP-HOSTING-GUIDE §7).
        var plan = Map(WithCredentials(new CredentialsSettings { Mode = mode, UserName = "admin" }));

        Assert.False(plan.GrabFocusOnConnect);
    }

    [Fact]
    public void Map_HostAndPort_AreTrimmedAndCopied()
    {
        var plan = Map(TestConnections.Default() with { Host = "  host.example.test ", Port = 3390, Name = " " });

        Assert.Equal("host.example.test", plan.Server);
        Assert.Equal(3390, plan.Port);
        Assert.Equal("host.example.test", plan.FullScreenTitle);
    }

    [Fact]
    public void Map_DirectWithStoredPassword_DecryptsIt()
    {
        var connection = WithCredentials(new CredentialsSettings
        {
            Mode = CredentialMode.Direct,
            UserName = " admin ",
            Domain = " CORP ",
            Password = _protector.Protect(DummySecrets.Password),
        });

        var plan = Map(connection);

        Assert.Equal("admin", plan.UserName);
        Assert.Equal("CORP", plan.Domain);
        Assert.Equal(RdpPasswordSource.Stored, plan.PasswordSource);
        Assert.Equal(DummySecrets.Password, plan.Password!.Take());
        Assert.True(plan.AllowPromptingForCredentials);
        Assert.False(plan.PromptForCredentials);
    }

    [Fact]
    public void Map_DirectWithoutPassword_LetsTheControlAsk()
    {
        var plan = Map(WithCredentials(new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "admin" }));

        Assert.Null(plan.Password);
        Assert.Equal(RdpPasswordSource.None, plan.PasswordSource);
        Assert.True(plan.AllowPromptingForCredentials);
        Assert.False(plan.PromptForCredentials);
    }

    [Fact]
    public void Map_PromptMode_IgnoresStoredPasswordAndAlwaysAsks()
    {
        var connection = WithCredentials(new CredentialsSettings
        {
            Mode = CredentialMode.Prompt,
            UserName = "admin",
            Password = _protector.Protect(DummySecrets.Password),
        });

        var plan = Map(connection);

        Assert.Null(plan.Password);
        Assert.Equal(RdpPasswordSource.None, plan.PasswordSource);
        Assert.Equal("admin", plan.UserName);
        Assert.True(plan.AllowPromptingForCredentials);
        Assert.True(plan.PromptForCredentials);
        Assert.Equal(0, _protector.UnprotectCalls);
    }

    [Fact]
    public void Map_PasswordFromAnotherUserOrPc_FallsBackToPrompting()
    {
        var connection = WithCredentials(new CredentialsSettings
        {
            Mode = CredentialMode.Direct,
            UserName = "admin",
            Password = FakeCredentialProtector.Undecryptable,
        });

        var plan = Map(connection);

        Assert.Null(plan.Password);
        Assert.Equal(RdpPasswordSource.DecryptionFailed, plan.PasswordSource);
        Assert.True(plan.AllowPromptingForCredentials);
        Assert.Equal("admin", plan.UserName);
    }

    [Fact]
    public void Map_EmptyStoredPassword_IsTreatedAsNone()
    {
        var plan = Map(WithCredentials(new CredentialsSettings { Mode = CredentialMode.Direct, Password = _protector.Protect(string.Empty) }));

        Assert.Null(plan.Password);
        Assert.Equal(RdpPasswordSource.None, plan.PasswordSource);
    }

    [Fact]
    public void Map_PlanText_NeverContainsThePassword()
    {
        var connection = WithCredentials(new CredentialsSettings { Mode = CredentialMode.Direct, Password = _protector.Protect(DummySecrets.Password) });

        var plan = Map(connection);

        Assert.DoesNotContain(DummySecrets.Password, plan.ToString(), StringComparison.Ordinal);
        Assert.Equal(DummySecrets.Password, plan.Password!.Take());
        Assert.Null(plan.Password.Take());
    }

    [Theory]
    [InlineData(1920, 1080, 1920, 1080)]
    [InlineData(1921, 1081, 1920, 1081)]
    [InlineData(150, 120, 200, 200)]
    [InlineData(9000, 9000, 8192, 8192)]
    public void Map_FitToPane_UsesNormalizedPaneSize(int paneWidth, int paneHeight, int width, int height)
    {
        var plan = RdpSettingsMapper.Map(TestConnections.Default(), new SessionDisplay(paneWidth, paneHeight, 100), _protector);

        Assert.Equal(width, plan.DesktopWidth);
        Assert.Equal(height, plan.DesktopHeight);
    }

    [Fact]
    public void Map_FitToPane_UnknownPaneSize_UsesConfiguredSize()
    {
        var connection = TestConnections.Default() with { Display = DisplaySettings.Default with { Width = 1281, Height = 721 } };

        var plan = RdpSettingsMapper.Map(connection, new SessionDisplay(0, 0, 100), _protector);

        Assert.Equal(1280, plan.DesktopWidth);
        Assert.Equal(721, plan.DesktopHeight);
    }

    [Fact]
    public void Map_FixedSize_IgnoresPaneSize()
    {
        var connection = TestConnections.Default() with
        {
            Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1280, Height = 720 },
        };

        var plan = Map(connection);

        Assert.Equal(1280, plan.DesktopWidth);
        Assert.Equal(720, plan.DesktopHeight);
        Assert.Equal(RdpResizeBehavior.None, plan.ResizeBehavior);
    }

    [Theory]
    [InlineData(DisplaySizeMode.FitToPane, ResizeMode.Dynamic, nameof(RdpResizeBehavior.Dynamic), false)]
    [InlineData(DisplaySizeMode.FitToPane, ResizeMode.SmartSizing, nameof(RdpResizeBehavior.SmartSizing), true)]
    [InlineData(DisplaySizeMode.FitToPane, ResizeMode.None, nameof(RdpResizeBehavior.None), false)]
    [InlineData(DisplaySizeMode.Fixed, ResizeMode.Dynamic, nameof(RdpResizeBehavior.None), false)]
    [InlineData(DisplaySizeMode.Fixed, ResizeMode.SmartSizing, nameof(RdpResizeBehavior.SmartSizing), true)]
    [InlineData(DisplaySizeMode.Fixed, ResizeMode.None, nameof(RdpResizeBehavior.None), false)]
    public void Map_ResizeMode_SetsBehaviorAndSmartSizing(DisplaySizeMode sizeMode, ResizeMode resizeMode, string behavior, bool smartSizing)
    {
        var plan = Map(TestConnections.Default() with { Display = new DisplaySettings { SizeMode = sizeMode, ResizeMode = resizeMode } });

        Assert.Equal(behavior, plan.ResizeBehavior.ToString());
        Assert.Equal(smartSizing, plan.SmartSizing);
    }

    [Theory]
    [InlineData(ColorDepth.Bpp15, 15)]
    [InlineData(ColorDepth.Bpp16, 16)]
    [InlineData(ColorDepth.Bpp24, 24)]
    [InlineData(ColorDepth.Bpp32, 32)]
    [InlineData((ColorDepth)8, 32)]
    public void Map_ColorDepth_IsBitsPerPixel(ColorDepth depth, int bits) =>
        Assert.Equal(bits, Map(TestConnections.Default() with { Display = DisplaySettings.Default with { ColorDepth = depth } }).ColorDepth);

    [Theory]
    [InlineData(100, 100u, 100u)]
    [InlineData(125, 125u, 100u)]
    [InlineData(150, 150u, 140u)]
    [InlineData(175, 175u, 140u)]
    [InlineData(200, 200u, 180u)]
    [InlineData(0, 100u, 100u)]
    [InlineData(600, 500u, 180u)]
    public void Map_Scale_SetsDesktopAndDeviceScaleFactors(int scale, uint desktop, uint device)
    {
        var plan = RdpSettingsMapper.Map(TestConnections.Default(), new SessionDisplay(1600, 900, scale), _protector);

        Assert.Equal(desktop, plan.DesktopScaleFactor);
        Assert.Equal(device, plan.DeviceScaleFactor);
    }

    [Fact]
    public void Map_Resources_AreCopied()
    {
        var resources = new ResourceSettings
        {
            Clipboard = false,
            Drives = DriveRedirection.All,
            Printers = false,
            SmartCards = false,
            Ports = true,
            Audio = AudioPlayback.Remote,
            Microphone = true,
            Keyboard = KeyboardHook.Remote,
        };

        var plan = Map(TestConnections.Default() with { Resources = resources });

        Assert.False(plan.RedirectClipboard);
        Assert.True(plan.RedirectDrives);
        Assert.True(plan.RedirectDynamicDrives);
        Assert.False(plan.RedirectPrinters);
        Assert.False(plan.RedirectSmartCards);
        Assert.True(plan.RedirectPorts);
        Assert.Equal(1, plan.AudioRedirectionMode);
        Assert.True(plan.AudioCaptureRedirection);
        Assert.Equal(1, plan.KeyboardHookMode);
    }

    [Theory]
    [InlineData(AudioPlayback.Local, 0)]
    [InlineData(AudioPlayback.Remote, 1)]
    [InlineData(AudioPlayback.None, 2)]
    [InlineData((AudioPlayback)9, 0)]
    public void Map_AudioPlayback_IsAudioRedirectionMode(AudioPlayback audio, int mode) =>
        Assert.Equal(mode, Map(TestConnections.Default() with { Resources = ResourceSettings.Default with { Audio = audio } }).AudioRedirectionMode);

    [Theory]
    [InlineData(KeyboardHook.Local, 0)]
    [InlineData(KeyboardHook.Remote, 1)]
    [InlineData(KeyboardHook.FullScreenOnly, 2)]
    [InlineData((KeyboardHook)9, 2)]
    public void Map_KeyboardHook_IsKeyboardHookMode(KeyboardHook keyboard, int mode) =>
        Assert.Equal(mode, Map(TestConnections.Default() with { Resources = ResourceSettings.Default with { Keyboard = keyboard } }).KeyboardHookMode);

    [Theory]
    [InlineData(NetworkConnectionType.Modem, 1u, false, 0x00F)]
    [InlineData(NetworkConnectionType.LowSpeedBroadband, 2u, false, 0x007)]
    [InlineData(NetworkConnectionType.Satellite, 3u, false, 0x107)]
    [InlineData(NetworkConnectionType.HighSpeedBroadband, 4u, false, 0x185)]
    [InlineData(NetworkConnectionType.Wan, 5u, false, 0x180)]
    [InlineData(NetworkConnectionType.Lan, 6u, false, 0x180)]
    [InlineData(NetworkConnectionType.AutoDetect, 7u, true, 0x180)]
    [InlineData((NetworkConnectionType)0, 7u, true, 0x180)]
    public void Map_ConnectionType_SetsTypeDetectionAndPerformanceFlags(NetworkConnectionType type, uint value, bool detect, int flags)
    {
        var plan = Map(TestConnections.Default() with { Experience = ExperienceSettings.Default with { ConnectionType = type } });

        Assert.Equal(value, plan.NetworkConnectionType);
        Assert.Equal(detect, plan.BandwidthDetection);
        Assert.Equal(flags, plan.PerformanceFlags);
    }

    [Fact]
    public void PerformanceFlags_UseDocumentedBitValues()
    {
        // TS_PERF_* values from the PerformanceFlags reference.
        Assert.Equal(0x1, RdpConstants.PerfDisableWallpaper);
        Assert.Equal(0x2, RdpConstants.PerfDisableFullWindowDrag);
        Assert.Equal(0x4, RdpConstants.PerfDisableMenuAnimations);
        Assert.Equal(0x8, RdpConstants.PerfDisableTheming);
        Assert.Equal(0x80, RdpConstants.PerfEnableFontSmoothing);
        Assert.Equal(0x100, RdpConstants.PerfEnableDesktopComposition);

        var modem = RdpSettingsMapper.PerformanceFlags(NetworkConnectionType.Modem);
        Assert.Equal(0, modem & RdpConstants.PerfEnableFontSmoothing);
        Assert.NotEqual(0, modem & RdpConstants.PerfDisableTheming);
        var lan = RdpSettingsMapper.PerformanceFlags(NetworkConnectionType.Lan);
        Assert.Equal(0, lan & 0xF);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Map_BitmapCaching_IsBitmapPersistence(bool caching, int persistence) =>
        Assert.Equal(persistence, Map(TestConnections.Default() with { Experience = ExperienceSettings.Default with { BitmapCaching = caching } }).BitmapPersistence);

    [Theory]
    [InlineData(true, 20, true, 20)]
    [InlineData(false, 20, false, 20)]
    [InlineData(true, 0, true, 0)]
    [InlineData(true, 500, true, 200)]
    [InlineData(true, -1, true, 0)]
    public void Map_AutoReconnect_ClampsAttemptsToActiveXRange(bool enabled, int attempts, bool expectedEnabled, int expectedAttempts)
    {
        var plan = Map(TestConnections.Default() with
        {
            Experience = ExperienceSettings.Default with { AutoReconnect = enabled, MaxReconnectAttempts = attempts },
        });

        Assert.Equal(expectedEnabled, plan.EnableAutoReconnect);
        Assert.Equal(expectedAttempts, plan.MaxReconnectAttempts);
    }

    [Theory]
    [InlineData(ServerAuthentication.Connect, 0u)]
    [InlineData(ServerAuthentication.DoNotConnect, 1u)]
    [InlineData(ServerAuthentication.Warn, 2u)]
    [InlineData((ServerAuthentication)7, 2u)]
    public void Map_ServerAuthentication_IsAuthenticationLevel(ServerAuthentication auth, uint level) =>
        Assert.Equal(level, Map(TestConnections.Default() with { Security = SecuritySettings.Default with { ServerAuth = auth } }).AuthenticationLevel);

    [Fact]
    public void Map_NlaAndAdminSession_AreCopied()
    {
        var plan = Map(TestConnections.Default() with { Security = new SecuritySettings { Nla = false, AdminSession = true } });

        Assert.False(plan.EnableCredSspSupport);
        Assert.True(plan.ConnectToAdministerServer);
    }

    [Theory]
    [InlineData(GatewayUsage.None, "gw.example.test")]
    [InlineData(GatewayUsage.Always, null)]
    [InlineData(GatewayUsage.Always, "  ")]
    [InlineData((GatewayUsage)5, "gw.example.test")]
    public void Map_Gateway_NotUsedOrWithoutHost_IsNull(GatewayUsage usage, string? host) =>
        Assert.Null(Map(TestConnections.Default() with { Gateway = new GatewaySettings { Usage = usage, Host = host } }).Gateway);

    [Theory]
    [InlineData(GatewayUsage.Always, RdpConstants.GatewayModeDirect)]
    [InlineData(GatewayUsage.Detect, RdpConstants.GatewayModeDetect)]
    public void Map_GatewayUsage_IsTranslatedToGatewayUsageMethod(GatewayUsage usage, uint method)
    {
        var gateway = Map(TestConnections.Default() with { Gateway = new GatewaySettings { Usage = usage, Host = " gw.example.test " } }).Gateway;

        Assert.NotNull(gateway);
        Assert.Equal("gw.example.test", gateway.Hostname);
        Assert.Equal(method, gateway.UsageMethod);
        Assert.Equal(RdpConstants.GatewayProfileExplicit, gateway.ProfileUsageMethod);
    }

    [Fact]
    public void Map_GatewayConstants_MatchTheDocumentation()
    {
        // IMsRdpClientTransportSettings: TSC_PROXY_MODE_DIRECT = 1, TSC_PROXY_MODE_DETECT = 2,
        // TSC_PROXY_PROFILE_MODE_EXPLICIT = 1, TSC_PROXY_CREDS_MODE_USERPASS = 0, TSC_PROXY_CREDS_MODE_ANY = 4.
        Assert.Equal(0u, RdpConstants.GatewayModeNoneDirect);
        Assert.Equal(1u, RdpConstants.GatewayModeDirect);
        Assert.Equal(2u, RdpConstants.GatewayModeDetect);
        Assert.Equal(1u, RdpConstants.GatewayProfileExplicit);
        Assert.Equal(0u, RdpConstants.GatewayCredsUserPass);
        Assert.Equal(4u, RdpConstants.GatewayCredsAny);
    }

    [Fact]
    public void Map_GatewaySameAsRemote_SharesTheRemoteCredentials()
    {
        var connection = WithCredentials(new CredentialsSettings
        {
            Mode = CredentialMode.Direct,
            UserName = "admin",
            Domain = "CORP",
            Password = _protector.Protect(DummySecrets.Password),
        }) with
        {
            Gateway = new GatewaySettings { Usage = GatewayUsage.Always, Host = "gw.example.test", Credentials = GatewayCredentials.SameAsRemote },
        };

        var plan = Map(connection);
        var gateway = plan.Gateway!;

        Assert.Equal(1u, gateway.CredSharing);
        Assert.Equal(RdpConstants.GatewayCredsAny, gateway.CredsSource);
        Assert.Equal("admin", gateway.UserName);
        Assert.Equal("CORP", gateway.Domain);
        Assert.Equal(DummySecrets.Password, gateway.Password!.Take());
        Assert.Equal(DummySecrets.Password, plan.Password!.Take());
    }

    [Fact]
    public void Map_GatewaySeparate_UsesItsOwnCredentials()
    {
        var connection = TestConnections.Default() with
        {
            Gateway = new GatewaySettings
            {
                Usage = GatewayUsage.Detect,
                Host = "gw.example.test",
                Credentials = GatewayCredentials.Separate,
                UserName = " gw-user ",
                Domain = " GW ",
                Password = _protector.Protect(DummySecrets.GatewayPassword),
            },
        };

        var gateway = Map(connection).Gateway!;

        Assert.Equal(0u, gateway.CredSharing);
        Assert.Equal(RdpConstants.GatewayCredsUserPass, gateway.CredsSource);
        Assert.Equal("gw-user", gateway.UserName);
        Assert.Equal("GW", gateway.Domain);
        Assert.Equal(RdpPasswordSource.Stored, gateway.PasswordSource);
        Assert.Equal(DummySecrets.GatewayPassword, gateway.Password!.Take());
    }

    [Fact]
    public void Map_GatewaySeparate_UndecryptablePassword_IsDropped()
    {
        var connection = TestConnections.Default() with
        {
            Gateway = new GatewaySettings
            {
                Usage = GatewayUsage.Always,
                Host = "gw.example.test",
                Credentials = GatewayCredentials.Separate,
                Password = FakeCredentialProtector.Undecryptable,
            },
        };

        var gateway = Map(connection).Gateway!;

        Assert.Null(gateway.Password);
        Assert.Equal(RdpPasswordSource.DecryptionFailed, gateway.PasswordSource);
    }

    [Fact]
    public void Map_GatewayPrompt_SharesNothing()
    {
        var connection = TestConnections.Default() with
        {
            Gateway = new GatewaySettings { Usage = GatewayUsage.Always, Host = "gw.example.test", Credentials = GatewayCredentials.Prompt, UserName = "ignored" },
        };

        var gateway = Map(connection).Gateway!;

        Assert.Equal(0u, gateway.CredSharing);
        Assert.Equal(RdpConstants.GatewayCredsAny, gateway.CredsSource);
        Assert.Null(gateway.UserName);
        Assert.Null(gateway.Password);
    }

    private RdpConnectPlan Map(ResolvedConnection connection) => RdpSettingsMapper.Map(connection, Pane, _protector);

    private static ResolvedConnection WithCredentials(CredentialsSettings credentials) =>
        TestConnections.Default() with { Credentials = credentials };
}
