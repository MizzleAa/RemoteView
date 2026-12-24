using RemoteView.Core.Abstractions;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Sessions;

/// <summary>
/// What the placeholder of a Google Remote browser window session (A, the emergency "브라우저로 열기") says beyond the Core
/// contract (App only, no Win32 or WPF types): the browser, and whether the session still looks for the window it opened.
/// Its <see cref="IRemoteSession.StateChanged"/> is also raised when one of these changes.
/// </summary>
internal interface IBrowserWindowSession : IGoogleRemoteSession
{
    /// <summary>
    /// The browser it opened. Null before the first start, and when neither Edge nor Chrome was found
    /// (<see cref="GoogleRemoteProblem.BrowserMissing"/>).
    /// </summary>
    BrowserKind? Browser { get; }

    /// <summary>
    /// The browser was started and its new window is still being looked for (at most 10 seconds): not tracked yet, but not
    /// given up either.
    /// </summary>
    bool IsFindingWindow { get; }

    /// <summary>
    /// Another search of the same browser overlapped this session's, so its window cannot be told apart (re-review fix):
    /// true until no search of that browser runs any more. Reopening meanwhile would only add another window of the same
    /// device, so the placeholder does not offer it yet.
    /// </summary>
    bool IsWindowSearchContested { get; }
}
