using Microsoft.Extensions.Logging;
using RemoteView.App.Services;
using RemoteView.Core.Sessions;
using RemoteView.Core.Tailscale;

namespace RemoteView.App.Sessions;

/// <summary>
/// The Tailscale hint of a status screen (VP-03, DESIGN-SYSTEM §2.7): the diagnosis, and whether [Tailscale 열기] can start
/// the app (<see cref="Core.Abstractions.TailscaleSnapshot.HasApp"/> of that check).
/// </summary>
public sealed record TailscaleSessionHint(TailscaleDiagnosis Diagnosis, bool CanOpenApp);

/// <summary>
/// Follows the RDP sessions to Tailscale addresses (VP-03; docs/plans/VPN.md D5, D8, §5.4.2, §5.8) and gives each one the
/// hint of its status screen. The workspace attaches every session it adds and detaches it when it goes; only RDP
/// sessions whose host <c>isTailscaleHost</c> accepts are followed. A state change never diagnoses in its own call: the
/// session raises Connecting before it calls the ActiveX Connect() (<c>RdpSession</c>: SetState, then StartConnection),
/// so the whole diagnosis — asking the gateway included — is posted to the UI thread's context and starts on its next
/// turn (review fix m1). Even a reused (cached) answer is shown after Connect(); nothing ever waits for it (D8). On the
/// session's state changes:
/// <list type="bullet">
/// <item>Connecting: the hint and the attempt's connecting cause go; then a check at most <see cref="ConnectingMaxAge"/>
/// old, whose hint is remembered as this attempt's connecting cause.</item>
/// <item>Error with a network or unknown disconnect (or none): a fresh check, diagnosed as a failure (name lookup failed:
/// reason 260) with the attempt's connecting cause — a cause on this PC that is gone now reads "now on, reconnect"
/// (review fix m2). Other errors (authentication, server, …) have no hint.</item>
/// <item>Any other state (the logon screen, connected, reconnecting, disconnecting, disconnected): the hint and the
/// connecting cause go (the attempt got past connecting).</item>
/// </list>
/// Every change starts a new generation: an answer — or a posted turn — that arrives after the session moved on, closed
/// or was detached is dropped. The log has the session id and the hint's kind only — never the host, a device name or an
/// address (VPN.md §5.6). UI thread only.
/// </summary>
internal sealed class TailscaleSessionHints
{
    /// <summary>How old a check may be when a connection starts (D4): a session that just failed asked a moment ago.</summary>
    public static readonly TimeSpan ConnectingMaxAge = TimeSpan.FromSeconds(2);

    /// <summary>The RDP disconnect reason of a name that could not be found (DNS lookup failure).</summary>
    internal const int NameLookupFailedReason = 260;

    /// <summary>What the test switch's hosts end with (VPN.md §5.7: the UI tests' <c>rv-smoke.invalid</c>).</summary>
    private const string InvalidSuffix = ".invalid";

    private readonly ITailscaleStatus _status;
    private readonly ILogger _logger;
    private readonly Func<string, bool> _isTailscaleHost;
    private readonly SynchronizationContext? _uiContext;
    private readonly Dictionary<Guid, Followed> _followed = [];

    /// <param name="status">The app's Tailscale gateway.</param>
    /// <param name="logger">Gets one line per hint (its kind only).</param>
    /// <param name="isTailscaleHost">Whether a session's host is followed (<see cref="IsTailscaleHost"/> in the app).</param>
    /// <param name="uiContext">
    /// The UI thread's context (the workspace's <see cref="UiThreadContext"/>): every diagnosis starts on its next
    /// turn, after the call that changed the state (review fix m1). Null (tests without a UI thread): at once.
    /// </param>
    public TailscaleSessionHints(ITailscaleStatus status, ILogger logger, Func<string, bool> isTailscaleHost, SynchronizationContext? uiContext)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(isTailscaleHost);
        _status = status;
        _logger = logger;
        _isTailscaleHost = isTailscaleHost;
        _uiContext = uiContext;
    }

    /// <summary>How many sessions are followed now.</summary>
    internal int Count => _followed.Count;

    /// <summary>
    /// D5: a Tailscale address — 100.64.0.0/10, fd7a:115c:a1e0::/48 or a <c>*.ts.net</c> name. With
    /// <paramref name="invalidHostsToo"/> (the test switch of the UI tests, <see cref="TestSwitches.TailscaleAliasesInvalidHosts"/>)
    /// a name ending with <c>.invalid</c> too, so a UI test makes a hint without looking up a real name.
    /// </summary>
    public static bool IsTailscaleHost(string? host, bool invalidHostsToo) =>
        TailscaleAddress.LooksLikeTailscale(host)
        || (invalidHostsToo && host is { Length: > 0 } && host.EndsWith(InvalidSuffix, StringComparison.OrdinalIgnoreCase));

    /// <summary>Starts following <paramref name="session"/> when it is an RDP session to a Tailscale address.</summary>
    public void Attach(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (session.Rdp is null || _followed.ContainsKey(session.Id) || !_isTailscaleHost(session.Connection.Host))
        {
            return;
        }

        var followed = new Followed(SessionState.Idle);
        _followed[session.Id] = followed;
        session.SessionChanged += OnSessionChanged;
        if (session.State != SessionState.Idle)
        {
            OnStateChanged(session, followed);
        }
    }

    /// <summary>Stops following <paramref name="session"/>: an answer still on its way is dropped.</summary>
    public void Detach(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (_followed.Remove(session.Id, out var followed))
        {
            followed.Generation++;
            session.SessionChanged -= OnSessionChanged;
        }
    }

    private void OnSessionChanged(object? sender, EventArgs e)
    {
        if (sender is not SessionViewModel session || !_followed.TryGetValue(session.Id, out var followed))
        {
            return;
        }

        if (session.IsClosing)
        {
            // Closing: whatever is on its way is not shown any more.
            followed.Generation++;
            return;
        }

        if (session.State != followed.State)
        {
            OnStateChanged(session, followed);
        }
    }

    private void OnStateChanged(SessionViewModel session, Followed followed)
    {
        followed.State = session.State;
        followed.Generation++;
        switch (session.State)
        {
            case SessionState.Connecting:
                // A new attempt: what its connecting screen will say is not known yet.
                followed.ConnectingCause = TailscaleHint.None;
                session.TailscaleHint = null;
                DiagnoseLater(session, followed, TailscaleDiagnosisPhase.Connecting, nameLookupFailed: false);
                break;
            case SessionState.Error when session.Rdp?.LastDisconnect is not { } disconnect
                || disconnect.Kind is DisconnectKind.Network or DisconnectKind.Unknown:
                // The hint of the connecting screen stays until the fresh one replaces it (no flicker).
                DiagnoseLater(session, followed, TailscaleDiagnosisPhase.Failed, session.Rdp?.LastDisconnect?.Reason == NameLookupFailedReason);
                break;
            default:
                // The attempt got past connecting (or ended otherwise): its connecting cause no longer explains anything.
                followed.ConnectingCause = TailscaleHint.None;
                session.TailscaleHint = null;
                break;
        }
    }

    /// <summary>
    /// Starts the diagnosis of the generation that is current now on the UI thread's next turn (review fix m1): the state
    /// change is still being raised — for Connecting before the ActiveX Connect() — and neither it nor Connect() waits
    /// for, or works on, a hint. Without a UI context (tests without a UI thread) it starts at once.
    /// </summary>
    private void DiagnoseLater(SessionViewModel session, Followed followed, TailscaleDiagnosisPhase phase, bool nameLookupFailed)
    {
        var generation = followed.Generation;
        if (_uiContext is { } context)
        {
            context.Post(_ => _ = DiagnoseAsync(session, followed, generation, phase, nameLookupFailed), null);
        }
        else
        {
            _ = DiagnoseAsync(session, followed, generation, phase, nameLookupFailed);
        }
    }

    /// <summary>
    /// Asks the gateway, then shows the hint — unless the session moved on, closed or was detached before its turn (then
    /// nothing is asked at all) or meanwhile. A connecting hint is remembered as the attempt's connecting cause; a failure
    /// is diagnosed with it (review fix m2).
    /// </summary>
    private async Task DiagnoseAsync(SessionViewModel session, Followed followed, int generation, TailscaleDiagnosisPhase phase, bool nameLookupFailed)
    {
        if (!IsCurrent(session, followed, generation))
        {
            return; // The session moved on before this turn came.
        }

        Core.Abstractions.TailscaleSnapshot snapshot;
        try
        {
            snapshot = await _status.GetAsync(phase == TailscaleDiagnosisPhase.Connecting ? ConnectingMaxAge : TimeSpan.Zero);
        }
        catch (Exception ex)
        {
            // Never a reason to change the connection or the screen; only the kind of failure is logged.
            _logger.LogWarning("Session {SessionId}: no Tailscale hint ({Error})", session.Id, ex.GetType().Name);
            return;
        }

        if (!IsCurrent(session, followed, generation))
        {
            return; // A late answer: the session moved on (or closed) meanwhile.
        }

        // While connecting the cause is None (a new attempt) and Core ignores it anyway.
        var diagnosis = TailscaleDiagnosis.Diagnose(session.Connection.Host, snapshot, phase, nameLookupFailed, followed.ConnectingCause);
        if (phase == TailscaleDiagnosisPhase.Connecting)
        {
            followed.ConnectingCause = diagnosis.Hint;
        }

        if (diagnosis.Hint == TailscaleHint.None)
        {
            session.TailscaleHint = null;
            return;
        }

        session.TailscaleHint = new TailscaleSessionHint(diagnosis, snapshot.HasApp);
        _logger.LogInformation("Session {SessionId}: Tailscale hint {Hint}", session.Id, diagnosis.Hint);
    }

    /// <summary>The session is still followed by this entry, open, and in the state of <paramref name="generation"/>.</summary>
    private bool IsCurrent(SessionViewModel session, Followed followed, int generation) =>
        generation == followed.Generation && !session.IsClosing
        && _followed.TryGetValue(session.Id, out var current) && ReferenceEquals(current, followed);

    /// <summary>
    /// The state a followed session was last seen in, the generation of its hint, and what the connecting screen of the
    /// current attempt said (review fix m2 — None until it said something, and once the attempt moved on).
    /// </summary>
    private sealed class Followed(SessionState state)
    {
        public SessionState State { get; set; } = state;

        public int Generation { get; set; }

        public TailscaleHint ConnectingCause { get; set; }
    }
}
