using RemoteView.Core.Model;

namespace RemoteView.Core.Import;

/// <summary>Where an <see cref="ImportPlan"/> came from.</summary>
public enum ImportSource
{
    /// <summary>mRemoteNG <c>confCons.xml</c> (CM-09).</summary>
    MremoteNg,

    /// <summary>One or more mstsc <c>.rdp</c> files (CM-10).</summary>
    RdpFile,
}

/// <summary>How serious an <see cref="ImportIssue"/> is.</summary>
public enum ImportIssueSeverity
{
    /// <summary>The item was not imported.</summary>
    Skipped,

    /// <summary>The item was imported, but something was changed or left out.</summary>
    Warning,
}

/// <summary>What happened to an imported item. The App picks the UI text by kind.</summary>
public enum ImportIssueKind
{
    // Skipped

    /// <summary>Not an RDP connection (mRemoteNG SSH, VNC …). Detail = the protocol.</summary>
    NotRdp,

    /// <summary>The connection has no host (or .rdp <c>full address</c>).</summary>
    MissingHost,

    /// <summary>The host (or host:port) is not valid.</summary>
    InvalidHost,

    /// <summary>A folder without any RDP connection was not created.</summary>
    EmptyFolderOmitted,

    /// <summary>A file could not be read. Detail = the <see cref="ImportErrorKind"/>.</summary>
    UnreadableFile,

    // Warning

    /// <summary>A stored password was not imported (never for .rdp files; mRemoteNG when it cannot be decrypted).</summary>
    PasswordNotImported,

    /// <summary>A group that partly inherited in mRemoteNG became the connection's own group (D5c).</summary>
    PartialInheritancePinned,

    /// <summary>The source started in full screen; RemoteView opens the connection in a tab.</summary>
    FullScreenStartIgnored,

    /// <summary>The color depth was not supported and was changed.</summary>
    ColorDepthAdjusted,

    /// <summary>Only some drives were redirected; RemoteView supports all or none (selection arrives in M5).</summary>
    DriveSelectionNotSupported,

    /// <summary>Gateway credentials of a kind RemoteView does not have were changed to "ask".</summary>
    GatewayCredentialsAdjusted,

    /// <summary>An option RemoteView does not support was left out. Detail = the option name.</summary>
    OptionNotSupported,

    /// <summary>The port was out of range and was reset to 3389.</summary>
    PortReset,

    /// <summary>A fixed desktop size was out of range and was adjusted.</summary>
    SizeAdjusted,

    /// <summary>The file comes from a newer version than tested (mRemoteNG ConfVersion &gt; 2.9). Path is empty.</summary>
    NewerFormat,
}

/// <summary>
/// One import problem. <paramref name="Path"/> is "folder / connection name" or the .rdp file name.
/// <paramref name="Detail"/> holds a protocol or option name and never a secret or file content.
/// </summary>
public sealed record ImportIssue(ImportIssueSeverity Severity, ImportIssueKind Kind, string Path, string? Detail = null);

/// <summary>
/// What an import would add, before anything is changed (preview). <paramref name="Nodes"/> are in pre-order with new
/// ids; a node's parent is a folder earlier in the plan or null (top level), and <see cref="Node.Order"/> is its
/// position among its siblings. Commit with <c>ConnectionCatalog.AddImported</c>.
/// </summary>
/// <param name="Source">The source format.</param>
/// <param name="Nodes">Folders and connections to add.</param>
/// <param name="Issues">Skipped items and warnings.</param>
/// <param name="SecretsImported">Passwords that were imported (protected with DPAPI).</param>
public sealed record ImportPlan(ImportSource Source, IReadOnlyList<Node> Nodes, IReadOnlyList<ImportIssue> Issues, int SecretsImported)
{
    /// <summary>Connections in <see cref="Nodes"/>.</summary>
    public int Connections => Nodes.Count(node => node is ConnectionNode);

    /// <summary>Folders in <see cref="Nodes"/>.</summary>
    public int Folders => Nodes.Count(node => node is FolderNode);

    /// <summary>Issues with <see cref="ImportIssueSeverity.Skipped"/>.</summary>
    public int Skipped => Issues.Count(issue => issue.Severity == ImportIssueSeverity.Skipped);

    /// <summary>Issues with <see cref="ImportIssueSeverity.Warning"/>.</summary>
    public int Warnings => Issues.Count(issue => issue.Severity == ImportIssueSeverity.Warning);

    /// <summary>
    /// Wraps the top-level nodes in one new folder named <paramref name="name"/> (D4). The folder inherits everything
    /// (empty overrides), so a plan built against the top level stays valid. A plan without nodes is returned unchanged.
    /// </summary>
    /// <exception cref="ArgumentException">The name is blank.</exception>
    public ImportPlan WithRootFolder(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Folder name is required.", nameof(name));
        }

        if (Nodes.Count == 0)
        {
            return this;
        }

        var folder = new FolderNode { Id = Guid.NewGuid(), Name = name.Trim(), Order = 0 };
        var nodes = new List<Node>(Nodes.Count + 1) { folder };
        foreach (var node in Nodes)
        {
            nodes.Add(node.ParentId is null ? node with { ParentId = folder.Id } : node);
        }

        return this with { Nodes = nodes };
    }
}

/// <summary>The result of committing an <see cref="ImportPlan"/>.</summary>
/// <param name="RootIds">The ids of the plan's top-level nodes, in their final order.</param>
/// <param name="Connections">Connections added.</param>
/// <param name="Folders">Folders added.</param>
public sealed record ImportCommit(IReadOnlyList<Guid> RootIds, int Connections, int Folders);
