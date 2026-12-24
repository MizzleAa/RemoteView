using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using RemoteView.App.Resources;

namespace RemoteView.App.Sessions;

/// <summary>
/// One pane (a tab group, LY-02) as the views see it: its sessions in tab order and the one it shows. A pane of the main
/// window, or the only pane of a detached window (LY-07, <see cref="IsFloating"/>). Kept in sync with
/// <see cref="LayoutService"/> by <see cref="SessionWorkspace"/>; the instance lives as long as the pane id.
/// </summary>
public sealed partial class PaneViewModel : ObservableObject
{
    private readonly SessionWorkspace _workspace;

    [ObservableProperty]
    private int _index;

    /// <summary>Where the pane is in the current preset ("왼쪽", "오른쪽 위", …), or "분리된 창".</summary>
    [ObservableProperty]
    private string _label = string.Empty;

    [ObservableProperty]
    private SessionViewModel? _selectedSession;

    /// <summary>
    /// The active pane of its window: for the main window the pane where new sessions open (an empty one is outlined in
    /// the accent color), a detached window's only pane always. The accent underline of a tab follows
    /// <see cref="SessionViewModel.IsActive"/> instead (the session activated last, in any window).
    /// </summary>
    [ObservableProperty]
    private bool _isActivePane;

    /// <summary>More than one pane is on screen (the active pane is then marked).</summary>
    [ObservableProperty]
    private bool _isSplit;

    internal PaneViewModel(Guid id, SessionWorkspace workspace, bool isFloating = false)
    {
        Id = id;
        _workspace = workspace;
        IsFloating = isFloating;
        Sessions.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    public Guid Id { get; }

    /// <summary>The pane of a detached window (LY-07), not one of the main window.</summary>
    public bool IsFloating { get; }

    /// <summary>The sessions of this pane in tab order.</summary>
    public ObservableCollection<SessionViewModel> Sessions { get; } = [];

    public bool IsEmpty => Sessions.Count == 0;

    /// <summary>Position names per preset (also used by "다른 패널로 이동").</summary>
    public static string LabelFor(LayoutPreset preset, int index) => (preset, index) switch
    {
        (LayoutPreset.Columns2, 0) => Strings.Pane_Left,
        (LayoutPreset.Columns2, _) => Strings.Pane_Right,
        (LayoutPreset.Rows2, 0) => Strings.Pane_Top,
        (LayoutPreset.Rows2, _) => Strings.Pane_Bottom,
        (LayoutPreset.OnePlusTwo, 0) => Strings.Pane_Left,
        (LayoutPreset.OnePlusTwo, 1) => Strings.Pane_RightTop,
        (LayoutPreset.OnePlusTwo, _) => Strings.Pane_RightBottom,
        (LayoutPreset.Grid2x2, 0) => Strings.Pane_LeftTop,
        (LayoutPreset.Grid2x2, 1) => Strings.Pane_RightTop,
        (LayoutPreset.Grid2x2, 2) => Strings.Pane_LeftBottom,
        (LayoutPreset.Grid2x2, _) => Strings.Pane_RightBottom,
        _ => Strings.Pane_Single,
    };

    /// <summary>Shows a tab of this pane and focuses it (tab click).</summary>
    public void Select(SessionViewModel session) => _workspace.Activate(session);

    /// <summary>Makes this pane the active one (click on its tab strip, on an empty pane, or into its session).</summary>
    public void Activate(bool focus = true) => _workspace.ActivatePane(this, focus);

    /// <summary>
    /// Drops a dragged tab here at <paramref name="insertIndex"/> (0…tab count, counted before the dragged tab leaves
    /// its place). Within the same pane this reorders the tabs; from another window it moves the session here (LY-07).
    /// </summary>
    public void Drop(SessionViewModel session, int insertIndex)
    {
        ArgumentNullException.ThrowIfNull(session);
        var current = Sessions.IndexOf(session);
        var index = current >= 0 && insertIndex > current ? insertIndex - 1 : insertIndex;
        _workspace.MoveSession(session, this, index);
    }

    /// <summary>LY-07: a tab of this pane was dropped outside the app — it opens in a new detached window at <paramref name="bounds"/>.</summary>
    public void Detach(SessionViewModel session, ScreenRect bounds)
    {
        ArgumentNullException.ThrowIfNull(session);
        _workspace.DetachSession(session, bounds);
    }

    public Task CloseAsync(SessionViewModel session) => _workspace.CloseAsync(session);
}
