using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Controls;
using RemoteView.App.Interop;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.ViewModels.Modals;

namespace RemoteView.App.Views.Modals;

/// <summary>
/// The window of every modal (DESIGN-SYSTEM §3.1): S/M/L size, header/body/footer, Esc closes (asking first when the
/// view model has unsaved changes, doing nothing while it cannot be closed), Enter runs the primary action (IsDefault),
/// short fade-and-scale entrance.
/// </summary>
public partial class ModalWindow
{
    private readonly ModalViewModel _viewModel;
    private readonly IDialogService _dialogs;
    private readonly RelayCommand _closeCommand;
    private bool _closeConfirmed;
    private bool _confirming;

    public ModalWindow(ModalViewModel viewModel, IDialogService dialogs)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(dialogs);
        _viewModel = viewModel;
        _dialogs = dialogs;
        _closeCommand = new RelayCommand(Close, () => _viewModel.CanClose);
        DataContext = viewModel;
        InitializeComponent();
        if (viewModel.SecondaryCommand is { } secondary)
        {
            // A secondary action that keeps the modal open ([다시 확인]); Esc and the close button still close it.
            SecondaryButton.Command = secondary;
        }

        ApplySize(viewModel.Size);
        viewModel.CloseRequested += OnCloseRequested;
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        Loaded += OnLoaded;
        ContentRendered += (_, _) => CenterOnOwner();
        Closing += OnClosing;
        Closed += OnClosed;
    }

    /// <summary>
    /// Close button, secondary button and Esc (the closing handler asks about unsaved changes). Off while the view model
    /// cannot be closed (<see cref="ModalViewModel.CanClose"/>): the close button is dimmed and Esc does nothing.
    /// </summary>
    public ICommand CloseCommand => _closeCommand;

    /// <summary>
    /// Focuses the footer's primary button (or the secondary one when there is no primary): for bodies that change their
    /// content while open (the import steps), so the keyboard focus never stays on an element that went away.
    /// </summary>
    public void FocusFooter() => FooterFocusTarget?.Focus();

    /// <summary>The footer button <see cref="FocusFooter"/> focuses: the primary one, or the secondary one when there is no primary.</summary>
    internal UIElement? FooterFocusTarget =>
        PrimaryButton is { IsVisible: true, IsEnabled: true } ? PrimaryButton
        : SecondaryButton.IsVisible ? SecondaryButton
        : null;

    private static T Resource<T>(string key) => (T)Application.Current.FindResource(key);

    private void ApplySize(ModalSize size)
    {
        switch (size)
        {
            case ModalSize.Small:
                Width = Resource<double>("RV.Modal.S.Width");
                SizeToContent = SizeToContent.Height;
                MaxHeight = Resource<double>("RV.Modal.L.Height");
                ResizeMode = ResizeMode.NoResize;
                break;
            case ModalSize.Medium:
                Width = Resource<double>("RV.Modal.M.Width");
                Height = Resource<double>("RV.Modal.M.Height");
                ResizeMode = ResizeMode.NoResize;
                break;
            default:
                Width = Resource<double>("RV.Modal.L.Width");
                Height = Resource<double>("RV.Modal.L.Height");
                MinWidth = Resource<double>("RV.Modal.L.MinWidth");
                MinHeight = Resource<double>("RV.Modal.L.MinHeight");
                ResizeMode = ResizeMode.CanResize;
                break;
        }
    }

    /// <summary>
    /// SH-02 "소유자 창 중앙에 뜬다": centers the modal on its owner once its size is final (after the first layout and
    /// again after the first frame). WPF places a CenterOwner window while its size still includes the standard frame
    /// that WPF-UI's chrome removes afterwards, so a content-sized (S) modal would end up about 20 px above the center.
    /// Works in physical pixels on the visible bounds, so it is also right for a maximized owner.
    /// </summary>
    private void CenterOnOwner()
    {
        if (Owner is not { } owner || WindowStartupLocation != WindowStartupLocation.CenterOwner)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        var ownerHandle = new WindowInteropHelper(owner).Handle;
        if (handle == IntPtr.Zero || ownerHandle == IntPtr.Zero || NativeMethods.IsIconic(ownerHandle)
            || !NativeMethods.TryGetVisibleBounds(ownerHandle, out var area)
            || !NativeMethods.TryGetVisibleBounds(handle, out var visible)
            || !NativeMethods.TryGetWindowRect(handle, out var window))
        {
            return;
        }

        var dx = area.Left + ((area.Width - visible.Width) / 2) - visible.Left;
        var dy = area.Top + ((area.Height - visible.Height) / 2) - visible.Top;
        if (dx != 0 || dy != 0)
        {
            NativeMethods.SetWindowPos(
                handle,
                IntPtr.Zero,
                window.Left + dx,
                window.Top + dy,
                0,
                0,
                NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        CenterOnOwner();
        PlayEntrance();

        // Focus the marked element (search box, first field) once the body template is in the tree.
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (FindInitialFocus(Body) is { } initial)
            {
                switch (initial)
                {
                    // A navigation list: focus its selected entry so the arrow keys move between sections.
                    case ListBox list when list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) is ListBoxItem item:
                        item.Focus();
                        break;
                    case TextBox box:
                        box.Focus();
                        box.SelectAll(); // Typing replaces the value (rename, search).
                        break;
                    default:
                        initial.Focus();
                        Keyboard.Focus(initial);
                        break;
                }
            }
            else if (PrimaryButton.IsVisible)
            {
                PrimaryButton.Focus();
            }
            else
            {
                SecondaryButton.Focus();
            }
        });
    }

    private void PlayEntrance()
    {
        var duration = Resource<Duration>("RV.Motion.Normal");
        if (duration.TimeSpan <= TimeSpan.Zero)
        {
            return;
        }

        var ease = Resource<IEasingFunction>("RV.Motion.Ease");
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        var scale = new DoubleAnimation(Resource<double>("RV.Scale.ModalEntrance"), 1, duration) { EasingFunction = ease };
        RootScale.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
        RootScale.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
    }

    private static UIElement? FindInitialFocus(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { IsVisible: true, Focusable: true } element && ModalFocus.GetIsInitial(child))
            {
                return element;
            }

            if (FindInitialFocus(child) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void OnHeaderMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnCloseRequested(object? sender, EventArgs e)
    {
        _closeConfirmed = true;
        Close();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ModalViewModel.CanClose))
        {
            _closeCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        switch (ModalCloseRules.OnClosing(_closeConfirmed, _viewModel.CanClose, _viewModel.IsDirty, _confirming))
        {
            case ModalCloseDecision.Stay:
                // Alt+F4 or the system menu while a step that cannot be undone runs (the import's save), or while the
                // discard question is open: the modal stays. It can be closed again once that step has ended.
                e.Cancel = true;
                break;
            case ModalCloseDecision.AskToDiscard:
                // Ask after the closing event has returned: a window cannot be closed from inside its own Closing handler.
                // Asking counts from now, so a second request before the question shows does not ask twice.
                e.Cancel = true;
                _confirming = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Normal, ConfirmDiscardAsync);
                break;
        }
    }

    private async Task ConfirmDiscardAsync()
    {
        try
        {
            if (await _dialogs.ShowConfirmAsync(_viewModel.DiscardTitle, _viewModel.DiscardMessage, Strings.Discard_Confirm, isDanger: true))
            {
                _closeConfirmed = true;
                Close();
            }
        }
        finally
        {
            _confirming = false;
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _viewModel.CloseRequested -= OnCloseRequested;
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.OnClosed();
    }
}
