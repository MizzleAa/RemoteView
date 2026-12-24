using RemoteView.Core.Model;

namespace RemoteView.Rdp.Settings;

/// <summary>Where a password in a plan came from.</summary>
internal enum RdpPasswordSource
{
    /// <summary>No password (prompt mode, or none stored): the control asks when it needs one.</summary>
    None,

    /// <summary>Decrypted from the stored <see cref="ProtectedSecret"/>.</summary>
    Stored,

    /// <summary>The stored password could not be decrypted (other Windows user or PC): the control asks instead.</summary>
    DecryptionFailed,
}

/// <summary>What happens when the pane size changes while connected (RD-D03).</summary>
internal enum RdpResizeBehavior
{
    /// <summary>Dynamic resolution: UpdateSessionDisplaySettings → Reconnect(w, h) → SmartSizing (RDP-HOSTING-GUIDE §5).</summary>
    Dynamic,

    /// <summary>The control scales the remote image (SmartSizing is enabled before connecting).</summary>
    SmartSizing,

    /// <summary>The remote size stays as connected.</summary>
    None,
}

/// <summary>
/// A decrypted secret on its way to the ActiveX. <see cref="ToString"/> never shows it and <see cref="Take"/> hands it
/// over once, so the plan does not keep the plaintext after it has been applied.
/// </summary>
internal sealed class RdpSecret(string value)
{
    private string? _value = value;

    public bool IsAvailable => _value is not null;

    /// <summary>Returns the secret and forgets it.</summary>
    public string? Take()
    {
        var value = _value;
        _value = null;
        return value;
    }

    public override string ToString() => ProtectedSecret.Mask;
}

/// <summary>RD Gateway part of a plan (mapper only in the MVP; the editing UI arrives in M5).</summary>
internal sealed record RdpGatewayPlan
{
    public required string Hostname { get; init; }

    /// <summary>GatewayUsageMethod (TSC_PROXY_MODE_*).</summary>
    public required uint UsageMethod { get; init; }

    /// <summary>GatewayProfileUsageMethod (TSC_PROXY_PROFILE_MODE_*).</summary>
    public required uint ProfileUsageMethod { get; init; }

    /// <summary>GatewayCredsSource (TSC_PROXY_CREDS_MODE_*).</summary>
    public required uint CredsSource { get; init; }

    /// <summary>GatewayCredSharing: 1 = use the same credentials for the gateway and the remote computer.</summary>
    public required uint CredSharing { get; init; }

    public string? UserName { get; init; }

    public string? Domain { get; init; }

    public RdpSecret? Password { get; init; }

    public RdpPasswordSource PasswordSource { get; init; }
}

/// <summary>
/// Everything applied to the ActiveX before <c>Connect()</c>, produced by the pure <see cref="RdpSettingsMapper"/>.
/// Values use the ActiveX property types. Rows refer to docs/RDP-FEATURE-MATRIX.md.
/// </summary>
internal sealed record RdpConnectPlan
{
    // RD-C01..C04: server, port, credentials

    public required string Server { get; init; }

    public required int Port { get; init; }

    public string? UserName { get; init; }

    public string? Domain { get; init; }

    public RdpSecret? Password { get; init; }

    public RdpPasswordSource PasswordSource { get; init; }

    /// <summary>IMsRdpClientNonScriptable5.AllowPromptingForCredentials.</summary>
    public bool AllowPromptingForCredentials { get; init; }

    /// <summary>IMsRdpClientNonScriptable3.PromptForCredentials (always ask, like mstsc "prompt for credentials").</summary>
    public bool PromptForCredentials { get; init; }

    // RD-D01..D04: display

    public required int DesktopWidth { get; init; }

    public required int DesktopHeight { get; init; }

    public int ColorDepth { get; init; }

    public bool SmartSizing { get; init; }

    /// <summary>Runtime behavior used by the session (not an ActiveX property).</summary>
    public RdpResizeBehavior ResizeBehavior { get; init; }

    /// <summary>IMsRdpExtendedSettings "DesktopScaleFactor" (VT_UI4, 100..500).</summary>
    public uint DesktopScaleFactor { get; init; }

    /// <summary>IMsRdpExtendedSettings "DeviceScaleFactor" (VT_UI4, 100 / 140 / 180).</summary>
    public uint DeviceScaleFactor { get; init; }

    // RD-R01..R13: local resources

    public bool RedirectClipboard { get; init; }

    public bool RedirectDrives { get; init; }

    /// <summary>IMsRdpClientNonScriptable3.RedirectDynamicDrives (drives connected later).</summary>
    public bool RedirectDynamicDrives { get; init; }

    public bool RedirectPrinters { get; init; }

    public bool RedirectSmartCards { get; init; }

    public bool RedirectPorts { get; init; }

    /// <summary>SecuredSettings3.AudioRedirectionMode: 0 this computer, 1 remote computer, 2 do not play.</summary>
    public int AudioRedirectionMode { get; init; }

    /// <summary>AdvancedSettings9.AudioCaptureRedirectionMode (microphone).</summary>
    public bool AudioCaptureRedirection { get; init; }

    /// <summary>SecuredSettings3.KeyboardHookMode: 0 local, 1 remote, 2 full screen only.</summary>
    public int KeyboardHookMode { get; init; }

    // RD-E01..E04: experience

    public uint NetworkConnectionType { get; init; }

    public bool BandwidthDetection { get; init; }

    /// <summary>TS_PERF_* flags.</summary>
    public int PerformanceFlags { get; init; }

    /// <summary>AdvancedSettings9.BitmapPersistence: 0 off, 1 on.</summary>
    public int BitmapPersistence { get; init; }

    public bool EnableAutoReconnect { get; init; }

    public int MaxReconnectAttempts { get; init; }

    // RD-S01, RD-S02, RD-C05: security

    /// <summary>AdvancedSettings9.AuthenticationLevel: 0 connect, 1 do not connect, 2 warn.</summary>
    public uint AuthenticationLevel { get; init; }

    public bool EnableCredSspSupport { get; init; }

    public bool ConnectToAdministerServer { get; init; }

    // RD-D06, RD-B01, RD-B02: session behavior (fixed values in the MVP)

    public bool DisplayConnectionBar { get; init; }

    public bool PinConnectionBar { get; init; }

    public bool ConnectionBarShowMinimizeButton { get; init; }

    public bool ConnectionBarShowRestoreButton { get; init; }

    /// <summary>
    /// AdvancedSettings9.GrabFocusOnConnect. False: the control does not take the keyboard focus when it connects, so a
    /// session in a hidden tab or another pane leaves the user's focus alone; the App focuses the active session.
    /// </summary>
    public bool GrabFocusOnConnect { get; init; }

    public int HotKeyFocusReleaseLeft { get; init; }

    public int HotKeyFocusReleaseRight { get; init; }

    /// <summary>
    /// IMsRdpExtendedSettings "AllowAxToContainerEvents": since Windows 11 22H2 the default (false) sends Ctrl+Alt+Arrow
    /// to the remote session and never raises OnFocusReleased. True restores the focus-release event (RD-B02).
    /// </summary>
    public bool AllowAxToContainerEvents { get; init; }

    /// <summary>0: the ActiveX handles full screen itself (RDP-HOSTING-GUIDE §6).</summary>
    public int ContainerHandledFullScreen { get; init; }

    public string FullScreenTitle { get; init; } = string.Empty;

    /// <summary>IMsRdpClientNonScriptable3.ShowRedirectionWarningDialog (false: like a connection typed into mstsc).</summary>
    public bool ShowRedirectionWarningDialog { get; init; }

    // RD-G01, RD-G02

    /// <summary>Null when no gateway is used (the ActiveX defaults are left untouched).</summary>
    public RdpGatewayPlan? Gateway { get; init; }
}
