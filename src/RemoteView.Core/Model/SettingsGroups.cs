namespace RemoteView.Core.Model;

// Settings groups are immutable and inherited as a whole (null in SettingsOverrides = inherit).
// Default values follow mstsc's default behavior (docs/plans/MVP.md §4.1).

/// <summary>Remote credentials.</summary>
public sealed record CredentialsSettings
{
    public static CredentialsSettings Default { get; } = new();

    public CredentialMode Mode { get; init; } = CredentialMode.Prompt;

    public string? UserName { get; init; }

    public string? Domain { get; init; }

    /// <summary>Encrypted password. Decrypt only right before connecting.</summary>
    public ProtectedSecret? Password { get; init; }

    /// <summary>
    /// The <see cref="CredentialProfile"/> to use. Meaningful only when <see cref="Mode"/> is
    /// <see cref="CredentialMode.Profile"/> (then the other fields of this group are ignored).
    /// </summary>
    public Guid? ProfileId { get; init; }
}

/// <summary>Remote display size, color depth and resize behavior.</summary>
public sealed record DisplaySettings
{
    public const int DefaultWidth = 1920;
    public const int DefaultHeight = 1080;

    public static DisplaySettings Default { get; } = new();

    public DisplaySizeMode SizeMode { get; init; } = DisplaySizeMode.FitToPane;

    /// <summary>Fixed width in physical pixels (used when <see cref="SizeMode"/> is Fixed).</summary>
    public int Width { get; init; } = DefaultWidth;

    /// <summary>Fixed height in physical pixels (used when <see cref="SizeMode"/> is Fixed).</summary>
    public int Height { get; init; } = DefaultHeight;

    public ColorDepth ColorDepth { get; init; } = ColorDepth.Bpp32;

    public ResizeMode ResizeMode { get; init; } = ResizeMode.Dynamic;
}

/// <summary>Local resources redirected to the remote session.</summary>
public sealed record ResourceSettings
{
    public static ResourceSettings Default { get; } = new();

    public bool Clipboard { get; init; } = true;

    public DriveRedirection Drives { get; init; } = DriveRedirection.None;

    public bool Printers { get; init; } = true;

    public bool SmartCards { get; init; } = true;

    public bool Ports { get; init; }

    public AudioPlayback Audio { get; init; } = AudioPlayback.Local;

    public bool Microphone { get; init; }

    public KeyboardHook Keyboard { get; init; } = KeyboardHook.FullScreenOnly;
}

/// <summary>Connection experience (performance and reconnection).</summary>
public sealed record ExperienceSettings
{
    public const int DefaultMaxReconnectAttempts = 20;

    public static ExperienceSettings Default { get; } = new();

    public NetworkConnectionType ConnectionType { get; init; } = NetworkConnectionType.AutoDetect;

    public bool BitmapCaching { get; init; } = true;

    public bool AutoReconnect { get; init; } = true;

    public int MaxReconnectAttempts { get; init; } = DefaultMaxReconnectAttempts;
}

/// <summary>Server authentication, NLA and admin session.</summary>
public sealed record SecuritySettings
{
    public static SecuritySettings Default { get; } = new();

    public ServerAuthentication ServerAuth { get; init; } = ServerAuthentication.Warn;

    public bool Nla { get; init; } = true;

    public bool AdminSession { get; init; }
}

/// <summary>RD Gateway (model only in the MVP; UI in M5).</summary>
public sealed record GatewaySettings
{
    public static GatewaySettings Default { get; } = new();

    public GatewayUsage Usage { get; init; } = GatewayUsage.None;

    public string? Host { get; init; }

    public GatewayCredentials Credentials { get; init; } = GatewayCredentials.SameAsRemote;

    public string? UserName { get; init; }

    public string? Domain { get; init; }

    /// <summary>Encrypted gateway password (used when <see cref="Credentials"/> is Separate).</summary>
    public ProtectedSecret? Password { get; init; }
}
