using RemoteView.Core.Sessions;

namespace RemoteView.App.Sessions;

/// <summary>Why the page of an in-app Google Remote session could not be opened (<see cref="GoogleRemoteProblem.NavigationFailed"/>).</summary>
internal enum WebPageFailure
{
    /// <summary>The navigation was stopped or replaced by another one: not a failure the user sees.</summary>
    Canceled,

    /// <summary>The network connection is gone.</summary>
    Offline,

    /// <summary>The server's name could not be resolved.</summary>
    NameNotResolved,

    /// <summary>The server could not be reached or refused the connection.</summary>
    CannotConnect,

    /// <summary>The server did not answer in time.</summary>
    Timeout,

    /// <summary>The connection was aborted or reset on the way.</summary>
    ConnectionLost,

    /// <summary>The server's certificate (or the client certificate) has a problem.</summary>
    Certificate,

    /// <summary>A proxy or the network asks for credentials.</summary>
    Authentication,

    /// <summary>Anything else (an unexpected response, a failed redirect, an unknown error).</summary>
    Other,
}

/// <summary><see cref="IInAppSession.DeviceRequested"/>: the Chrome Remote Desktop device a page asked to open in a new window.</summary>
internal sealed class InAppDeviceRequestedEventArgs : EventArgs
{
    /// <param name="deviceUrl">The device link, normalized (<c>GoogleRemoteLink.TryNormalizeDeviceUrl</c>).</param>
    public InAppDeviceRequestedEventArgs(string deviceUrl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(deviceUrl);
        DeviceUrl = deviceUrl;
    }

    /// <summary>The normalized device link (no query or fragment). Never logged whole: only its short id.</summary>
    public string DeviceUrl { get; }
}

/// <summary>
/// What the status screen and the workspace need from an in-app Google Remote session (B) beyond the Core contract (App
/// only, no WebView2 types — the view models never see the WebView2 session itself). Its
/// <see cref="IRemoteSession.StateChanged"/> is also raised when one of these changes.
/// </summary>
internal interface IInAppSession : IGoogleRemoteSession
{
    /// <summary>
    /// The page asked to open a Chrome Remote Desktop device in a new window — the user Ctrl+clicked or middle-clicked a
    /// device of the device list — and the user did ask for it (at most one every two seconds, like any page's request to
    /// open something). The workspace opens that device in a new tab in the app, never in a browser window (review fix m1
    /// of 2026-12-21, docs/plans/GR.md §9.6). Raised on the UI thread's next turn, never inside the web control's callback.
    /// </summary>
    event EventHandler<InAppDeviceRequestedEventArgs>? DeviceRequested;

    /// <summary>Why the page could not be opened while <see cref="IGoogleRemoteSession.Problem"/> is NavigationFailed; otherwise null.</summary>
    WebPageFailure? PageFailure { get; }

    /// <summary>
    /// While <see cref="IGoogleRemoteSession.Problem"/> is UnsupportedPage: the host of the page the session did not open,
    /// so the status screen can name it (user decision 2026-12-21, docs/plans/GR.md §5.7). Only the host name of an https
    /// address, as ASCII (punycode for an international name, so a look-alike shows as what it is; the value the log has),
    /// or <c>http://</c> and the host name for an http address (the app opens https only) — never the port, user name,
    /// path, query or fragment. Null otherwise, and when the address had no such host (about:blank, data:, javascript:,
    /// file:, unreadable text).
    /// </summary>
    string? RefusedHost { get; }

    /// <summary>
    /// Its web control cannot be used again (the browser process ended, or WPF shut the control down): [다시 연결] has to
    /// start a new session in its place.
    /// </summary>
    bool NeedsNewSession { get; }
}
