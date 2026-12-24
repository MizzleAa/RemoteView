namespace RemoteView.App.Services;

/// <summary>
/// The UI thread's synchronization context — one for the whole app (review fix A3). The composition root
/// (<c>AppServices</c>) makes it on the UI thread as a dispatcher context at Normal priority instead of the startup code's
/// Send priority, which runs batch connect turns and browser window checks ahead of every waiting operation: at Normal
/// they queue with the app's other UI work (first in, first out) — still ahead of rendering and input, which WPF ranks
/// lower. The session workspace (batch connect, and the Tailscale hints it moves past the state change that asked for
/// them — M8 review fix m1) and the Google Remote session factory (browser window timers) both take this one from their
/// constructors and post to it; neither reads <see cref="SynchronizationContext.Current"/>. No WPF type here: view models
/// and the session layer may hold it.
/// </summary>
/// <param name="context">
/// The UI thread's context, or null when the app was composed without a UI thread (some tests): batch connect then
/// refuses to start and browser windows are not tracked (said once, when it is made).
/// </param>
public sealed class UiThreadContext(SynchronizationContext? context)
{
    public SynchronizationContext? Context { get; } = context;
}
