using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.Sessions;
using RemoteView.Core.Sessions;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>A pane the session can move to ("다른 패널로 이동").</summary>
public sealed record PaneTarget(Guid PaneId, int Index, string Label)
{
    public string AutomationId => "Modal.SessionActions.MoveTo." + Index.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// Session actions (SS-07, S): an info card (RDP: host, user, state, resolution, connected time; Google Remote: kind
/// ("Google 원격" — no way of opening since 2026-12-21), device, state, connected time) and the actions of a session. The
/// modal only records the choice; the caller runs it after the modal closed, when the session has the keyboard focus again
/// (Ctrl+Alt+Del and full screen need it). "새 창으로 분리" (LY-07) moves the session into a detached window; for a session
/// of a detached window "다른 패널로 이동" lists the main window's panes. Google Remote (D15) has no Ctrl+Alt+Del or full
/// screen; a browser window (A, the emergency way) offers "창으로 이동" and "앱 안에서 다시 열기" and calls reconnect and
/// disconnect "다시 열기" and "창 닫기", an in-app session (B) offers "브라우저로 열기" — the only way to an outside browser
/// window (no status screen offers it, review fix n4 of 2026-12-21).
/// </summary>
public sealed partial class SessionActionsViewModel : ModalViewModel
{
    private readonly SessionWorkspace _workspace;
    private readonly ICatalogService _catalog;

    /// <summary>The session is the only tab of its detached window: "새 창으로 분리" would only make the same window again.</summary>
    private bool _aloneInWindow;

    [ObservableProperty]
    private SessionViewModel? _session;

    public SessionActionsViewModel(SessionWorkspace workspace, ICatalogService catalog)
        : base("Modal.SessionActions", ModalSize.Small)
    {
        _workspace = workspace;
        _catalog = catalog;
        Title = Strings.SessionActions_Title;
        PrimaryText = null;
        SecondaryText = Strings.Common_Close;
    }

    /// <summary>
    /// Where the session can move: the other panes of the main window, or — for a session of a detached window — the main
    /// window's panes ("메인 창" when it has one pane). Empty with the tab preset in the main window.
    /// </summary>
    public IReadOnlyList<PaneTarget> MoveTargets { get; private set; } = [];

    public bool CanMove => MoveTargets.Count > 0;

    /// <summary>The session is in a detached window (LY-07).</summary>
    public bool IsDetached { get; private set; }

    /// <summary>The chosen action, or null when the modal was closed without one.</summary>
    public SessionAction? Chosen { get; private set; }

    /// <summary>The target pane of <see cref="SessionAction.Move"/>.</summary>
    public Guid? ChosenPaneId { get; private set; }

    public bool IsSaved => Session is { IsQuickConnection: false };

    /// <summary>A Google Remote session: its own info rows, no Ctrl+Alt+Del or full screen.</summary>
    public bool IsGoogleRemote => Session is { IsGoogleRemote: true };

    /// <summary>A Google Remote browser window (A): "창으로 이동", "앱 안에서 다시 열기", and "다시 열기" / "창 닫기".</summary>
    public bool IsBrowserWindow => Session is { IsExternal: true };

    /// <summary>An in-app Google Remote session (B): "브라우저로 열기".</summary>
    public bool IsInApp => Session is { IsGoogleRemote: true, IsExternal: false };

    public string UserText => Session?.UserName ?? Strings.SessionInfo_NoValue;

    public string ResolutionText => Session?.RemoteSizeText ?? Strings.SessionInfo_NoValue;

    public string ConnectedText => Session?.ConnectedForText ?? Strings.SessionInfo_NoValue;

    /// <summary>"Google 원격".</summary>
    public string KindText => Session?.KindText ?? Strings.SessionInfo_NoValue;

    /// <summary>"…1a2b3c4d" or "장치 목록".</summary>
    public string DeviceText => Session?.DeviceText ?? Strings.SessionInfo_NoValue;

    /// <summary>"다시 열기" for a browser window (it opens a new one), "다시 연결" otherwise.</summary>
    public string ReconnectText => IsBrowserWindow ? Strings.SessionActions_Reopen : Strings.SessionActions_Reconnect;

    /// <summary>"창 닫기" for a browser window (it closes the window it tracks), "연결 끊기" otherwise.</summary>
    public string DisconnectText => IsBrowserWindow ? Strings.SessionActions_CloseWindow : Strings.SessionActions_Disconnect;

    public void Initialize(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.RefreshTimes();
        var window = _workspace.WindowOf(session);
        IsDetached = window is not null;
        _aloneInWindow = window is { Pane.Sessions.Count: 1 };
        if (window is null)
        {
            var current = _workspace.Layout.PaneOf(session.Id)?.Id;
            MoveTargets = [.. _workspace.Panes.Where(pane => pane.Id != current).Select(pane => new PaneTarget(pane.Id, pane.Index, pane.Label))];
        }
        else
        {
            // From a detached window back into the main window: its panes by position, or the main window as a whole.
            MoveTargets = [.. _workspace.Panes.Select(pane => new PaneTarget(pane.Id, pane.Index, pane.IsSplit ? pane.Label : Strings.Pane_MainWindow))];
        }

        Session = session;
        OnPropertyChanged(nameof(IsDetached));
        OnPropertyChanged(nameof(MoveTargets));
        OnPropertyChanged(nameof(CanMove));
        DetachCommand.NotifyCanExecuteChanged();
    }

    public override void OnClosed()
    {
        if (Session is not null)
        {
            Session.PropertyChanged -= OnSessionPropertyChanged;
        }
    }

    partial void OnSessionChanged(SessionViewModel? oldValue, SessionViewModel? newValue)
    {
        if (oldValue is not null)
        {
            oldValue.PropertyChanged -= OnSessionPropertyChanged;
        }

        if (newValue is not null)
        {
            newValue.PropertyChanged += OnSessionPropertyChanged;
        }

        Refresh();
    }

    // The session can change while the modal is open (it connects, fails, gets saved).
    private void OnSessionPropertyChanged(object? sender, PropertyChangedEventArgs e) => Refresh();

    private void Refresh()
    {
        OnPropertyChanged(nameof(IsSaved));
        OnPropertyChanged(nameof(IsGoogleRemote));
        OnPropertyChanged(nameof(IsBrowserWindow));
        OnPropertyChanged(nameof(IsInApp));
        OnPropertyChanged(nameof(UserText));
        OnPropertyChanged(nameof(ResolutionText));
        OnPropertyChanged(nameof(ConnectedText));
        OnPropertyChanged(nameof(KindText));
        OnPropertyChanged(nameof(DeviceText));
        OnPropertyChanged(nameof(ReconnectText));
        OnPropertyChanged(nameof(DisconnectText));
        ReconnectCommand.NotifyCanExecuteChanged();
        DisconnectCommand.NotifyCanExecuteChanged();
        SendCtrlAltDelCommand.NotifyCanExecuteChanged();
        FullScreenCommand.NotifyCanExecuteChanged();
        BringToFrontCommand.NotifyCanExecuteChanged();
        OpenInBrowserCommand.NotifyCanExecuteChanged();
        ReopenInAppCommand.NotifyCanExecuteChanged();
        EditCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
        DetachCommand.NotifyCanExecuteChanged();
        CloseTabCommand.NotifyCanExecuteChanged();
    }

    private bool IsUsable => Session is { IsClosing: false };

    /// <summary>Not while disconnecting, nor while a browser window search is contested (it would only add another window, re-review fix).</summary>
    private bool CanReconnect() => IsUsable && Session!.State != SessionState.Disconnecting && !Session.IsWindowSearchContested;

    /// <summary>A browser window (A) can only close the window it tracks; the others disconnect while they connect or are connected.</summary>
    private bool CanDisconnect() => IsUsable && (IsBrowserWindow
        ? Session!.State == SessionState.Connected && Session.GoogleRemote is { CanBringToFront: true }
        : Session!.State is SessionState.Connecting or SessionState.LoggingOn or SessionState.Connected or SessionState.Reconnecting);

    /// <summary>RDP: Ctrl+Alt+Del also at the remote logon screen (a logon banner or a password change can ask for it).</summary>
    private bool CanSendCtrlAltDel() => IsUsable && Session!.Rdp is not null && Session.State is SessionState.LoggingOn or SessionState.Connected;

    /// <summary>RDP: full screen only once logged on (the ActiveX refuses it before).</summary>
    private bool CanFullScreen() => IsUsable && Session!.Rdp is not null && Session.IsConnected;

    /// <summary>(A) while its browser window is tracked.</summary>
    private bool CanBringToFront() => IsUsable && Session!.ShowsBringToFront;

    /// <summary>(B) at any time but while it disconnects.</summary>
    private bool CanOpenInBrowser() => IsUsable && IsInApp && Session!.State != SessionState.Disconnecting;

    /// <summary>(A) at any time: going back into the app is always possible (its window closes like with the tab).</summary>
    private bool CanReopenInApp() => IsUsable && IsBrowserWindow;

    private bool CanEdit() => IsUsable && IsSaved;

    private bool CanSave() => IsUsable && !IsSaved && !_catalog.IsReadOnly;

    /// <summary>LY-07: any session, except the only tab of a detached window (it already has its own window).</summary>
    private bool CanDetach() => IsUsable && !_aloneInWindow;

    private bool CanCloseTab() => IsUsable;

    private void Choose(SessionAction action, Guid? paneId = null)
    {
        Chosen = action;
        ChosenPaneId = paneId;
        Close(true);
    }

    [RelayCommand(CanExecute = nameof(CanReconnect))]
    private void Reconnect() => Choose(SessionAction.Reconnect);

    [RelayCommand(CanExecute = nameof(CanDisconnect))]
    private void Disconnect() => Choose(SessionAction.Disconnect);

    [RelayCommand(CanExecute = nameof(CanSendCtrlAltDel))]
    private void SendCtrlAltDel() => Choose(SessionAction.SendCtrlAltDel);

    [RelayCommand(CanExecute = nameof(CanFullScreen))]
    private void FullScreen() => Choose(SessionAction.FullScreen);

    /// <summary>"창으로 이동" (A): the browser window comes to the front.</summary>
    [RelayCommand(CanExecute = nameof(CanBringToFront))]
    private void BringToFront() => Choose(SessionAction.BringToFront);

    /// <summary>"브라우저로 열기" (B): this time in a browser window.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenInBrowser))]
    private void OpenInBrowser() => Choose(SessionAction.OpenInBrowser);

    /// <summary>"앱 안에서 다시 열기" (A): back in the app, in the same tab.</summary>
    [RelayCommand(CanExecute = nameof(CanReopenInApp))]
    private void ReopenInApp() => Choose(SessionAction.ReopenInApp);

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private void Edit() => Choose(SessionAction.Edit);

    [RelayCommand(CanExecute = nameof(CanSave))]
    private void Save() => Choose(SessionAction.Save);

    [RelayCommand]
    private void MoveTo(PaneTarget? target)
    {
        if (target is not null && IsUsable)
        {
            Choose(SessionAction.Move, target.PaneId);
        }
    }

    /// <summary>"새 창으로 분리" (LY-07): the session opens in its own window, still connected.</summary>
    [RelayCommand(CanExecute = nameof(CanDetach))]
    private void Detach() => Choose(SessionAction.Detach);

    [RelayCommand(CanExecute = nameof(CanCloseTab))]
    private void CloseTab() => Choose(SessionAction.Close);
}
