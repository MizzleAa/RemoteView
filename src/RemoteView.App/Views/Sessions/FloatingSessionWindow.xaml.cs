using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using RemoteView.App.Interop;
using RemoteView.App.Sessions;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace RemoteView.App.Views.Sessions;

/// <summary>
/// A detached session window (LY-07, ARCHITECTURE §6.2): a solid independent top-level window around one
/// <see cref="PaneView"/>. It opens where the layout says (a drop point, or over the pane the session left), reports
/// where the user moves it, makes its pane active when it is activated or its remote desktop is clicked, and hands its
/// sessions back to the main window before it is destroyed — a session's RDP window must never be inside a window that
/// is destroyed (that would end the connection).
/// </summary>
public partial class FloatingSessionWindow
{
    private readonly FloatingWindowViewModel _viewModel;

    /// <summary>The layout no longer has this window (merged, emptied): it hides and closes without touching sessions.</summary>
    private bool _removed;

    private bool _closing;
    private bool _closed;

    public FloatingSessionWindow(FloatingWindowViewModel viewModel, PaneView pane)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(pane);
        _viewModel = viewModel;
        Pane = pane;
        DataContext = viewModel;
        InitializeComponent();
        PaneHost.Content = pane;
        SourceInitialized += OnSourceInitialized;

        // Once the activation settled (a click on its tabs or buttons came first): its session is the active session.
        Activated += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (IsInLayout)
            {
                _viewModel.OnActivated();
            }
        });
        LocationChanged += (_, _) => ReportBounds();
        SizeChanged += (_, _) => ReportBounds();
        Closing += OnClosing;
        Closed += OnClosed;
        viewModel.ActivationRequested += OnActivationRequested;
        viewModel.FocusReleased += OnFocusReleased;
        viewModel.MinimizeRequested += OnMinimizeRequested;
    }

    /// <summary>
    /// What the window adds above its pane (device-independent): the title bar and the hairline under it. A window
    /// sized "pane + chrome" shows the pane, and so the remote desktop, at the size it had in the main window.
    /// </summary>
    public static double ChromeHeight =>
        (double)Application.Current.FindResource("RV.Size.TitleBarHeight") + ((Thickness)Application.Current.FindResource("RV.Stroke.Top")).Top;

    /// <summary>The layout id of this window (modals opened from it name it, <c>DialogOwner.ForWindow</c>).</summary>
    public Guid WindowId => _viewModel.Id;

    /// <summary>The window's pane: its tab strip and session views.</summary>
    public PaneView Pane { get; }

    /// <summary>Shown, in the layout and not closing: modals may be placed over it.</summary>
    public bool IsInLayout => !_removed && !_closing && !_closed;

    /// <summary>
    /// The layout no longer has this window (its sessions were merged, moved or closed): the session views left already;
    /// what is left of the pane is cleared, the window hides at once and closes right after. When it was the active
    /// window, the main window takes over unless another window of the app is active now (a drop target, a new window).
    /// </summary>
    internal void RemoveFromLayout()
    {
        if (_removed)
        {
            return;
        }

        _removed = true;
        Pane.Clear();
        if (_closing || _closed)
        {
            return;
        }

        var wasActive = IsActive;
        Hide();
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            if (!_closed)
            {
                Close();
            }

            if (wasActive)
            {
                ActivateMainWindowIfNoneIsActive();
            }
        });
    }

    /// <summary>
    /// The only tab of this window was dropped outside the app: the window itself moves there (same size), instead of a
    /// new window opening for the same session.
    /// </summary>
    internal void MoveTo(ScreenRect bounds)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero || !IsInLayout)
        {
            return;
        }

        if (WindowState != WindowState.Normal)
        {
            WindowState = WindowState.Normal;
        }

        if (NativeMethods.TryGetWindowRect(handle, out var current))
        {
            var rect = NativeMethods.FitToWorkArea(bounds with { Width = current.Width, Height = current.Height });
            NativeMethods.SetWindowPos(handle, IntPtr.Zero, rect.Left, rect.Top, 0, 0, NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder);
        }

        Activate();
    }

    private static double Resource(string key) => (double)Application.Current.FindResource(key);

    /// <summary>Brings the main window to the front (restored) when no window of the app is active, unless the app is closing.</summary>
    private void ActivateMainWindowIfNoneIsActive()
    {
        if (_viewModel.IsAppShuttingDown || Application.Current is not { } app || app.MainWindow is not { IsVisible: true } main
            || app.Windows.OfType<Window>().Any(window => window.IsActive))
        {
            return;
        }

        if (main.WindowState == WindowState.Minimized)
        {
            main.WindowState = WindowState.Normal;
        }

        main.Activate();
    }

    /// <summary>Centered on the main window with the default size, when the layout gave no place.</summary>
    private static ScreenRect? DefaultBounds()
    {
        if (Application.Current?.MainWindow is not { } main)
        {
            return null;
        }

        var handle = new WindowInteropHelper(main).Handle;
        if (handle == IntPtr.Zero || !NativeMethods.TryGetVisibleBounds(handle, out var area))
        {
            return null;
        }

        var dpi = VisualTreeHelper.GetDpi(main);
        var width = (int)Math.Round(Resource("RV.Floating.Width") * dpi.DpiScaleX);
        var height = (int)Math.Round(Resource("RV.Floating.Height") * dpi.DpiScaleY);
        return new ScreenRect(area.Left + ((area.Width - width) / 2), area.Top + ((area.Height - height) / 2), width, height);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(OnWindowMessage);

        // Solid like the main window (no backdrop) with the dark frame in the dark theme. WPF-UI updates only the main
        // window and the windows it owns; this one has no owner, so ThemeService updates it on theme changes too.
        WindowBackgroundManager.UpdateBackground(this, ApplicationThemeManager.GetAppTheme(), WindowBackdropType.None);

        if ((_viewModel.Bounds ?? DefaultBounds()) is { } requested)
        {
            // Position first: on a monitor with another scale Windows rescales the window (WM_DPICHANGED); then the size,
            // there. The window keeps the physical size of the pane it came from (the remote resolution stays the same).
            var rect = NativeMethods.FitToWorkArea(requested);
            NativeMethods.SetWindowPos(handle, IntPtr.Zero, rect.Left, rect.Top, 0, 0, NativeMethods.SwpNoSize | NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
            NativeMethods.SetWindowPos(handle, IntPtr.Zero, 0, 0, rect.Width, rect.Height, NativeMethods.SwpNoMove | NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate);
        }
    }

    /// <summary>A click into the remote desktop goes straight to the ActiveX; WM_PARENTNOTIFY makes this pane the active one.</summary>
    private IntPtr OnWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == NativeMethods.WmParentNotify && IsInLayout
            && (int)(wParam.ToInt64() & 0xFFFF) is NativeMethods.WmLButtonDown or NativeMethods.WmRButtonDown
                or NativeMethods.WmMButtonDown or NativeMethods.WmXButtonDown or NativeMethods.WmPointerDown)
        {
            _viewModel.Pane.Activate(focus: false);
        }

        return IntPtr.Zero;
    }

    private void ReportBounds()
    {
        if (!IsInLayout || WindowState != WindowState.Normal)
        {
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero && NativeMethods.TryGetWindowRect(handle, out var rect))
        {
            _viewModel.ReportBounds(new ScreenRect(rect.Left, rect.Top, rect.Width, rect.Height));
        }
    }

    /// <summary>
    /// ✕, Alt+F4 or the taskbar: the sessions go back to the main window now, while this window still exists — they
    /// move out of it before it is destroyed and stay connected (D10). The main window takes over afterwards.
    /// </summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (e.Cancel || _closing)
        {
            return;
        }

        _closing = true;
        var userClosed = !_removed;
        var wasActive = IsActive;
        if (userClosed)
        {
            _viewModel.ReturnToMain();
        }

        // Nothing of the layout may stay in a window that is destroyed (the layout took the session views already).
        Pane.Clear();
        if (userClosed && wasActive)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, ActivateMainWindowIfNoneIsActive);
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _viewModel.ActivationRequested -= OnActivationRequested;
        _viewModel.FocusReleased -= OnFocusReleased;
        _viewModel.MinimizeRequested -= OnMinimizeRequested;
    }

    /// <summary>SS-02 from the connection list: come to the front once the list closed (a disabled window cannot be activated).</summary>
    private void OnActivationRequested(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
        {
            if (!IsInLayout || !IsVisible || ComponentDispatcher.IsThreadModal)
            {
                return;
            }

            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Activate();
        });

    /// <summary>Ctrl+Alt+← / → in the session: the keyboard comes to the title bar's session actions (Enter opens them).</summary>
    private void OnFocusReleased(object? sender, EventArgs e) => ActionsButton.Focus();

    private void OnMinimizeRequested(object? sender, EventArgs e) => WindowState = WindowState.Minimized;
}
