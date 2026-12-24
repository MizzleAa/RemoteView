using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Infrastructure.Import;

namespace RemoteView.App.ViewModels.Modals.List;

/// <summary>'모두 | 최근' next to the search box (M4 D8).</summary>
public enum ConnectionListMode
{
    /// <summary>The folder tree.</summary>
    All,

    /// <summary>The recent connections, most recent first (a flat list of at most 10).</summary>
    Recent,
}

/// <summary>
/// Connection list (CM-02/03/04/05, L): search (focused on open), '모두 | 최근', folder tree with status dots, a selection
/// of several rows (Ctrl/Shift, kept here because the WPF tree selects one row, M4 R11), connect (one now, several one
/// second apart, a folder's connections in tree order — M4 D7; a running batch shows a notice with [중지]), new
/// connection/folder, edit (a folder opens the folder editor, CM-08), rename, delete, duplicate (D9), .rdp export
/// (CM-10, reported in the footer), import (CM-09/10) and drag to move or reorder. A read-only session (unreadable
/// connection file) links to the settings' backups (CM-11). Google Remote connections (GR-01) are rows like the others
/// with their own icon and "Google 원격 · 브라우저 창" as the address; the .rdp export leaves them out and says how many.
/// </summary>
public sealed partial class ConnectionListViewModel : ModalViewModel
{
    /// <summary>A batch connect of more connections than this asks first (M4 D7).</summary>
    public const int BatchConfirmThreshold = 10;

    private readonly ICatalogService _catalogService;
    private readonly ISessionWorkspace _workspace;
    private readonly IDialogService _dialogs;
    private readonly IAppSettingsService _settings;
    private readonly IFileDialogService _files;
    private readonly IRdpFileService _rdpFiles;
    private readonly HashSet<Guid> _collapsed = [];

    /// <summary>The selected rows (several with Ctrl/Shift). The tree's current row is <see cref="_selectionId"/>.</summary>
    private readonly HashSet<Guid> _selection = [];

    /// <summary>The current row (the tree's selected item, keyboard focus).</summary>
    private Guid? _selectionId;

    /// <summary>Where a Shift range starts (the row clicked or toggled last).</summary>
    private Guid? _anchorId;

    private bool _rebuilding;

    /// <summary>The view model moves the tree's current row itself: that change is not a plain single selection.</summary>
    private bool _gesture;

    [ObservableProperty]
    private string _searchText = string.Empty;

    [ObservableProperty]
    private ConnectionTreeItemViewModel? _selectedItem;

    [ObservableProperty]
    private ObservableCollection<ConnectionTreeItemViewModel> _items = [];

    [ObservableProperty]
    private ConnectionListMode _mode;

    public ConnectionListViewModel(
        ICatalogService catalogService,
        ISessionWorkspace workspace,
        IDialogService dialogs,
        IAppSettingsService settings,
        IFileDialogService files,
        IRdpFileService rdpFiles)
        : base("Modal.ConnectionList", ModalSize.Large)
    {
        _catalogService = catalogService;
        _workspace = workspace;
        _dialogs = dialogs;
        _settings = settings;
        _files = files;
        _rdpFiles = rdpFiles;
        Title = Strings.ConnectionList_Title;
        PrimaryText = Strings.Common_Connect;
        SecondaryText = Strings.Common_Close;
        _catalogService.Catalog.Changed += OnCatalogChanged;
        _catalogService.ReadOnlyChanged += OnReadOnlyChanged;
        _workspace.SessionsChanged += OnSessionsChanged;
        _workspace.BatchChanged += OnBatchChanged;
        _settings.Changed += OnSettingsChanged;
        Rebuild();
    }

    public bool IsSearching => !string.IsNullOrWhiteSpace(SearchText);

    public bool IsReadOnly => _catalogService.IsReadOnly;

    /// <summary>The read-only notice offers the backups (a damaged or newer file; not a locked one).</summary>
    public bool CanRestoreFromBackup => _catalogService.LoadFailure is { CanRestoreFromBackup: true };

    /// <summary>The catalog has no nodes at all (first run).</summary>
    public bool IsCatalogEmpty => _catalogService.Catalog.Count == 0;

    /// <summary>The first-run notice offers the mRemoteNG import (not in a read-only session).</summary>
    public bool CanOfferImport => IsCatalogEmpty && !IsReadOnly;

    /// <summary>A search is active and nothing matches.</summary>
    public bool HasNoResults => IsSearching && Items.Count == 0;

    /// <summary>The recent view without any recent connection (and nothing searched).</summary>
    public bool HasNoRecent => Mode == ConnectionListMode.Recent && !IsSearching && !IsCatalogEmpty && Items.Count == 0;

    /// <summary>
    /// A batch connect still has connections to open (it outlives the list that started it): the notice with [중지]
    /// shows (M4 6a, the one way to cancel it).
    /// </summary>
    public bool IsBatchRunning => _workspace.PendingBatchCount > 0;

    /// <summary>"남은 연결 3개를 1초 간격으로 여는 중입니다" (counts down with every turn).</summary>
    public string BatchNotice =>
        string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_BatchRunning, _workspace.PendingBatchCount);

    /// <summary>The selected rows in display order.</summary>
    public IReadOnlyList<ConnectionTreeItemViewModel> SelectedItems => [.. Flatten(Items).Where(item => _selection.Contains(item.Id))];

    /// <summary>How many rows are selected.</summary>
    public int SelectionCount => _selection.Count;

    /// <summary>
    /// Where a node dropped on <paramref name="target"/> goes: the parent and the index among its children, counted after
    /// <paramref name="source"/> was taken out (<see cref="ConnectionCatalog.Move"/>).
    /// </summary>
    public static (Guid? ParentId, int Index) GetMoveTarget(Node source, Node target, DropPosition position)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        if (position == DropPosition.Inside)
        {
            return (target.Id, int.MaxValue);
        }

        var index = position == DropPosition.After ? target.Order + 1 : target.Order;
        if (source.ParentId == target.ParentId && source.Order < target.Order)
        {
            index--;
        }

        return (target.ParentId, index);
    }

    /// <summary>"{name} (복사본)", or "(복사본 2)" … when a sibling already has that name (D9, ignoring case).</summary>
    public static string CopyName(string name, IEnumerable<string> siblingNames)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(siblingNames);
        var used = siblingNames.Select(sibling => sibling.Trim()).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var candidate = string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_CopyName, name.Trim());
        for (var number = 2; used.Contains(candidate); number++)
        {
            candidate = string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_CopyNameNumbered, name.Trim(), number);
        }

        return candidate;
    }

    /// <summary>
    /// The .rdp file of every connection exported into <paramref name="folder"/>: the default name of its connection
    /// (<see cref="RdpFileService.GetDefaultFileName"/>), "name (2).rdp" … when that name is already used in this export
    /// or by an existing file (nothing is overwritten).
    /// </summary>
    public static IReadOnlyList<string> ExportPaths(string folder, IReadOnlyList<string> connectionNames, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(connectionNames);
        ArgumentNullException.ThrowIfNull(exists);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var paths = new List<string>(connectionNames.Count);
        foreach (var name in connectionNames)
        {
            var fileName = RdpFileService.GetDefaultFileName(name);
            var stem = Path.GetFileNameWithoutExtension(fileName);
            var path = Path.Combine(folder, fileName);
            for (var number = 2; taken.Contains(path) || exists(path); number++)
            {
                path = Path.Combine(folder, string.Format(CultureInfo.InvariantCulture, "{0} ({1}){2}", stem, number, RdpFileService.FileExtension));
            }

            taken.Add(path);
            paths.Add(path);
        }

        return paths;
    }

    /// <summary>True when dropping <paramref name="sourceId"/> at <paramref name="position"/> of <paramref name="targetId"/> is allowed.</summary>
    public bool CanMove(Guid sourceId, Guid targetId, DropPosition position)
    {
        if (IsReadOnly || Mode != ConnectionListMode.All || position == DropPosition.None || sourceId == targetId)
        {
            return false;
        }

        var catalog = _catalogService.Catalog;
        if (catalog.Find(sourceId) is not { } source || catalog.Find(targetId) is not { } target)
        {
            return false;
        }

        if (position == DropPosition.Inside && target is not FolderNode)
        {
            return false;
        }

        // A folder cannot move into itself or anything below it.
        var parentId = position == DropPosition.Inside ? target.Id : target.ParentId;
        return source is not FolderNode || !IsSelfOrBelow(parentId, source.Id);
    }

    /// <summary>Moves a node (drag and drop) and saves. Returns false when the move is not allowed.</summary>
    public async Task<bool> MoveAsync(Guid sourceId, Guid targetId, DropPosition position)
    {
        if (!CanMove(sourceId, targetId, position))
        {
            return false;
        }

        var catalog = _catalogService.Catalog;
        var (parentId, index) = GetMoveTarget(catalog.Find(sourceId)!, catalog.Find(targetId)!, position);
        if (position == DropPosition.Inside)
        {
            _collapsed.Remove(targetId);
        }

        SetSingle(sourceId);
        catalog.Move(sourceId, parentId, index);
        await _catalogService.SaveAsync();
        return true;
    }

    /// <summary>Selects (and reveals) a node alone; the tree view is shown when the recent list does not have it.</summary>
    public void Select(Guid id)
    {
        SetSingle(id);
        for (var folder = _catalogService.Catalog.Find(id)?.ParentId; folder is Guid f; folder = _catalogService.Catalog.Find(f)?.ParentId)
        {
            _collapsed.Remove(f);
        }

        if (Mode == ConnectionListMode.Recent && !_settings.Current.RecentConnectionIds.Contains(id))
        {
            Mode = ConnectionListMode.All; // Rebuilds.
            return;
        }

        Rebuild();
    }

    /// <summary>A plain click (or the arrow keys): <paramref name="item"/> alone is selected and becomes the current row.</summary>
    public void SelectOnly(ConnectionTreeItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ApplySelection([item.Id], item, item.Id);
    }

    /// <summary>Ctrl+click or Ctrl+Space: <paramref name="item"/> joins or leaves the selection and becomes the current row.</summary>
    public void ToggleSelection(ConnectionTreeItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var ids = new HashSet<Guid>(_selection);
        if (!ids.Remove(item.Id))
        {
            ids.Add(item.Id);
        }

        ApplySelection(ids, item, item.Id);
    }

    /// <summary>
    /// Shift+click or Shift+↑/↓: the rows from the anchor to <paramref name="item"/> as they are shown (added to the
    /// selection with Ctrl). The anchor stays; <paramref name="item"/> becomes the current row.
    /// </summary>
    public void ExtendSelection(ConnectionTreeItemViewModel item, bool keepSelection = false)
    {
        ArgumentNullException.ThrowIfNull(item);
        var visible = Visible(Items).ToList();
        var anchor = (_anchorId is Guid anchorId ? visible.Find(row => row.Id == anchorId) : null) ?? SelectedItem;
        var from = anchor is null ? -1 : visible.IndexOf(anchor);
        var to = visible.IndexOf(item);
        if (from < 0 || to < 0)
        {
            SelectOnly(item);
            return;
        }

        var range = visible.GetRange(Math.Min(from, to), Math.Abs(to - from) + 1).Select(row => row.Id);
        ApplySelection(keepSelection ? _selection.Union(range).ToList() : range.ToList(), item, anchor!.Id);
    }

    /// <summary>Ctrl+↑/↓: the current row moves without changing the selection (Ctrl+Space then toggles it).</summary>
    public void MoveCurrent(ConnectionTreeItemViewModel item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ApplySelection([.. _selection], item, _anchorId);
    }

    /// <summary>Ctrl+A in the tree: every row that is shown.</summary>
    public void SelectAll()
    {
        var visible = Visible(Items).ToList();
        if (visible.Count > 0)
        {
            ApplySelection(visible.Select(row => row.Id).ToList(), SelectedItem ?? visible[0], _anchorId);
        }
    }

    /// <summary>The row <paramref name="step"/> rows below (negative: above) <paramref name="item"/> as shown, or null.</summary>
    public ConnectionTreeItemViewModel? VisibleNeighbor(ConnectionTreeItemViewModel item, int step)
    {
        ArgumentNullException.ThrowIfNull(item);
        var visible = Visible(Items).ToList();
        var index = visible.IndexOf(item);
        return index < 0 || index + step < 0 || index + step >= visible.Count ? null : visible[index + step];
    }

    /// <summary>
    /// The saved connections the selection opens (and exports): the selected connections and every connection below a
    /// selected folder, once each, in tree order (M4 D7).
    /// </summary>
    public IReadOnlyList<Guid> ConnectionTargets()
    {
        if (_selection.Count == 0)
        {
            return [];
        }

        var catalog = _catalogService.Catalog;
        var folders = _selection.Where(id => catalog.Find(id) is FolderNode).ToHashSet();
        var targets = new List<Guid>();
        foreach (var connection in catalog.Search(string.Empty))
        {
            if (_selection.Contains(connection.Id) || (folders.Count > 0 && IsBelowAny(connection, folders)))
            {
                targets.Add(connection.Id);
            }
        }

        return targets;
    }

    /// <summary>
    /// The list closed: it stops listening. A batch connect it started goes on (the workspace owns the queue, D7).
    /// </summary>
    public override void OnClosed()
    {
        _catalogService.Catalog.Changed -= OnCatalogChanged;
        _catalogService.ReadOnlyChanged -= OnReadOnlyChanged;
        _workspace.SessionsChanged -= OnSessionsChanged;
        _workspace.BatchChanged -= OnBatchChanged;
        _settings.Changed -= OnSettingsChanged;
    }

    protected override bool CanRunPrimary() => ConnectionTargets().Count > 0;

    /// <summary>
    /// [연결] / Enter: one connection opens now; several (or a folder's) open one second apart (asking first above
    /// <see cref="BatchConfirmThreshold"/>). The list closes.
    /// </summary>
    protected override async Task OnPrimaryAsync()
    {
        var targets = ConnectionTargets();
        if (targets.Count == 0)
        {
            return;
        }

        if (targets.Count == 1)
        {
            _workspace.Open(_catalogService.Catalog.Resolve(targets[0]));
            Close(true);
            return;
        }

        if (targets.Count > BatchConfirmThreshold && !await _dialogs.ShowConfirmAsync(
                Strings.ConnectionList_ConnectManyTitle,
                string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_ConnectManyMessage, targets.Count),
                Strings.ConnectionList_ConnectManyConfirm))
        {
            return;
        }

        _workspace.OpenSequentially(targets);
        Close(true);
    }

    /// <summary>Connects to <paramref name="item"/> (double-click) and closes the list.</summary>
    [RelayCommand]
    private void Open(ConnectionTreeItemViewModel? item)
    {
        if (item is ConnectionItemViewModel connection)
        {
            _workspace.Open(_catalogService.Catalog.Resolve(connection.Id));
            Close(true);
        }
    }

    /// <summary>
    /// [중지] in the batch notice: the connections the batch has not opened yet are dropped (the open tabs stay), and the
    /// footer says how many. The list stays open.
    /// </summary>
    [RelayCommand(CanExecute = nameof(IsBatchRunning))]
    private void StopBatch()
    {
        var dropped = _workspace.CancelBatch();
        if (dropped > 0)
        {
            ShowDone(string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_BatchStopped, dropped));
        }
    }

    [RelayCommand(CanExecute = nameof(CanModify))]
    private async Task NewConnectionAsync()
    {
        ConnectionEditorViewModel? editor = null;
        var parentId = TargetFolderId();
        var saved = await _dialogs.ShowModalAsync<ConnectionEditorViewModel>(vm =>
        {
            editor = vm;
            vm.InitializeNew(parentId);
        });
        if (saved && editor?.SavedConnectionId is Guid id)
        {
            Select(id);
        }
    }

    [RelayCommand(CanExecute = nameof(CanModify))]
    private async Task NewFolderAsync()
    {
        var prompt = new TextPromptViewModel(
            "Modal.NewFolder",
            Strings.ConnectionList_NewFolderTitle,
            Strings.ConnectionList_NameLabel,
            Strings.ConnectionList_DefaultFolderName,
            Strings.Common_Create,
            Strings.Validation_NameRequired);
        if (!await _dialogs.ShowModalAsync(prompt))
        {
            return;
        }

        var folder = _catalogService.Catalog.AddFolder(prompt.Value, TargetFolderId());
        await _catalogService.SaveAsync();
        Select(folder.Id);
    }

    [RelayCommand(CanExecute = nameof(CanChangeSingle))]
    private async Task EditAsync()
    {
        switch (SingleSelected())
        {
            case ConnectionItemViewModel connection:
                var id = connection.Id;
                if (await _dialogs.ShowModalAsync<ConnectionEditorViewModel>(vm => vm.InitializeEdit(id)))
                {
                    Select(id);
                }

                break;
            case FolderItemViewModel folder:
                var folderId = folder.Id;
                if (await _dialogs.ShowModalAsync<FolderEditorViewModel>(vm => vm.InitializeEdit(folderId)))
                {
                    Select(folderId);
                }

                break;
        }
    }

    /// <summary>"폴더 편집…" (⋯ and the context menu): the selected folder, or the folder of the selected connection.</summary>
    [RelayCommand(CanExecute = nameof(CanEditFolder))]
    private async Task EditFolderAsync()
    {
        if (FolderOfSelection() is Guid folderId)
        {
            await _dialogs.ShowModalAsync<FolderEditorViewModel>(vm => vm.InitializeEdit(folderId));
        }
    }

    /// <summary>"백업에서 복원…" in the read-only notice: the settings' backups over this list.</summary>
    [RelayCommand(CanExecute = nameof(CanRestoreFromBackup))]
    private Task OpenBackupsAsync() =>
        _dialogs.ShowModalAsync<SettingsViewModel>(vm => vm.SelectedSection = SettingsSection.Backups);

    [RelayCommand(CanExecute = nameof(CanChangeSingle))]
    private async Task RenameAsync()
    {
        if (SingleSelected() is not { } item || _catalogService.Catalog.Find(item.Id) is not { } node)
        {
            return;
        }

        var prompt = new TextPromptViewModel(
            "Modal.Rename",
            Strings.ConnectionList_RenameTitle,
            Strings.ConnectionList_NameLabel,
            node.Name,
            Strings.Common_Save,
            Strings.Validation_NameRequired);
        if (!await _dialogs.ShowModalAsync(prompt) || prompt.Value == node.Name)
        {
            return;
        }

        SetSingle(node.Id);
        _catalogService.Catalog.Update(node with { Name = prompt.Value });
        await _catalogService.SaveAsync();
    }

    /// <summary>Del: the selected rows (a folder with everything below it) after one confirmation.</summary>
    [RelayCommand(CanExecute = nameof(CanDelete))]
    private async Task DeleteAsync()
    {
        var catalog = _catalogService.Catalog;
        var nodes = TopSelectedNodes();
        if (nodes.Count == 0)
        {
            return;
        }

        string title;
        string message;
        if (nodes is [FolderNode folder])
        {
            var below = catalog.CountDescendants(folder.Id);
            title = Strings.ConnectionList_DeleteFolderTitle;
            message = below == 0
                ? string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_DeleteEmptyFolderMessage, folder.Name)
                : string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_DeleteFolderMessage, folder.Name, below);
        }
        else if (nodes is [var connection])
        {
            title = Strings.ConnectionList_DeleteConnectionTitle;
            message = string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_DeleteConnectionMessage, connection.Name);
        }
        else
        {
            var below = nodes.Sum(node => catalog.CountDescendants(node.Id));
            title = Strings.ConnectionList_DeleteManyTitle;
            message = string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_DeleteManyMessage, nodes.Count);
            if (below > 0)
            {
                message += " " + string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_DeleteManyBelow, below);
            }
        }

        if (!await _dialogs.ShowConfirmAsync(title, message, Strings.Common_Delete, isDanger: true))
        {
            return;
        }

        var deleted = nodes.Select(node => node.Id).ToHashSet();
        var next = NeighborOf(nodes[^1], deleted);
        _selection.Clear();
        _selectionId = next;
        _anchorId = next;
        if (next is Guid nextId)
        {
            _selection.Add(nextId);
        }

        foreach (var node in nodes)
        {
            catalog.Delete(node.Id);
        }

        await _catalogService.SaveAsync();
    }

    /// <summary>Ctrl+D (D9): a copy of the selected connection right below it, named "(복사본)", then selected.</summary>
    [RelayCommand(CanExecute = nameof(CanDuplicate))]
    private async Task DuplicateAsync()
    {
        var catalog = _catalogService.Catalog;
        if (SingleSelected() is not ConnectionItemViewModel item || catalog.Find(item.Id) is not ConnectionNode node)
        {
            return;
        }

        var name = CopyName(node.Name, catalog.GetChildren(node.ParentId).Select(sibling => sibling.Name));
        var copy = catalog.Duplicate(node.Id, name);
        Select(copy.Id);
        await _catalogService.SaveAsync();
    }

    /// <summary>
    /// The connections the selection exports to .rdp files, in tree order: the RDP ones of <see cref="ConnectionTargets"/>
    /// (a Google Remote connection has no .rdp form, GR-01).
    /// </summary>
    public IReadOnlyList<Guid> ExportTargets()
    {
        var catalog = _catalogService.Catalog;
        return [.. ConnectionTargets().Where(id => catalog.Find(id) is ConnectionNode { Protocol: ConnectionProtocol.Rdp })];
    }

    /// <summary>
    /// ".rdp 파일로 내보내기…" (CM-10): one connection to the file the user names, several (or a folder's) into a folder the
    /// user picks (default names, nothing overwritten). Passwords are never written. Google Remote connections are left out
    /// (GR-01) and the footer says how many. The files are written off the UI thread; the footer then says briefly what
    /// was written (no extra modal), a failure shows an error.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportRdpAsync()
    {
        var targets = ExportTargets();
        if (targets.Count == 0)
        {
            return;
        }

        var skipped = ConnectionTargets().Count - targets.Count;
        var catalog = _catalogService.Catalog;
        var connections = targets.Select(id => catalog.Resolve(id)).ToList();
        IReadOnlyList<string> paths;
        string? folder = null;
        if (connections.Count == 1)
        {
            var path = _files.PickSaveFile(Strings.Export_SaveTitle, RdpFileService.GetDefaultFileName(connections[0].Name), [FileFilter.Rdp]);
            if (path is null)
            {
                return;
            }

            paths = [path];
        }
        else
        {
            folder = _files.PickFolder(string.Format(CultureInfo.CurrentCulture, Strings.Export_FolderTitle, connections.Count));
            if (folder is null)
            {
                return;
            }

            paths = ExportPaths(folder, [.. connections.Select(connection => connection.Name)], File.Exists);
        }

        var written = 0;
        try
        {
            await Task.Run(() =>
            {
                for (var i = 0; i < connections.Count; i++)
                {
                    _rdpFiles.Export(connections[i], paths[i]);
                    written++;
                }
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var message = written == 0
                ? Strings.Error_ExportMessage
                : string.Format(CultureInfo.CurrentCulture, Strings.Error_ExportPartial, written, connections.Count);
            await _dialogs.ShowErrorAsync(Strings.Error_ExportTitle, message, ex.Message);
            return;
        }

        var done = folder is null
            ? string.Format(CultureInfo.CurrentCulture, Strings.Export_DoneOne, Path.GetFileName(paths[0]))
            : string.Format(CultureInfo.CurrentCulture, Strings.Export_DoneMany, written, FolderName(folder));
        ShowDone(skipped > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.Export_SkippedGoogle, done, skipped) : done);
    }

    /// <summary>"가져오기…" (⋯): the import modal at its source step; the imported folder or connection is selected after.</summary>
    [RelayCommand(CanExecute = nameof(CanModify))]
    private async Task ImportAsync()
    {
        ImportViewModel? import = null;
        await _dialogs.ShowModalAsync<ImportViewModel>(vm => import = vm);
        SelectImported(import);
    }

    /// <summary>"mRemoteNG에서 가져오기" on the first-run notice: the file first, then the import modal.</summary>
    [RelayCommand(CanExecute = nameof(CanModify))]
    private async Task ImportMremoteNgAsync()
    {
        var paths = ImportViewModel.PickSources(_files, ImportSource.MremoteNg);
        if (paths.Count == 0)
        {
            return;
        }

        ImportViewModel? import = null;
        await _dialogs.ShowModalAsync<ImportViewModel>(vm =>
        {
            import = vm;
            vm.Start(ImportSource.MremoteNg, paths);
        });
        SelectImported(import);
    }

    private static int CountConnections(IEnumerable<ConnectionTreeItemViewModel> items) =>
        items.Sum(item => item is FolderItemViewModel folder ? folder.ConnectionCount : 1);

    /// <summary>The folder's own name for a short message ("dev" of C:\…\dev); a drive root stays as it is ("D:\").</summary>
    private static string FolderName(string folder)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder));
        return name.Length > 0 ? name : folder;
    }

    private static IEnumerable<ConnectionTreeItemViewModel> Flatten(IEnumerable<ConnectionTreeItemViewModel> items)
    {
        foreach (var item in items)
        {
            yield return item;
            if (item is FolderItemViewModel folder)
            {
                foreach (var child in Flatten(folder.Children))
                {
                    yield return child;
                }
            }
        }
    }

    /// <summary>The rows as shown (children of collapsed folders are left out).</summary>
    private static IEnumerable<ConnectionTreeItemViewModel> Visible(IEnumerable<ConnectionTreeItemViewModel> items)
    {
        foreach (var item in items)
        {
            yield return item;
            if (item is FolderItemViewModel { IsExpanded: true } folder)
            {
                foreach (var child in Visible(folder.Children))
                {
                    yield return child;
                }
            }
        }
    }

    private bool CanModify() => !IsReadOnly;

    private bool CanChangeSingle() => !IsReadOnly && SingleSelected() is not null;

    private bool CanDelete() => !IsReadOnly && _selection.Count > 0;

    private bool CanDuplicate() => !IsReadOnly && SingleSelected() is ConnectionItemViewModel;

    /// <summary>Some RDP connection is selected: a selection of Google Remote connections only has nothing to export.</summary>
    private bool CanExport() => ExportTargets().Count > 0;

    private bool CanEditFolder() => !IsReadOnly && FolderOfSelection() is not null;

    /// <summary>The selected row when exactly one is selected.</summary>
    private ConnectionTreeItemViewModel? SingleSelected() =>
        _selection.Count == 1 ? Flatten(Items).FirstOrDefault(item => _selection.Contains(item.Id)) : null;

    /// <summary>The folder "폴더 편집…" edits: the selected folder, or the folder of the selected connection.</summary>
    private Guid? FolderOfSelection() => SingleSelected() switch
    {
        FolderItemViewModel folder => folder.Id,
        ConnectionItemViewModel connection => _catalogService.Catalog.Find(connection.Id)?.ParentId,
        _ => null,
    };

    /// <summary>The selected nodes without those inside a selected folder (they go with it), in display order.</summary>
    private List<Node> TopSelectedNodes()
    {
        var catalog = _catalogService.Catalog;
        var nodes = new List<Node>();
        foreach (var item in SelectedItems)
        {
            if (catalog.Find(item.Id) is { } node && !catalog.GetAncestors(node.Id).Any(ancestor => _selection.Contains(ancestor.Id)))
            {
                nodes.Add(node);
            }
        }

        return nodes;
    }

    /// <summary>The folder new nodes go to: the current folder row, or the current connection's folder.</summary>
    private Guid? TargetFolderId() => SelectedItem switch
    {
        FolderItemViewModel folder => folder.Id,
        ConnectionItemViewModel connection => _catalogService.Catalog.Find(connection.Id)?.ParentId,
        _ => null,
    };

    private bool IsSelfOrBelow(Guid? candidate, Guid folderId)
    {
        var catalog = _catalogService.Catalog;
        for (var current = candidate; current is Guid id; current = catalog.Find(id)?.ParentId)
        {
            if (id == folderId)
            {
                return true;
            }
        }

        return false;
    }

    private bool IsBelowAny(Node node, HashSet<Guid> folders)
    {
        var catalog = _catalogService.Catalog;
        var guard = 0;
        for (var parent = node.ParentId; parent is Guid id && guard <= catalog.Count; parent = catalog.Find(id)?.ParentId, guard++)
        {
            if (folders.Contains(id))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The node to select after deleting <paramref name="node"/> (and the other <paramref name="deleted"/> nodes): the
    /// next sibling, the previous one, or the parent — skipping deleted ones.
    /// </summary>
    private Guid? NeighborOf(Node node, HashSet<Guid> deleted)
    {
        var siblings = _catalogService.Catalog.GetChildren(node.ParentId).ToList();
        var index = siblings.FindIndex(n => n.Id == node.Id);
        for (var i = index + 1; index >= 0 && i < siblings.Count; i++)
        {
            if (!deleted.Contains(siblings[i].Id))
            {
                return siblings[i].Id;
            }
        }

        for (var i = index - 1; i >= 0; i--)
        {
            if (!deleted.Contains(siblings[i].Id))
            {
                return siblings[i].Id;
            }
        }

        return node.ParentId is Guid parent && !deleted.Contains(parent) ? parent : null;
    }

    /// <summary>"운영 / 실험실" for a connection in the recent list (null at the top level).</summary>
    private string? FolderPathOf(Node node)
    {
        var ancestors = _catalogService.Catalog.GetAncestors(node.Id);
        return ancestors.Count == 0 ? null : string.Join(Strings.Editor_FolderPathSeparator, ancestors.Select(folder => folder.Name));
    }

    private void SelectImported(ImportViewModel? import)
    {
        if (import?.Committed is { RootIds: [var first, ..] })
        {
            Select(first);
        }
    }

    /// <summary>The next rebuild selects <paramref name="id"/> alone.</summary>
    private void SetSingle(Guid id)
    {
        _selection.Clear();
        _selection.Add(id);
        _selectionId = id;
        _anchorId = id;
    }

    /// <summary>Sets the selection and the current row (the tree follows <see cref="ConnectionTreeItemViewModel.IsSelected"/>).</summary>
    private void ApplySelection(IReadOnlyCollection<Guid> ids, ConnectionTreeItemViewModel? current, Guid? anchor)
    {
        _selection.Clear();
        _selection.UnionWith(ids);
        _anchorId = anchor;
        _gesture = true;
        try
        {
            if (current is not null)
            {
                current.IsSelected = true;
            }

            _selectionId = current?.Id;
            SelectedItem = current;
        }
        finally
        {
            _gesture = false;
        }

        RefreshMarks();
        OnSelectionChanged();
    }

    private void RefreshMarks()
    {
        foreach (var item in Flatten(Items))
        {
            item.IsMarked = _selection.Contains(item.Id);
        }
    }

    /// <summary>The primary button names what it opens ("연결" / "폴더 연결" / "3개 연결"); the footer counts the selection.</summary>
    private void OnSelectionChanged()
    {
        var single = SingleSelected();
        var targets = _selection.Count > 1 ? ConnectionTargets().Count : 0;
        PrimaryText = single switch
        {
            FolderItemViewModel => Strings.ConnectionList_ConnectFolder,
            null when targets > 0 => string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_ConnectMany, targets),
            _ => Strings.Common_Connect,
        };
        FooterNote = Footer();
        IsFooterNoteSuccess = false; // A finished action's status lasts until the next selection.
        OnPropertyChanged(nameof(SelectionCount));
        PrimaryCommand.NotifyCanExecuteChanged();
        EditCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        ExportRdpCommand.NotifyCanExecuteChanged();
        EditFolderCommand.NotifyCanExecuteChanged();
    }

    /// <summary>A finished action, said briefly in the footer instead of a modal (DESIGN-SYSTEM §3.1 "완료 상태").</summary>
    private void ShowDone(string message)
    {
        FooterNote = message;
        IsFooterNoteSuccess = true;
    }

    private string? Footer()
    {
        if (_catalogService.Catalog.Count == 0)
        {
            return null;
        }

        var summary = Mode == ConnectionListMode.Recent
            ? string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_RecentSummary, Items.Count)
            : string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_Summary, CountConnections(Items));
        return _selection.Count > 1
            ? string.Format(CultureInfo.CurrentCulture, Strings.ConnectionList_SummarySelected, summary, _selection.Count)
            : summary;
    }

    partial void OnSearchTextChanged(string value)
    {
        // A new search starts from its first result.
        _selectionId = null;
        _selection.Clear();
        Rebuild();
    }

    partial void OnModeChanged(ConnectionListMode value) => Rebuild();

    partial void OnSelectedItemChanged(ConnectionTreeItemViewModel? value)
    {
        if (!_rebuilding && !_gesture)
        {
            _selectionId = value?.Id;
        }
    }

    private void OnCatalogChanged(object? sender, CatalogChangedEventArgs e) => Rebuild();

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (Mode == ConnectionListMode.Recent)
        {
            Rebuild();
        }
    }

    /// <summary>
    /// The read-only state changed (a restored backup ended it, or a failed reload started it): the notice follows and
    /// every command of the list is asked again. Connect, the .rdp export and [중지] do not write the connection file and
    /// stay available either way.
    /// </summary>
    private void OnReadOnlyChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsReadOnly));
        OnPropertyChanged(nameof(CanRestoreFromBackup));
        OnPropertyChanged(nameof(CanOfferImport));
        NewConnectionCommand.NotifyCanExecuteChanged();
        NewFolderCommand.NotifyCanExecuteChanged();
        EditCommand.NotifyCanExecuteChanged();
        RenameCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
        DuplicateCommand.NotifyCanExecuteChanged();
        EditFolderCommand.NotifyCanExecuteChanged();
        ExportRdpCommand.NotifyCanExecuteChanged();
        StopBatchCommand.NotifyCanExecuteChanged();
        ImportCommand.NotifyCanExecuteChanged();
        ImportMremoteNgCommand.NotifyCanExecuteChanged();
        OpenBackupsCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The batch queued, opened or dropped connections: the notice and its [중지] follow.</summary>
    private void OnBatchChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsBatchRunning));
        OnPropertyChanged(nameof(BatchNotice));
        StopBatchCommand.NotifyCanExecuteChanged();
    }

    private void OnSessionsChanged(object? sender, EventArgs e)
    {
        foreach (var connection in Flatten(Items).OfType<ConnectionItemViewModel>())
        {
            connection.State = _workspace.GetState(connection.Id);
        }
    }

    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_rebuilding)
        {
            return;
        }

        switch (sender, e.PropertyName)
        {
            case (ConnectionTreeItemViewModel { IsSelected: true } item, nameof(ConnectionTreeItemViewModel.IsSelected)):
                if (!_gesture)
                {
                    // The tree moved its current row (arrow keys, a plain click, UI Automation): a single selection.
                    SelectOnly(item);
                }

                break;
            case (FolderItemViewModel folder, nameof(FolderItemViewModel.IsExpanded)) when !IsSearching:
                if (folder.IsExpanded)
                {
                    _collapsed.Remove(folder.Id);
                }
                else
                {
                    _collapsed.Add(folder.Id);
                }

                break;
        }
    }

    private void Rebuild()
    {
        _rebuilding = true;
        try
        {
            var catalog = _catalogService.Catalog;
            var matches = IsSearching ? catalog.Search(SearchText).Select(c => c.Id).ToHashSet() : null;
            var roots = Mode == ConnectionListMode.Recent ? BuildRecent(matches) : Build(null, null, matches);
            Items = new ObservableCollection<ConnectionTreeItemViewModel>(roots);

            var all = Flatten(roots).ToList();
            var current = (_selectionId is Guid id ? all.Find(item => item.Id == id) : null)
                ?? (IsSearching ? all.Find(item => item is ConnectionItemViewModel) : null);

            // Rows that are not in the list any more (deleted, filtered out) leave the selection.
            _selection.IntersectWith(all.Select(item => item.Id));
            if (current is not null && _selection.Count == 0)
            {
                _selection.Add(current.Id);
                _anchorId = current.Id;
            }

            if (current is not null)
            {
                current.IsSelected = true;
            }

            _selectionId = current?.Id;
            SelectedItem = current;
            RefreshMarks();
        }
        finally
        {
            _rebuilding = false;
        }

        OnSelectionChanged();
        OnPropertyChanged(nameof(IsCatalogEmpty));
        OnPropertyChanged(nameof(CanOfferImport));
        OnPropertyChanged(nameof(HasNoResults));
        OnPropertyChanged(nameof(HasNoRecent));
        OnPropertyChanged(nameof(IsSearching));
    }

    private List<ConnectionTreeItemViewModel> Build(Guid? parentId, FolderItemViewModel? parent, HashSet<Guid>? matches)
    {
        var result = new List<ConnectionTreeItemViewModel>();
        foreach (var node in _catalogService.Catalog.GetChildren(parentId))
        {
            ConnectionTreeItemViewModel item;
            switch (node)
            {
                case FolderNode folderNode:
                    var folder = new FolderItemViewModel(folderNode, parent);
                    var children = Build(folderNode.Id, folder, matches);
                    if (matches is not null && children.Count == 0)
                    {
                        continue;
                    }

                    foreach (var child in children)
                    {
                        folder.Children.Add(child);
                    }

                    folder.ConnectionCount = CountConnections(children);
                    folder.IsExpanded = matches is not null || !_collapsed.Contains(folderNode.Id);
                    item = folder;
                    break;
                case ConnectionNode connection:
                    if (matches is not null && !matches.Contains(connection.Id))
                    {
                        continue;
                    }

                    item = new ConnectionItemViewModel(connection, parent, _workspace.GetState(connection.Id), null);
                    break;
                default:
                    continue;
            }

            item.PropertyChanged += OnItemPropertyChanged;
            result.Add(item);
        }

        return result;
    }

    /// <summary>The recent view (D8): the saved recent connections that still exist, most recent first, with their folders.</summary>
    private List<ConnectionTreeItemViewModel> BuildRecent(HashSet<Guid>? matches)
    {
        var result = new List<ConnectionTreeItemViewModel>();
        foreach (var id in _settings.Current.RecentConnectionIds)
        {
            if (_catalogService.Catalog.Find(id) is not ConnectionNode node || (matches is not null && !matches.Contains(id)))
            {
                continue;
            }

            var item = new ConnectionItemViewModel(node, null, _workspace.GetState(id), FolderPathOf(node));
            item.PropertyChanged += OnItemPropertyChanged;
            result.Add(item);
            if (result.Count == AppSettings.MaxRecentConnections)
            {
                break;
            }
        }

        return result;
    }
}
