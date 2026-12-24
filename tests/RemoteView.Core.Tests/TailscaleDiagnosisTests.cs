using RemoteView.Core.Abstractions;
using RemoteView.Core.Tailscale;

namespace RemoteView.Core.Tests;

/// <summary>
/// VP-03 / docs/plans/VPN.md §5.1 and D8: what the session status screen says for a connection to a Tailscale address.
/// The tailnet is running.json: rv-test-b (online), rv-test-phone (offline), rv-test-old (expired), this PC rv-test-a.
/// </summary>
public sealed class TailscaleDiagnosisTests
{
    private const string OnlineName = "rv-test-b.tailnet-test.ts.net";
    private const string OnlineIp = "100.64.0.12";
    private const string OfflineName = "rv-test-phone.tailnet-test.ts.net";
    private const string ExpiredName = "rv-test-old.tailnet-test.ts.net";
    private const string MissingName = "rv-test-missing.tailnet-test.ts.net";

    private static readonly TailscaleStatus Tailnet = TailscaleStatusParserTests.Parse("running.json");

    public static TheoryData<TailscaleAvailability, TailscaleBackendState?, TailscaleHint> ThisPcCases => new()
    {
        { TailscaleAvailability.NotInstalled, null, TailscaleHint.NotInstalled },
        { TailscaleAvailability.ServiceNotRunning, null, TailscaleHint.ServiceNotRunning },
        { TailscaleAvailability.Unavailable, null, TailscaleHint.None },
        { TailscaleAvailability.Ready, TailscaleBackendState.Stopped, TailscaleHint.Stopped },
        { TailscaleAvailability.Ready, TailscaleBackendState.NeedsLogin, TailscaleHint.NeedsLogin },
        { TailscaleAvailability.Ready, TailscaleBackendState.NeedsMachineAuth, TailscaleHint.NeedsApproval },
        { TailscaleAvailability.Ready, TailscaleBackendState.Starting, TailscaleHint.Starting },
        { TailscaleAvailability.Ready, TailscaleBackendState.NoState, TailscaleHint.Starting },
        { TailscaleAvailability.Ready, TailscaleBackendState.Unknown, TailscaleHint.None },
    };

    [Theory]
    [MemberData(nameof(ThisPcCases))]
    public void ThisPcStates_MapToTheirHints(TailscaleAvailability availability, TailscaleBackendState? state, TailscaleHint expected)
    {
        var snapshot = Snapshot(availability, state is null ? null : Tailnet with { BackendState = state.Value });

        foreach (var phase in Enum.GetValues<TailscaleDiagnosisPhase>())
        {
            // This PC's problems come first and hold for every peer, known or not (IPv4 hosts: SharedRangeIPv4 below).
            foreach (var host in (string[])[OnlineName, "fd7a:115c:a1e0::c", MissingName])
            {
                var diagnosis = TailscaleDiagnosis.Diagnose(host, snapshot, phase, nameLookupFailed: true);

                Assert.Equal(new TailscaleDiagnosis(expected, null), diagnosis);
            }
        }
    }

    [Theory]
    [InlineData(TailscaleFailure.CliMissing)]
    [InlineData(TailscaleFailure.StartFailed)]
    [InlineData(TailscaleFailure.TimedOut)]
    [InlineData(TailscaleFailure.TooLarge)]
    [InlineData(TailscaleFailure.ExitCode)]
    [InlineData(TailscaleFailure.Unreadable)]
    public void Unavailable_SaysNothing(TailscaleFailure failure)
    {
        var snapshot = new TailscaleSnapshot(TailscaleAvailability.Unavailable, "1.0.0.0", HasApp: true, Status: null, failure);

        Assert.Same(TailscaleDiagnosis.None, TailscaleDiagnosis.Diagnose(MissingName, snapshot, TailscaleDiagnosisPhase.Failed));
    }

    [Fact]
    public void ReadyWithoutAStatus_SaysNothing()
    {
        var snapshot = new TailscaleSnapshot(TailscaleAvailability.Ready, "1.0.0.0", HasApp: true, Status: null);

        Assert.Equal(TailscaleDiagnosis.None, TailscaleDiagnosis.Diagnose(MissingName, snapshot, TailscaleDiagnosisPhase.Failed));
    }

    [Fact]
    public void Peer_MissingOfflineExpiredOnline()
    {
        var snapshot = Running();
        var failed = TailscaleDiagnosisPhase.Failed;

        Assert.Equal(new TailscaleDiagnosis(TailscaleHint.PeerNotFound, null), TailscaleDiagnosis.Diagnose(MissingName, snapshot, failed));
        Assert.Equal(new TailscaleDiagnosis(TailscaleHint.PeerOffline, Peer("rv-test-phone")), TailscaleDiagnosis.Diagnose(OfflineName, snapshot, failed));
        Assert.Equal(new TailscaleDiagnosis(TailscaleHint.PeerExpired, Peer("rv-test-old")), TailscaleDiagnosis.Diagnose(ExpiredName, snapshot, failed));
        Assert.Equal(new TailscaleDiagnosis(TailscaleHint.PeerOnline, Peer("rv-test-b")), TailscaleDiagnosis.Diagnose(OnlineName, snapshot, failed));
        Assert.Equal(new TailscaleDiagnosis(TailscaleHint.PeerOnline, Peer("rv-test-b")), TailscaleDiagnosis.Diagnose(OnlineIp, snapshot, failed));
        Assert.Equal(new TailscaleDiagnosis(TailscaleHint.PeerOnline, Peer("rv-test-b")), TailscaleDiagnosis.Diagnose("[fd7a:115c:a1e0::c]", snapshot, failed));
    }

    [Fact]
    public void Peer_ExpiredWinsOverOnline()
    {
        var expiredOnline = Peer("rv-test-b") with { IsExpired = true };
        var snapshot = Snapshot(TailscaleAvailability.Ready, Tailnet with { Peers = [expiredOnline] });

        Assert.Equal(
            new TailscaleDiagnosis(TailscaleHint.PeerExpired, expiredOnline),
            TailscaleDiagnosis.Diagnose(OnlineName, snapshot, TailscaleDiagnosisPhase.Connecting));
    }

    [Fact]
    public void Connecting_ShowsBlockingCausesOnly()
    {
        var snapshot = Running();
        var connecting = TailscaleDiagnosisPhase.Connecting;

        Assert.Equal(TailscaleHint.PeerNotFound, TailscaleDiagnosis.Diagnose(MissingName, snapshot, connecting).Hint);
        Assert.Equal(TailscaleHint.PeerOffline, TailscaleDiagnosis.Diagnose(OfflineName, snapshot, connecting).Hint);
        Assert.Equal(TailscaleHint.PeerExpired, TailscaleDiagnosis.Diagnose(ExpiredName, snapshot, connecting).Hint);

        // An online peer does not block anything: no hint while connecting, also when a name lookup failure is passed.
        Assert.Same(TailscaleDiagnosis.None, TailscaleDiagnosis.Diagnose(OnlineName, snapshot, connecting));
        Assert.Same(TailscaleDiagnosis.None, TailscaleDiagnosis.Diagnose(OnlineName, snapshot, connecting, nameLookupFailed: true));
        Assert.Same(TailscaleDiagnosis.None, TailscaleDiagnosis.Diagnose(OnlineIp, snapshot, connecting));
    }

    [Fact]
    public void NameLookupFailed_SuggestsTheIp_OnlyForNames()
    {
        var snapshot = Running();
        var failed = TailscaleDiagnosisPhase.Failed;

        Assert.Equal(
            new TailscaleDiagnosis(TailscaleHint.PeerNameNotResolved, Peer("rv-test-b")),
            TailscaleDiagnosis.Diagnose(OnlineName, snapshot, failed, nameLookupFailed: true));
        Assert.Equal(
            new TailscaleDiagnosis(TailscaleHint.PeerNameNotResolved, Peer("rv-test-b")),
            TailscaleDiagnosis.Diagnose("RV-TEST-B.tailnet-test.ts.net.", snapshot, failed, nameLookupFailed: true));

        // An address needs no name lookup, and without the failure flag an online peer is "online".
        Assert.Equal(TailscaleHint.PeerOnline, TailscaleDiagnosis.Diagnose(OnlineIp, snapshot, failed, nameLookupFailed: true).Hint);
        Assert.Equal(TailscaleHint.PeerOnline, TailscaleDiagnosis.Diagnose("fd7a:115c:a1e0::c", snapshot, failed, nameLookupFailed: true).Hint);
        Assert.Equal(TailscaleHint.PeerOnline, TailscaleDiagnosis.Diagnose(OnlineName, snapshot, failed).Hint);

        // Offline and expired say so, whatever the lookup did.
        Assert.Equal(TailscaleHint.PeerOffline, TailscaleDiagnosis.Diagnose(OfflineName, snapshot, failed, nameLookupFailed: true).Hint);
        Assert.Equal(TailscaleHint.PeerExpired, TailscaleDiagnosis.Diagnose(ExpiredName, snapshot, failed, nameLookupFailed: true).Hint);
    }

    /// <summary>
    /// Review fix m2: the connecting screen of the attempt blamed this PC (it was off, signed out, …); after the failure the
    /// fresh check finds this PC's Tailscale running and the other PC online — the attempt failed for the cause it started
    /// with (the user turned Tailscale on meanwhile). "Now on, reconnect" — never the online PC's Remote Desktop and
    /// firewall, nor its name. What is still a fact now wins: a missing, offline or signed-out PC, or this PC still off.
    /// </summary>
    [Theory]
    [InlineData(TailscaleHint.NotInstalled)]
    [InlineData(TailscaleHint.ServiceNotRunning)]
    [InlineData(TailscaleHint.Stopped)]
    [InlineData(TailscaleHint.NeedsLogin)]
    [InlineData(TailscaleHint.NeedsApproval)]
    [InlineData(TailscaleHint.Starting)]
    public void CauseOnThisPcWhileConnecting_RunningNow_SaysToReconnect(TailscaleHint connecting)
    {
        var snapshot = Running();
        var failed = TailscaleDiagnosisPhase.Failed;

        foreach (var host in (string[])[OnlineName, OnlineIp, "[fd7a:115c:a1e0::c]"])
        {
            foreach (var lookupFailed in (bool[])[false, true])
            {
                Assert.Equal(new TailscaleDiagnosis(TailscaleHint.NowRunning, null), TailscaleDiagnosis.Diagnose(host, snapshot, failed, lookupFailed, connecting));
            }
        }

        Assert.Equal(TailscaleHint.PeerNotFound, TailscaleDiagnosis.Diagnose(MissingName, snapshot, failed, connectingHint: connecting).Hint);
        Assert.Equal(TailscaleHint.PeerOffline, TailscaleDiagnosis.Diagnose(OfflineName, snapshot, failed, connectingHint: connecting).Hint);
        Assert.Equal(TailscaleHint.PeerExpired, TailscaleDiagnosis.Diagnose(ExpiredName, snapshot, failed, connectingHint: connecting).Hint);
        var stillOff = Snapshot(TailscaleAvailability.Ready, Tailnet with { BackendState = TailscaleBackendState.Stopped });
        Assert.Equal(TailscaleHint.Stopped, TailscaleDiagnosis.Diagnose(OnlineName, stillOff, failed, connectingHint: connecting).Hint);
        Assert.Same(TailscaleDiagnosis.None, TailscaleDiagnosis.Diagnose("100.64.0.11", snapshot, failed, connectingHint: connecting)); // This PC itself.

        // While connecting nothing failed yet: the hint is ignored.
        Assert.Same(TailscaleDiagnosis.None, TailscaleDiagnosis.Diagnose(OnlineName, snapshot, TailscaleDiagnosisPhase.Connecting, connectingHint: connecting));
    }

    /// <summary>m2: a connecting hint about the other PC, none, or an undefined value leaves a failure's diagnosis as it was.</summary>
    [Theory]
    [InlineData(TailscaleHint.None)]
    [InlineData(TailscaleHint.PeerNotFound)]
    [InlineData(TailscaleHint.PeerOffline)]
    [InlineData(TailscaleHint.PeerExpired)]
    [InlineData(TailscaleHint.PeerNameNotResolved)]
    [InlineData(TailscaleHint.PeerOnline)]
    [InlineData(TailscaleHint.NowRunning)]
    [InlineData((TailscaleHint)99)]
    public void OtherCausesWhileConnecting_ChangeNothing(TailscaleHint connecting)
    {
        var snapshot = Running();
        var failed = TailscaleDiagnosisPhase.Failed;

        Assert.Equal(new TailscaleDiagnosis(TailscaleHint.PeerOnline, Peer("rv-test-b")), TailscaleDiagnosis.Diagnose(OnlineIp, snapshot, failed, connectingHint: connecting));
        Assert.Equal(TailscaleHint.PeerNameNotResolved, TailscaleDiagnosis.Diagnose(OnlineName, snapshot, failed, nameLookupFailed: true, connectingHint: connecting).Hint);
        Assert.Equal(TailscaleHint.PeerOffline, TailscaleDiagnosis.Diagnose(OfflineName, snapshot, failed, connectingHint: connecting).Hint);
    }

    [Fact]
    public void SharedRangeIPv4_NeverBlamesAMissingTailscaleOrDevice()
    {
        // 100.64.0.0/10 is also carrier-grade NAT: an unknown 100.x host may not be a Tailscale device at all.
        const string unknownSharedHost = "100.64.0.99";
        var notInstalled = Snapshot(TailscaleAvailability.NotInstalled, null);

        foreach (var phase in Enum.GetValues<TailscaleDiagnosisPhase>())
        {
            Assert.Same(TailscaleDiagnosis.None, TailscaleDiagnosis.Diagnose(unknownSharedHost, notInstalled, phase));
            Assert.Same(TailscaleDiagnosis.None, TailscaleDiagnosis.Diagnose(unknownSharedHost, Running(), phase));

            // The other hints still apply: this PC's state, and a 100.x address that is a known peer.
            Assert.Equal(TailscaleHint.Stopped, TailscaleDiagnosis.Diagnose(unknownSharedHost, Snapshot(TailscaleAvailability.Ready, Tailnet with { BackendState = TailscaleBackendState.Stopped }), phase).Hint);
            Assert.Equal(TailscaleHint.ServiceNotRunning, TailscaleDiagnosis.Diagnose(unknownSharedHost, Snapshot(TailscaleAvailability.ServiceNotRunning, null), phase).Hint);
            Assert.Equal(TailscaleHint.PeerOffline, TailscaleDiagnosis.Diagnose("100.64.0.13", Running(), phase).Hint);
        }

        // Names and IPv6 addresses are certain Tailscale addresses: they do say so.
        Assert.Equal(TailscaleHint.NotInstalled, TailscaleDiagnosis.Diagnose(MissingName, notInstalled, TailscaleDiagnosisPhase.Failed).Hint);
        Assert.Equal(TailscaleHint.NotInstalled, TailscaleDiagnosis.Diagnose("fd7a:115c:a1e0::99", notInstalled, TailscaleDiagnosisPhase.Failed).Hint);
        Assert.Equal(TailscaleHint.PeerNotFound, TailscaleDiagnosis.Diagnose("fd7a:115c:a1e0::99", Running(), TailscaleDiagnosisPhase.Failed).Hint);
    }

    [Theory]
    [InlineData("rv-test-a.tailnet-test.ts.net")]
    [InlineData("100.64.0.11")]
    [InlineData("fd7a:115c:a1e0::b")]
    public void ThisPcsOwnAddress_IsNotAMissingDevice(string host)
    {
        foreach (var phase in Enum.GetValues<TailscaleDiagnosisPhase>())
        {
            Assert.Same(TailscaleDiagnosis.None, TailscaleDiagnosis.Diagnose(host, Running(), phase, nameLookupFailed: true));
        }
    }

    [Fact]
    public void SharedInDevice_IsNotAPeer()
    {
        Assert.Equal(TailscaleHint.PeerNotFound, TailscaleDiagnosis.Diagnose("rv-test-shared.other-tailnet-test.ts.net", Running(), TailscaleDiagnosisPhase.Failed).Hint);
    }

    [Fact]
    public void PeerIsSetOnlyForPeerHints()
    {
        var snapshot = Running();
        var hosts = (string[])[OnlineName, OfflineName, ExpiredName, MissingName, OnlineIp];

        foreach (var phase in Enum.GetValues<TailscaleDiagnosisPhase>())
        {
            foreach (var host in hosts)
            {
                foreach (var lookupFailed in (bool[])[false, true])
                {
                    var diagnosis = TailscaleDiagnosis.Diagnose(host, snapshot, phase, lookupFailed);
                    var hasPeer = diagnosis.Hint is TailscaleHint.PeerOffline or TailscaleHint.PeerExpired
                        or TailscaleHint.PeerNameNotResolved or TailscaleHint.PeerOnline;
                    Assert.Equal(hasPeer, diagnosis.Peer is not null);
                }
            }
        }
    }

    [Fact]
    public void Arguments_AreChecked()
    {
        var snapshot = Running();

        Assert.Throws<ArgumentNullException>(() => TailscaleDiagnosis.Diagnose(null!, snapshot, TailscaleDiagnosisPhase.Failed));
        Assert.Throws<ArgumentNullException>(() => TailscaleDiagnosis.Diagnose(OnlineName, null!, TailscaleDiagnosisPhase.Failed));
        Assert.Throws<ArgumentOutOfRangeException>(() => TailscaleDiagnosis.Diagnose(OnlineName, snapshot, (TailscaleDiagnosisPhase)9));
    }

    [Fact]
    public void ToString_HasNoNamesOrAddresses()
    {
        var text = TailscaleDiagnosis.Diagnose(OfflineName, Running(), TailscaleDiagnosisPhase.Failed).ToString();

        Assert.Contains("PeerOffline", text, StringComparison.Ordinal);
        Assert.DoesNotContain("rv-test", text, StringComparison.Ordinal);
        Assert.DoesNotContain("100.64.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Snapshot_IsInstalled_UnlessNotInstalled()
    {
        Assert.False(Snapshot(TailscaleAvailability.NotInstalled, null).IsInstalled);
        Assert.True(Snapshot(TailscaleAvailability.ServiceNotRunning, null).IsInstalled);
        Assert.True(Snapshot(TailscaleAvailability.Unavailable, null).IsInstalled);
        Assert.True(Running().IsInstalled);
    }

    private static TailscaleSnapshot Running() => Snapshot(TailscaleAvailability.Ready, Tailnet);

    private static TailscaleSnapshot Snapshot(TailscaleAvailability availability, TailscaleStatus? status) =>
        new(availability, availability == TailscaleAvailability.NotInstalled ? null : "1.0.0.0", HasApp: availability != TailscaleAvailability.NotInstalled, status);

    private static TailscaleDevice Peer(string name) => Tailnet.Peers.Single(peer => peer.Name == name);
}
