using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace RemoteView.Core.Tailscale;

/// <summary>
/// This PC's Tailscale state: the <c>BackendState</c> of <c>tailscale status --json</c> (Tailscale's ipn.State, case
/// ignored, docs/plans/VPN.md §5.1). A value this build does not know is <see cref="Unknown"/>.
/// </summary>
public enum TailscaleBackendState
{
    /// <summary>Missing, not a string, or a state this build does not know.</summary>
    Unknown = 0,

    /// <summary>The service has just started and has no state yet.</summary>
    NoState,

    /// <summary>Signed out: the user signs in in the Tailscale app.</summary>
    NeedsLogin,

    /// <summary>Signed in; an administrator of the tailnet has to approve this device.</summary>
    NeedsMachineAuth,

    /// <summary>Signed in but turned off.</summary>
    Stopped,

    /// <summary>Connecting to the tailnet.</summary>
    Starting,

    /// <summary>Connected.</summary>
    Running,
}

/// <summary>
/// One device of the tailnet (this PC or a peer): only the values the screens show and a connection needs. Accounts,
/// keys, endpoints and the login link are never part of it (D11). Immutable and compared by value
/// (<see cref="Addresses"/> in order). <see cref="ToString"/> has no name and no address, so it may go to a log.
/// </summary>
public sealed record TailscaleDevice
{
    /// <summary>
    /// Display name: the first label of <see cref="DnsName"/> (the machine name), otherwise the cleaned host name,
    /// otherwise the first address. Never empty.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// The MagicDNS name without the trailing dot: lower-case ASCII labels of <c>[a-z0-9-]</c> joined by dots, at most
    /// 253 characters. Null when the output has none or it is not of that form.
    /// </summary>
    public string? DnsName { get; init; }

    /// <summary>The valid Tailscale addresses of <c>TailscaleIPs</c> (100.64.0.0/10, fd7a:115c:a1e0::/48), IPv4 first.</summary>
    public IReadOnlyList<IPAddress> Addresses { get; init; } = [];

    /// <summary>
    /// "windows", "linux", "macOS", "iOS", "android" and so on (control and format characters removed, at most 32
    /// characters). Empty when unknown.
    /// </summary>
    public string Os { get; init; } = "";

    /// <summary>Connected to the coordination server.</summary>
    public bool IsOnline { get; init; }

    /// <summary>The device's key expired: nobody reaches it until it signs in again.</summary>
    public bool IsExpired { get; init; }

    /// <summary>When the coordination server last saw the device (UTC). Null when unknown or never (Go's zero time 0001-01-01).</summary>
    public DateTimeOffset? LastSeen { get; init; }

    /// <summary>The device runs Windows (<see cref="Os"/> is "windows", case ignored).</summary>
    public bool IsWindows => string.Equals(Os, "windows", StringComparison.OrdinalIgnoreCase);

    /// <summary>The first IPv4 address of <see cref="Addresses"/>, or null.</summary>
    public IPAddress? IPv4 => Addresses.FirstOrDefault(static address => address.AddressFamily == AddressFamily.InterNetwork);

    public bool Equals(TailscaleDevice? other) =>
        ReferenceEquals(this, other)
        || (other is not null
            && string.Equals(Name, other.Name, StringComparison.Ordinal)
            && string.Equals(DnsName, other.DnsName, StringComparison.Ordinal)
            && Addresses.SequenceEqual(other.Addresses)
            && string.Equals(Os, other.Os, StringComparison.Ordinal)
            && IsOnline == other.IsOnline
            && IsExpired == other.IsExpired
            && LastSeen == other.LastSeen);

    public override int GetHashCode()
    {
        var hash = default(HashCode);
        hash.Add(Name, StringComparer.Ordinal);
        hash.Add(DnsName, StringComparer.Ordinal);
        foreach (var address in Addresses)
        {
            hash.Add(address);
        }

        hash.Add(Os, StringComparer.Ordinal);
        hash.Add(IsOnline);
        hash.Add(IsExpired);
        hash.Add(LastSeen);
        return hash.ToHashCode();
    }

    /// <summary>
    /// "device (windows, online)": the kind of OS and the state only. Any OS other than Windows is "other OS", so text
    /// that a device reports about itself never reaches a log.
    /// </summary>
    public override string ToString()
    {
        var os = IsWindows ? "windows" : Os.Length == 0 ? "unknown OS" : "other OS";
        return "device (" + os + (IsOnline ? ", online" : ", offline") + (IsExpired ? ", expired)" : ")");
    }
}

/// <summary>
/// What one <c>tailscale status --json</c> said (docs/plans/VPN.md §5.1). Immutable and compared by value
/// (<see cref="Peers"/> in order). <see cref="ToString"/> has no names, addresses or tailnet, so it may go to a log.
/// </summary>
public sealed record TailscaleStatus
{
    public TailscaleBackendState BackendState { get; init; }

    /// <summary>This PC, when the output describes it.</summary>
    public TailscaleDevice? Self { get; init; }

    /// <summary>
    /// The devices of the <c>Peer</c> map without the devices shared in from other accounts (<c>ShareeNode</c>). The order
    /// means nothing: the screens sort.
    /// </summary>
    public IReadOnlyList<TailscaleDevice> Peers { get; init; } = [];

    /// <summary><c>CurrentTailnet.MagicDNSEnabled</c>; null when the output does not have it (signed out, older versions).</summary>
    public bool? MagicDnsEnabled { get; init; }

    /// <summary>How many of <see cref="Peers"/> are online.</summary>
    public int OnlinePeerCount => Peers.Count(static peer => peer.IsOnline);

    public bool Equals(TailscaleStatus? other) =>
        ReferenceEquals(this, other)
        || (other is not null
            && BackendState == other.BackendState
            && Equals(Self, other.Self)
            && Peers.SequenceEqual(other.Peers)
            && MagicDnsEnabled == other.MagicDnsEnabled);

    public override int GetHashCode()
    {
        var hash = default(HashCode);
        hash.Add(BackendState);
        hash.Add(Self);
        foreach (var peer in Peers)
        {
            hash.Add(peer);
        }

        hash.Add(MagicDnsEnabled);
        return hash.ToHashCode();
    }

    /// <summary>"Running, 3 devices (2 online)": the state and the counts only.</summary>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{BackendState}, {Peers.Count} devices ({OnlinePeerCount} online)");
}
