using System.Windows.Input;
using RemoteView.App.Services;
using RemoteView.App.Sessions;
using RemoteView.Core.Services;

namespace RemoteView.App.GoogleRemote;

/// <summary>What a top-level navigation of an in-app session is (<see cref="WebViewPolicy.Navigation"/>).</summary>
internal enum WebViewNavigationKind
{
    /// <summary>The app's own about:blank (the test start page, [연결 끊기], closing) — never classified as a page.</summary>
    AppPage,

    /// <summary>A Google sign-in page: the session is LoggingOn (input needed).</summary>
    SignIn,

    /// <summary>Google refused the sign-in in this browser (D7): SignInBlocked.</summary>
    SignInRejected,

    /// <summary>A page of the web client or another allowed Google page: Connected.</summary>
    Allowed,

    /// <summary>Not https on an allowed host (D11): cancelled, UnsupportedPage.</summary>
    Outside,
}

/// <summary>The decision about one navigation, with what the log may say about it (the host, never the path or query).</summary>
internal readonly record struct WebViewNavigation(WebViewNavigationKind Kind, GoogleRemotePage? Page, string Host)
{
    /// <summary>The navigation must not happen (D11).</summary>
    public bool Cancel => Kind == WebViewNavigationKind.Outside;
}

/// <summary>Why a page's request to show something in the default browser was not done (<see cref="WebViewPolicy.ExternalOpen"/>).</summary>
internal enum WebViewExternalOpenRefusal
{
    /// <summary>It was done.</summary>
    None,

    /// <summary>Not an https address (the launcher opens nothing else).</summary>
    NotHttps,

    /// <summary>A script asked on its own, not the user (a click or a key).</summary>
    NotUserInitiated,

    /// <summary>Within <see cref="WebViewPolicy.ExternalOpenInterval"/> of the last one the session opened.</summary>
    TooSoon,
}

/// <summary>The decision about one request to show a page in the default browser: the address to open, or why not.</summary>
internal readonly record struct WebViewExternalOpen(Uri? Target, WebViewExternalOpenRefusal Refusal);

/// <summary>Where a page's request for a new window goes (<see cref="WebViewPolicy.NewWindow"/>, review fix m1 of 2026-12-21).</summary>
internal enum WebViewNewWindowKind
{
    /// <summary>Any other page: the default browser, by the rules of <see cref="WebViewPolicy.ExternalOpen"/>.</summary>
    Other,

    /// <summary>A Chrome Remote Desktop device (its link normalizes): a new tab in the app, never a browser window.</summary>
    CrdDevice,

    /// <summary>Another page of the Chrome Remote Desktop site (its device list, its help …): nothing opens.</summary>
    CrdPage,
}

/// <summary>
/// The decision about one new window: where it goes, the normalized device link of a <see cref="WebViewNewWindowKind.CrdDevice"/>,
/// and what the log may say about a Chrome Remote Desktop page (its kind and host — never a path or query).
/// </summary>
internal readonly record struct WebViewNewWindow(WebViewNewWindowKind Kind, string? DeviceUrl, GoogleRemotePage? Page, string? Host);

/// <summary>
/// The rules of in-app sessions (B, docs/plans/GR.md §5.7, D10/D11), pure so they are unit tested: which top-level
/// navigations go ahead and what they mean, which permission is granted, what a page may hand to the default browser
/// (and how often), which key gives the keyboard back to the app, the WebView2 settings, and which failures end the
/// page. Page classification itself is Core's <see cref="GoogleRemoteLink.Classify"/> (the one place for hosts and paths).
/// </summary>
internal static class WebViewPolicy
{
    /// <summary>The page the app opens itself (the test start page, [연결 끊기] and closing).</summary>
    public const string BlankPage = "about:blank";

    private const string CrdHost = "remotedesktop.google.com";

    /// <summary>How often one session may hand a page to the default browser (review fix M3): at most one every two seconds.</summary>
    public static readonly TimeSpan ExternalOpenInterval = TimeSpan.FromSeconds(2);

    /// <summary>
    /// What a top-level navigation to <paramref name="uri"/> is. <paramref name="isAppPage"/>: the app itself asked for
    /// about:blank and this is that navigation — checked before <see cref="GoogleRemoteLink.Classify"/>, which calls
    /// about:blank Outside. A page that navigates to about:blank by itself is Outside like any other non-Google page.
    /// </summary>
    public static WebViewNavigation Navigation(string? uri, bool isAppPage)
    {
        if (isAppPage && IsBlank(uri))
        {
            return new WebViewNavigation(WebViewNavigationKind.AppPage, null, BlankPage);
        }

        if (!Uri.TryCreate(uri, UriKind.Absolute, out var url))
        {
            return new WebViewNavigation(WebViewNavigationKind.Outside, GoogleRemotePage.Outside, "(unreadable)");
        }

        var page = GoogleRemoteLink.Classify(url);
        var kind = page switch
        {
            GoogleRemotePage.SignIn => WebViewNavigationKind.SignIn,
            GoogleRemotePage.SignInRejected => WebViewNavigationKind.SignInRejected,
            GoogleRemotePage.Outside => WebViewNavigationKind.Outside,
            _ => WebViewNavigationKind.Allowed,
        };
        return new WebViewNavigation(kind, page, HostForLog(url));
    }

    /// <summary>about:blank (case ignored).</summary>
    public static bool IsBlank(string? uri) => string.Equals(uri, BlankPage, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// D11: only Chrome Remote Desktop itself (https://remotedesktop.google.com, default port) may read the clipboard —
    /// that is how it pastes local text into the remote desktop. Every other permission, and every other origin, is denied
    /// without asking (no prompt over the session).
    /// </summary>
    public static bool AllowsPermission(string? requestUri, WebViewPermission permission) =>
        permission == WebViewPermission.ClipboardRead && IsCrdOrigin(requestUri);

    /// <summary>https://remotedesktop.google.com with the default port and no user name (ASCII host, case ignored).</summary>
    public static bool IsCrdOrigin(string? uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var url)
        && string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        && url.IsDefaultPort
        && url.UserInfo.Length == 0
        && string.Equals(url.IdnHost, CrdHost, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// D11 (review fix M3): a page never opens a window inside the app, and what it hands on — a new window, or (review fix
    /// m1) a link the user clicked to a page outside the allowed hosts, to the default browser; since the review fix m1 of
    /// 2026-12-21 also a Chrome Remote Desktop device asked for in a new window, to a new tab in the app — is opened only
    /// when it is an https address (the launcher's rule), the user asked for it (a click or a key, not a script on its own)
    /// and the session opened none in the last <see cref="ExternalOpenInterval"/> (<paramref name="lastOpened"/>; a clock
    /// that went back does not hold it up). So a page that keeps calling window.open never floods the default browser (or
    /// the tab strip) with tabs.
    /// </summary>
    public static WebViewExternalOpen ExternalOpen(string? uri, bool isUserInitiated, DateTimeOffset now, DateTimeOffset? lastOpened)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var url) || !SystemLauncher.IsAllowedUrl(url))
        {
            return new WebViewExternalOpen(null, WebViewExternalOpenRefusal.NotHttps);
        }

        if (!isUserInitiated)
        {
            return new WebViewExternalOpen(null, WebViewExternalOpenRefusal.NotUserInitiated);
        }

        if (lastOpened is { } last && now >= last && now - last < ExternalOpenInterval)
        {
            return new WebViewExternalOpen(null, WebViewExternalOpenRefusal.TooSoon);
        }

        return new WebViewExternalOpen(url, WebViewExternalOpenRefusal.None);
    }

    /// <summary>
    /// Where a page's request for a new window goes (review fix m1 of 2026-12-21 — "항상 앱 안", docs/plans/GR.md §9.6),
    /// before the rules of <see cref="ExternalOpen"/>: a Chrome Remote Desktop device — the link normalizes
    /// (<see cref="GoogleRemoteLink.TryNormalizeDeviceUrl"/>), as a Ctrl+click or a middle click on a device of the device
    /// list asks for it — is a new tab in the app, never the default browser; another http(s) page of the Chrome Remote
    /// Desktop site (the device list, its help) opens nowhere; any other page is the default browser's (an ordinary link).
    /// </summary>
    public static WebViewNewWindow NewWindow(string? uri)
    {
        if (GoogleRemoteLink.TryNormalizeDeviceUrl(uri, out var deviceUrl))
        {
            return new WebViewNewWindow(WebViewNewWindowKind.CrdDevice, deviceUrl, GoogleRemotePage.DeviceSession, CrdHost);
        }

        if (Uri.TryCreate(uri, UriKind.Absolute, out var url) && url.Scheme is "http" or "https"
            && string.Equals(url.IdnHost, CrdHost, StringComparison.OrdinalIgnoreCase))
        {
            return new WebViewNewWindow(WebViewNewWindowKind.CrdPage, null, GoogleRemoteLink.Classify(url), HostForLog(url));
        }

        return new WebViewNewWindow(WebViewNewWindowKind.Other, null, null, null);
    }

    /// <summary>
    /// Ctrl+Alt+← / → — RDP's focus release hotkey — gives the keyboard back to the app (the first sidebar button). Exactly
    /// Ctrl and Alt: with Shift or the Windows key the keys go to the remote desktop.
    /// </summary>
    public static bool IsFocusReleaseKey(Key key, ModifierKeys modifiers) =>
        key is Key.Left or Key.Right
        && (modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows)) == (ModifierKeys.Control | ModifierKeys.Alt);

    /// <summary>
    /// The settings before the first navigation (D10, GR.md §5.7): no password saving or autofill (Google's password and
    /// the PIN are typed into Google's pages only), no browser shortcuts (the keys go to the remote desktop), no context
    /// menu, status bar, zoom, pinch or swipe, and no channel from the page to the app (web messages, host objects —
    /// review fix n8). DevTools only when <paramref name="devTools"/> (a Debug-only switch).
    /// </summary>
    public static WebViewOptions Options(bool devTools) => new(
        PasswordAutosave: false,
        GeneralAutofill: false,
        BrowserAcceleratorKeys: false,
        DevTools: devTools,
        DefaultContextMenus: false,
        StatusBar: false,
        ZoomControl: false,
        PinchZoom: false,
        SwipeNavigation: false,
        WebMessages: false,
        HostObjects: false);

    /// <summary>
    /// A navigation that did not succeed is shown as a failure (NavigationFailed) unless it was stopped or replaced by
    /// another navigation (a click while loading, a redirect, the app's own cancel).
    /// </summary>
    public static bool IsPageFailure(WebPageFailure failure) => failure != WebPageFailure.Canceled;

    /// <summary>
    /// The failures that end the page (WebViewFailed): the browser process, or the page's renderer ending or hanging. A
    /// helper process (GPU, utility, an iframe's renderer) restarts by itself and is only logged.
    /// </summary>
    public static bool EndsThePage(WebViewProcessFailure failure) =>
        failure is WebViewProcessFailure.BrowserProcessExited or WebViewProcessFailure.RenderProcessExited
            or WebViewProcessFailure.RenderProcessUnresponsive;

    /// <summary>After this failure the control cannot be used again: [다시 연결] starts a new session.</summary>
    public static bool NeedsNewControl(WebViewProcessFailure failure) => failure == WebViewProcessFailure.BrowserProcessExited;

    /// <summary>What the log may say about an address: its host (ASCII), or its scheme for non-web addresses — never a path, query or fragment.</summary>
    public static string HostForLog(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return url.Scheme is "http" or "https" ? url.IdnHost : url.Scheme + ":";
    }

    /// <summary><see cref="HostForLog(Uri)"/> for text that may not be an address.</summary>
    public static string HostForLog(string? uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var url) ? HostForLog(url) : "(unreadable)";

    /// <summary>
    /// The host of a page the session did not open (UnsupportedPage), as the status screen names it (user decision
    /// 2026-12-21, <see cref="IInAppSession.RefusedHost"/>): the ASCII host name of an https address (punycode for an
    /// international name — the value the log has). An http address keeps <c>http://</c> in front: the app opens https
    /// pages only, and the bare name could be one it does open (http://remotedesktop.google.com). Never the port, user
    /// name, path, query or fragment. Null for any other address (about:blank, data:, javascript:, file:) and for text
    /// that is no address — and (review fix n6 of 2026-12-21) for an https address whose host the app does open, refused
    /// only for its port or user name (https://remotedesktop.google.com:8443/…): naming that host would say the app does
    /// not open it, so the status screen says the general text instead.
    /// </summary>
    public static string? RefusedHost(string? uri)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
        {
            return null;
        }

        var host = url.IdnHost;
        if (host.Length == 0 || !host.All(c => c is > ' ' and < '\u007F'))
        {
            return null;
        }

        if (url.Scheme is not "https")
        {
            return Uri.UriSchemeHttp + Uri.SchemeDelimiter + host;
        }

        return IsAllowedWithoutPortOrUser(url) ? null : host;
    }

    /// <summary>The same https address without its port and user name is one the app opens (its host is on the allow list).</summary>
    private static bool IsAllowedWithoutPortOrUser(Uri url)
    {
        try
        {
            var plain = new UriBuilder(url) { Port = -1, UserName = string.Empty, Password = string.Empty }.Uri;
            return GoogleRemoteLink.Classify(plain) != GoogleRemotePage.Outside;
        }
        catch (UriFormatException)
        {
            return false;
        }
    }
}
