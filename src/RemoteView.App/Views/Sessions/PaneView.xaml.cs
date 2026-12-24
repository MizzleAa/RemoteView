using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using RemoteView.App.Interop;
using RemoteView.App.Sessions;

namespace RemoteView.App.Views.Sessions;

/// <summary>
/// A pane: tab strip (click selects, middle click closes, drag moves the tab to any pane's strip — in any window of the
/// app, LY-03/LY-07 — and a tab dropped outside the app opens in a detached window) and the session views of the pane.
/// <see cref="SyncSessions"/> keeps the stack equal to the pane's sessions; only the selected session is visible, the
/// others are Collapsed (their HWNDs stay where they are). The same view is the content of a detached window.
/// </summary>
public partial class PaneView
{
    /// <summary>Drag data format of a tab (in-process only).</summary>
    private const string TabFormat = "RemoteView.SessionTab";

    private readonly SessionViewRegistry _views;
    private Point? _dragStart;
    private SessionViewModel? _dragSession;

    /// <summary>Where the pointer held the dragged tab (tab coordinates): the new window's tab ends up under it.</summary>
    private Point _dragGrip;

    /// <summary>Whether the running tab drag was cancelled — Esc or a second mouse button (no drop either, and no detach).</summary>
    private readonly TabDragCancelLatch _drag = new();

    public PaneView(PaneViewModel viewModel, SessionViewRegistry views)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(views);
        ViewModel = viewModel;
        _views = views;
        DataContext = viewModel;
        InitializeComponent();
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        UpdateEmptyFrame(dropTarget: false);
    }

    public PaneViewModel ViewModel { get; }

    /// <summary>
    /// Makes the stack hold exactly the views of the pane's sessions: a view that belongs to another pane is taken from
    /// there (its WindowsFormsHost HWND is reparented, not recreated). Visibility is set before a view is added.
    /// </summary>
    public void SyncSessions()
    {
        var wanted = ViewModel.Sessions.Select(_views.GetOrCreate).ToList();
        foreach (var view in wanted)
        {
            view.Visibility = ReferenceEquals(view.ViewModel, ViewModel.SelectedSession) ? Visibility.Visible : Visibility.Collapsed;
            if (!ReferenceEquals(view.Parent, SessionStack))
            {
                (view.Parent as Panel)?.Children.Remove(view);
                SessionStack.Children.Add(view);
            }
        }

        foreach (var stale in SessionStack.Children.OfType<SessionView>().Where(view => !wanted.Contains(view)).ToList())
        {
            SessionStack.Children.Remove(stale);
        }
    }

    /// <summary>The pane is going away (fewer panes): its sessions were already moved to another pane.</summary>
    public void Clear()
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        SessionStack.Children.Clear();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PaneViewModel.IsActivePane) or nameof(PaneViewModel.IsSplit))
        {
            UpdateEmptyFrame(dropTarget: false);
        }
    }

    // ----- Tabs -----

    private static SessionViewModel? SessionOf(object sender) => (sender as FrameworkElement)?.DataContext as SessionViewModel;

    private void OnTabClick(object sender, RoutedEventArgs e)
    {
        if (SessionOf(sender) is { } session)
        {
            ViewModel.Select(session);
        }
    }

    private void OnTabMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle && SessionOf(sender) is { } session)
        {
            e.Handled = true;
            _ = ViewModel.CloseAsync(session);
        }
    }

    private void OnTabToolTipOpening(object sender, ToolTipEventArgs e) => SessionOf(sender)?.RefreshTimes();

    private void OnTabPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Not from the close button inside the tab.
        if (e.OriginalSource is DependencyObject source && FindAncestor<Wpf.Ui.Controls.Button>(source) is not null)
        {
            _dragStart = null;
            return;
        }

        _dragStart = e.GetPosition(this);
        _dragSession = SessionOf(sender);
        _dragGrip = sender is IInputElement tab ? e.GetPosition(tab) : default;
    }

    private void OnTabPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // A click, not a drag: forget the press so a later drag over this tab does not pick it up.
        _dragStart = null;
        _dragSession = null;
    }

    private void OnTabPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || _dragSession is not { } session || e.LeftButton != MouseButtonState.Pressed
            || !ReferenceEquals(SessionOf(sender), session))
        {
            return;
        }

        var delta = e.GetPosition(this) - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragStart = null;
        _dragSession = null;
        if (sender is UIElement tab)
        {
            // The tab button captured the mouse on press; release it so the drop does not end in a click.
            tab.ReleaseMouseCapture();
            _drag.Start();

            // The returned effect does not tell where the tab went (another app may accept any drag): unless the drag
            // was cancelled, the drop point decides (TabDragRules.ShouldDetach, LY-07).
            _ = DragDrop.DoDragDrop(tab, new DataObject(TabFormat, session), DragDropEffects.Move);
            if (NativeMethods.TryGetCursor(out var cursor)
                && _drag.ShouldDetach(session.IsClosing, NativeMethods.IsOwnWindowAt(cursor)))
            {
                DetachAt(session, cursor);
            }
        }
    }

    /// <summary>
    /// WPF ends the drag as cancelled on Esc or a second mouse button, with no drop: remember it, so the tab is not
    /// detached either (<see cref="TabDragRules.IsCancel"/>, review fix m8).
    /// </summary>
    private void OnTabQueryContinueDrag(object sender, QueryContinueDragEventArgs e) => _drag.Query(e.EscapePressed, e.KeyStates);

    /// <summary>
    /// LY-07: a tab drag ended outside the app (<see cref="TabDragRules.ShouldDetach"/>) — also over another app's window
    /// that accepted the drag. The session opens in a new detached window with this pane's size, placed so its tab sits
    /// under the pointer where the pointer held it, inside the work area of the monitor of the drop point
    /// (<see cref="ScreenRect.FitInto"/>). The only tab of a detached window moves its window there instead.
    /// </summary>
    private void DetachAt(SessionViewModel session, NativeMethods.CursorPoint cursor)
    {
        if (PresentationSource.FromVisual(this) is null)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var chrome = FloatingSessionWindow.ChromeHeight;
        var strip = Resource<GridLength>("RV.Size.TabStrip").Value;
        var tab = Resource<double>("RV.Size.Tab");
        var padding = Resource<Thickness>("RV.TabStrip.Padding");

        // The new window: title bar, then this pane's tab strip whose first tab (bottom-aligned in the strip) is the dragged
        // one; the pane keeps its size (the remote desktop does not have to change its resolution).
        var gripX = padding.Left + _dragGrip.X;
        var gripY = chrome + (strip - tab) + _dragGrip.Y;
        // On the monitor of the drop point: near its edge the window moves in to fit there (still over the drop point)
        // instead of jumping to the neighboring monitor that a window of this size would mostly cover.
        var bounds = NativeMethods.FitToWorkArea(
            new ScreenRect(
                (int)Math.Round(cursor.X - (gripX * dpi.DpiScaleX)),
                (int)Math.Round(cursor.Y - (gripY * dpi.DpiScaleY)),
                (int)Math.Round(ActualWidth * dpi.DpiScaleX),
                (int)Math.Round((ActualHeight + chrome) * dpi.DpiScaleY)),
            cursor);

        if (ViewModel.IsFloating && ViewModel.Sessions.Count == 1 && Window.GetWindow(this) is FloatingSessionWindow own)
        {
            own.MoveTo(bounds);
            return;
        }

        ViewModel.Detach(session, bounds);
    }

    private static T Resource<T>(string key) => (T)Application.Current.FindResource(key);

    /// <summary>A tab dropped into this pane from another window: this window comes to the front with it (LY-07).</summary>
    private void ActivateOwnWindow()
    {
        if (Window.GetWindow(this) is { IsActive: false, IsVisible: true } window)
        {
            window.Activate();
        }
    }

    private void OnTabsMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // Wheel scrolls the tabs sideways when they do not fit.
        if (TabScroller.ScrollableWidth > 0)
        {
            TabScroller.ScrollToHorizontalOffset(TabScroller.HorizontalOffset - e.Delta);
            e.Handled = true;
        }
    }

    // A click on the strip background or on an empty pane (tabs handle their own clicks) makes the pane active.
    private void OnStripMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => ViewModel.Activate();

    // A click on a status screen (any button) makes its pane active; the click itself goes on as usual.
    private void OnSessionAreaPreviewMouseDown(object sender, MouseButtonEventArgs e) => ViewModel.Activate(focus: false);

    /// <summary>
    /// A click into an in-app Google Remote page gives it the focus, but the click goes to the browser's own window, which
    /// may not report WM_PARENTNOTIFY: the page's GotFocus (raised by the WebView2 from its controller) makes the pane
    /// active instead — the focus is already where the user put it (GR.md §5.7). Not the page of a hidden tab: nobody
    /// clicked it — Windows gives the focus back to a page that a new tab covers — and taking that for the user's click would
    /// end the wait for the new tab (re-review fix N1, §9.7).
    /// </summary>
    private void OnSessionAreaGotFocus(object sender, RoutedEventArgs e)
    {
        if (SessionStack.Children.OfType<SessionView>().Any(view => view.IsVisible && view.IsWebHost(e.OriginalSource)))
        {
            ViewModel.Activate(focus: false);
        }
    }

    // ----- Drop on the tab strip: insertion line between tabs -----

    private void OnStripDragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(TabFormat) is not SessionViewModel)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        e.Effects = DragDropEffects.Move;
        e.Handled = true;
        var (_, x) = InsertionPoint(e.GetPosition(TabStrip));
        DropLine.Height = TabStrip.ActualHeight;
        Canvas.SetLeft(DropLine, Math.Max(0, x - (DropLine.Width / 2)));
        Canvas.SetTop(DropLine, 0);
        DropLine.Visibility = Visibility.Visible;
    }

    private void OnStripDragLeave(object sender, DragEventArgs e) => DropLine.Visibility = Visibility.Collapsed;

    private void OnStripDrop(object sender, DragEventArgs e)
    {
        DropLine.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(TabFormat) is SessionViewModel session)
        {
            e.Handled = true;
            var (index, _) = InsertionPoint(e.GetPosition(TabStrip));
            ViewModel.Drop(session, index);
            ActivateOwnWindow();
        }
    }

    /// <summary>Tab index before which a tab dropped at <paramref name="point"/> goes, and the x of that gap.</summary>
    private (int Index, double X) InsertionPoint(Point point)
    {
        var count = Tabs.Items.Count;
        var lastRight = TabScroller.Padding.Left;
        for (var index = 0; index < count; index++)
        {
            if (Tabs.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement container || !container.IsVisible)
            {
                continue;
            }

            var bounds = container.TransformToAncestor(TabStrip).TransformBounds(new Rect(container.RenderSize));
            if (point.X < bounds.Left + (bounds.Width / 2))
            {
                return (index, bounds.Left);
            }

            lastRight = bounds.Right;
        }

        return (count, lastRight);
    }

    // ----- Drop on an empty pane -----

    private void OnEmptyDragOver(object sender, DragEventArgs e)
    {
        var accepted = e.Data.GetData(TabFormat) is SessionViewModel;
        e.Effects = accepted ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
        UpdateEmptyFrame(accepted);
    }

    private void OnEmptyDragLeave(object sender, DragEventArgs e) => UpdateEmptyFrame(dropTarget: false);

    private void OnEmptyDrop(object sender, DragEventArgs e)
    {
        UpdateEmptyFrame(dropTarget: false);
        if (e.Data.GetData(TabFormat) is SessionViewModel session)
        {
            e.Handled = true;
            ViewModel.Drop(session, 0);
            ActivateOwnWindow();
        }
    }

    /// <summary>The dashed frame of an empty pane: accent while it is the active pane (new sessions open here) or a drop target.</summary>
    private void UpdateEmptyFrame(bool dropTarget)
    {
        var accent = dropTarget || (ViewModel.IsActivePane && ViewModel.IsSplit);
        EmptyFrame.SetResourceReference(Shape.StrokeProperty, accent ? "RV.Color.Accent" : "RV.Color.Divider");
        if (dropTarget)
        {
            EmptyFrame.SetResourceReference(Shape.FillProperty, "RV.Color.SubtleFill");
        }
        else
        {
            EmptyFrame.Fill = Brushes.Transparent;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? element)
        where T : DependencyObject
    {
        for (var current = element; current is not null; current = current is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current))
        {
            if (current is T match)
            {
                return match;
            }
        }

        return null;
    }
}
