using RemoteView.Core.Model;

namespace RemoteView.Core.Services;

/// <summary>
/// Resolves effective settings. For each group the first non-null value wins:
/// connection → nearest folder → … → root folder → document defaults. The origin of every group is recorded.
/// A credentials group in <see cref="CredentialMode.Profile"/> is expanded with its profile (M4 D1).
/// Pure: no IO, no state.
/// </summary>
public static class InheritanceResolver
{
    /// <summary>Resolves a saved connection of <paramref name="doc"/>, expanding profiles from <c>doc.CredentialProfiles</c>.</summary>
    /// <exception cref="KeyNotFoundException">No node has <paramref name="connectionId"/>.</exception>
    /// <exception cref="ArgumentException">The node is a folder.</exception>
    public static ResolvedConnection Resolve(ConnectionDocument doc, Guid connectionId)
    {
        ArgumentNullException.ThrowIfNull(doc);
        var index = new Dictionary<Guid, Node>(doc.Nodes.Count);
        foreach (var node in doc.Nodes)
        {
            if (node is not null)
            {
                index.TryAdd(node.Id, node);
            }
        }

        if (!index.TryGetValue(connectionId, out var found))
        {
            throw new KeyNotFoundException($"Connection {connectionId} was not found.");
        }

        if (found is not ConnectionNode connection)
        {
            throw new ArgumentException($"Node {connectionId} is not a connection.", nameof(connectionId));
        }

        var profiles = new Dictionary<Guid, CredentialProfile>();
        foreach (var profile in doc.CredentialProfiles ?? [])
        {
            if (profile is not null)
            {
                profiles.TryAdd(profile.Id, profile);
            }
        }

        return Resolve(connection, doc.Defaults, id => index.GetValueOrDefault(id), id => profiles.GetValueOrDefault(id));
    }

    /// <summary>
    /// Resolves <paramref name="connection"/> (saved or a draft) using <paramref name="findNode"/> to walk up its folders.
    /// The walk stops at a missing parent, a non-folder parent or a cycle. A credentials group in
    /// <see cref="CredentialMode.Profile"/> becomes <see cref="CredentialMode.Direct"/> with the profile's user name,
    /// domain and password, or <see cref="CredentialMode.Prompt"/> when <paramref name="findProfile"/> does not find the
    /// profile (no lookup = every profile is missing); <see cref="ResolvedConnection.CredentialProfileId"/> keeps the id.
    /// <see cref="ConnectionNode.Protocol"/> and <see cref="ConnectionNode.GoogleRemote"/> are copied (GR-01); the RDP
    /// groups are resolved for every protocol. A Google Remote draft without settings gets the default settings (device
    /// list, browser window) and an RDP one never carries Google Remote settings.
    /// </summary>
    public static ResolvedConnection Resolve(
        ConnectionNode connection,
        SettingsSet defaults,
        Func<Guid, Node?> findNode,
        Func<Guid, CredentialProfile?>? findProfile = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(findNode);

        var folders = CollectFolders(connection.ParentId, connection.Id, findNode);
        var resolved = ResolveGroups(connection.Settings ?? SettingsOverrides.Empty, folders, defaults, out var origins);
        var (credentials, profileId) = ExpandProfile(resolved.Credentials, findProfile);

        return new ResolvedConnection(
            connection.Id,
            connection.Name,
            connection.Host,
            connection.Port,
            credentials,
            resolved.Display,
            resolved.Resources,
            resolved.Experience,
            resolved.Security,
            resolved.Gateway,
            origins.AsReadOnly())
        {
            CredentialProfileId = profileId,
            Protocol = connection.Protocol,
            GoogleRemote = connection.Protocol == ConnectionProtocol.GoogleRemote ? connection.GoogleRemote ?? new GoogleRemoteSettings() : null,
        };
    }

    /// <summary>
    /// What a node placed directly inside <paramref name="folderId"/> (null = top level) inherits, with origins.
    /// Profiles are not expanded (editor display, import folding). The walk stops at a missing folder, an id that is not
    /// a folder, or a cycle; an unknown <paramref name="folderId"/> therefore yields the defaults.
    /// </summary>
    public static InheritedSettings ResolveInherited(Guid? folderId, SettingsSet defaults, Func<Guid, Node?> findNode)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(findNode);

        var folders = CollectFolders(folderId, selfId: null, findNode);
        var values = ResolveGroups(SettingsOverrides.Empty, folders, defaults, out var origins);
        return new InheritedSettings(values, origins.AsReadOnly());
    }

    /// <summary>Quick connection (CM-06): defaults only, no connection id. Name is the formatted address.</summary>
    public static ResolvedConnection ResolveForQuickConnect(SettingsSet defaults, string host, int port)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new ArgumentException("Host is required.", nameof(host));
        }

        if (!HostAddressParser.IsValidPort(port))
        {
            throw new ArgumentOutOfRangeException(nameof(port), port, "Port must be between 1 and 65535.");
        }

        var trimmed = host.Trim();
        var origins = Enum.GetValues<SettingsGroup>().ToDictionary(group => group, _ => SettingOrigin.Defaults);
        return new ResolvedConnection(
            null,
            HostAddressParser.Format(trimmed, port),
            trimmed,
            port,
            defaults.Credentials,
            defaults.Display,
            defaults.Resources,
            defaults.Experience,
            defaults.Security,
            defaults.Gateway,
            origins.AsReadOnly());
    }

    /// <summary>
    /// Google Remote quick connection (GR-05, D13): <paramref name="name"/> (trimmed; the App picks it from its
    /// resources), no connection id, host "", port 3389, the defaults for the RDP groups (unused) and
    /// <paramref name="settings"/> with its device link normalized (null = the device list).
    /// </summary>
    /// <exception cref="ArgumentException">The name is blank, or the device link is not a device link.</exception>
    public static ResolvedConnection ResolveGoogleRemoteQuickConnect(SettingsSet defaults, string name, GoogleRemoteSettings settings)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        string? deviceUrl = null;
        if (!string.IsNullOrWhiteSpace(settings.DeviceUrl) && !GoogleRemoteLink.TryNormalizeDeviceUrl(settings.DeviceUrl, out deviceUrl))
        {
            throw new ArgumentException("The device link is not a Google Remote device link.", nameof(settings));
        }

        var origins = Enum.GetValues<SettingsGroup>().ToDictionary(group => group, _ => SettingOrigin.Defaults);
        return new ResolvedConnection(
            null,
            name.Trim(),
            string.Empty,
            ConnectionNode.DefaultPort,
            defaults.Credentials,
            defaults.Display,
            defaults.Resources,
            defaults.Experience,
            defaults.Security,
            defaults.Gateway,
            origins.AsReadOnly())
        {
            Protocol = ConnectionProtocol.GoogleRemote,
            GoogleRemote = settings with { DeviceUrl = deviceUrl },
        };
    }

    /// <summary>
    /// D1: a profile group becomes Direct with the profile's values (or Prompt when the profile is missing).
    /// Other modes pass through unchanged and have no profile id.
    /// </summary>
    private static (CredentialsSettings Credentials, Guid? ProfileId) ExpandProfile(
        CredentialsSettings credentials,
        Func<Guid, CredentialProfile?>? findProfile)
    {
        if (credentials.Mode != CredentialMode.Profile)
        {
            return (credentials, null);
        }

        var profileId = credentials.ProfileId;
        var profile = profileId is Guid id && findProfile is not null ? findProfile(id) : null;
        if (profile is null)
        {
            // Deleted profile or a damaged file: Windows asks for the credentials.
            return (new CredentialsSettings { Mode = CredentialMode.Prompt }, profileId);
        }

        return (
            new CredentialsSettings
            {
                Mode = CredentialMode.Direct,
                UserName = profile.UserName,
                Domain = profile.Domain,
                Password = profile.Password,
            },
            profile.Id);
    }

    /// <summary>Folders from <paramref name="startId"/> upwards (nearest first), stopping at a missing or non-folder node or a cycle.</summary>
    private static List<FolderNode> CollectFolders(Guid? startId, Guid? selfId, Func<Guid, Node?> findNode)
    {
        var folders = new List<FolderNode>();
        var visited = new HashSet<Guid>();
        if (selfId is Guid self)
        {
            visited.Add(self);
        }

        var parentId = startId;
        while (parentId is Guid id && visited.Add(id) && findNode(id) is FolderNode folder)
        {
            folders.Add(folder);
            parentId = folder.ParentId;
        }

        return folders;
    }

    private static SettingsSet ResolveGroups(
        SettingsOverrides own,
        List<FolderNode> folders,
        SettingsSet defaults,
        out Dictionary<SettingsGroup, SettingOrigin> origins)
    {
        origins = new Dictionary<SettingsGroup, SettingOrigin>(6);
        return new SettingsSet
        {
            Credentials = Pick(SettingsGroup.Credentials, own.Credentials, folders, static s => s.Credentials, defaults.Credentials, origins),
            Display = Pick(SettingsGroup.Display, own.Display, folders, static s => s.Display, defaults.Display, origins),
            Resources = Pick(SettingsGroup.Resources, own.Resources, folders, static s => s.Resources, defaults.Resources, origins),
            Experience = Pick(SettingsGroup.Experience, own.Experience, folders, static s => s.Experience, defaults.Experience, origins),
            Security = Pick(SettingsGroup.Security, own.Security, folders, static s => s.Security, defaults.Security, origins),
            Gateway = Pick(SettingsGroup.Gateway, own.Gateway, folders, static s => s.Gateway, defaults.Gateway, origins),
        };
    }

    private static T Pick<T>(
        SettingsGroup group,
        T? own,
        List<FolderNode> folders,
        Func<SettingsOverrides, T?> select,
        T defaults,
        Dictionary<SettingsGroup, SettingOrigin> origins)
        where T : class
    {
        if (own is not null)
        {
            origins[group] = SettingOrigin.Self;
            return own;
        }

        foreach (var folder in folders)
        {
            var value = select(folder.Settings ?? SettingsOverrides.Empty);
            if (value is not null)
            {
                origins[group] = SettingOrigin.Folder(folder.Id, folder.Name);
                return value;
            }
        }

        origins[group] = SettingOrigin.Defaults;
        return defaults;
    }
}
