namespace RemoteView.App.GoogleRemote;

/// <summary>
/// The Win32 side of a browser window session (A, docs/plans/GR.md §5.6): start the browser, list its windows, bring one
/// to the front, ask one to close. Everything else — which browser, the search for the new window, the check that it is
/// still open — is <see cref="ExternalBrowserSession"/>'s and is unit tested with a fake. Windows are compared by the
/// browser's executable name, not by process id: Chrome and Edge hand a new window to a process that is already running
/// (GR-S0 pre-test). Only a window a session tracks (<see cref="Track"/>) is ever checked, activated or closed: any other
/// handle reads as gone (fail-closed, review fix A1). UI thread only.
/// </summary>
internal interface IExternalWindows
{
    /// <summary>
    /// Starts <paramref name="executable"/> (a full path) with exactly <paramref name="arguments"/> (Process.Start with
    /// ArgumentList, UseShellExecute = false: no shell parsing). False when it could not be started (logged).
    /// </summary>
    bool Start(string executable, IReadOnlyList<string> arguments);

    /// <summary>
    /// The visible top-level windows (unowned, not tool windows) of the processes named <paramref name="executableName"/>
    /// ("chrome.exe").
    /// </summary>
    IReadOnlySet<nint> Snapshot(string executableName);

    /// <summary>
    /// The visible top-level windows of <paramref name="executableName"/> that are not in <paramref name="before"/> — all of
    /// them, so that the session can tell one new window from several (it tracks exactly one, never a guess). Remembers
    /// nothing: a window is only known once it is tracked.
    /// </summary>
    IReadOnlyList<nint> FindNew(string executableName, IReadOnlySet<nint> before);

    /// <summary>
    /// A session tracks <paramref name="window"/> from now on: the window — still a visible top-level window of
    /// <paramref name="executableName"/> — and the process it belongs to are remembered, so a handle that Windows later
    /// gives to another window is never activated or closed. False (nothing remembered) when it is no such window.
    /// </summary>
    bool Track(string executableName, nint window);

    /// <summary>The session no longer tracks <paramref name="window"/> (the window itself is not touched).</summary>
    void Forget(nint window);

    /// <summary>
    /// The tracked window still exists and still belongs to the process it was tracked in. False for a handle that is not
    /// tracked (fail-closed).
    /// </summary>
    bool IsAlive(nint window);

    /// <summary>Restores the tracked window when it is minimized and brings it to the front. False when it is gone, not tracked, or refused.</summary>
    bool Activate(nint window);

    /// <summary>
    /// Asks the tracked window to close (WM_CLOSE posted, not waited for) and forgets it. Nothing happens when it is gone
    /// or not tracked.
    /// </summary>
    void RequestClose(nint window);
}
