using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using RemoteView.App.Sessions;

namespace RemoteView.App.Views.Sessions;

/// <summary>
/// The session area's panes (docs/ARCHITECTURE.md §6.2): one Grid whose rows, columns and GridSplitters follow the
/// preset. <see cref="PaneView"/>s are reused by pane id, so a preset change only moves them between cells; session
/// views move between panes only when their session does. Splitters sit in their own grid cells (nothing is drawn
/// over a session) and a double click on one makes its panes equal again (LY-05).
/// </summary>
public sealed class LayoutHost : Grid
{
    private readonly SessionWorkspace _workspace;
    private readonly SessionViewRegistry _views;
    private readonly Dictionary<Guid, PaneView> _paneViews = [];
    private readonly List<GridSplitter> _splitters = [];
    private LayoutPreset? _builtPreset;
    private List<Guid> _builtPanes = [];

    public LayoutHost(SessionWorkspace workspace, SessionViewRegistry views)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(views);
        _workspace = workspace;
        _views = views;
        Focusable = false;
        AutomationProperties.SetAutomationId(this, "LayoutHost");
        workspace.LayoutChanged += (_, _) => Sync();
        Sync();
    }

    /// <summary>
    /// A mouse button went down at <paramref name="screenPoint"/> (physical pixels) inside a session's RDP window.
    /// WPF never sees that click, so the main window reports it (WM_PARENTNOTIFY) and the pane under it becomes active.
    /// </summary>
    public void ActivateAt(Point screenPoint)
    {
        if (!IsVisible || PresentationSource.FromVisual(this) is null)
        {
            return;
        }

        foreach (var pane in _paneViews.Values)
        {
            var local = pane.PointFromScreen(screenPoint);
            if (local.X >= 0 && local.Y >= 0 && local.X < pane.ActualWidth && local.Y < pane.ActualHeight)
            {
                pane.ViewModel.Activate(focus: false);
                return;
            }
        }
    }

    private static double Resource(string key) => (double)Application.Current.FindResource(key);

    private static GridLength Star => new(1, GridUnitType.Star);

    /// <summary>Follows the workspace: pane views, session views per pane, then the grid shape when it changed.</summary>
    private void Sync()
    {
        var panes = _workspace.Panes;
        foreach (var pane in panes)
        {
            if (!_paneViews.ContainsKey(pane.Id))
            {
                var view = new PaneView(pane, _views);
                _paneViews.Add(pane.Id, view);
                Children.Add(view);
            }
        }

        // Sessions first: views leaving a pane that disappears are taken by the pane that now holds them.
        foreach (var pane in panes)
        {
            _paneViews[pane.Id].SyncSessions();
        }

        foreach (var gone in _paneViews.Keys.Except(panes.Select(pane => pane.Id)).ToList())
        {
            var view = _paneViews[gone];
            view.Clear();
            Children.Remove(view);
            _paneViews.Remove(gone);
        }

        var ids = panes.Select(pane => pane.Id).ToList();
        if (_builtPreset != _workspace.Preset || !ids.SequenceEqual(_builtPanes))
        {
            Build(_workspace.Preset, [.. ids.Select(id => _paneViews[id])]);
            _builtPreset = _workspace.Preset;
            _builtPanes = ids;
        }
    }

    private void Build(LayoutPreset preset, IReadOnlyList<PaneView> panes)
    {
        foreach (var splitter in _splitters)
        {
            Children.Remove(splitter);
        }

        _splitters.Clear();
        RowDefinitions.Clear();
        ColumnDefinitions.Clear();

        switch (preset)
        {
            case LayoutPreset.Columns2:
                Columns();
                Place(panes, 0, 0, 0);
                Place(panes, 1, 0, 2);
                AddSplitter(GridResizeDirection.Columns, row: 0, column: 1, rowSpan: 1, columnSpan: 1);
                break;
            case LayoutPreset.Rows2:
                Rows();
                Place(panes, 0, 0, 0);
                Place(panes, 1, 2, 0);
                AddSplitter(GridResizeDirection.Rows, row: 1, column: 0, rowSpan: 1, columnSpan: 1);
                break;
            case LayoutPreset.OnePlusTwo:
                Columns();
                Rows();
                Place(panes, 0, 0, 0, rowSpan: 3);
                Place(panes, 1, 0, 2);
                Place(panes, 2, 2, 2);
                AddSplitter(GridResizeDirection.Columns, row: 0, column: 1, rowSpan: 3, columnSpan: 1);
                AddSplitter(GridResizeDirection.Rows, row: 1, column: 2, rowSpan: 1, columnSpan: 1);
                break;
            case LayoutPreset.Grid2x2:
                Columns();
                Rows();
                Place(panes, 0, 0, 0);
                Place(panes, 1, 0, 2);
                Place(panes, 2, 2, 0);
                Place(panes, 3, 2, 2);
                AddSplitter(GridResizeDirection.Columns, row: 0, column: 1, rowSpan: 3, columnSpan: 1);
                AddSplitter(GridResizeDirection.Rows, row: 1, column: 0, rowSpan: 1, columnSpan: 3);
                break;
            default:
                Place(panes, 0, 0, 0);
                break;
        }
    }

    private void Columns()
    {
        var min = Resource("RV.Size.PaneMinWidth");
        ColumnDefinitions.Add(new ColumnDefinition { Width = Star, MinWidth = min });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Resource("RV.Size.Splitter")) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = Star, MinWidth = min });
    }

    private void Rows()
    {
        var min = Resource("RV.Size.PaneMinHeight");
        RowDefinitions.Add(new RowDefinition { Height = Star, MinHeight = min });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(Resource("RV.Size.Splitter")) });
        RowDefinitions.Add(new RowDefinition { Height = Star, MinHeight = min });
    }

    private static void Place(IReadOnlyList<PaneView> panes, int index, int row, int column, int rowSpan = 1)
    {
        if (index >= panes.Count)
        {
            return;
        }

        var pane = panes[index];
        SetRow(pane, row);
        SetColumn(pane, column);
        SetRowSpan(pane, rowSpan);
        SetColumnSpan(pane, 1);
    }

    private void AddSplitter(GridResizeDirection direction, int row, int column, int rowSpan, int columnSpan)
    {
        var splitter = new GridSplitter
        {
            ResizeDirection = direction,
            ResizeBehavior = GridResizeBehavior.PreviousAndNext,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            ShowsPreview = false,
            Focusable = false,
            Cursor = direction == GridResizeDirection.Columns ? Cursors.SizeWE : Cursors.SizeNS,
        };
        splitter.SetResourceReference(StyleProperty, "RV.Splitter");
        AutomationProperties.SetAutomationId(splitter, direction == GridResizeDirection.Columns ? "LayoutHost.SplitterVertical" : "LayoutHost.SplitterHorizontal");
        SetRow(splitter, row);
        SetColumn(splitter, column);
        SetRowSpan(splitter, rowSpan);
        SetColumnSpan(splitter, columnSpan);
        splitter.MouseDoubleClick += (_, _) => Equalize(direction);
        _splitters.Add(splitter);
        Children.Add(splitter);
    }

    /// <summary>LY-05: a double click on a splitter makes its panes equal.</summary>
    private void Equalize(GridResizeDirection direction)
    {
        if (direction == GridResizeDirection.Columns)
        {
            foreach (var column in ColumnDefinitions.Where(column => column.Width.IsStar))
            {
                column.Width = Star;
            }
        }
        else
        {
            foreach (var row in RowDefinitions.Where(row => row.Height.IsStar))
            {
                row.Height = Star;
            }
        }
    }
}
