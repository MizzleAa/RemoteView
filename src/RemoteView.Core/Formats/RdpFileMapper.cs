using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Core.Formats;

/// <summary>
/// The result of reading one .rdp file: the connection (null when it was skipped) and its issues.
/// The connection has a new id, no parent and only the groups that differ from what it inherits.
/// </summary>
public sealed record RdpFileImport(ConnectionNode? Connection, IReadOnlyList<ImportIssue> Issues);

/// <summary>
/// Maps .rdp keys to the model and back (CM-10, docs/plans/M4.md §4.7). Import: a missing key means mstsc's default
/// behavior (= the RemoteView default); each group equal to the inherited value is left null (D5b). Export writes every
/// key of the table explicitly and never a password key. Pure: no IO.
/// </summary>
public static class RdpFileMapper
{
    private const string FullAddress = "full address";
    private const string AlternateFullAddress = "alternate full address";
    private const string ServerPort = "server port";
    private const string UserName = "username";
    private const string Domain = "domain";
    private const string PromptForCredentials = "prompt for credentials";
    private const string ScreenModeId = "screen mode id";
    private const string DesktopWidth = "desktopwidth";
    private const string DesktopHeight = "desktopheight";
    private const string SessionBpp = "session bpp";
    private const string DynamicResolution = "dynamic resolution";
    private const string SmartSizing = "smart sizing";
    private const string RedirectClipboard = "redirectclipboard";
    private const string DrivesToRedirect = "drivestoredirect";
    private const string RedirectDrives = "redirectdrives";
    private const string RedirectPrinters = "redirectprinters";
    private const string RedirectSmartCards = "redirectsmartcards";
    private const string RedirectComPorts = "redirectcomports";
    private const string AudioMode = "audiomode";
    private const string AudioCaptureMode = "audiocapturemode";
    private const string KeyboardHookKey = "keyboardhook";
    private const string ConnectionType = "connection type";
    private const string NetworkAutoDetect = "networkautodetect";
    private const string BandwidthAutoDetect = "bandwidthautodetect";
    private const string BitmapCachePersist = "bitmapcachepersistenable";
    private const string AutoReconnectionEnabled = "autoreconnection enabled";
    private const string AutoReconnectMaxRetries = "autoreconnect max retries";
    private const string AuthenticationLevel = "authentication level";
    private const string EnableCredSsp = "enablecredsspsupport";
    private const string AdministrativeSession = "administrative session";
    private const string GatewayHostname = "gatewayhostname";
    private const string GatewayUsageMethod = "gatewayusagemethod";
    private const string GatewayProfileUsageMethod = "gatewayprofileusagemethod";
    private const string GatewayCredentialsSource = "gatewaycredentialssource";
    private const string PromptCredentialOnce = "promptcredentialonce";

    /// <summary>mstsc screen mode: 1 = window, 2 = full screen (mstsc's default when the key is missing).</summary>
    private const int ScreenModeWindow = 1;
    private const int ScreenModeFullScreen = 2;
    private const string AllDrives = "*";
    private const int MaxReconnectAttempts = 200;

    /// <summary>"Allow me to select later" (TSC_PROXY_CREDS_MODE_ANY), as the Rdp mapper sets it.</summary>
    private const int GatewayCredentialsAny = 4;

    /// <summary>Gateway profile usage: explicit settings (TSC_PROXY_PROFILE_MODE_EXPLICIT).</summary>
    private const int GatewayProfileExplicit = 1;

    /// <summary>Gateway usage "use default gateway settings" (TSC_PROXY_MODE_DEFAULT), which RemoteView does not have.</summary>
    private const int GatewayUsageDefault = 3;

    private static readonly string[] WarningOnlyKeys = ["alternate shell", "shell working directory", "loadbalanceinfo"];

    /// <summary>
    /// Reads a connection from <paramref name="file"/>. <paramref name="name"/> becomes the connection name (the host
    /// when blank) and the <see cref="ImportIssue.Path"/> of every issue. <paramref name="inherited"/> is what the
    /// connection will inherit where it is added; equal groups are not stored. Passwords are never read.
    /// </summary>
    public static RdpFileImport FromRdp(RdpFile file, string name, InheritedSettings inherited)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(inherited);
        var path = name?.Trim() ?? string.Empty;
        var issues = new List<ImportIssue>();

        var address = Trimmed(file.GetString(FullAddress)) ?? Trimmed(file.GetString(AlternateFullAddress));
        if (address is null)
        {
            issues.Add(Skipped(ImportIssueKind.MissingHost, path));
            return new RdpFileImport(null, issues);
        }

        if (!HostAddressParser.TryParse(address, out var parsed))
        {
            issues.Add(Skipped(ImportIssueKind.InvalidHost, path));
            return new RdpFileImport(null, issues);
        }

        var port = parsed.Port;
        if (!HasExplicitPort(address) && file.GetInt(ServerPort) is int serverPort)
        {
            if (HostAddressParser.IsValidPort(serverPort))
            {
                port = serverPort;
            }
            else
            {
                issues.Add(Warning(ImportIssueKind.PortReset, path));
            }
        }

        var values = inherited.Values;
        var settings = new SettingsOverrides
        {
            Credentials = Fold(ReadCredentials(file, issues, path), values.Credentials),
            Display = Fold(ReadDisplay(file, values.Display, issues, path), values.Display),
            Resources = Fold(ReadResources(file, issues, path), values.Resources),
            Experience = Fold(ReadExperience(file), values.Experience),
            Security = Fold(ReadSecurity(file), values.Security),
            Gateway = Fold(ReadGateway(file, values.Gateway, issues, path), values.Gateway),
        };

        foreach (var key in WarningOnlyKeys)
        {
            if (Trimmed(file.GetString(key)) is not null)
            {
                issues.Add(Warning(ImportIssueKind.OptionNotSupported, path, key));
            }
        }

        var connection = new ConnectionNode
        {
            Id = Guid.NewGuid(),
            Name = path.Length > 0 ? path : HostAddressParser.Format(parsed.Host, port),
            Host = parsed.Host,
            Port = port,
            Settings = settings,
        };
        return new RdpFileImport(connection, issues);
    }

    /// <summary>
    /// Writes every key of the table explicitly (mstsc defaults differ for <c>screen mode id</c> and
    /// <c>authentication level</c>). No password key is ever written, not even for a stored password.
    /// Only RDP connections have an .rdp form (the App leaves Google Remote connections out first, GR-01).
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="connection"/> is not an RDP connection.</exception>
    public static RdpFile ToRdp(ResolvedConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.Protocol != ConnectionProtocol.Rdp)
        {
            throw new ArgumentException("Only RDP connections can be written to an .rdp file.", nameof(connection));
        }

        var file = new RdpFile();

        file.Set(FullAddress, FormatAddress(Clean(connection.Host) ?? string.Empty, connection.Port));

        var credentials = connection.Credentials;
        if (Clean(credentials.UserName) is { } user)
        {
            file.Set(UserName, user);
        }

        if (Clean(credentials.Domain) is { } domain)
        {
            file.Set(Domain, domain);
        }

        file.Set(PromptForCredentials, credentials.Mode == CredentialMode.Prompt ? 1 : 0);

        var display = connection.Display;
        file.Set(ScreenModeId, ScreenModeWindow);
        file.Set(DesktopWidth, Math.Clamp(display.Width, ConnectionValidator.MinResolution, ConnectionValidator.MaxResolution));
        file.Set(DesktopHeight, Math.Clamp(display.Height, ConnectionValidator.MinResolution, ConnectionValidator.MaxResolution));
        file.Set(SessionBpp, Enum.IsDefined(display.ColorDepth) ? (int)display.ColorDepth : (int)ColorDepth.Bpp32);
        file.Set(DynamicResolution, Bit(display.SizeMode == DisplaySizeMode.FitToPane && display.ResizeMode == ResizeMode.Dynamic));
        file.Set(SmartSizing, Bit(display.ResizeMode == ResizeMode.SmartSizing));

        var resources = connection.Resources;
        file.Set(RedirectClipboard, Bit(resources.Clipboard));
        file.Set(DrivesToRedirect, resources.Drives == DriveRedirection.All ? AllDrives : string.Empty);
        file.Set(RedirectPrinters, Bit(resources.Printers));
        file.Set(RedirectSmartCards, Bit(resources.SmartCards));
        file.Set(RedirectComPorts, Bit(resources.Ports));
        file.Set(AudioMode, Enum.IsDefined(resources.Audio) ? (int)resources.Audio : (int)AudioPlayback.Local);
        file.Set(AudioCaptureMode, Bit(resources.Microphone));
        file.Set(KeyboardHookKey, Enum.IsDefined(resources.Keyboard) ? (int)resources.Keyboard : (int)KeyboardHook.FullScreenOnly);

        var experience = connection.Experience;
        var autoDetect = experience.ConnectionType is not (>= NetworkConnectionType.Modem and <= NetworkConnectionType.Lan);
        file.Set(ConnectionType, autoDetect ? (int)NetworkConnectionType.AutoDetect : (int)experience.ConnectionType);
        file.Set(NetworkAutoDetect, Bit(autoDetect));
        file.Set(BandwidthAutoDetect, Bit(autoDetect));
        file.Set(BitmapCachePersist, Bit(experience.BitmapCaching));
        file.Set(AutoReconnectionEnabled, Bit(experience.AutoReconnect));
        file.Set(AutoReconnectMaxRetries, Math.Clamp(experience.MaxReconnectAttempts, 0, MaxReconnectAttempts));

        var security = connection.Security;
        file.Set(AuthenticationLevel, security.ServerAuth switch
        {
            ServerAuthentication.Connect => 0,
            ServerAuthentication.DoNotConnect => 1,
            _ => 2,
        });
        file.Set(EnableCredSsp, Bit(security.Nla));
        file.Set(AdministrativeSession, Bit(security.AdminSession));

        var gateway = connection.Gateway;
        if (gateway.Usage is (GatewayUsage.Always or GatewayUsage.Detect) && Clean(gateway.Host) is { } gatewayHost)
        {
            file.Set(GatewayHostname, gatewayHost);
            file.Set(GatewayUsageMethod, gateway.Usage == GatewayUsage.Always ? 1 : 2);
            file.Set(GatewayProfileUsageMethod, GatewayProfileExplicit);
            file.Set(GatewayCredentialsSource, GatewayCredentialsAny);
            file.Set(PromptCredentialOnce, Bit(gateway.Credentials == GatewayCredentials.SameAsRemote));
        }
        else
        {
            file.Set(GatewayUsageMethod, 0);
            file.Set(GatewayProfileUsageMethod, GatewayProfileExplicit);
        }

        return file;
    }

    private static CredentialsSettings ReadCredentials(RdpFile file, List<ImportIssue> issues, string path)
    {
        // mstsc keeps the password elsewhere (password 51 is DPAPI data of the PC that saved it): never read, only warn.
        if (file.Entries.Any(entry => entry.Key.Contains("password", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(entry.Value)))
        {
            issues.Add(Warning(ImportIssueKind.PasswordNotImported, path));
        }

        return new CredentialsSettings
        {
            Mode = Flag(file, PromptForCredentials, fallback: false) ? CredentialMode.Prompt : CredentialMode.Direct,
            UserName = Trimmed(file.GetString(UserName)),
            Domain = Trimmed(file.GetString(Domain)),
        };
    }

    private static DisplaySettings ReadDisplay(RdpFile file, DisplaySettings inherited, List<ImportIssue> issues, string path)
    {
        if (file.GetInt(ScreenModeId) == ScreenModeFullScreen)
        {
            issues.Add(Warning(ImportIssueKind.FullScreenStartIgnored, path));
        }

        var (sizeMode, resize) = Flag(file, SmartSizing, fallback: false)
            ? (DisplaySizeMode.Fixed, ResizeMode.SmartSizing)
            : file.GetInt(DynamicResolution) == 0
                ? (DisplaySizeMode.Fixed, ResizeMode.None)
                : (DisplaySizeMode.FitToPane, ResizeMode.Dynamic);

        // The size matters only for a fixed size; otherwise it follows the inherited group (folding).
        var (width, height) = (inherited.Width, inherited.Height);
        if (sizeMode == DisplaySizeMode.Fixed)
        {
            if (file.GetInt(DesktopWidth) is int w && file.GetInt(DesktopHeight) is int h)
            {
                width = Math.Clamp(w, ConnectionValidator.MinResolution, ConnectionValidator.MaxResolution);
                height = Math.Clamp(h, ConnectionValidator.MinResolution, ConnectionValidator.MaxResolution);
                if (width != w || height != h)
                {
                    issues.Add(Warning(ImportIssueKind.SizeAdjusted, path));
                }
            }
            else
            {
                sizeMode = DisplaySizeMode.FitToPane;
            }
        }

        var colorDepth = DisplaySettings.Default.ColorDepth;
        if (file.GetInt(SessionBpp) is int bpp)
        {
            if (Enum.IsDefined((ColorDepth)bpp))
            {
                colorDepth = (ColorDepth)bpp;
            }
            else
            {
                issues.Add(Warning(ImportIssueKind.ColorDepthAdjusted, path));
            }
        }

        return new DisplaySettings { SizeMode = sizeMode, Width = width, Height = height, ColorDepth = colorDepth, ResizeMode = resize };
    }

    private static ResourceSettings ReadResources(RdpFile file, List<ImportIssue> issues, string path)
    {
        var defaults = ResourceSettings.Default;
        return new ResourceSettings
        {
            Clipboard = Flag(file, RedirectClipboard, defaults.Clipboard),
            Drives = ReadDrives(file, issues, path),
            Printers = Flag(file, RedirectPrinters, defaults.Printers),
            SmartCards = Flag(file, RedirectSmartCards, defaults.SmartCards),
            Ports = Flag(file, RedirectComPorts, defaults.Ports),
            Audio = file.GetInt(AudioMode) switch
            {
                0 => AudioPlayback.Local,
                1 => AudioPlayback.Remote,
                2 => AudioPlayback.None,
                _ => defaults.Audio,
            },
            Microphone = Flag(file, AudioCaptureMode, defaults.Microphone),
            Keyboard = ReadKeyboard(file, issues, path),
        };
    }

    private static DriveRedirection ReadDrives(RdpFile file, List<ImportIssue> issues, string path)
    {
        var value = file.GetString(DrivesToRedirect);
        if (value is null)
        {
            return Flag(file, RedirectDrives, fallback: false) ? DriveRedirection.All : ResourceSettings.Default.Drives;
        }

        var tokens = value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return DriveRedirection.None;
        }

        if (tokens.Contains(AllDrives))
        {
            return DriveRedirection.All;
        }

        // Single drives and "DynamicDrives" need drive selection (M5).
        issues.Add(Warning(ImportIssueKind.DriveSelectionNotSupported, path));
        return DriveRedirection.None;
    }

    private static KeyboardHook ReadKeyboard(RdpFile file, List<ImportIssue> issues, string path)
    {
        switch (file.GetInt(KeyboardHookKey))
        {
            case 0:
                return KeyboardHook.Local;
            case 1:
                return KeyboardHook.Remote;
            case 2:
                return KeyboardHook.FullScreenOnly;
            case 3:
                // 3 applies to RemoteApp only.
                issues.Add(Warning(ImportIssueKind.OptionNotSupported, path, KeyboardHookKey));
                return KeyboardHook.FullScreenOnly;
            default:
                return ResourceSettings.Default.Keyboard;
        }
    }

    private static ExperienceSettings ReadExperience(RdpFile file)
    {
        var defaults = ExperienceSettings.Default;
        var type = Flag(file, NetworkAutoDetect, fallback: false)
            ? NetworkConnectionType.AutoDetect
            : file.GetInt(ConnectionType) is int value && Enum.IsDefined((NetworkConnectionType)value)
                ? (NetworkConnectionType)value
                : defaults.ConnectionType;
        return new ExperienceSettings
        {
            ConnectionType = type,
            BitmapCaching = Flag(file, BitmapCachePersist, defaults.BitmapCaching),
            AutoReconnect = Flag(file, AutoReconnectionEnabled, defaults.AutoReconnect),
            MaxReconnectAttempts = file.GetInt(AutoReconnectMaxRetries) is int retries
                ? Math.Clamp(retries, 0, MaxReconnectAttempts)
                : defaults.MaxReconnectAttempts,
        };
    }

    private static SecuritySettings ReadSecurity(RdpFile file)
    {
        var defaults = SecuritySettings.Default;
        return new SecuritySettings
        {
            ServerAuth = file.GetInt(AuthenticationLevel) switch
            {
                0 => ServerAuthentication.Connect,
                1 => ServerAuthentication.DoNotConnect,
                _ => ServerAuthentication.Warn,
            },
            Nla = Flag(file, EnableCredSsp, defaults.Nla),
            AdminSession = Flag(file, AdministrativeSession, defaults.AdminSession),
        };
    }

    private static GatewaySettings ReadGateway(RdpFile file, GatewaySettings inherited, List<ImportIssue> issues, string path)
    {
        var method = file.GetInt(GatewayUsageMethod);
        if (method == GatewayUsageDefault)
        {
            issues.Add(Warning(ImportIssueKind.OptionNotSupported, path, GatewayUsageMethod));
        }

        var usage = method switch
        {
            1 => GatewayUsage.Always,
            2 => GatewayUsage.Detect,
            _ => GatewayUsage.None,
        };
        var host = Trimmed(file.GetString(GatewayHostname));
        if (usage == GatewayUsage.None || host is null)
        {
            // No gateway (the Rdp mapper ignores a gateway without a host too): the rest does not matter.
            return inherited.Usage == GatewayUsage.None ? inherited : GatewaySettings.Default;
        }

        return new GatewaySettings
        {
            Usage = usage,
            Host = host,
            Credentials = Flag(file, PromptCredentialOnce, fallback: true) ? GatewayCredentials.SameAsRemote : GatewayCredentials.Prompt,
        };
    }

    /// <summary>D5b: a group equal to what the node inherits is not stored.</summary>
    private static T? Fold<T>(T value, T inherited)
        where T : class, IEquatable<T> =>
        value.Equals(inherited) ? null : value;

    /// <summary>A 0/1 key: 0 is false, any other number true, missing (or not a number) is <paramref name="fallback"/>.</summary>
    private static bool Flag(RdpFile file, string key, bool fallback) => file.GetInt(key) is int value ? value != 0 : fallback;

    private static int Bit(bool value) => value ? 1 : 0;

    /// <summary>True when the address carries a port: <c>host:port</c> or <c>[v6]:port</c> (a bare IPv6 address has none).</summary>
    private static bool HasExplicitPort(string address)
    {
        if (address.StartsWith('['))
        {
            return address.Contains("]:", StringComparison.Ordinal);
        }

        var first = address.IndexOf(':', StringComparison.Ordinal);
        return first >= 0 && first == address.LastIndexOf(':');
    }

    /// <summary>
    /// <c>host</c>, <c>host:port</c> (port omitted when 3389), and IPv6 always in brackets (<c>[v6]</c>, <c>[v6]:port</c>)
    /// so no reader can take the last group of the address for a port.
    /// </summary>
    private static string FormatAddress(string host, int port)
    {
        var formatted = HostAddressParser.Format(host, port);
        return host.Contains(':', StringComparison.Ordinal) && port == ConnectionNode.DefaultPort ? $"[{host}]" : formatted;
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>A string value for the file: line breaks become spaces (they would end the line), blank is null.</summary>
    private static string? Clean(string? value) => Trimmed(value?.Replace('\r', ' ').Replace('\n', ' '));

    private static ImportIssue Skipped(ImportIssueKind kind, string path) => new(ImportIssueSeverity.Skipped, kind, path);

    private static ImportIssue Warning(ImportIssueKind kind, string path, string? detail = null) =>
        new(ImportIssueSeverity.Warning, kind, path, detail);
}
