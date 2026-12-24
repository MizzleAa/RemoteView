using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Extensions.Logging;
using RemoteView.App.Interop;

namespace RemoteView.App.GoogleRemote;

/// <summary>
/// The window every in-app browser starts in (review fix M1·M2, docs/plans/GR.md §5.7 '시작 창'). The WPF WebView2
/// remembers the window it is in when its browser has started (<c>Window.GetWindow</c> at the end of
/// <c>EnsureCoreWebView2Async</c>) and keeps it, wherever the control moves later: when that window closes it closes the
/// browser, and when the page calls <c>window.close()</c> it closes that window (measured in the assembly). So no in-app
/// browser starts in a window the user can close — a detached window that closes or empties after a session was
/// recreated in it, or the main window, which a page's <c>window.close()</c> would close with every session. Each
/// control waits here while its browser starts, then moves to its session's frame (<see cref="WebViewControl"/>).
/// <list type="bullet">
/// <item>A <see cref="Window"/>: with none to remember, WebView2 closes whatever window holds the control on
/// <c>window.close()</c>.</item>
/// <item>Never seen: cloaked (DWM), shown once without activation and hidden at once. A window that was never shown has
/// no visual tree, so a control in it would never get its window handle and its browser would never start (measured).
/// When DWM does not take the cloak, that one showing happens off every screen. Not in the taskbar, never active, never
/// listed by UI Automation.</item>
/// <item>Over the session's window while a browser starts (re-review m3): <see cref="Hold"/> moves the hidden window onto
/// the window the session is shown in — the same monitor, in physical pixels — so the browser starts at that monitor's
/// scale (the WPF WebView2 does nothing about scale itself). Several browsers that start at once share it: the latest
/// one's window wins (they are nearly always in the same window).</item>
/// <item>Never closes: its Closing is cancelled. An app exit (Application.Shutdown) ignores that and closes it after the
/// sessions were closed.</item>
/// </list>
/// One for the app, made on first use (<see cref="WebViewEnvironmentProvider.StartWindow"/>). UI thread only. No WebView2
/// type here: it holds the controls as WPF elements.
/// </summary>
internal sealed class WebViewStartWindow
{
    /// <summary>Where the window shows once when DWM does not cloak it: far left of and above any monitor (the position Windows itself parks minimized windows at).</summary>
    private const int OffScreen = -32000;

    private const uint MoveOnly = NativeMethods.SwpNoZOrder | NativeMethods.SwpNoActivate | NativeMethods.SwpNoOwnerZOrder;

    private readonly Window _window;
    private readonly Grid _holder = new();
    private readonly ILogger _logger;

    public WebViewStartWindow(ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(logger);
        _logger = logger;
        _window = new Window
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Width = 1,
            Height = 1,
            Content = _holder,
        };
        AutomationProperties.SetAutomationId(_window, "WebViewStartWindow");
        _window.Closing += OnClosing;
        var handle = new WindowInteropHelper(_window).EnsureHandle();
        var cloaked = NativeMethods.Cloak(handle);
        if (cloaked)
        {
            // Over the main window (cloaked: never drawn); every start moves it over its session's window again.
            if (Application.Current?.MainWindow is { } main)
            {
                MoveOver(main);
            }
        }
        else
        {
            // Re-review nit: DWM did not take the cloak — the one showing below must not appear on any screen.
            NativeMethods.SetWindowPos(handle, IntPtr.Zero, OffScreen, OffScreen, 1, 1, MoveOnly);
        }

        _window.Show();
        _window.Hide();
        logger.LogInformation("The in-app browsers' start window is ready (cloaked: {Cloaked})", cloaked);
    }

    /// <summary>The window the WPF WebView2 of every in-app session remembers as the one its browser started in.</summary>
    public Window Window => _window;

    /// <summary>
    /// Holds <paramref name="control"/> while its browser starts (<see cref="Release"/> takes it out again). First the
    /// hidden window moves over <paramref name="target"/> — the window the session is shown in; null: the main window — so
    /// the browser starts at the scale of the monitor it will be shown on (re-review m3). Nothing shows: the window is
    /// hidden. The log says over which window and at which scale both are (WPF's view of the hidden window: a monitor with
    /// another scale is checked by QA-41·QA-17).
    /// </summary>
    public void Hold(FrameworkElement control, Window? target)
    {
        ArgumentNullException.ThrowIfNull(control);
        if ((target ?? Application.Current?.MainWindow) is { } over && MoveOver(over))
        {
            _logger.LogInformation(
                "The in-app browsers' start window is over the {Window} ({Scale} %; start window {StartScale} %)",
                over.GetType().Name,
                Scale(over),
                Scale(_window));
        }

        if (!_holder.Children.Contains(control))
        {
            _holder.Children.Add(control);
        }
    }

    /// <summary>Lets go of <paramref name="control"/> (its browser started, or failed to).</summary>
    public void Release(FrameworkElement control)
    {
        ArgumentNullException.ThrowIfNull(control);
        _holder.Children.Remove(control);
    }

    /// <summary>The scale WPF draws <paramref name="visual"/> at, in percent.</summary>
    private static int Scale(Visual visual) => (int)Math.Round(VisualTreeHelper.GetDpi(visual).DpiScaleX * 100);

    /// <summary>
    /// The app is exiting: its main window is gone (closed, or never there). WPF then closes this window whatever Closing
    /// says, after the sessions were closed.
    /// </summary>
    private static bool AppIsExiting() =>
        Application.Current?.MainWindow is not { } main || PresentationSource.FromVisual(main) is null;

    /// <summary>
    /// Puts the hidden window where <paramref name="target"/> is: the same rectangle in physical pixels (so the same
    /// monitor, whatever the scales — WPF's own Left/Top would convert at this window's scale). Not over a minimized window
    /// (it sits off screen then): the window stays where it is. False when it did not move.
    /// </summary>
    private bool MoveOver(Window target)
    {
        var handle = new WindowInteropHelper(_window).Handle;
        var over = new WindowInteropHelper(target).Handle;
        if (handle == IntPtr.Zero || over == IntPtr.Zero || NativeMethods.IsIconic(over) || !NativeMethods.TryGetWindowRect(over, out var rect))
        {
            return false;
        }

        return NativeMethods.SetWindowPos(handle, IntPtr.Zero, rect.Left, rect.Top, Math.Max(1, rect.Width), Math.Max(1, rect.Height), MoveOnly);
    }

    /// <summary>
    /// A page's <c>window.close()</c> (the WPF WebView2 closes the window its browser started in) or anything else: the
    /// window stays. An app exit closes it anyway — then only a Debug line says so (re-review nit: the Information line
    /// said "it stays open" at every exit).
    /// </summary>
    private void OnClosing(object? sender, CancelEventArgs e)
    {
        e.Cancel = true;
        if (AppIsExiting())
        {
            _logger.LogDebug("The in-app browsers' start window closes with the app");
            return;
        }

        _logger.LogInformation("The in-app browsers' start window was asked to close; it stays open (only the app's exit closes it)");
    }
}
