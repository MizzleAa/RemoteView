using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using RemoteView.App.ViewModels.Modals.List;

namespace RemoteView.App.Views.Modals;

/// <summary>
/// Connection list view. Code-behind is limited to what MVVM cannot express: focus moves (↓ from the search box),
/// the selection gestures of the tree (Ctrl/Shift + click or arrows, Ctrl+Space, Ctrl+A — the view model keeps the
/// selection, M4 R11), double-click on a row, the ⋯ menu, and drag-and-drop hit testing. The move itself is
/// <see cref="ConnectionListViewModel.MoveAsync"/>.
/// </summary>
public partial class ConnectionListView
{
    private const string DragFormat = "RemoteView.NodeId";

    private Point _dragStart;
    private ConnectionTreeItemViewModel? _dragCandidate;
    private ConnectionTreeItemViewModel? _dropTarget;

    public ConnectionListView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private ConnectionListViewModel? ViewModel => DataContext as ConnectionListViewModel;

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.OldValue is ConnectionListViewModel previous)
        {
            previous.PropertyChanged -= OnViewModelPropertyChanged;
        }

        if (e.NewValue is ConnectionListViewModel current)
        {
            current.PropertyChanged += OnViewModelPropertyChanged;
        }
    }

    // The tree is rebuilt after every change (rename, delete, move). When it had the keyboard focus, give the focus to
    // the newly selected row so the keyboard flow continues (also after a nested modal closes: logical focus).
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ConnectionListViewModel.Items) || Window.GetWindow(this) is not { } window)
        {
            return;
        }

        var focused = FocusManager.GetFocusedElement(window);
        if (focused is not TreeViewItem && !ReferenceEquals(focused, Tree))
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            IInputElement target = ViewModel?.SelectedItem is { } item && ContainerOf(item) is { } container ? container : Tree;
            FocusManager.SetFocusedElement(window, target);
            if (window.IsActive)
            {
                target.Focus();
            }
        });
    }

    private static DependencyObject? ParentOf(DependencyObject element) =>
        element is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(element)
            : LogicalTreeHelper.GetParent(element);

    private static TreeViewItem? ContainerFrom(DependencyObject? source)
    {
        for (var current = source; current is not null; current = ParentOf(current))
        {
            if (current is TreeViewItem item)
            {
                return item;
            }

            if (current is TreeView)
            {
                return null;
            }
        }

        return null;
    }

    private static DropPosition PositionIn(TreeViewItem container, ConnectionTreeItemViewModel target, DragEventArgs e)
    {
        var row = container.Template?.FindName("Row", container) as FrameworkElement ?? container;
        var y = e.GetPosition(row).Y;
        var height = Math.Max(row.ActualHeight, 1);
        if (target.IsFolder)
        {
            return y < height * 0.25 ? DropPosition.Before : y > height * 0.75 ? DropPosition.After : DropPosition.Inside;
        }

        return y < height / 2 ? DropPosition.Before : DropPosition.After;
    }

    // ↓ from the search box moves into the tree (selected row, or the first one).
    private void OnSearchPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down || ViewModel is not { } viewModel)
        {
            return;
        }

        var target = viewModel.SelectedItem ?? viewModel.Items.FirstOrDefault();
        if (target is not null && ContainerOf(target) is { } container)
        {
            target.IsSelected = true;
            container.Focus();
            e.Handled = true;
        }
    }

    private TreeViewItem? ContainerOf(ConnectionTreeItemViewModel item)
    {
        var path = new Stack<ConnectionTreeItemViewModel>();
        for (ConnectionTreeItemViewModel? current = item; current is not null; current = current.Parent)
        {
            path.Push(current);
        }

        ItemsControl owner = Tree;
        TreeViewItem? container = null;
        while (path.Count > 0)
        {
            container = owner.ItemContainerGenerator.ContainerFromItem(path.Pop()) as TreeViewItem;
            if (container is null)
            {
                return null;
            }

            owner = container;
        }

        return container;
    }

    private void OnItemDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Raised on every TreeViewItem up the tree: only the selected connection row reacts.
        if (sender is TreeViewItem { IsSelected: true, DataContext: ConnectionItemViewModel item } && ViewModel is { } viewModel)
        {
            viewModel.OpenCommand.Execute(item);
            e.Handled = true;
        }
    }

    /// <summary>
    /// A click on a row: with Ctrl it joins or leaves the selection, with Shift it selects the range from the anchor (Ctrl
    /// adds the range), plain it selects that row alone (also when it was part of a selection). The expander only
    /// expands or collapses.
    /// </summary>
    private void OnTreePreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStart = e.GetPosition(Tree);
        var container = ContainerFrom(e.OriginalSource as DependencyObject);
        _dragCandidate = container?.DataContext as ConnectionTreeItemViewModel;
        if (container is null || _dragCandidate is not { } item || ViewModel is not { } viewModel || IsOnExpander(e.OriginalSource as DependencyObject, container))
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            viewModel.ExtendSelection(item, keepSelection: modifiers.HasFlag(ModifierKeys.Control));
        }
        else if (modifiers.HasFlag(ModifierKeys.Control))
        {
            viewModel.ToggleSelection(item);
        }
        else
        {
            viewModel.SelectOnly(item);
            return; // The tree focuses the row and may start a drag.
        }

        // Ctrl/Shift: the tree must not turn the click into a plain selection; the row gets the keyboard focus here.
        _dragCandidate = null;
        container.Focus();
        e.Handled = true;
    }

    /// <summary>Right-click: a row outside the selection is selected alone first (the menu acts on the selection).</summary>
    private void OnTreePreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (ContainerFrom(e.OriginalSource as DependencyObject) is { DataContext: ConnectionTreeItemViewModel item } container &&
            ViewModel is { } viewModel && !item.IsMarked)
        {
            viewModel.SelectOnly(item);
            container.Focus();
        }
    }

    /// <summary>
    /// Selection keys of the tree (the plain arrows stay the tree's own: they select one row): Shift+↑/↓ extends from
    /// the anchor, Ctrl+↑/↓ moves the current row only, Ctrl+Space toggles it, Ctrl+A selects every row shown.
    /// </summary>
    private void OnTreePreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        var modifiers = Keyboard.Modifiers;
        var current = viewModel.SelectedItem;
        switch (e.Key)
        {
            case Key.Up or Key.Down when current is not null && (modifiers == ModifierKeys.Shift || modifiers == ModifierKeys.Control):
                if (viewModel.VisibleNeighbor(current, e.Key == Key.Down ? 1 : -1) is { } next)
                {
                    if (modifiers == ModifierKeys.Shift)
                    {
                        viewModel.ExtendSelection(next);
                    }
                    else
                    {
                        viewModel.MoveCurrent(next);
                    }

                    FocusRow(next);
                }

                e.Handled = true;
                break;
            case Key.Space when current is not null && modifiers == ModifierKeys.Control:
                viewModel.ToggleSelection(current);
                e.Handled = true;
                break;
            case Key.A when modifiers == ModifierKeys.Control:
                viewModel.SelectAll();
                e.Handled = true;
                break;
        }
    }

    /// <summary>
    /// ⋯: opens its menu under the button, right edges aligned (the button is the last one of the bar, so the menu opens
    /// inward over the list instead of hanging past the modal). It is the button's context menu, a separate window.
    /// </summary>
    private void OnMoreClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { ContextMenu: { } menu } button)
        {
            // "Left" puts the menu's right edge at the button's left edge, top edges aligned; the offsets move it by the
            // button's size: right edges aligned, just below the button. No menu size is needed (it is measured late).
            menu.PlacementTarget = button;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Left;
            menu.HorizontalOffset = button.ActualWidth;
            menu.VerticalOffset = button.ActualHeight;
            menu.IsOpen = true;
        }
    }

    private static bool IsOnExpander(DependencyObject? source, TreeViewItem container)
    {
        for (var current = source; current is not null && !ReferenceEquals(current, container); current = ParentOf(current))
        {
            if (current is System.Windows.Controls.Primitives.ToggleButton)
            {
                return true;
            }
        }

        return false;
    }

    private void FocusRow(ConnectionTreeItemViewModel item)
    {
        if (ContainerOf(item) is not { } container)
        {
            Tree.UpdateLayout();
            if (ContainerOf(item) is not { } realized)
            {
                return;
            }

            container = realized;
        }

        container.BringIntoView();
        container.Focus();
    }

    private void OnTreePreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate is not { } source || ViewModel is not { IsReadOnly: false })
        {
            return;
        }

        var delta = _dragStart - e.GetPosition(Tree);
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragCandidate = null;
        DragDrop.DoDragDrop(Tree, new DataObject(DragFormat, source.Id), DragDropEffects.Move);
        ClearDropTarget();
    }

    private void OnTreeDragOver(object sender, DragEventArgs e)
    {
        e.Effects = DragDropEffects.None;
        e.Handled = true;
        AutoScroll(e);
        if (ViewModel is not { } viewModel || e.Data.GetData(DragFormat) is not Guid sourceId ||
            ContainerFrom(e.OriginalSource as DependencyObject) is not { DataContext: ConnectionTreeItemViewModel target } container)
        {
            ClearDropTarget();
            return;
        }

        var position = PositionIn(container, target, e);
        if (!viewModel.CanMove(sourceId, target.Id, position))
        {
            ClearDropTarget();
            return;
        }

        if (!ReferenceEquals(_dropTarget, target))
        {
            ClearDropTarget();
            _dropTarget = target;
        }

        target.DropIndicator = position;
        e.Effects = DragDropEffects.Move;
    }

    private void OnTreeDragLeave(object sender, DragEventArgs e)
    {
        // DragLeave also fires between child elements; clear only when the pointer left the tree.
        var point = e.GetPosition(Tree);
        if (point.X < 0 || point.Y < 0 || point.X > Tree.ActualWidth || point.Y > Tree.ActualHeight)
        {
            ClearDropTarget();
        }
    }

    private async void OnTreeDrop(object sender, DragEventArgs e)
    {
        var target = _dropTarget;
        var position = target?.DropIndicator ?? DropPosition.None;
        ClearDropTarget();
        if (ViewModel is { } viewModel && target is not null && e.Data.GetData(DragFormat) is Guid sourceId)
        {
            e.Handled = true;
            await viewModel.MoveAsync(sourceId, target.Id, position);
        }
    }

    private void ClearDropTarget()
    {
        if (_dropTarget is not null)
        {
            _dropTarget.DropIndicator = DropPosition.None;
            _dropTarget = null;
        }
    }

    private void AutoScroll(DragEventArgs e)
    {
        if (FindScrollViewer(Tree) is not { } scroll)
        {
            return;
        }

        // The edge band that scrolls while dragging is a design token (RV.Size.DragAutoScrollZone).
        var zone = (double)FindResource("RV.Size.DragAutoScrollZone");
        var y = e.GetPosition(Tree).Y;
        if (y < zone)
        {
            scroll.LineUp();
        }
        else if (y > Tree.ActualHeight - zone)
        {
            scroll.LineDown();
        }
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ScrollViewer scroll)
            {
                return scroll;
            }

            if (FindScrollViewer(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }
}
