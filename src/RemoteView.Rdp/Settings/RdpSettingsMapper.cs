using System.Security.Cryptography;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.Rdp.Settings;

/// <summary>
/// Maps a resolved connection plus runtime values (pane size, scale) to an <see cref="RdpConnectPlan"/>. Pure apart
/// from decrypting stored passwords through the injected <see cref="ICredentialProtector"/>; no COM, no UI.
/// </summary>
internal static class RdpSettingsMapper
{
    /// <summary>
    /// Builds the plan. A stored password that cannot be decrypted (another Windows user or PC) is dropped and the
    /// control is allowed to prompt instead (<see cref="RdpPasswordSource.DecryptionFailed"/>).
    /// </summary>
    /// <param name="connection">The connection with every settings group resolved.</param>
    /// <param name="display">Current pane size in physical pixels and monitor scale; 0 x 0 when unknown (hidden pane).</param>
    /// <param name="protector">Decrypts stored passwords.</param>
    public static RdpConnectPlan Map(ResolvedConnection connection, SessionDisplay display, ICredentialProtector protector)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(protector);

        var credentials = connection.Credentials;
        var prompt = credentials.Mode != CredentialMode.Direct;
        var (password, passwordSource) = prompt ? (null, RdpPasswordSource.None) : Decrypt(credentials.Password, protector);
        var (width, height) = DesktopSize(connection.Display, display);
        var (resizeBehavior, smartSizing) = Resize(connection.Display);
        var (desktopScale, deviceScale) = RdpDisplayMath.ScaleFactors(display.ScalePercent);
        var resources = connection.Resources;
        var experience = connection.Experience;
        var security = connection.Security;

        return new RdpConnectPlan
        {
            Server = connection.Host.Trim(),
            Port = connection.Port,
            UserName = TrimToNull(credentials.UserName),
            Domain = TrimToNull(credentials.Domain),
            Password = password is null ? null : new RdpSecret(password),
            PasswordSource = passwordSource,

            // Prompting stays allowed in every mode so a missing or rejected password can be entered, like mstsc.
            AllowPromptingForCredentials = true,
            PromptForCredentials = prompt,

            DesktopWidth = width,
            DesktopHeight = height,
            ColorDepth = ColorDepthBits(connection.Display.ColorDepth),
            SmartSizing = smartSizing,
            ResizeBehavior = resizeBehavior,
            DesktopScaleFactor = desktopScale,
            DeviceScaleFactor = deviceScale,

            RedirectClipboard = resources.Clipboard,

            // "All drives" is .rdp `drivestoredirect:s:*`: every drive, including drives connected later.
            RedirectDrives = resources.Drives == DriveRedirection.All,
            RedirectDynamicDrives = resources.Drives == DriveRedirection.All,
            RedirectPrinters = resources.Printers,
            RedirectSmartCards = resources.SmartCards,
            RedirectPorts = resources.Ports,
            AudioRedirectionMode = AudioMode(resources.Audio),
            AudioCaptureRedirection = resources.Microphone,
            KeyboardHookMode = KeyboardMode(resources.Keyboard),

            NetworkConnectionType = ConnectionType(experience.ConnectionType),
            BandwidthDetection = ConnectionType(experience.ConnectionType) == RdpConstants.ConnectionTypeAutoDetect,
            PerformanceFlags = PerformanceFlags(experience.ConnectionType),
            BitmapPersistence = experience.BitmapCaching ? 1 : 0,
            EnableAutoReconnect = experience.AutoReconnect,
            MaxReconnectAttempts = Math.Clamp(experience.MaxReconnectAttempts, 0, RdpConstants.MaxReconnectAttemptsLimit),

            AuthenticationLevel = AuthenticationLevel(security.ServerAuth),
            EnableCredSspSupport = security.Nla,
            ConnectToAdministerServer = security.AdminSession,

            // mstsc defaults (displayconnectionbar:i:1, pinconnectionbar:i:1); per-connection settings arrive with RD-D06.
            DisplayConnectionBar = true,
            PinConnectionBar = true,
            ConnectionBarShowMinimizeButton = true,
            ConnectionBarShowRestoreButton = true,

            // Not the control's default (true): a session that connects in a hidden tab or another pane must not take
            // the focus from where the user is typing. The App focuses the active session (FocusSession).
            GrabFocusOnConnect = false,
            HotKeyFocusReleaseLeft = RdpConstants.VirtualKeyLeft,
            HotKeyFocusReleaseRight = RdpConstants.VirtualKeyRight,
            AllowAxToContainerEvents = true,
            ContainerHandledFullScreen = 0,
            FullScreenTitle = string.IsNullOrWhiteSpace(connection.Name) ? connection.Host.Trim() : connection.Name.Trim(),
            ShowRedirectionWarningDialog = false,

            Gateway = Gateway(connection.Gateway, credentials, password, passwordSource, protector),
        };
    }

    /// <summary>
    /// Visual-effect presets per connection type, following the check boxes the mstsc Experience tab sets for each
    /// type (to be compared with mstsc when RD-E02 adds per-effect settings in M5). Auto-detect, LAN and WAN enable
    /// every effect; slower links turn effects off.
    /// </summary>
    internal static int PerformanceFlags(NetworkConnectionType type) => type switch
    {
        NetworkConnectionType.Modem =>
            RdpConstants.PerfDisableWallpaper | RdpConstants.PerfDisableFullWindowDrag
            | RdpConstants.PerfDisableMenuAnimations | RdpConstants.PerfDisableTheming,
        NetworkConnectionType.LowSpeedBroadband =>
            RdpConstants.PerfDisableWallpaper | RdpConstants.PerfDisableFullWindowDrag | RdpConstants.PerfDisableMenuAnimations,
        NetworkConnectionType.Satellite =>
            RdpConstants.PerfDisableWallpaper | RdpConstants.PerfDisableFullWindowDrag
            | RdpConstants.PerfDisableMenuAnimations | RdpConstants.PerfEnableDesktopComposition,
        NetworkConnectionType.HighSpeedBroadband =>
            RdpConstants.PerfDisableWallpaper | RdpConstants.PerfDisableMenuAnimations
            | RdpConstants.PerfEnableFontSmoothing | RdpConstants.PerfEnableDesktopComposition,
        _ => RdpConstants.PerfEnableFontSmoothing | RdpConstants.PerfEnableDesktopComposition,
    };

    private static (string? Plain, RdpPasswordSource Source) Decrypt(ProtectedSecret? secret, ICredentialProtector protector)
    {
        if (secret is null)
        {
            return (null, RdpPasswordSource.None);
        }

        try
        {
            var plain = protector.Unprotect(secret);
            return string.IsNullOrEmpty(plain) ? (null, RdpPasswordSource.None) : (plain, RdpPasswordSource.Stored);
        }
        catch (CryptographicException)
        {
            // Encrypted by another Windows user or on another PC (ICredentialProtector contract): ask instead.
            return (null, RdpPasswordSource.DecryptionFailed);
        }
    }

    private static (int Width, int Height) DesktopSize(DisplaySettings settings, SessionDisplay display) =>
        settings.SizeMode == DisplaySizeMode.Fixed || display.Width <= 0 || display.Height <= 0
            ? RdpDisplayMath.NormalizeDesktopSize(settings.Width, settings.Height)
            : RdpDisplayMath.NormalizeDesktopSize(display.Width, display.Height);

    private static (RdpResizeBehavior Behavior, bool SmartSizing) Resize(DisplaySettings settings) =>
        (settings.SizeMode, settings.ResizeMode) switch
        {
            (_, ResizeMode.SmartSizing) => (RdpResizeBehavior.SmartSizing, true),

            // A fixed size keeps the remote resolution: no dynamic resolution, scroll bars when the pane is smaller.
            (DisplaySizeMode.Fixed, _) => (RdpResizeBehavior.None, false),
            (_, ResizeMode.None) => (RdpResizeBehavior.None, false),
            _ => (RdpResizeBehavior.Dynamic, false),
        };

    private static int ColorDepthBits(ColorDepth depth) => depth switch
    {
        ColorDepth.Bpp15 => 15,
        ColorDepth.Bpp16 => 16,
        ColorDepth.Bpp24 => 24,
        _ => 32,
    };

    private static int AudioMode(AudioPlayback audio) => audio switch
    {
        AudioPlayback.Remote => 1,
        AudioPlayback.None => 2,
        _ => 0,
    };

    private static int KeyboardMode(KeyboardHook keyboard) => keyboard switch
    {
        KeyboardHook.Local => 0,
        KeyboardHook.Remote => 1,
        _ => 2,
    };

    private static uint ConnectionType(NetworkConnectionType type) =>
        type is >= NetworkConnectionType.Modem and <= NetworkConnectionType.Lan ? (uint)type : RdpConstants.ConnectionTypeAutoDetect;

    private static uint AuthenticationLevel(ServerAuthentication serverAuth) => serverAuth switch
    {
        ServerAuthentication.Connect => 0,
        ServerAuthentication.DoNotConnect => 1,
        _ => 2,
    };

    /// <summary>
    /// RD Gateway (mapper only in the MVP). The model's <see cref="GatewayUsage"/> is translated explicitly to
    /// GatewayUsageMethod instead of being cast: the ActiveX also has TSC_PROXY_MODE_DEFAULT (3) and
    /// TSC_PROXY_MODE_NONE_DETECT (4), which the model does not use. No host or <see cref="GatewayUsage.None"/> → null,
    /// which leaves the ActiveX defaults (no gateway) untouched.
    /// </summary>
    private static RdpGatewayPlan? Gateway(
        GatewaySettings gateway,
        CredentialsSettings remote,
        string? remotePassword,
        RdpPasswordSource remotePasswordSource,
        ICredentialProtector protector)
    {
        uint? usage = gateway.Usage switch
        {
            GatewayUsage.Always => RdpConstants.GatewayModeDirect,
            GatewayUsage.Detect => RdpConstants.GatewayModeDetect,
            _ => null,
        };
        if (usage is not { } usageMethod || string.IsNullOrWhiteSpace(gateway.Host))
        {
            return null;
        }

        var plan = new RdpGatewayPlan
        {
            Hostname = gateway.Host.Trim(),
            UsageMethod = usageMethod,
            ProfileUsageMethod = RdpConstants.GatewayProfileExplicit,
            CredsSource = RdpConstants.GatewayCredsAny,
            CredSharing = 0,
        };

        switch (gateway.Credentials)
        {
            case GatewayCredentials.Separate:
                var (password, source) = Decrypt(gateway.Password, protector);
                return plan with
                {
                    CredsSource = RdpConstants.GatewayCredsUserPass,
                    UserName = TrimToNull(gateway.UserName),
                    Domain = TrimToNull(gateway.Domain),
                    Password = password is null ? null : new RdpSecret(password),
                    PasswordSource = source,
                };
            case GatewayCredentials.Prompt:
                return plan;
            default:
                // Same as the remote computer. Credential sharing does not cover a ClearTextPassword (GatewayCredSharing
                // remarks), so a stored remote password is passed to the gateway explicitly as well.
                return plan with
                {
                    CredSharing = 1,
                    UserName = remote.Mode == CredentialMode.Direct ? TrimToNull(remote.UserName) : null,
                    Domain = remote.Mode == CredentialMode.Direct ? TrimToNull(remote.Domain) : null,
                    Password = remotePassword is null ? null : new RdpSecret(remotePassword),
                    PasswordSource = remotePasswordSource,
                };
        }
    }

    private static string? TrimToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
