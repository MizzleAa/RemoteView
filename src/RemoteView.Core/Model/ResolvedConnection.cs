namespace RemoteView.Core.Model;

/// <summary>Kind of <see cref="SettingOrigin"/> (handy for XAML triggers).</summary>
public enum SettingOriginKind
{
    Self,
    Folder,
    Defaults,
}

/// <summary>Where a resolved settings group came from: the connection itself, an ancestor folder, or the defaults.</summary>
public abstract record SettingOrigin
{
    private SettingOrigin()
    {
    }

    /// <summary>The connection's own override.</summary>
    public static SettingOrigin Self { get; } = new SelfOrigin();

    /// <summary>The global defaults.</summary>
    public static SettingOrigin Defaults { get; } = new DefaultsOrigin();

    public abstract SettingOriginKind Kind { get; }

    /// <summary>An ancestor folder's override.</summary>
    public static SettingOrigin Folder(Guid id, string name) => new FolderOrigin(id, name);

    public sealed record SelfOrigin : SettingOrigin
    {
        public override SettingOriginKind Kind => SettingOriginKind.Self;
    }

    public sealed record FolderOrigin(Guid Id, string Name) : SettingOrigin
    {
        public override SettingOriginKind Kind => SettingOriginKind.Folder;
    }

    public sealed record DefaultsOrigin : SettingOrigin
    {
        public override SettingOriginKind Kind => SettingOriginKind.Defaults;
    }
}

/// <summary>
/// A connection with every settings group filled in, plus the origin of each group.
/// <see cref="ConnectionId"/> is null for a quick connection. For Google Remote (<see cref="Protocol"/>) the RDP groups
/// are still filled in the usual way, but nothing uses them: the session reads <see cref="GoogleRemote"/>.
/// </summary>
public sealed record ResolvedConnection(
    Guid? ConnectionId,
    string Name,
    string Host,
    int Port,
    CredentialsSettings Credentials,
    DisplaySettings Display,
    ResourceSettings Resources,
    ExperienceSettings Experience,
    SecuritySettings Security,
    GatewaySettings Gateway,
    IReadOnlyDictionary<SettingsGroup, SettingOrigin> Origins)
{
    /// <summary>
    /// The profile the effective credentials came from (M4 D1), or null. When the chosen group used a profile that no
    /// longer exists, this is still its id while <see cref="Credentials"/> is <see cref="CredentialMode.Prompt"/>.
    /// </summary>
    public Guid? CredentialProfileId { get; init; }

    /// <summary>The connection kind (GR-01). It chooses the session factory (D12).</summary>
    public ConnectionProtocol Protocol { get; init; } = ConnectionProtocol.Rdp;

    /// <summary>
    /// The Google Remote settings: never null when <see cref="Protocol"/> is
    /// <see cref="ConnectionProtocol.GoogleRemote"/>, always null for RDP.
    /// </summary>
    public GoogleRemoteSettings? GoogleRemote { get; init; }
}
