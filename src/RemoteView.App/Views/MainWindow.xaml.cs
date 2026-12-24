using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using RemoteView.App.Interop;
using RemoteView.App.Services;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels;
using RemoteView.App.Views.Sessions;

namespace RemoteView.App.Views;

public partial class MainWindow
{
    private readonly ShellViewModel _viewModel;
    private readonly LayoutHost _layoutHost;
    private readonly FloatingWindowManager _floatingWindows;
    private readonly ILogger<MainWindow> _logger;
    private bool _exitConfirmed;
    private bool _confirmingExit;

    public MainWindow(
        ShellViewModel viewModel,
        LayoutHost layoutHost,
        FloatingWindowManager floatingWindows,
        SessionWorkspace workspace,
        IFocusRestorer focusRestorer,
        ILogger<MainWindow> logger)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        ArgumentNullException.ThrowIfNull(layoutHost);
        ArgumentNullException.ThrowIfNull(floatingWindows);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(focusRestorer);
        ArgumentNullException.ThrowIfNull(logger);
        _viewModel = viewModel;
        _layoutHost = layoutHost;
        _floatingWindows = floatingWindows;
        _logger = logger;
        DataContext = viewModel;
        InitializeComponent();
        SessionHost.Content = layoutHost;
        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(OnWindowMessage);
        workspace.FocusRequested += (_, _) => focusRestorer.RestoreFocus();
        workspace.FocusReleased += (_, _) => Sidebar.FocusFirst();
        workspace.MinimizeRequested += (_, _) => WindowState = WindowState.Minimized;
        workspace.ActivationRequested += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, BringToFront);

        // Review fix M1: a session whose remote desktop appeared while another app (or a detached window) was in front gets
        // the focus when the user comes back. Checked after the activation settled: the focus Windows restores and a click
        // that activated the window (a tab, a pane, the sidebar) come first — the user's own choice wins.
        Activated += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, workspace.OnMainWindowActivated);
        Closing += OnClosing;
    }

    /// <summary>The container of the session area (it holds the layout host).</summary>
    public ContentControl SessionContainer => SessionHost;

    /// <summary>
    /// A click into a session's RDP window goes straight to the ActiveX; Windows reports it to the ancestor windows as
    /// WM_PARENTNOTIFY, which makes the clicked pane the active one (title, session actions, where new sessions open).
    /// </summary>
    private IntPtr OnWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == NativeMethods.WmParentNotify
            && (int)(wParam.ToInt64() & 0xFFFF) is NativeMethods.WmLButtonDown or NativeMethods.WmRButtonDown
                or NativeMethods.WmMButtonDown or NativeMethods.WmXButtonDown or NativeMethods.WmPointerDown
            && NativeMethods.GetCursorPos(out var cursor))
        {
            _layoutHost.ActivateAt(new Point(cursor.X, cursor.Y));
        }

        return IntPtr.Zero;
    }

    /// <summary>
    /// A page in a detached window asked for a device whose tab is in this window (docs/plans/GR.md §9.7 N2): the window comes to
    /// the front with it, like a detached window does for a session opened again. The tab gets the focus once the window is
    /// active (<see cref="SessionWorkspace.OnMainWindowActivated"/>).
    /// </summary>
    private void BringToFront()
    {
        if (!IsVisible || ComponentDispatcher.IsThreadModal)
        {
            return;
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    /// <summary>
    /// SS-11: with sessions (in any window, LY-07), closing asks first (not when only closing tabs are left) and closes
    /// every session (CloseAsync → detach → Dispose), waiting for tabs that were already closing, then the detached
    /// windows, before the window goes. The question is asked after the Closing event returned (a window cannot close
    /// inside it); further close requests meanwhile are ignored.
    /// </summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_exitConfirmed || !_viewModel.HasSessions)
        {
            return;
        }

        e.Cancel = true;
        if (!_confirmingExit)
        {
            _confirmingExit = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Normal, ConfirmExitAsync);
        }
    }

    /// <summary>
    /// Asks, closes the sessions, then closes the window. Once the exit is confirmed the window always closes (review fix
    /// m2): the view model logs a failure while closing the sessions and still says yes, and any other failure here is
    /// logged and closes the window too — a window that cannot be closed would be worse.
    /// </summary>
    private async Task ConfirmExitAsync()
    {
        bool exit;
        try
        {
            exit = await _viewModel.ConfirmExitAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "The exit confirmation failed; closing the window anyway");
            exit = true;
        }
        finally
        {
            _confirmingExit = false;
        }

        if (exit)
        {
            _exitConfirmed = true;

            // The sessions are closed: their detached windows left the layout already; close whatever is still open.
            _floatingWindows.CloseAll();
            Close();
        }
    }
}
