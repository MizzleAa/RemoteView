namespace RemoteView.Rdp.Settings;

/// <summary>
/// ActiveX constant values that are not in the type library, with their source. Microsoft Learn pages are under
/// https://learn.microsoft.com/windows/win32/termserv/ (checked 2026-12-18).
/// </summary>
internal static class RdpConstants
{
    // IMsRdpClientTransportSettings::GatewayUsageMethod (imsrdpclienttransportsettings-gatewayusagemethod)

    /// <summary>TSC_PROXY_MODE_NONE_DIRECT: do not use an RD Gateway server.</summary>
    public const uint GatewayModeNoneDirect = 0;

    /// <summary>TSC_PROXY_MODE_DIRECT: always use an RD Gateway server.</summary>
    public const uint GatewayModeDirect = 1;

    /// <summary>TSC_PROXY_MODE_DETECT: use an RD Gateway server if a direct connection cannot be made ("bypass for local addresses").</summary>
    public const uint GatewayModeDetect = 2;

    // IMsRdpClientTransportSettings::GatewayProfileUsageMethod (imsrdpclienttransportsettings-gatewayprofileusagemethod)

    /// <summary>TSC_PROXY_PROFILE_MODE_EXPLICIT: use the explicit settings instead of the administrator's default profile.</summary>
    public const uint GatewayProfileExplicit = 1;

    // IMsRdpClientTransportSettings::GatewayCredsSource (imsrdpclienttransportsettings-gatewaycredssource)

    /// <summary>TSC_PROXY_CREDS_MODE_USERPASS: password (NTLM) authentication to the gateway.</summary>
    public const uint GatewayCredsUserPass = 0;

    /// <summary>TSC_PROXY_CREDS_MODE_ANY: any authentication method (the ActiveX default, observed 2026-12-18).</summary>
    public const uint GatewayCredsAny = 4;

    // IMsRdpClientAdvancedSettings7::NetworkConnectionType (imsrdpclientadvancedsettings7-networkconnectiontype)
    // documents CONNECTION_TYPE_MODEM (1) .. CONNECTION_TYPE_LAN (6), the same numbers as RemoteView.Core.Model.NetworkConnectionType.

    /// <summary>
    /// Automatic detection (.rdp <c>connection type:i:7</c>). Not listed on the NetworkConnectionType page, but it is the
    /// ActiveX default and is accepted by the setter (mstscax 10.0.26100.10248, 2026-12-18).
    /// </summary>
    public const uint ConnectionTypeAutoDetect = 7;

    // IMsRdpClientAdvancedSettings::PerformanceFlags (imsrdpclientadvancedsettings-performanceflags)

    /// <summary>TS_PERF_DISABLE_WALLPAPER.</summary>
    public const int PerfDisableWallpaper = 0x00000001;

    /// <summary>TS_PERF_DISABLE_FULLWINDOWDRAG.</summary>
    public const int PerfDisableFullWindowDrag = 0x00000002;

    /// <summary>TS_PERF_DISABLE_MENUANIMATIONS.</summary>
    public const int PerfDisableMenuAnimations = 0x00000004;

    /// <summary>TS_PERF_DISABLE_THEMING.</summary>
    public const int PerfDisableTheming = 0x00000008;

    /// <summary>TS_PERF_ENABLE_FONT_SMOOTHING.</summary>
    public const int PerfEnableFontSmoothing = 0x00000080;

    /// <summary>TS_PERF_ENABLE_DESKTOP_COMPOSITION.</summary>
    public const int PerfEnableDesktopComposition = 0x00000100;

    // IMsRdpClientAdvancedSettings2::MaxReconnectAttempts (imsrdpclientadvancedsettings2-maxreconnectattempts): 0..200.
    // The setter rejects larger values with E_INVALIDARG (observed 2026-12-18).

    public const int MaxReconnectAttemptsLimit = 200;

    // IMsRdpClientAdvancedSettings6::HotKeyFocusReleaseLeft/Right: a virtual-key code added to Ctrl+Alt.
    // The ActiveX defaults are VK_LEFT / VK_RIGHT (observed 37 / 39, 2026-12-18).

    /// <summary>VK_LEFT.</summary>
    public const int VirtualKeyLeft = 0x25;

    /// <summary>VK_RIGHT.</summary>
    public const int VirtualKeyRight = 0x27;

    // IMsRdpClient9::UpdateSessionDisplaySettings orientation (MS-RDPEDISP 2.2.2.2.1 DISPLAYCONTROL_MONITOR_LAYOUT).

    /// <summary>ORIENTATION_LANDSCAPE.</summary>
    public const uint OrientationLandscape = 0;

    // Keyboard scan codes for IMsRdpClientNonScriptable::SendKeys (set 1).

    /// <summary>Left Ctrl.</summary>
    public const int ScanCodeControl = 0x1D;

    /// <summary>Left Alt.</summary>
    public const int ScanCodeAlt = 0x38;

    /// <summary>Delete (keypad position; Ctrl+Alt+Del is recognized with it).</summary>
    public const int ScanCodeDelete = 0x53;
}
