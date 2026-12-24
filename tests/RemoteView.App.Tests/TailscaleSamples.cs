using System.Net;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Tailscale;

namespace RemoteView.App.Tests;

/// <summary>
/// Made-up Tailscale states for the App tests (M8): devices <c>rv-test-*</c>, the tailnet <c>tailnet-test.ts.net</c> and
/// addresses <c>100.64.0.x</c> — never a real device, account or tailnet (docs/plans/VPN.md safety rules).
/// </summary>
internal static class TailscaleSamples
{
    public const string Tailnet = "tailnet-test.ts.net";

    public const string Version = "1.80.2.0";

    /// <summary>This PC as its own status describes it.</summary>
    public static TailscaleDevice Self { get; } = Device("rv-test-self", "100.64.0.10");

    public static TailscaleSnapshot NotInstalled { get; } = new(TailscaleAvailability.NotInstalled, null, false, null);

    public static TailscaleSnapshot ServiceNotRunning { get; } = new(TailscaleAvailability.ServiceNotRunning, Version, true, null);

    public static TailscaleSnapshot Unavailable { get; } = new(TailscaleAvailability.Unavailable, Version, true, null, TailscaleFailure.ExitCode);

    /// <summary>A device named <paramref name="name"/> with the MagicDNS name <c>{name}.tailnet-test.ts.net</c> (unless <paramref name="hasDnsName"/> is false).</summary>
    public static TailscaleDevice Device(
        string name,
        string ip,
        bool online = true,
        string os = "windows",
        bool expired = false,
        DateTimeOffset? lastSeen = null,
        bool hasDnsName = true) => new()
        {
            Name = name,
            DnsName = hasDnsName ? name + "." + Tailnet : null,
            Addresses = [IPAddress.Parse(ip)],
            Os = os,
            IsOnline = online,
            IsExpired = expired,
            LastSeen = lastSeen,
        };

    public static TailscaleStatus Status(TailscaleBackendState state, bool? magicDns, params TailscaleDevice[] peers) => new()
    {
        BackendState = state,
        Self = Self,
        Peers = peers,
        MagicDnsEnabled = magicDns,
    };

    /// <summary>The status was read (the app can be opened unless <paramref name="hasApp"/> is false).</summary>
    public static TailscaleSnapshot Ready(TailscaleStatus status, bool hasApp = true) => new(TailscaleAvailability.Ready, Version, hasApp, status);

    /// <summary>Connected with MagicDNS on, and these peers.</summary>
    public static TailscaleSnapshot Running(params TailscaleDevice[] peers) => Ready(Status(TailscaleBackendState.Running, true, peers));

    /// <summary>Read, in <paramref name="state"/>, without peers.</summary>
    public static TailscaleSnapshot InState(TailscaleBackendState state, bool hasApp = true) => Ready(Status(state, null), hasApp);
}
