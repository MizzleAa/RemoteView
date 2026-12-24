using System.Windows;
using System.Windows.Input;
using RemoteView.App.Sessions;

namespace RemoteView.App.GoogleRemote;

/// <summary>A permission a page asks for (only what the policy tells apart).</summary>
internal enum WebViewPermission
{
    /// <summary>Reading the clipboard (Chrome Remote Desktop pastes local text into the remote desktop with it).</summary>
    ClipboardRead,

    /// <summary>Anything else: camera, microphone, location, notifications, …</summary>
    Other,
}

/// <summary>Which process of the in-app browser failed (only what the policy tells apart).</summary>
internal enum WebViewProcessFailure
{
    /// <summary>The browser process ended: the control cannot be used again.</summary>
    BrowserProcessExited,

    /// <summary>The page's renderer ended (a reload starts a new one).</summary>
    RenderProcessExited,

    /// <summary>The page's renderer hangs.</summary>
    RenderProcessUnresponsive,

    /// <summary>A helper process (GPU, utility, a frame's renderer, …): the browser starts it again by itself.</summary>
    Other,
}

/// <summary>
/// The WebView2 settings applied before the first navigation (GR.md §5.7; the user agent is never changed).
/// <see cref="WebMessages"/> and <see cref="HostObjects"/>: the page can neither post messages to the app nor reach host
/// objects (review fix n8 — the app offers none).
/// </summary>
internal sealed record WebViewOptions(
    bool PasswordAutosave,
    bool GeneralAutofill,
    bool BrowserAcceleratorKeys,
    bool DevTools,
    bool DefaultContextMenus,
    bool StatusBar,
    bool ZoomControl,
    bool PinchZoom,
    bool SwipeNavigation,
    bool WebMessages,
    bool HostObjects);

/// <summary>
/// A top-level navigation starts; setting <see cref="Cancel"/> stops it. A redirect of a navigation keeps its
/// <see cref="NavigationId"/> and is <see cref="IsRedirected"/>.
/// </summary>
internal sealed class WebViewNavigationStartingEventArgs(string? uri, ulong navigationId, bool isUserInitiated = false, bool isRedirected = false) : EventArgs
{
    public string? Uri { get; } = uri;

    public ulong NavigationId { get; } = navigationId;

    /// <summary>The user started it (a click or a key in the page), not a script or the app.</summary>
    public bool IsUserInitiated { get; } = isUserInitiated;

    /// <summary>A server redirect of a navigation that started earlier (same <see cref="NavigationId"/>).</summary>
    public bool IsRedirected { get; } = isRedirected;

    public bool Cancel { get; set; }
}

/// <summary>A top-level navigation finished (<see cref="Failure"/> is meaningful only without success).</summary>
internal sealed class WebViewNavigationCompletedEventArgs(ulong navigationId, bool isSuccess, WebPageFailure failure) : EventArgs
{
    public ulong NavigationId { get; } = navigationId;

    public bool IsSuccess { get; } = isSuccess;

    public WebPageFailure Failure { get; } = failure;
}

/// <summary>A process of the in-app browser failed.</summary>
internal sealed class WebViewProcessFailedEventArgs(WebViewProcessFailure failure, string kindName) : EventArgs
{
    public WebViewProcessFailure Failure { get; } = failure;

    /// <summary>The WebView2 name of the failure (for the log).</summary>
    public string KindName { get; } = kindName;
}

/// <summary>A page asks for a permission; <see cref="Allowed"/> answers it (null: not answered, which the control treats as denied).</summary>
internal sealed class WebViewPermissionRequestedEventArgs(string? uri, WebViewPermission permission, string kindName) : EventArgs
{
    /// <summary>The page that asks (its origin decides).</summary>
    public string? Uri { get; } = uri;

    public WebViewPermission Permission { get; } = permission;

    /// <summary>The WebView2 name of the permission (for the log).</summary>
    public string KindName { get; } = kindName;

    public bool? Allowed { get; set; }
}

/// <summary>A page wants a new window; <see cref="Handled"/> keeps the browser from opening one itself.</summary>
internal sealed class WebViewNewWindowRequestedEventArgs(string? uri, bool isUserInitiated) : EventArgs
{
    public string? Uri { get; } = uri;

    /// <summary>The user asked for it (a click or a key in the page), not a script on its own (review fix M3).</summary>
    public bool IsUserInitiated { get; } = isUserInitiated;

    public bool Handled { get; set; }
}

/// <summary>
/// A key went down while the page had the focus (the WPF control raises PreviewKeyDown from the controller's
/// AcceleratorKeyPressed and hands <see cref="Handled"/> back: a handled key never reaches the page).
/// </summary>
internal sealed class WebViewKeyEventArgs(Key key, ModifierKeys modifiers, bool isRepeat) : EventArgs
{
    public Key Key { get; } = key;

    public ModifierKeys Modifiers { get; } = modifiers;

    public bool IsRepeat { get; } = isRepeat;

    public bool Handled { get; set; }
}

/// <summary>
/// The web control of an in-app session as <see cref="WebViewSession"/> sees it: no WebView2 type crosses this boundary,
/// so the session's rules are unit tested with a fake (the real one is <see cref="WebViewControl"/>). UI thread only;
/// events are raised on the UI thread.
/// </summary>
internal interface IWebViewControl : IDisposable
{
    /// <summary>
    /// The element the session view hosts: a frame that holds the WPF WebView2 once its browser has started (it starts in
    /// the app's start window, <see cref="WebViewStartWindow"/>). Made once, never recreated.
    /// </summary>
    FrameworkElement Element { get; }

    /// <summary>The top-level page's address now (null before the first navigation or when unreadable).</summary>
    string? Source { get; }

    /// <summary>
    /// Creates the browser of this control in the app's shared environment and applies <paramref name="options"/> before
    /// anything is loaded. Throws when the environment or the control cannot be created. Once per control (a failed start
    /// may be started again).
    /// </summary>
    Task InitializeAsync(WebViewOptions options);

    /// <summary>Starts a top-level navigation (after <see cref="InitializeAsync"/>).</summary>
    void Navigate(string url);

    /// <summary>Gives the page the keyboard focus.</summary>
    void Focus();

    event EventHandler<WebViewNavigationStartingEventArgs>? NavigationStarting;

    /// <summary>The top-level address changed (<see cref="Source"/>), also within a page.</summary>
    event EventHandler? SourceChanged;

    event EventHandler<WebViewNavigationCompletedEventArgs>? NavigationCompleted;

    event EventHandler<WebViewProcessFailedEventArgs>? ProcessFailed;

    event EventHandler<WebViewPermissionRequestedEventArgs>? PermissionRequested;

    event EventHandler<WebViewNewWindowRequestedEventArgs>? NewWindowRequested;

    event EventHandler<WebViewKeyEventArgs>? KeyDown;

    event EventHandler? GotFocus;

    event EventHandler? LostFocus;

    /// <summary>
    /// The control was shut down under the session: the WPF WebView2 closes its browser when the window it was started in
    /// closes, even after it moved to another window. Every browser starts in the app's start window
    /// (<see cref="WebViewStartWindow"/>), which only an app exit closes — so this is a safety net, not a path users take.
    /// </summary>
    event EventHandler? Lost;
}
