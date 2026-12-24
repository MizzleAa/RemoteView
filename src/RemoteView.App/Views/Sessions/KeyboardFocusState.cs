using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using RemoteView.App.Services;

namespace RemoteView.App.Views.Sessions;

/// <summary>
/// <see cref="IKeyboardFocusState"/> from the app windows and the session views: whether the window that shows a session
/// (the main window or a detached one, LY-07) is in front, which session's RDP window (a Win32 child of its
/// WindowsFormsHost) has the keyboard focus, and whether a shell control (sidebar, tab strip, a detached window's title
/// bar buttons …) has it. UI thread only.
/// </summary>
public sealed class KeyboardFocusState(SessionViewRegistry views) : IKeyboardFocusState
{
    public bool IsWindowActive(Guid sessionId) =>
        WindowOf(sessionId) is { IsVisible: true, IsActive: true, WindowState: not WindowState.Minimized };

    public Guid? FocusedSessionId => views.FindFocusedSession();

    /// <summary>
    /// The WPF keyboard focus is on a visible control of the active main window or detached window that is not part of a
    /// session view (the status screen's buttons belong to their session), and no RDP window has the Win32 focus.
    /// </summary>
    public bool ShellHasFocus =>
        Keyboard.FocusedElement is UIElement { IsVisible: true } focused
        && Window.GetWindow(focused) is { IsActive: true } window
        && (ReferenceEquals(window, Application.Current?.MainWindow) || window is FloatingSessionWindow)
        && !ReferenceEquals(focused, window)
        && !IsInSessionView(focused)
        && views.FindFocusedSession() is null;

    /// <summary>The window the session's view is in; the main window while the view is not placed yet.</summary>
    private Window? WindowOf(Guid sessionId) =>
        (views.TryGet(sessionId) is { } view ? Window.GetWindow(view) : null) ?? Application.Current?.MainWindow;

    private static bool IsInSessionView(DependencyObject element)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is SessionView)
            {
                return true;
            }
        }

        return false;
    }
}
