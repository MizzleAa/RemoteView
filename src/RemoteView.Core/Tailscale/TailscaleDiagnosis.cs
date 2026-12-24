using RemoteView.Core.Abstractions;

namespace RemoteView.Core.Tailscale;

/// <summary>Why a connection to a Tailscale address may not work (VP-03, docs/plans/VPN.md D8). The screens choose the text.</summary>
public enum TailscaleHint
{
    /// <summary>Nothing to say.</summary>
    None,

    /// <summary>This PC has no Tailscale.</summary>
    NotInstalled,

    /// <summary>This PC's Tailscale service is not running.</summary>
    ServiceNotRunning,

    /// <summary>This PC's Tailscale is turned off.</summary>
    Stopped,

    /// <summary>This PC has to sign in to Tailscale.</summary>
    NeedsLogin,

    /// <summary>This PC waits for an administrator of the tailnet to approve it (NeedsMachineAuth).</summary>
    NeedsApproval,

    /// <summary>This PC's Tailscale is still connecting (Starting, NoState).</summary>
    Starting,

    /// <summary>No device of this tailnet has that address.</summary>
    PeerNotFound,

    /// <summary>The other PC is offline (turned off or asleep).</summary>
    PeerOffline,

    /// <summary>The other PC's key expired.</summary>
    PeerExpired,

    /// <summary>Failures only: the name was not found (disconnect reason 260); the other PC's IP address may work.</summary>
    PeerNameNotResolved,

    /// <summary>Failures only: the other PC is online, so check its Remote Desktop, firewall and incoming connections.</summary>
    PeerOnline,

    /// <summary>
    /// Failures only (review fix m2): the connecting screen of this attempt blamed this PC's Tailscale (missing, its
    /// service, off, signed out, waiting for approval, still connecting), and now it runs with the other PC online — the
    /// attempt failed for that cause, so [다시 연결] should work.
    /// </summary>
    NowRunning,
}

/// <summary>When the diagnosis is made: while connecting (only causes that block the connection) or after a failure.</summary>
public enum TailscaleDiagnosisPhase
{
    Connecting,
    Failed,
}

/// <summary>
/// A hint for a connection to a Tailscale address (VP-03, docs/plans/VPN.md §5.1). <see cref="Peer"/> is set only for
/// <see cref="TailscaleHint.PeerOffline"/>, <see cref="TailscaleHint.PeerExpired"/>,
/// <see cref="TailscaleHint.PeerNameNotResolved"/> and <see cref="TailscaleHint.PeerOnline"/> (the screen shows its name,
/// address and last-seen time).
/// </summary>
public sealed record TailscaleDiagnosis(TailscaleHint Hint, TailscaleDevice? Peer)
{
    /// <summary>No hint.</summary>
    public static TailscaleDiagnosis None { get; } = new(TailscaleHint.None, null);

    /// <summary>
    /// Pure. Whether <paramref name="host"/> is a Tailscale address is the caller's decision (D5); here the device is
    /// looked up, and a host that is an IPv4 address of 100.64.0.0/10 (<see cref="TailscaleAddress.IsSharedRangeIPv4"/>,
    /// shared with carrier-grade NAT) never gets <see cref="TailscaleHint.NotInstalled"/> or
    /// <see cref="TailscaleHint.PeerNotFound"/>.
    /// <list type="bullet">
    /// <item>NotInstalled → NotInstalled; ServiceNotRunning → ServiceNotRunning; Unavailable → None (what could not be
    /// read is not guessed).</item>
    /// <item>Ready: Stopped, NeedsLogin, NeedsMachineAuth (→ NeedsApproval), Starting and NoState (→ Starting) as they
    /// are; Unknown → None.</item>
    /// <item>Running: no such device → PeerNotFound; expired → PeerExpired; offline → PeerOffline; online → None while
    /// connecting, and after a failure NowRunning when <paramref name="connectingHint"/> blamed this PC (review fix m2),
    /// else PeerNameNotResolved (the host is a name and <paramref name="nameLookupFailed"/>) or PeerOnline.</item>
    /// <item>The host is this PC's own address or name → None (it is not another PC, and it is not missing).</item>
    /// </list>
    /// </summary>
    /// <param name="connectingHint">
    /// After a failure: the hint the connecting screen of the same attempt showed (None when it showed none). When it was a
    /// cause on this PC (NotInstalled, ServiceNotRunning, Stopped, NeedsLogin, NeedsApproval, Starting) and this PC's
    /// Tailscale runs now with the other PC online, the attempt failed for that cause — not for the other PC's Remote
    /// Desktop, firewall or name. Any other value, and every value while connecting, changes nothing.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="phase"/> is not a defined value.</exception>
    public static TailscaleDiagnosis Diagnose(
        string host,
        TailscaleSnapshot snapshot,
        TailscaleDiagnosisPhase phase,
        bool nameLookupFailed = false,
        TailscaleHint connectingHint = TailscaleHint.None)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!Enum.IsDefined(phase))
        {
            throw new ArgumentOutOfRangeException(nameof(phase), phase, "Unknown diagnosis phase.");
        }

        var sharedRange = TailscaleAddress.IsSharedRangeIPv4(host);
        return snapshot.Availability switch
        {
            TailscaleAvailability.NotInstalled => sharedRange ? None : Of(TailscaleHint.NotInstalled),
            TailscaleAvailability.ServiceNotRunning => Of(TailscaleHint.ServiceNotRunning),
            TailscaleAvailability.Ready when snapshot.Status is not null => DiagnoseReady(host, snapshot.Status, phase, nameLookupFailed, connectingHint, sharedRange),
            _ => None,
        };
    }

    /// <summary>
    /// A cause on this PC: Tailscale is missing, its service is not running, it is off, signed out, waiting for approval
    /// or still connecting — what the user changes here (installing it, the Tailscale app), never the other PC.
    /// </summary>
    private static bool IsAboutThisPc(TailscaleHint hint) => hint is TailscaleHint.NotInstalled or TailscaleHint.ServiceNotRunning
        or TailscaleHint.Stopped or TailscaleHint.NeedsLogin or TailscaleHint.NeedsApproval or TailscaleHint.Starting;

    private static TailscaleDiagnosis DiagnoseReady(
        string host,
        TailscaleStatus status,
        TailscaleDiagnosisPhase phase,
        bool nameLookupFailed,
        TailscaleHint connectingHint,
        bool sharedRange)
    {
        switch (status.BackendState)
        {
            case TailscaleBackendState.Stopped:
                return Of(TailscaleHint.Stopped);
            case TailscaleBackendState.NeedsLogin:
                return Of(TailscaleHint.NeedsLogin);
            case TailscaleBackendState.NeedsMachineAuth:
                return Of(TailscaleHint.NeedsApproval);
            case TailscaleBackendState.Starting or TailscaleBackendState.NoState:
                return Of(TailscaleHint.Starting);
            case TailscaleBackendState.Running:
                break;
            default:
                return None;
        }

        var peer = TailscaleAddress.FindPeer(status, host);
        if (peer is null)
        {
            return sharedRange || TailscaleAddress.Names(status.Self, host) ? None : Of(TailscaleHint.PeerNotFound);
        }

        if (peer.IsExpired)
        {
            return new(TailscaleHint.PeerExpired, peer);
        }

        if (!peer.IsOnline)
        {
            return new(TailscaleHint.PeerOffline, peer);
        }

        if (phase == TailscaleDiagnosisPhase.Connecting)
        {
            return None;
        }

        if (IsAboutThisPc(connectingHint))
        {
            // The other PC is online and this PC's Tailscale runs now, but it did not when the attempt started (the user
            // turned it on meanwhile): that is why it failed — neither the other PC's Remote Desktop nor the name.
            return Of(TailscaleHint.NowRunning);
        }

        var hostIsName = !TailscaleAddress.TryParseIp(host, allowBrackets: true, out _);
        return new(nameLookupFailed && hostIsName ? TailscaleHint.PeerNameNotResolved : TailscaleHint.PeerOnline, peer);
    }

    private static TailscaleDiagnosis Of(TailscaleHint hint) => new(hint, null);
}
