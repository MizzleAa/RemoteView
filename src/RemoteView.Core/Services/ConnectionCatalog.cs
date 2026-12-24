using RemoteView.Core.Abstractions;
using RemoteView.Core.Import;
using RemoteView.Core.Model;

namespace RemoteView.Core.Services;

public enum CatalogChangeKind
{
    /// <summary>The whole catalog was (re)loaded.</summary>
    Reset,

    /// <summary>Nodes were added (a connection, a folder, a duplicate, or a whole import).</summary>
    Added,
    Updated,

    /// <summary>Nodes were deleted (a folder together with its subtree).</summary>
    Removed,

    /// <summary>A node changed parent or position; sibling orders may have changed too.</summary>
    Moved,
    DefaultsChanged,

    /// <summary>
    /// A credential profile was added, changed or deleted. Connections using it may resolve differently.
    /// After a delete, <see cref="CatalogChangedEventArgs.NodeIds"/> lists the nodes switched to "ask" (otherwise empty).
    /// </summary>
    ProfilesChanged,
}

public sealed class CatalogChangedEventArgs(CatalogChangeKind kind, IReadOnlyList<Guid> nodeIds) : EventArgs
{
    public CatalogChangeKind Kind { get; } = kind;

    /// <summary>Affected node ids (empty for Reset and DefaultsChanged).</summary>
    public IReadOnlyList<Guid> NodeIds { get; } = nodeIds;
}

/// <summary>
/// What <see cref="ConnectionCatalog.Load"/> dropped while repairing the stored document (GR review m2), so the App can
/// log it. The other repairs keep every node and every value this schema uses (new ids, root placement, renumbering;
/// the fields of the other protocol are cleared, D2) and are not listed.
/// </summary>
/// <param name="DroppedDeviceLinkIds">
/// The Google Remote connections, in tree order, whose stored device link was no device link
/// (<see cref="GoogleRemoteLink.TryNormalizeDeviceUrl"/>) and was dropped: they open the device list now, and the next
/// save removes the text from the file. A blank link is no link and is not listed. An id that <c>Load</c> replaced
/// (empty or duplicate) is listed with its new value. Ids only: the App logs them, never the link.
/// </param>
public sealed record CatalogLoadResult(IReadOnlyList<Guid> DroppedDeviceLinkIds)
{
    /// <summary>How many device links were dropped (<see cref="DroppedDeviceLinkIds"/>); 0 when nothing was.</summary>
    public int DroppedDeviceLinkCount => DroppedDeviceLinkIds.Count;
}

/// <summary>
/// In-memory connection tree with change notifications. Persistence is delegated to <see cref="IConnectionStore"/>.
/// Not thread-safe: call it from the UI thread. <see cref="SaveAsync"/> snapshots synchronously, then writes in the background.
/// </summary>
public sealed class ConnectionCatalog
{
    private static readonly Guid RootKey = Guid.Empty;

    private readonly IConnectionStore _store;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private Dictionary<Guid, Node> _nodes = [];
    private Dictionary<Guid, List<Guid>> _children = new() { [RootKey] = [] };
    private List<CredentialProfile> _profiles = [];
    private SettingsSet _defaults = SettingsSet.Default;
    private ConnectionNode[]? _connectionsInTreeOrder;
    private long _snapshotSequence;
    private long _writtenSequence;

    public ConnectionCatalog(IConnectionStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Raised synchronously after every change.</summary>
    public event EventHandler<CatalogChangedEventArgs>? Changed;

    /// <summary>Global defaults (the last step of inheritance). Setting a different value raises <see cref="Changed"/>.</summary>
    public SettingsSet Defaults
    {
        get => _defaults;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            if (value.Equals(_defaults))
            {
                return;
            }

            _defaults = value;
            Raise(CatalogChangeKind.DefaultsChanged, []);
        }
    }

    /// <summary>Credential profiles in the order they were added. Every change replaces the list instance.</summary>
    public IReadOnlyList<CredentialProfile> CredentialProfiles => _profiles;

    /// <summary>Number of nodes (folders and connections).</summary>
    public int Count => _nodes.Count;

    /// <summary>
    /// Loads from the store and replaces the current content. Inconsistent data is repaired without losing nodes:
    /// empty/duplicate ids get new ids, nodes whose parent is missing (or not a folder, or part of a cycle) become root nodes,
    /// and sibling orders are renumbered 0..n-1. Profiles with an empty or duplicate id get a new id (references keep
    /// pointing at the first one). References to missing profiles are kept; they resolve to "ask".
    /// Connections get the fields of their protocol (D2): Google Remote ones host "", port 3389, no RDP overrides and
    /// settings (the defaults when missing) whose device link is normalized, or dropped when it is not a device link
    /// (it opens the device list; only checked links ever reach a browser); RDP ones no Google Remote settings.
    /// Returns the connections whose device link was dropped (<see cref="CatalogLoadResult"/>): the next save removes
    /// that text from the file, so the App logs a warning.
    /// On failure the current content is kept and the exception propagates.
    /// </summary>
    public CatalogLoadResult Load()
    {
        var document = _store.Load() ?? throw new InvalidOperationException("The connection store returned no document.");
        var (nodes, children) = BuildIndex(document.Nodes ?? []);
        var dropped = NormalizeProtocols(nodes);
        var profiles = RepairProfiles(document.CredentialProfiles ?? []);
        _nodes = nodes;
        _children = children;
        _profiles = profiles;
        _defaults = document.Defaults ?? SettingsSet.Default;
        Invalidate();
        var result = new CatalogLoadResult(dropped.Count == 0 ? [] : [.. FlattenTree().Select(node => node.Id).Where(dropped.Contains)]);
        Raise(CatalogChangeKind.Reset, []);
        return result;
    }

    /// <summary>
    /// Snapshots the catalog on the calling thread, then saves it on a worker thread.
    /// Saves are serialized; an older snapshot never overwrites a newer one.
    /// </summary>
    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        var snapshot = CreateSnapshot();
        var sequence = ++_snapshotSequence;
        await _saveGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (sequence < _writtenSequence)
            {
                return;
            }

            await Task.Run(() => _store.Save(snapshot), cancellationToken).ConfigureAwait(false);
            _writtenSequence = sequence;
        }
        finally
        {
            _saveGate.Release();
        }
    }

    /// <summary>A detached copy of the current content (nodes in tree order).</summary>
    public ConnectionDocument CreateSnapshot() => new()
    {
        SchemaVersion = ConnectionDocument.CurrentSchemaVersion,
        Defaults = _defaults,
        CredentialProfiles = [.. _profiles],
        Nodes = FlattenTree(),
    };

    /// <summary>Children of a folder (or of the root when <paramref name="parentId"/> is null), in order.</summary>
    public IReadOnlyList<Node> GetChildren(Guid? parentId) =>
        _children.TryGetValue(parentId ?? RootKey, out var ids) ? ids.Select(id => _nodes[id]).ToArray() : [];

    public Node? Find(Guid id) => _nodes.GetValueOrDefault(id);

    /// <summary>Ancestor folders from the root down to the immediate parent.</summary>
    public IReadOnlyList<FolderNode> GetAncestors(Guid id)
    {
        var result = new List<FolderNode>();
        if (!_nodes.TryGetValue(id, out var node))
        {
            return result;
        }

        var parentId = node.ParentId;
        while (parentId is Guid p && result.Count < _nodes.Count && _nodes.TryGetValue(p, out var parent) && parent is FolderNode folder)
        {
            result.Add(folder);
            parentId = folder.ParentId;
        }

        result.Reverse();
        return result;
    }

    /// <summary>Number of nodes below <paramref name="id"/> (for the "delete folder" confirmation). 0 when unknown.</summary>
    public int CountDescendants(Guid id) => _nodes.ContainsKey(id) ? CollectSubtree(id).Count - 1 : 0;

    /// <summary>Adds a folder at the end of <paramref name="parentId"/>'s children.</summary>
    /// <exception cref="ArgumentException">The name is blank, or the parent is missing or not a folder.</exception>
    public FolderNode AddFolder(string name, Guid? parentId)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Folder name is required.", nameof(name));
        }

        var siblings = GetSiblingList(parentId, nameof(parentId));
        var folder = new FolderNode { Id = Guid.NewGuid(), ParentId = parentId, Name = name.Trim(), Order = siblings.Count };
        Insert(folder, siblings);
        Raise(CatalogChangeKind.Added, [folder.Id]);
        return folder;
    }

    /// <summary>
    /// Adds <paramref name="connection"/> at the end of its parent's children and returns the stored instance
    /// (name and host trimmed, <see cref="Node.Order"/> assigned). A Google Remote connection is stored with host "",
    /// port 3389, no RDP overrides and its device link normalized (D2); an RDP one without Google Remote settings.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Empty or duplicate id, an unknown protocol, validation errors, a missing credential profile, or an invalid parent.
    /// </exception>
    public ConnectionNode AddConnection(ConnectionNode connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.Id == Guid.Empty)
        {
            throw new ArgumentException("Connection id must not be empty.", nameof(connection));
        }

        if (_nodes.ContainsKey(connection.Id))
        {
            throw new ArgumentException($"A node with id {connection.Id} already exists.", nameof(connection));
        }

        ThrowIfUnknownProtocol(connection, nameof(connection));
        ThrowIfInvalid(connection, nameof(connection));
        var normalized = (ConnectionNode)Normalize(connection);
        ThrowIfUnknownProfile(normalized, existing: null, nameof(connection));
        var siblings = GetSiblingList(connection.ParentId, nameof(connection));
        var stored = normalized with { Order = siblings.Count };
        Insert(stored, siblings);
        Raise(CatalogChangeKind.Added, [stored.Id]);
        return stored;
    }

    /// <summary>
    /// Replaces the node with the same id and returns the stored instance. <see cref="Node.Order"/> is ignored
    /// (use <see cref="Move"/>); a different <see cref="Node.ParentId"/> moves the node to the end of the new parent.
    /// </summary>
    /// <exception cref="KeyNotFoundException">The node does not exist.</exception>
    /// <exception cref="ArgumentException">
    /// The node type or the connection protocol changed (GR-01: a new connection is needed for another protocol),
    /// validation failed, the new parent is invalid, or the node newly refers to a missing credential profile (an
    /// unchanged reference that was already missing is kept).
    /// </exception>
    public Node Update(Node node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (!_nodes.TryGetValue(node.Id, out var existing))
        {
            throw new KeyNotFoundException($"Node {node.Id} was not found.");
        }

        if (existing.GetType() != node.GetType())
        {
            throw new ArgumentException("The node type cannot change.", nameof(node));
        }

        if (existing is ConnectionNode before && node is ConnectionNode after && before.Protocol != after.Protocol)
        {
            throw new ArgumentException("The connection protocol cannot change.", nameof(node));
        }

        ThrowIfInvalid(node, nameof(node));
        var normalized = Normalize(node);
        ThrowIfUnknownProfile(normalized, existing, nameof(node));
        if (normalized.ParentId == existing.ParentId)
        {
            _nodes[node.Id] = normalized with { Order = existing.Order };
        }
        else
        {
            var target = GetSiblingList(normalized.ParentId, nameof(node));
            ThrowIfMovingIntoOwnSubtree(existing, normalized.ParentId, nameof(node));
            var source = _children[existing.ParentId ?? RootKey];
            source.Remove(node.Id);
            target.Add(node.Id);
            _nodes[node.Id] = normalized with { Order = target.Count - 1 };
            Renumber(existing.ParentId, source);
        }

        Invalidate();
        Raise(CatalogChangeKind.Updated, [node.Id]);
        return _nodes[node.Id];
    }

    /// <summary>Deletes a node; a folder is deleted with everything below it. Returns the number of deleted nodes (0 when unknown).</summary>
    public int Delete(Guid id)
    {
        if (!_nodes.TryGetValue(id, out var node))
        {
            return 0;
        }

        var removed = CollectSubtree(id);
        var siblings = _children[node.ParentId ?? RootKey];
        siblings.Remove(id);
        foreach (var removedId in removed)
        {
            _nodes.Remove(removedId);
            _children.Remove(removedId);
        }

        Renumber(node.ParentId, siblings);
        Invalidate();
        Raise(CatalogChangeKind.Removed, removed);
        return removed.Count;
    }

    /// <summary>
    /// Moves a node under <paramref name="newParent"/> (null = root) at <paramref name="index"/>, counted after the node
    /// was taken out of its current place. The index is clamped to the valid range.
    /// </summary>
    /// <exception cref="KeyNotFoundException">The node does not exist.</exception>
    /// <exception cref="ArgumentException">The parent is missing, not a folder, or inside the moved folder.</exception>
    public void Move(Guid id, Guid? newParent, int index)
    {
        if (!_nodes.TryGetValue(id, out var node))
        {
            throw new KeyNotFoundException($"Node {id} was not found.");
        }

        var target = GetSiblingList(newParent, nameof(newParent));
        ThrowIfMovingIntoOwnSubtree(node, newParent, nameof(newParent));
        var source = _children[node.ParentId ?? RootKey];
        source.Remove(id);
        target.Insert(Math.Clamp(index, 0, target.Count), id);
        Renumber(node.ParentId, source);
        if (!ReferenceEquals(source, target))
        {
            Renumber(newParent, target);
        }

        Invalidate();
        Raise(CatalogChangeKind.Moved, [id]);
    }

    /// <summary>
    /// Connections whose name, host or description contains every whitespace-separated term (case-insensitive),
    /// in tree order. A blank query returns every connection.
    /// </summary>
    public IReadOnlyList<ConnectionNode> Search(string query)
    {
        var connections = _connectionsInTreeOrder ??= FlattenTree().OfType<ConnectionNode>().ToArray();
        var terms = (query ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (terms.Length == 0)
        {
            return [.. connections];
        }

        var results = new List<ConnectionNode>();
        foreach (var connection in connections)
        {
            if (MatchesAll(connection, terms))
            {
                results.Add(connection);
            }
        }

        return results;
    }

    /// <summary>
    /// Resolves a saved connection (see <see cref="InheritanceResolver"/>). A profile is expanded with this catalog's
    /// profiles: Direct with the profile's values, or Prompt when the profile is missing (D1).
    /// </summary>
    /// <exception cref="KeyNotFoundException">The connection does not exist.</exception>
    /// <exception cref="ArgumentException">The id belongs to a folder.</exception>
    public ResolvedConnection Resolve(Guid connectionId)
    {
        if (!_nodes.TryGetValue(connectionId, out var node))
        {
            throw new KeyNotFoundException($"Connection {connectionId} was not found.");
        }

        if (node is not ConnectionNode connection)
        {
            throw new ArgumentException($"Node {connectionId} is not a connection.", nameof(connectionId));
        }

        return InheritanceResolver.Resolve(connection, _defaults, Find, FindProfile);
    }

    /// <summary>Resolves a draft (for example the connection being edited) against this catalog's folders, profiles and defaults.</summary>
    public ResolvedConnection Resolve(ConnectionNode connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return InheritanceResolver.Resolve(connection, _defaults, Find, FindProfile);
    }

    /// <summary>
    /// What a node placed directly inside <paramref name="folderId"/> (null = top level) inherits, with origins.
    /// Profiles are not expanded. An unknown id or a connection id yields the defaults.
    /// </summary>
    public InheritedSettings ResolveInherited(Guid? folderId) => InheritanceResolver.ResolveInherited(folderId, _defaults, Find);

    /// <summary>
    /// Copies a connection (D9): new id, <paramref name="name"/> (trimmed), the same protocol, settings and stored
    /// passwords (DPAPI data as is) or Google Remote settings, placed right after the original. Raises
    /// <see cref="CatalogChangeKind.Added"/>. The App chooses the free "(copy)" name.
    /// </summary>
    /// <exception cref="KeyNotFoundException">The connection does not exist.</exception>
    /// <exception cref="ArgumentException">The name is blank, the id is a folder, or the copy is invalid.</exception>
    public ConnectionNode Duplicate(Guid connectionId, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Name is required.", nameof(name));
        }

        if (!_nodes.TryGetValue(connectionId, out var node))
        {
            throw new KeyNotFoundException($"Connection {connectionId} was not found.");
        }

        if (node is not ConnectionNode source)
        {
            throw new ArgumentException($"Node {connectionId} is not a connection; only connections can be duplicated.", nameof(connectionId));
        }

        var copy = source with { Id = Guid.NewGuid(), Name = name.Trim() };
        ThrowIfInvalid(copy, nameof(name));
        var siblings = _children[source.ParentId ?? RootKey];
        siblings.Insert(siblings.IndexOf(source.Id) + 1, copy.Id);
        _nodes.Add(copy.Id, copy);
        Renumber(source.ParentId, siblings);
        Invalidate();
        Raise(CatalogChangeKind.Added, [copy.Id]);
        return (ConnectionNode)_nodes[copy.Id];
    }

    /// <summary>
    /// Adds every node of <paramref name="plan"/> under <paramref name="parentId"/> (null = top level) at once: all nodes
    /// are validated first and nothing changes when one is invalid. The plan's top-level nodes go to the end of the
    /// parent's children; siblings keep the plan's <see cref="Node.Order"/> (ties: plan order). Raises one
    /// <see cref="CatalogChangeKind.Added"/> with every new id (pre-order). An empty plan changes nothing.
    /// Nodes are normalized like <see cref="AddConnection"/> (protocol fields included).
    /// </summary>
    /// <exception cref="ArgumentException">
    /// The parent is missing or not a folder; or a node is null, of an unknown type, has an empty, duplicate or existing
    /// id, a parent that is not an earlier folder of the plan, an unknown protocol, validation errors, or a missing
    /// credential profile.
    /// </exception>
    public ImportCommit AddImported(ImportPlan plan, Guid? parentId)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var target = GetSiblingList(parentId, nameof(parentId));
        var source = plan.Nodes ?? [];

        // 1) Validate everything before changing anything.
        var planFolders = new HashSet<Guid>();
        var planIds = new HashSet<Guid>();
        var nodes = new List<Node>(source.Count);
        foreach (var item in source)
        {
            if (item is not (FolderNode or ConnectionNode))
            {
                throw new ArgumentException("The plan contains a node that is null or of an unknown type.", nameof(plan));
            }

            if (item.Id == Guid.Empty || _nodes.ContainsKey(item.Id) || !planIds.Add(item.Id))
            {
                throw new ArgumentException($"The plan contains an empty, duplicate or existing node id ({item.Id}).", nameof(plan));
            }

            if (item.ParentId is Guid planParent && !planFolders.Contains(planParent))
            {
                throw new ArgumentException($"Node {item.Id} has a parent that is not an earlier folder of the plan.", nameof(plan));
            }

            ThrowIfUnknownProtocol(item, nameof(plan));
            ThrowIfInvalid(item, nameof(plan));
            var normalized = Normalize(item);
            ThrowIfUnknownProfile(normalized, existing: null, nameof(plan));
            if (item is FolderNode)
            {
                planFolders.Add(item.Id);
            }

            nodes.Add(normalized);
        }

        if (nodes.Count == 0)
        {
            return new ImportCommit([], 0, 0);
        }

        // 2) Insert (cannot fail any more): plan folders get child lists, siblings sorted by Order (stable).
        foreach (var node in nodes)
        {
            _nodes.Add(node.Id, node);
            if (node is FolderNode)
            {
                _children[node.Id] = [];
            }
        }

        var roots = new List<Guid>();
        foreach (var group in nodes.GroupBy(node => node.ParentId))
        {
            var ordered = group.OrderBy(node => node.Order).Select(node => node.Id);
            if (group.Key is Guid folderId)
            {
                _children[folderId].AddRange(ordered);
                Renumber(folderId, _children[folderId]);
            }
            else
            {
                roots.AddRange(ordered);
            }
        }

        target.AddRange(roots);
        Renumber(parentId, target);
        Invalidate();

        var added = roots.SelectMany(CollectSubtree).ToArray();
        Raise(CatalogChangeKind.Added, added);
        return new ImportCommit(roots, nodes.Count(node => node is ConnectionNode), nodes.Count(node => node is FolderNode));
    }

    /// <summary>The profile with <paramref name="id"/>, or null.</summary>
    public CredentialProfile? FindProfile(Guid id)
    {
        foreach (var profile in _profiles)
        {
            if (profile.Id == id)
            {
                return profile;
            }
        }

        return null;
    }

    /// <summary>
    /// Adds a credential profile and returns the stored instance (name, user name and domain trimmed; blanks become null).
    /// Raises <see cref="CatalogChangeKind.ProfilesChanged"/>.
    /// </summary>
    /// <exception cref="ArgumentException">Empty or duplicate id, or a blank or duplicate name (ignoring case and spaces).</exception>
    public CredentialProfile AddProfile(CredentialProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.Id == Guid.Empty)
        {
            throw new ArgumentException("Profile id must not be empty.", nameof(profile));
        }

        if (FindProfile(profile.Id) is not null)
        {
            throw new ArgumentException($"A profile with id {profile.Id} already exists.", nameof(profile));
        }

        var stored = NormalizeProfile(profile, nameof(profile));
        _profiles = [.. _profiles, stored];
        Raise(CatalogChangeKind.ProfilesChanged, []);
        return stored;
    }

    /// <summary>
    /// Replaces the profile with the same id (keeping its position) and returns the stored instance. Every connection
    /// that uses it resolves the new values from now on. Raises <see cref="CatalogChangeKind.ProfilesChanged"/>.
    /// </summary>
    /// <exception cref="KeyNotFoundException">The profile does not exist.</exception>
    /// <exception cref="ArgumentException">The name is blank or used by another profile (ignoring case and spaces).</exception>
    public CredentialProfile UpdateProfile(CredentialProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var index = IndexOfProfile(profile.Id);
        if (index < 0)
        {
            throw new KeyNotFoundException($"Profile {profile.Id} was not found.");
        }

        var stored = NormalizeProfile(profile, nameof(profile));
        var profiles = _profiles.ToList();
        profiles[index] = stored;
        _profiles = profiles;
        Raise(CatalogChangeKind.ProfilesChanged, []);
        return stored;
    }

    /// <summary>Number of nodes (folders and connections) whose own credentials group uses the profile.</summary>
    public int CountProfileUsage(Guid profileId) => _nodes.Values.Count(node => UsesProfile(SettingsOf(node)?.Credentials, profileId));

    /// <summary>
    /// Deletes a profile (D2). Nodes whose own credentials group used it switch to "ask when connecting" and keep the
    /// profile's user name and domain (the global defaults too). Returns the switched node ids; raises one
    /// <see cref="CatalogChangeKind.ProfilesChanged"/> with them. An unknown id returns an empty list without an event.
    /// </summary>
    public IReadOnlyList<Guid> DeleteProfile(Guid profileId)
    {
        var index = IndexOfProfile(profileId);
        if (index < 0)
        {
            return [];
        }

        var profile = _profiles[index];
        var prompt = new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = profile.UserName, Domain = profile.Domain };
        var switched = new List<Guid>();
        foreach (var id in FlattenTree().Select(node => node.Id))
        {
            var node = _nodes[id];
            if (UsesProfile(SettingsOf(node)?.Credentials, profileId))
            {
                _nodes[id] = WithCredentials(node, prompt);
                switched.Add(id);
            }
        }

        if (UsesProfile(_defaults.Credentials, profileId))
        {
            _defaults = _defaults with { Credentials = prompt };
        }

        var profiles = _profiles.ToList();
        profiles.RemoveAt(index);
        _profiles = profiles;
        Invalidate();
        Raise(CatalogChangeKind.ProfilesChanged, switched);
        return switched;
    }

    private static bool MatchesAll(ConnectionNode connection, string[] terms)
    {
        foreach (var term in terms)
        {
            var match = connection.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || connection.Host.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (connection.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false);
            if (!match)
            {
                return false;
            }
        }

        return true;
    }

    private static void ThrowIfInvalid(Node node, string paramName)
    {
        var errors = ConnectionValidator.Validate(node);
        if (errors.Count > 0)
        {
            var fields = string.Join(", ", errors.Select(e => $"{e.Field}:{e.Kind}"));
            throw new ArgumentException($"The node is invalid ({fields}).", paramName);
        }
    }

    private static SettingsOverrides? SettingsOf(Node node) => node switch
    {
        ConnectionNode connection => connection.Settings,
        FolderNode folder => folder.Settings,
        _ => null,
    };

    private static Node WithCredentials(Node node, CredentialsSettings credentials) => node switch
    {
        ConnectionNode connection => connection with { Settings = (connection.Settings ?? SettingsOverrides.Empty) with { Credentials = credentials } },
        FolderNode folder => folder with { Settings = (folder.Settings ?? SettingsOverrides.Empty) with { Credentials = credentials } },
        _ => node,
    };

    private static bool UsesProfile(CredentialsSettings? credentials, Guid profileId) =>
        credentials is { Mode: CredentialMode.Profile } && credentials.ProfileId == profileId;

    private static string? TrimToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Profiles with an empty or duplicate id get a new id; null entries are dropped. Order is kept.</summary>
    private static List<CredentialProfile> RepairProfiles(IEnumerable<CredentialProfile> source)
    {
        var seen = new HashSet<Guid>();
        var result = new List<CredentialProfile>();
        foreach (var profile in source)
        {
            if (profile is null)
            {
                continue;
            }

            var repaired = profile.Id == Guid.Empty || seen.Contains(profile.Id) ? profile with { Id = Guid.NewGuid() } : profile;
            seen.Add(repaired.Id);
            result.Add(repaired);
        }

        return result;
    }

    /// <summary>
    /// Rejects a node that refers to a credential profile this catalog does not have. When <paramref name="existing"/>
    /// already had the same (missing) reference, it is kept: a damaged file must not block unrelated edits.
    /// </summary>
    private void ThrowIfUnknownProfile(Node node, Node? existing, string paramName)
    {
        var credentials = SettingsOf(node)?.Credentials;
        if (credentials is not { Mode: CredentialMode.Profile, ProfileId: Guid profileId } || FindProfile(profileId) is not null)
        {
            return;
        }

        if (existing is not null && UsesProfile(SettingsOf(existing)?.Credentials, profileId))
        {
            return;
        }

        throw new ArgumentException($"Credential profile {profileId} does not exist.", paramName);
    }

    private int IndexOfProfile(Guid id)
    {
        for (var i = 0; i < _profiles.Count; i++)
        {
            if (_profiles[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Trims the fields and checks the name: required and unique among the other profiles (ignoring case).</summary>
    private CredentialProfile NormalizeProfile(CredentialProfile profile, string paramName)
    {
        var name = TrimToNull(profile.Name) ?? throw new ArgumentException("Profile name is required.", paramName);
        foreach (var other in _profiles)
        {
            if (other.Id != profile.Id && string.Equals(other.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("Another profile already has this name.", paramName);
            }
        }

        return profile with { Name = name, UserName = TrimToNull(profile.UserName), Domain = TrimToNull(profile.Domain) };
    }

    private static Node Normalize(Node node) => node switch
    {
        ConnectionNode connection => NormalizeProtocol(connection with
        {
            Name = connection.Name.Trim(),
            Host = connection.Host.Trim(),
            Description = string.IsNullOrWhiteSpace(connection.Description) ? null : connection.Description,
            Settings = connection.Settings ?? SettingsOverrides.Empty,
        }),
        FolderNode folder => folder with
        {
            Name = folder.Name.Trim(),
            Settings = folder.Settings ?? SettingsOverrides.Empty,
        },
        _ => node with { Name = node.Name.Trim() },
    };

    /// <summary>
    /// D2: a Google Remote connection has host "", port 3389, no RDP overrides, and settings (the defaults when missing)
    /// whose device link is normalized, or null when it is blank or not a device link (validated callers never get there;
    /// only <see cref="Load"/> does, for a hand-edited file). An RDP connection has no Google Remote settings.
    /// Unchanged nodes keep their instance.
    /// </summary>
    private static ConnectionNode NormalizeProtocol(ConnectionNode connection)
    {
        if (connection.Protocol != ConnectionProtocol.GoogleRemote)
        {
            return connection.GoogleRemote is null ? connection : connection with { GoogleRemote = null };
        }

        var settings = connection.GoogleRemote ?? new GoogleRemoteSettings();
        var deviceUrl = GoogleRemoteLink.TryNormalizeDeviceUrl(settings.DeviceUrl, out var normalized) ? normalized : null;
        var normalizedSettings = string.Equals(deviceUrl, settings.DeviceUrl, StringComparison.Ordinal)
            ? settings
            : settings with { DeviceUrl = deviceUrl };
        if (connection.Host.Length == 0
            && connection.Port == ConnectionNode.DefaultPort
            && connection.Settings is { IsEmpty: true }
            && ReferenceEquals(normalizedSettings, connection.GoogleRemote))
        {
            return connection;
        }

        return connection with
        {
            Host = string.Empty,
            Port = ConnectionNode.DefaultPort,
            Settings = SettingsOverrides.Empty,
            GoogleRemote = normalizedSettings,
        };
    }

    /// <summary>
    /// <see cref="Load"/>: gives every connection the fields of its protocol (<see cref="NormalizeProtocol"/>) and returns
    /// the ids of the Google Remote connections whose non-blank device link was dropped because it was no device link.
    /// </summary>
    private static HashSet<Guid> NormalizeProtocols(Dictionary<Guid, Node> nodes)
    {
        var dropped = new HashSet<Guid>();
        foreach (var (id, node) in nodes.ToArray())
        {
            if (node is not ConnectionNode connection)
            {
                continue;
            }

            var normalized = NormalizeProtocol(connection);
            if (normalized.GoogleRemote is { DeviceUrl: null } && !string.IsNullOrWhiteSpace(connection.GoogleRemote?.DeviceUrl))
            {
                dropped.Add(id);
            }

            nodes[id] = normalized;
        }

        return dropped;
    }

    private static void ThrowIfUnknownProtocol(Node node, string paramName)
    {
        if (node is ConnectionNode connection && !Enum.IsDefined(connection.Protocol))
        {
            throw new ArgumentException($"Unknown connection protocol {(int)connection.Protocol}.", paramName);
        }
    }

    private static (Dictionary<Guid, Node> Nodes, Dictionary<Guid, List<Guid>> Children) BuildIndex(IEnumerable<Node> source)
    {
        // 1) Unique, non-empty ids (file order is kept).
        var nodes = new Dictionary<Guid, Node>();
        var sequence = new List<Guid>();
        foreach (var item in source)
        {
            if (item is null)
            {
                continue;
            }

            var node = item.Id == Guid.Empty || nodes.ContainsKey(item.Id) ? item with { Id = Guid.NewGuid() } : item;
            nodes.Add(node.Id, node);
            sequence.Add(node.Id);
        }

        // 2) A parent must exist and be a folder.
        var parents = new Dictionary<Guid, Guid?>(nodes.Count);
        foreach (var id in sequence)
        {
            var parentId = nodes[id].ParentId;
            parents[id] = parentId is Guid p && p != id && nodes.TryGetValue(p, out var parent) && parent is FolderNode ? p : null;
        }

        // 3) Break cycles: walking up from each node, the first node seen twice becomes a root.
        const byte OnPath = 1;
        const byte ReachesRoot = 2;
        var state = new Dictionary<Guid, byte>(nodes.Count);
        var path = new List<Guid>();
        foreach (var start in sequence)
        {
            path.Clear();
            var current = start;
            while (true)
            {
                var mark = state.GetValueOrDefault(current);
                if (mark == ReachesRoot)
                {
                    break;
                }

                if (mark == OnPath)
                {
                    parents[current] = null;
                    break;
                }

                state[current] = OnPath;
                path.Add(current);
                if (parents[current] is not Guid next)
                {
                    break;
                }

                current = next;
            }

            foreach (var id in path)
            {
                state[id] = ReachesRoot;
            }
        }

        // 4) Siblings ordered by stored Order (stable: ties keep file order), renumbered 0..n-1.
        var children = new Dictionary<Guid, List<Guid>> { [RootKey] = [] };
        foreach (var id in sequence)
        {
            if (nodes[id] is FolderNode)
            {
                children[id] = [];
            }
        }

        foreach (var group in sequence.GroupBy(id => parents[id] ?? RootKey))
        {
            children[group.Key].AddRange(group.OrderBy(id => nodes[id].Order));
        }

        foreach (var (key, ids) in children)
        {
            Guid? parentId = key == RootKey ? null : key;
            for (var i = 0; i < ids.Count; i++)
            {
                var node = nodes[ids[i]];
                if (node.Order != i || node.ParentId != parentId)
                {
                    nodes[ids[i]] = node with { Order = i, ParentId = parentId };
                }
            }
        }

        return (nodes, children);
    }

    private List<Guid> GetSiblingList(Guid? parentId, string paramName)
    {
        if (parentId is not Guid id)
        {
            return _children[RootKey];
        }

        if (!_nodes.TryGetValue(id, out var parent))
        {
            throw new ArgumentException($"Parent folder {id} does not exist.", paramName);
        }

        if (parent is not FolderNode)
        {
            throw new ArgumentException($"Parent {id} is not a folder.", paramName);
        }

        return _children[id];
    }

    private void ThrowIfMovingIntoOwnSubtree(Node node, Guid? newParent, string paramName)
    {
        if (node is not FolderNode)
        {
            return;
        }

        var current = newParent;
        for (var guard = 0; current is Guid id && guard <= _nodes.Count; guard++)
        {
            if (id == node.Id)
            {
                throw new ArgumentException("A folder cannot be moved into itself or one of its descendants.", paramName);
            }

            current = _nodes.TryGetValue(id, out var ancestor) ? ancestor.ParentId : null;
        }
    }

    private void Insert(Node node, List<Guid> siblings)
    {
        _nodes.Add(node.Id, node);
        siblings.Add(node.Id);
        if (node is FolderNode)
        {
            _children[node.Id] = [];
        }

        Invalidate();
    }

    private void Renumber(Guid? parentId, List<Guid> ids)
    {
        for (var i = 0; i < ids.Count; i++)
        {
            var node = _nodes[ids[i]];
            if (node.Order != i || node.ParentId != parentId)
            {
                _nodes[ids[i]] = node with { Order = i, ParentId = parentId };
            }
        }
    }

    /// <summary>Pre-order ids of <paramref name="id"/> and everything below it.</summary>
    private List<Guid> CollectSubtree(Guid id)
    {
        var result = new List<Guid>();
        var stack = new Stack<Guid>();
        stack.Push(id);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            result.Add(current);
            if (_children.TryGetValue(current, out var ids))
            {
                for (var i = ids.Count - 1; i >= 0; i--)
                {
                    stack.Push(ids[i]);
                }
            }
        }

        return result;
    }

    /// <summary>All nodes in pre-order (folder before its children, siblings by Order).</summary>
    private List<Node> FlattenTree()
    {
        var result = new List<Node>(_nodes.Count);
        foreach (var rootId in _children[RootKey])
        {
            foreach (var id in CollectSubtree(rootId))
            {
                result.Add(_nodes[id]);
            }
        }

        return result;
    }

    private void Invalidate() => _connectionsInTreeOrder = null;

    private void Raise(CatalogChangeKind kind, IReadOnlyList<Guid> nodeIds) =>
        Changed?.Invoke(this, new CatalogChangedEventArgs(kind, nodeIds));
}
