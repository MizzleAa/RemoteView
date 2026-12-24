using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RemoteView.App.Resources;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Core.Sessions;

namespace RemoteView.App.ViewModels.Modals.List;

/// <summary>Where a dragged node lands relative to the node under the pointer.</summary>
public enum DropPosition
{
    None,
    Before,
    Inside,
    After,
}

/// <summary>
/// A row of the connection tree (folder or connection). <see cref="IsSelected"/> is the tree's current row (keyboard
/// focus, one at a time); <see cref="IsMarked"/> is membership of the list's selection, which can hold several rows
/// (Ctrl/Shift, M4 R11) and is what the row highlight shows.
/// </summary>
public abstract partial class ConnectionTreeItemViewModel : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    /// <summary>Part of the selection (drawn selected; screen readers hear <see cref="SelectionStatus"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectionStatus))]
    private bool _isMarked;

    /// <summary>Drop feedback while a node is dragged over this row (view state, set by the view).</summary>
    [ObservableProperty]
    private DropPosition _dropIndicator;

    /// <summary>Folders only (connections have no children); on the base so the tree binds one shape.</summary>
    [ObservableProperty]
    private bool _isExpanded;

    protected ConnectionTreeItemViewModel(Node node, FolderItemViewModel? parent)
    {
        ArgumentNullException.ThrowIfNull(node);
        Id = node.Id;
        Name = node.Name;
        Parent = parent;
    }

    public Guid Id { get; }

    public string Name { get; }

    public FolderItemViewModel? Parent { get; }

    public abstract bool IsFolder { get; }

    /// <summary>UI Automation item status of a selected row ("선택됨"), empty otherwise.</summary>
    public string SelectionStatus => IsMarked ? Strings.ConnectionList_ItemSelected : string.Empty;
}

public sealed class FolderItemViewModel : ConnectionTreeItemViewModel
{
    public FolderItemViewModel(FolderNode node, FolderItemViewModel? parent)
        : base(node, parent)
    {
        IsExpanded = true;
    }

    public override bool IsFolder => true;

    public ObservableCollection<ConnectionTreeItemViewModel> Children { get; } = [];

    /// <summary>Connections anywhere below this folder (caption).</summary>
    public int ConnectionCount { get; internal set; }
}

public sealed partial class ConnectionItemViewModel : ConnectionTreeItemViewModel
{
    /// <summary>Session state from the workspace (null = no session): drives the status dot.</summary>
    [ObservableProperty]
    private SessionState? _state;

    /// <param name="node">The connection.</param>
    /// <param name="parent">Its folder row in the tree (null at the top level and in the recent list).</param>
    /// <param name="state">The state of its session, or null.</param>
    /// <param name="folderPath">"운영 / 실험실" in the recent list.</param>
    public ConnectionItemViewModel(ConnectionNode node, FolderItemViewModel? parent, SessionState? state, string? folderPath)
        : base(node, parent)
    {
        Protocol = node.Protocol;
        Address = node.Protocol == ConnectionProtocol.GoogleRemote
            ? Strings.Session_GoogleAddress
            : HostAddressParser.Format(node.Host, node.Port);
        Description = node.Description;
        FolderPath = folderPath;
        _state = state;
    }

    public override bool IsFolder => false;

    /// <summary>RDP or Google 원격 (GR-01): the row's icon.</summary>
    public ConnectionProtocol Protocol { get; }

    public bool IsGoogleRemote => Protocol == ConnectionProtocol.GoogleRemote;

    /// <summary>
    /// The secondary text: host (and port when not 3389), or "Google 원격" — whatever way a Google Remote connection was
    /// stored with, it opens in the app (2026-12-21, docs/plans/GR.md §9; the empty state's recent list says the same).
    /// </summary>
    public string Address { get; }

    public string? Description { get; }

    /// <summary>The folders the connection is in ("운영 / 실험실"), shown in the flat recent list only (null in the tree).</summary>
    public string? FolderPath { get; }
}
