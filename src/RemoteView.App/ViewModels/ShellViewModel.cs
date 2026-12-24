using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.App.ViewModels.Modals.List;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.App.ViewModels;

/// <summary>
/// Main window: title with the active session (SH-04), the left sidebar (SH-01), the empty state with recent
/// connections (SH-03), tab shortcuts and the exit confirmation (SS-11). Every sidebar command opens a modal through
/// <see cref="IDialogService"/>; the button that opened it shows the active bar until the modal closes. Once the exit
/// is confirmed the sidebar and the commands that open something are disabled. When the connection file could not be
/// read at startup it offers to restore a backup (CM-11).
/// </summary>
public sealed partial class ShellViewModel : ObservableObject
{
    /// <summary>Recent connections shown on the empty state.</summary>
    public const int RecentLimit = 5;

    private readonly IDialogService _dialogs;
    private readonly SessionWorkspace _workspace;
    private readonly ICatalogService _catalog;
    private readonly IAppSettingsService _settings;
    private readonly IConnectionBackupStore _backups;
    private readonly IFileDialogService _files;
    private readonly ILogger<ShellViewModel> _logger;

    /// <summary>Window and title bar text: "RemoteView — {active session}".</summary>
    [ObservableProperty]
    private string _title = Strings.App_Title;

    /// <summary>The sidebar button whose modal is open (null when none).</summary>
    [ObservableProperty]
    private SidebarItemKind? _activeItem;

    public ShellViewModel(
        IDialogService dialogs,
        SessionWorkspace workspace,
        ICatalogService catalog,
        IAppSettingsService settings,
        IConnectionBackupStore backups,
        IFileDialogService files,
        ILogger<ShellViewModel> logger)
    {
        _dialogs = dialogs;
        _workspace = workspace;
        _catalog = catalog;
        _settings = settings;
        _backups = backups;
        _files = files;
        _logger = logger;

        Connections = new(SidebarItemKind.Connections, Strings.Sidebar_Connections, Strings.Shortcut_Connections, OpenConnectionsCommand);
        NewConnection = new(SidebarItemKind.NewConnection, Strings.Sidebar_NewConnection, Strings.Shortcut_NewConnection, NewConnectionCommand);
        QuickConnect = new(SidebarItemKind.QuickConnect, Strings.Sidebar_QuickConnect, Strings.Shortcut_QuickConnect, QuickConnectCommand);
        Layout = new(SidebarItemKind.Layout, Strings.Sidebar_Layout, Strings.Shortcut_Layout, OpenLayoutCommand);
        SessionActions = new(SidebarItemKind.SessionActions, Strings.Sidebar_SessionActions, Strings.Shortcut_SessionActions, OpenSessionActionsCommand);
        FullScreen = new(SidebarItemKind.FullScreen, Strings.Sidebar_FullScreen, Strings.Shortcut_FullScreen, ToggleFullScreenCommand);
        Settings = new(SidebarItemKind.Settings, Strings.Sidebar_Settings, Strings.Shortcut_Settings, OpenSettingsCommand);
        SidebarItems = [Connections, NewConnection, QuickConnect, Layout, SessionActions, FullScreen, Settings];

        _workspace.SessionsChanged += OnSessionsChanged;
        _workspace.PropertyChanged += OnWorkspacePropertyChanged;
        _catalog.Catalog.Changed += OnCatalogChanged;
        _catalog.ReadOnlyChanged += OnReadOnlyChanged;
        _settings.Changed += OnSettingsChanged;
        RefreshRecents();
    }

    public SidebarItemViewModel Connections { get; }

    public SidebarItemViewModel NewConnection { get; }

    public SidebarItemViewModel QuickConnect { get; }

    public SidebarItemViewModel Layout { get; }

    public SidebarItemViewModel SessionActions { get; }

    public SidebarItemViewModel FullScreen { get; }

    public SidebarItemViewModel Settings { get; }

    public IReadOnlyList<SidebarItemViewModel> SidebarItems { get; }

    public bool HasSessions => _workspace.HasSessions;

    /// <summary>The session area shows the empty state (no WPF content is ever drawn over a session).</summary>
    public bool ShowEmptyState => !_workspace.HasSessions;

    /// <summary>At least one saved connection exists (otherwise the empty state invites to create one).</summary>
    public bool HasConnections => _catalog.Catalog.Search(string.Empty).Count > 0;

    public bool CanCreateConnections => !_catalog.IsReadOnly;

    public ObservableCollection<RecentConnectionViewModel> RecentConnections { get; } = [];

    public bool HasRecentConnections => RecentConnections.Count > 0;

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private Task OpenConnectionsAsync() =>
        FromSidebarAsync(SidebarItemKind.Connections, () => _dialogs.ShowModalAsync<ConnectionListViewModel>());

    [RelayCommand(CanExecute = nameof(CanCreateConnection))]
    private Task NewConnectionAsync() =>
        FromSidebarAsync(SidebarItemKind.NewConnection, () => _dialogs.ShowModalAsync<ConnectionEditorViewModel>(vm => vm.InitializeNew(null)));

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private Task QuickConnectAsync() =>
        FromSidebarAsync(SidebarItemKind.QuickConnect, () => _dialogs.ShowModalAsync<QuickConnectViewModel>());

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private Task OpenLayoutAsync() =>
        FromSidebarAsync(SidebarItemKind.Layout, () => _dialogs.ShowModalAsync<LayoutViewModel>());

    /// <summary>
    /// Session actions of the active session — the session activated last, also when it is in a detached window
    /// (LY-07) — over the main window; the chosen action runs after the modal closed (an editor it opens stays on the main
    /// window). Concurrent: while a chosen "탭 닫기" waits for its session to disconnect, the sidebar button keeps working
    /// for the other tabs.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOpenSessionActions), AllowConcurrentExecutions = true)]
    private async Task OpenSessionActionsAsync()
    {
        if (_workspace.ActiveSession is not { } session || _dialogs.IsModalOpen)
        {
            return;
        }

        SessionActionsViewModel? actions = null;
        await FromSidebarAsync(SidebarItemKind.SessionActions, () => _dialogs.ShowModalAsync<SessionActionsViewModel>(
            vm =>
            {
                vm.Initialize(session);
                actions = vm;
            },
            DialogOwner.Main));
        if (actions?.Chosen is { } chosen)
        {
            await _workspace.RunAsync(session, chosen, actions.ChosenPaneId, DialogOwner.Main);
        }
    }

    /// <summary>Full screen of the active session, in any window (sidebar, F11 while the session has no focus).</summary>
    [RelayCommand(CanExecute = nameof(CanToggleFullScreen))]
    private void ToggleFullScreen() => _workspace.ToggleFullScreen();

    private bool CanToggleFullScreen() => _workspace.CanToggleFullScreen && !_workspace.IsShuttingDown;

    /// <summary>Ctrl+Tab in the main window: the tabs of its active pane (a detached window switches its own).</summary>
    [RelayCommand(CanExecute = nameof(HasSessions))]
    private void NextTab() => _workspace.ActivateNext(forward: true);

    [RelayCommand(CanExecute = nameof(HasSessions))]
    private void PreviousTab() => _workspace.ActivateNext(forward: false);

    /// <summary>
    /// Ctrl+W in the main window: its shown tab (a detached window closes its own). Concurrent: another tab can be closed
    /// while the previous one still waits for its disconnect.
    /// </summary>
    [RelayCommand(CanExecute = nameof(HasSessions), AllowConcurrentExecutions = true)]
    private Task CloseTabAsync() => _workspace.CloseActiveAsync();

    /// <summary>
    /// App exit (SS-11): with open sessions — those of the detached windows count too (LY-07) — asks "활성 세션 n개를 닫고
    /// 종료할까요?" and closes them all (CloseAsync → detach → Dispose), also waiting for tabs that were already closing. The
    /// main window closes the detached windows afterwards. With only closing tabs left it
    /// does not ask, it just waits for them. False when the user keeps the app open. Never throws (review fix m2): once
    /// the exit is confirmed a failure while closing the sessions is logged and the app still exits; a question that
    /// cannot be shown counts as yes, since the user asked to close the window.
    /// </summary>
    public async Task<bool> ConfirmExitAsync()
    {
        var count = _workspace.Sessions.Count(session => !session.IsClosing);
        if (count > 0 && !await AskToExitAsync(count))
        {
            return false;
        }

        try
        {
            await _workspace.CloseAllAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Closing the sessions failed; the app exits anyway");
        }

        return true;
    }

    /// <summary>
    /// After startup, when the connection file could not be read (read-only session): a damaged or newer file with at
    /// least one backup asks "백업에서 복원할까요?" and opens the settings' backups; otherwise (a locked file, no backup) it
    /// explains the read-only session as before.
    /// </summary>
    public async Task ReportLoadFailureAsync()
    {
        if (_catalog.LoadFailure is not { } failure)
        {
            return;
        }

        if (!failure.CanRestoreFromBackup || !HasBackups())
        {
            await _dialogs.ShowErrorAsync(Strings.Error_CatalogLoadTitle, failure.UserMessage, failure.FilePath ?? failure.Message);
            return;
        }

        var message = failure.UserMessage + Environment.NewLine + Environment.NewLine + Strings.Backups_RestoreOffer;
        if (await _dialogs.ShowConfirmAsync(Strings.Error_CatalogLoadTitle, message, Strings.Backups_OfferConfirm))
        {
            await OpenSettingsAtAsync(SettingsSection.Backups);
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpen))]
    private Task OpenSettingsAsync() =>
        FromSidebarAsync(SidebarItemKind.Settings, () => _dialogs.ShowModalAsync<SettingsViewModel>());

    /// <summary>The settings modal at <paramref name="section"/>, with the sidebar's settings button marked.</summary>
    private Task OpenSettingsAtAsync(SettingsSection section) =>
        FromSidebarAsync(SidebarItemKind.Settings, () => _dialogs.ShowModalAsync<SettingsViewModel>(vm => vm.SelectedSection = section));

    private bool HasBackups()
    {
        try
        {
            return _backups.ListBackups().Count > 0;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Backups could not be listed");
            return false;
        }
    }

    /// <summary>
    /// "mRemoteNG에서 가져오기" on the first-run empty state (CM-09): the file dialog first, then the import modal (nothing
    /// opens when the dialog is cancelled).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCreateConnection))]
    private async Task ImportFromMremoteNgAsync()
    {
        if (_dialogs.IsModalOpen || _workspace.IsShuttingDown)
        {
            return;
        }

        var paths = ImportViewModel.PickSources(_files, ImportSource.MremoteNg);
        if (paths.Count > 0)
        {
            await _dialogs.ShowModalAsync<ImportViewModel>(vm => vm.Start(ImportSource.MremoteNg, paths));
        }
    }

    /// <summary>Connects to a recent connection (empty state).</summary>
    [RelayCommand(CanExecute = nameof(CanOpen))]
    private void OpenRecent(RecentConnectionViewModel? recent)
    {
        if (recent is not null && !_workspace.IsShuttingDown && _catalog.Catalog.Find(recent.Id) is ConnectionNode)
        {
            _workspace.Open(_catalog.Catalog.Resolve(recent.Id));
        }
    }

    /// <summary>The sidebar modals and the recent connections: not once the exit was confirmed (the sessions are closing).</summary>
    private bool CanOpen() => !_workspace.IsShuttingDown;

    private bool CanCreateConnection() => CanCreateConnections && CanOpen();

    private bool CanOpenSessionActions() => HasSessions && CanOpen();

    private async Task<bool> AskToExitAsync(int count)
    {
        var message = string.Format(CultureInfo.CurrentCulture, Strings.Exit_Message, count);
        try
        {
            return await _dialogs.ShowConfirmAsync(Strings.Exit_Title, message, Strings.Exit_Confirm);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The exit question could not be shown; exiting as the user asked");
            return true;
        }
    }

    /// <summary>
    /// Shows the modal of a sidebar button with the button marked active. Ignored while a modal is open and once the exit
    /// was confirmed (the commands are disabled then; a key binding or a direct call still lands here).
    /// </summary>
    private async Task FromSidebarAsync(SidebarItemKind kind, Func<Task<bool>> show)
    {
        if (_dialogs.IsModalOpen || _workspace.IsShuttingDown)
        {
            return;
        }

        ActiveItem = kind;
        try
        {
            await show();
        }
        finally
        {
            ActiveItem = null;
        }
    }

    partial void OnActiveItemChanged(SidebarItemKind? value)
    {
        foreach (var item in SidebarItems)
        {
            item.IsActive = item.Kind == value;
        }
    }

    private void OnSessionsChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(HasSessions));
        OnPropertyChanged(nameof(ShowEmptyState));
        OpenSessionActionsCommand.NotifyCanExecuteChanged();
        ToggleFullScreenCommand.NotifyCanExecuteChanged();
        NextTabCommand.NotifyCanExecuteChanged();
        PreviousTabCommand.NotifyCanExecuteChanged();
        CloseTabCommand.NotifyCanExecuteChanged();
        RefreshTitle();
    }

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SessionWorkspace.ActiveSession) or nameof(SessionWorkspace.MainActiveSession) or nameof(SessionWorkspace.CanToggleFullScreen))
        {
            ToggleFullScreenCommand.NotifyCanExecuteChanged();
            RefreshTitle();
        }
        else if (e.PropertyName == nameof(SessionWorkspace.IsShuttingDown))
        {
            // The exit was confirmed: the sidebar buttons, their shortcuts and the recent connections turn off.
            OpenConnectionsCommand.NotifyCanExecuteChanged();
            NewConnectionCommand.NotifyCanExecuteChanged();
            QuickConnectCommand.NotifyCanExecuteChanged();
            OpenLayoutCommand.NotifyCanExecuteChanged();
            OpenSessionActionsCommand.NotifyCanExecuteChanged();
            ToggleFullScreenCommand.NotifyCanExecuteChanged();
            OpenSettingsCommand.NotifyCanExecuteChanged();
            OpenRecentCommand.NotifyCanExecuteChanged();
            ImportFromMremoteNgCommand.NotifyCanExecuteChanged();
        }
    }

    /// <summary>A row of the recent list: the host, or "Google 원격" for a Google Remote connection (it has no host, GR-01).</summary>
    private static RecentConnectionViewModel Recent(ConnectionNode node) =>
        node.Protocol == ConnectionProtocol.GoogleRemote
            ? new RecentConnectionViewModel(node.Id, node.Name, Strings.Session_GoogleAddress, IsGoogleRemote: true)
            : new RecentConnectionViewModel(node.Id, node.Name, HostAddressParser.Format(node.Host, node.Port));

    /// <summary>The main window shows its own session ("RemoteView — web-01"); a detached window titles itself (LY-07).</summary>
    private void RefreshTitle() =>
        Title = _workspace.MainActiveSession is { } session
            ? string.Format(CultureInfo.CurrentCulture, Strings.App_TitleWithSession, session.Title)
            : Strings.App_Title;

    private void OnCatalogChanged(object? sender, CatalogChangedEventArgs e)
    {
        if (e.Kind is CatalogChangeKind.Removed)
        {
            // Deleted connections leave the recent list too (the event fires on the UI thread).
            _settings.RemoveRecentConnections(e.NodeIds);
        }

        OnPropertyChanged(nameof(HasConnections));
        RefreshRecents();
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => RefreshRecents();

    /// <summary>A restored backup ended the read-only session: new connections can be created again.</summary>
    private void OnReadOnlyChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(CanCreateConnections));
        NewConnectionCommand.NotifyCanExecuteChanged();
        ImportFromMremoteNgCommand.NotifyCanExecuteChanged();
    }

    private void RefreshRecents()
    {
        var recents = _settings.Current.RecentConnectionIds
            .Select(id => _catalog.Catalog.Find(id))
            .OfType<ConnectionNode>()
            .Take(RecentLimit)
            .Select(Recent)
            .ToList();
        if (recents.SequenceEqual(RecentConnections))
        {
            return;
        }

        RecentConnections.Clear();
        foreach (var recent in recents)
        {
            RecentConnections.Add(recent);
        }

        OnPropertyChanged(nameof(HasRecentConnections));
    }
}
