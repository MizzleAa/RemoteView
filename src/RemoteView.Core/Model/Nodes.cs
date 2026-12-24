namespace RemoteView.Core.Model;

/// <summary>
/// A tree node. The document stores nodes as a flat list with <see cref="ParentId"/>; the tree is rebuilt on load.
/// Nodes are immutable: change them with <c>with</c> and hand them to <c>ConnectionCatalog.Update</c>.
/// </summary>
public abstract record Node
{
    public required Guid Id { get; init; }

    /// <summary>Parent folder id, or null for a root node.</summary>
    public Guid? ParentId { get; init; }

    public required string Name { get; init; }

    /// <summary>Position among siblings (0-based). Managed by <c>ConnectionCatalog</c>.</summary>
    public int Order { get; init; }
}

/// <summary>A folder. Its overrides are inherited by every node below it.</summary>
public sealed record FolderNode : Node
{
    public SettingsOverrides Settings { get; init; } = SettingsOverrides.Empty;
}

/// <summary>
/// A connection: RDP, or Google Remote (<see cref="Protocol"/>, GR-01, schema 3). The catalog stores a Google Remote
/// connection with <see cref="Host"/> = "", <see cref="Port"/> = <see cref="DefaultPort"/> and empty
/// <see cref="Settings"/> (D2); its only settings are <see cref="GoogleRemote"/>.
/// </summary>
public sealed record ConnectionNode : Node
{
    public const int DefaultPort = 3389;

    /// <summary>The connection kind, chosen when the connection is created. It cannot change (<c>ConnectionCatalog.Update</c>).</summary>
    public ConnectionProtocol Protocol { get; init; } = ConnectionProtocol.Rdp;

    /// <summary>Host name, IPv4 or IPv6 address (without port). Empty for Google Remote.</summary>
    public required string Host { get; init; }

    public int Port { get; init; } = DefaultPort;

    public string? Description { get; init; }

    /// <summary>
    /// Present (and required) only when <see cref="Protocol"/> is <see cref="ConnectionProtocol.GoogleRemote"/>;
    /// null for RDP connections.
    /// </summary>
    public GoogleRemoteSettings? GoogleRemote { get; init; }

    /// <summary>RDP settings overrides. Always empty for Google Remote.</summary>
    public SettingsOverrides Settings { get; init; } = SettingsOverrides.Empty;
}

/// <summary>
/// A reusable account (CM-07). Nodes use it with <see cref="CredentialMode.Profile"/>; changing the profile changes
/// every connection that uses it. Managed by <c>ConnectionCatalog</c> (names are unique, ignoring case).
/// </summary>
public sealed record CredentialProfile
{
    public required Guid Id { get; init; }

    /// <summary>Display name (required, unique ignoring case and surrounding spaces).</summary>
    public required string Name { get; init; }

    public string? UserName { get; init; }

    public string? Domain { get; init; }

    public ProtectedSecret? Password { get; init; }
}

/// <summary>The persisted connection document (<c>connections.json</c>).</summary>
public sealed class ConnectionDocument
{
    /// <summary>
    /// The schema version written by this build. 2 (M4) added <see cref="CredentialMode.Profile"/> and
    /// <see cref="CredentialsSettings.ProfileId"/>; 3 (M7) added <see cref="ConnectionNode.Protocol"/> and
    /// <see cref="ConnectionNode.GoogleRemote"/>. Older files are migrated on load. A build that knows only version 2
    /// opens a version 3 file read-only (newer version).
    /// </summary>
    public const int CurrentSchemaVersion = 3;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public SettingsSet Defaults { get; set; } = SettingsSet.Default;

    public List<CredentialProfile> CredentialProfiles { get; set; } = [];

    public List<Node> Nodes { get; set; } = [];
}
