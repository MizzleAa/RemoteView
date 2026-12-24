using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Services;

/// <summary>
/// The session area as seen by the connection list and quick connect: open a connection, show its status dot.
/// Implemented by <see cref="Sessions.SessionWorkspace"/> (sessions, panes and tabs). Call every member on the UI thread.
/// </summary>
public interface ISessionWorkspace
{
    /// <summary>True while at least one session is open (enables "session actions" and "full screen").</summary>
    bool HasSessions { get; }

    /// <summary>
    /// True while an in-app Google Remote session (B) is open — closing ones included, they hold the in-app browser until
    /// they are gone. The in-app sign-in cannot be cleared meanwhile (GR-07). <see cref="SessionsChanged"/> follows it.
    /// </summary>
    bool HasInAppSessions { get; }

    /// <summary>
    /// Opens a session for <paramref name="connection"/>, or activates the existing one when that saved connection
    /// is already open (SS-02). Saved connections (<see cref="ResolvedConnection.ConnectionId"/> not null) are added to
    /// the recent connections.
    /// </summary>
    void Open(ResolvedConnection connection);

    /// <summary>
    /// Batch connect (CM-05, M4 D7): queues saved connections and returns at once with the number queued. The first one
    /// opens now and every further new session one <see cref="Sessions.SessionWorkspace.BatchConnectInterval"/> after
    /// the previous one, in the given order. A connection that is already open is shown in its turn (SS-02) without a
    /// wait; one deleted meanwhile is skipped. Settings are resolved when its turn comes. The queue outlives the modal
    /// that started it; it stops when the user cancels it (<see cref="CancelBatch"/>) or the app starts closing. Every
    /// turn runs on the UI thread.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The workspace has no UI thread context to run the later turns on (it was not created on the UI thread).
    /// </exception>
    int OpenSequentially(IReadOnlyList<Guid> connectionIds);

    /// <summary>The saved connections the batch connect has not opened yet (0: no batch is running).</summary>
    int PendingBatchCount { get; }

    /// <summary>
    /// Stops the batch connect ([중지] in the connection list): the connections not opened yet are dropped, the sessions
    /// already opened stay. Returns how many were dropped (0 when no batch was running).
    /// </summary>
    int CancelBatch();

    /// <summary>Activates the open session of a saved connection. False when it is not open.</summary>
    bool TryActivate(Guid connectionId);

    /// <summary>The state of the saved connection's session, or null when it is not open.</summary>
    SessionState? GetState(Guid connectionId);

    /// <summary>Raised after sessions were opened or closed, a state changed, or another session became active.</summary>
    event EventHandler? SessionsChanged;

    /// <summary>
    /// Raised after <see cref="PendingBatchCount"/> changed: connections were queued, a turn of the batch ran, or the
    /// batch was cancelled or dropped at app exit.
    /// </summary>
    event EventHandler? BatchChanged;
}
