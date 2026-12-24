using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.ViewModels.Modals;

namespace RemoteView.App.Sessions;

/// <summary>
/// A detached session window (LY-07, DESIGN-SYSTEM §2.5): one pane of tabs, its title (the session it shows), the title
/// bar's "메인 창으로 합치기" and "세션 작업 (⋯)", and the same tab shortcuts as the main window (Ctrl+W, Ctrl+Tab,
/// Ctrl+Shift+Tab, Ctrl+., F11), which act on this window's session. Its modals are owned by this window
/// (<see cref="Owner"/>). Created and removed by <see cref="SessionWorkspace"/>; no WPF types. UI thread only.
/// </summary>
public sealed partial class FloatingWindowViewModel : ObservableObject
{
    private readonly SessionWorkspace _workspace;
    private readonly IDialogService _dialogs;
    private SessionViewModel? _titled;
    private bool _detached;

    /// <summary>The title bar text: the name of the session the window shows.</summary>
    [ObservableProperty]
    private string _title = Strings.App_Title;

    /// <summary>The window title (taskbar, Alt+Tab): "{session} — RemoteView".</summary>
    [ObservableProperty]
    private string _windowTitle = Strings.App_Title;

    internal FloatingWindowViewModel(Guid id, PaneViewModel pane, ScreenRect? bounds, SessionWorkspace workspace, IDialogService dialogs)
    {
        Id = id;
        Pane = pane;
        Bounds = bounds;
        _workspace = workspace;
        _dialogs = dialogs;
        pane.PropertyChanged += OnPanePropertyChanged;
        workspace.SessionsChanged += OnSessionsChanged;
        workspace.PropertyChanged += OnWorkspacePropertyChanged;
        Retitle();
    }

    /// <summary>The window should come to the front: its session was opened again from the connection list (SS-02).</summary>
    public event EventHandler? ActivationRequested;

    /// <summary>The window's session released the keyboard focus (Ctrl+Alt+← / →): the window moves it to its title bar.</summary>
    public event EventHandler? FocusReleased;

    /// <summary>The window's full-screen session asked to minimize the window (connection bar).</summary>
    public event EventHandler? MinimizeRequested;

    public Guid Id { get; }

    /// <summary>The window's only pane (its tab strip and sessions).</summary>
    public PaneViewModel Pane { get; }

    /// <summary>Where the window opens (physical pixels), or null for a default place on the main window.</summary>
    public ScreenRect? Bounds { get; }

    /// <summary>Modals opened from this window are centered on it and dim it.</summary>
    public DialogOwner Owner => DialogOwner.ForWindow(Id);

    /// <summary>The session the window shows (its selected tab).</summary>
    public SessionViewModel? Session => Pane.SelectedSession;

    /// <summary>The app exit was confirmed: the window closes with the others and hands nothing over.</summary>
    public bool IsAppShuttingDown => _workspace.IsShuttingDown;

    /// <summary>The window became the active window: its session is the active session now (sidebar, F11, accent).</summary>
    public void OnActivated() => _workspace.OnFloatingWindowActivated(this);

    /// <summary>
    /// The user closed the window (✕, Alt+F4, the taskbar): its sessions go back to the main window, still connected.
    /// Called while the window is closing, before it is destroyed, so the session windows are moved out of it first.
    /// </summary>
    public void ReturnToMain() => _workspace.MergeFloating(this);

    /// <summary>The user moved or resized the window (physical pixels, normal state).</summary>
    public void ReportBounds(ScreenRect bounds) => _workspace.UpdateFloatingBounds(this, bounds);

    internal void RequestActivation() => ActivationRequested?.Invoke(this, EventArgs.Empty);

    internal void RaiseFocusReleased() => FocusReleased?.Invoke(this, EventArgs.Empty);

    internal void RaiseMinimizeRequested() => MinimizeRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>The window left the layout: stop following the workspace.</summary>
    internal void Detach()
    {
        if (_detached)
        {
            return;
        }

        _detached = true;
        Pane.PropertyChanged -= OnPanePropertyChanged;
        _workspace.SessionsChanged -= OnSessionsChanged;
        _workspace.PropertyChanged -= OnWorkspacePropertyChanged;
        Follow(null);
    }

    private bool IsOpen => !_detached && !_workspace.IsShuttingDown;

    private bool CanMerge() => IsOpen;

    private bool CanUseSession() => IsOpen && Session is { IsClosing: false };

    /// <summary>Full screen is an RDP feature (Google Remote has none in the app, GR-09).</summary>
    private bool CanToggleFullScreen() => IsOpen && Session is { IsConnected: true, IsClosing: false, Rdp: not null };

    private bool CanSwitchTabs() => IsOpen && Pane.Sessions.Count > 1;

    /// <summary>"메인 창으로 합치기": the window closes and its sessions join the main window's active pane.</summary>
    [RelayCommand(CanExecute = nameof(CanMerge))]
    private void Merge() => _workspace.MergeFloating(this);

    /// <summary>
    /// "세션 작업 (⋯)" and Ctrl+.: the session actions of this window's session, over this window; the chosen action runs
    /// after the modal closed, with the same owner (an editor opened from there stays on this window). Concurrent like the
    /// sidebar's: a chosen "탭 닫기" may wait for its session to disconnect.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUseSession), AllowConcurrentExecutions = true)]
    private async Task OpenSessionActionsAsync()
    {
        if (Session is not { IsClosing: false } session || _dialogs.IsModalOpen || !IsOpen)
        {
            return;
        }

        SessionActionsViewModel? actions = null;
        await _dialogs.ShowModalAsync<SessionActionsViewModel>(
            vm =>
            {
                vm.Initialize(session);
                actions = vm;
            },
            Owner);
        if (actions?.Chosen is { } chosen)
        {
            await _workspace.RunAsync(session, chosen, actions.ChosenPaneId, Owner);
        }
    }

    /// <summary>F11 in this window: full screen of its session (connected only), on this window's monitor.</summary>
    [RelayCommand(CanExecute = nameof(CanToggleFullScreen))]
    private void ToggleFullScreen()
    {
        if (CanToggleFullScreen() && Session is { Rdp: { } rdp } session)
        {
            rdp.SetFullScreen(!session.IsFullScreen);
        }
    }

    [RelayCommand(CanExecute = nameof(CanSwitchTabs))]
    private void NextTab() => _workspace.ActivateNext(Pane, forward: true);

    [RelayCommand(CanExecute = nameof(CanSwitchTabs))]
    private void PreviousTab() => _workspace.ActivateNext(Pane, forward: false);

    /// <summary>Ctrl+W in this window: closes its shown tab (concurrent, like the main window's).</summary>
    [RelayCommand(CanExecute = nameof(CanUseSession), AllowConcurrentExecutions = true)]
    private Task CloseTabAsync() => Session is { } session ? _workspace.CloseAsync(session) : Task.CompletedTask;

    private void OnPanePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PaneViewModel.SelectedSession))
        {
            OnPropertyChanged(nameof(Session));
            Retitle();
            Refresh();
        }
        else if (e.PropertyName == nameof(PaneViewModel.IsEmpty))
        {
            // Raised on every change of the tabs: Ctrl+Tab needs two of them.
            Refresh();
        }
    }

    private void OnSessionsChanged(object? sender, EventArgs e) => Refresh();

    private void OnWorkspacePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SessionWorkspace.IsShuttingDown))
        {
            Refresh();
        }
    }

    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SessionViewModel.Title))
        {
            Retitle();
        }
    }

    private void Retitle()
    {
        Follow(Session);
        Title = Session?.Title ?? Strings.App_Title;
        WindowTitle = Session is { } session
            ? string.Format(CultureInfo.CurrentCulture, Strings.Floating_WindowTitle, session.Title)
            : Strings.App_Title;
    }

    /// <summary>Follows the title of the shown session (a rename in the catalog, "연결 저장").</summary>
    private void Follow(SessionViewModel? session)
    {
        if (ReferenceEquals(_titled, session))
        {
            return;
        }

        if (_titled is not null)
        {
            _titled.PropertyChanged -= OnSessionPropertyChanged;
        }

        _titled = session;
        if (session is not null)
        {
            session.PropertyChanged += OnSessionPropertyChanged;
        }
    }

    private void Refresh()
    {
        MergeCommand.NotifyCanExecuteChanged();
        OpenSessionActionsCommand.NotifyCanExecuteChanged();
        ToggleFullScreenCommand.NotifyCanExecuteChanged();
        NextTabCommand.NotifyCanExecuteChanged();
        PreviousTabCommand.NotifyCanExecuteChanged();
        CloseTabCommand.NotifyCanExecuteChanged();
    }
}
