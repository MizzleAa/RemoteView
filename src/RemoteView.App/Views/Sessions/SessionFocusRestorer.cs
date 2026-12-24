using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using RemoteView.App.Services;
using RemoteView.App.Sessions;

namespace RemoteView.App.Views.Sessions;

/// <summary>
/// Focus after a closed modal (DialogService) and after a tab switch, a move, a detach or merge, or a closed tab
/// (<see cref="SessionWorkspace.FocusRequested"/>, wired by the main window) — DESIGN-SYSTEM §3.1, ARCHITECTURE §6.3: the
/// active session gets the keyboard focus (<c>IRdpSession.FocusSession</c>), or its status screen's main button when
/// the remote desktop is not shown. Runs after layout, so a session that just became visible has its window shown.
/// While the window that shows the active session (the main window or a detached one, LY-07) is not the active window
/// nothing is focused; the workspace gives the focus when that window is active again (review fix M1).
/// </summary>
public sealed class SessionFocusRestorer : IFocusRestorer
{
    private readonly SessionWorkspace _workspace;
    private readonly SessionViewRegistry _views;
    private bool _pending;

    public SessionFocusRestorer(SessionWorkspace workspace, SessionViewRegistry views)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(views);
        _workspace = workspace;
        _views = views;
    }

    public void RestoreFocus()
    {
        if (_pending)
        {
            return;
        }

        _pending = true;
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            _pending = false;
            FocusNow();
        });
    }

    private void FocusNow()
    {
        // A modal keeps the focus while it is open (it gives the focus back when it closes).
        if (ComponentDispatcher.IsThreadModal)
        {
            return;
        }

        var view = _workspace.ActiveSession is { } session ? _views.TryGet(session.Id) : null;

        // Never steal the activation from another app or another window of the app: when the session's window is not
        // the active one (minimized, the user switched away) the focus is left alone, and the active session gets it once
        // the user is back in that window.
        var window = (view is null ? null : Window.GetWindow(view)) ?? Application.Current?.MainWindow;
        if (window is not { IsVisible: true, IsActive: true })
        {
            _workspace.DeferFocusUntilActivated();
            return;
        }

        view?.FocusContent();
    }
}
