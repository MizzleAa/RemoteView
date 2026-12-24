namespace RemoteView.App.Services;

/// <summary>What clearing the in-app Google sign-in did (<see cref="IInAppSignIn.ClearAsync"/>).</summary>
public enum InAppSignInClearResult
{
    /// <summary>The in-app browser's data (Google sign-in, cookies) is gone; the next in-app session signs in again.</summary>
    Cleared,

    /// <summary>The in-app browser still uses its files: they are deleted when the app starts next time.</summary>
    AtNextStart,

    /// <summary>An in-app session is open: nothing was deleted (close the in-app sessions first).</summary>
    SessionsOpen,

    /// <summary>
    /// The folder is not the app's own to delete — a junction or link, or a folder without the app's marker (one the app
    /// did not make, review fix m5): nothing was deleted.
    /// </summary>
    NotDeleted,
}

/// <summary>
/// The in-app Google sign-in (GR-07, docs/plans/GR.md §5.7): the WebView2 user data folder of the in-app sessions, where
/// the web pages keep the Google sign-in. The app never reads it (Chromium protects it); it can only delete it, while no
/// in-app session is open. Implemented by <c>GoogleRemote.WebViewEnvironmentProvider</c>. UI thread only.
/// </summary>
public interface IInAppSignIn
{
    /// <summary>
    /// Deletes the in-app browser's user data folder once its browser process let go of it (a few seconds after the last
    /// in-app session closed). When it is still in use it is deleted at the next start; while an in-app session is open
    /// nothing is deleted, and a folder that is not the app's own is never deleted. Never throws for file errors.
    /// </summary>
    Task<InAppSignInClearResult> ClearAsync();
}
