#if DEBUG
using System.IO;
using RemoteView.App.Services;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Tailscale;

namespace RemoteView.App.Tests;

/// <summary>
/// The UI tests' stand-ins of M8 (Debug builds, docs/plans/VPN.md §5.7): REMOTEVIEW_TEST_TAILSCALE describes this PC's
/// Tailscale without any process — a status file goes through the real parser —, the component check follows it, and
/// REMOTEVIEW_TEST_RDP_HOST is a fixed answer. The status file here is made up (rv-test-*, 100.64.0.x).
/// </summary>
public sealed class TestTailscaleTests
{
    /// <summary>A made-up status: this PC and one offline peer named like the UI tests' smoke host.</summary>
    private const string StatusJson = """
        {
          "BackendState": "Running",
          "Self": { "HostName": "rv-test-self", "DNSName": "rv-test-self.tailnet-test.ts.net.", "TailscaleIPs": ["100.64.0.10"], "OS": "windows", "Online": true },
          "Peer": {
            "nodekey:0000000000000000000000000000000000000000000000000000000000000021": {
              "HostName": "rv-smoke", "DNSName": "rv-smoke.invalid.", "TailscaleIPs": ["100.64.0.21"], "OS": "windows",
              "Online": false, "LastSeen": "2026-12-20T14:10:00Z"
            }
          },
          "CurrentTailnet": { "MagicDNSEnabled": true }
        }
        """;

    [Theory]
    [InlineData(nameof(TestTailscaleMode.Missing), TailscaleAvailability.NotInstalled, null)]
    [InlineData(nameof(TestTailscaleMode.ServiceStopped), TailscaleAvailability.ServiceNotRunning, null)]
    [InlineData(nameof(TestTailscaleMode.Stopped), TailscaleAvailability.Ready, TailscaleBackendState.Stopped)]
    [InlineData(nameof(TestTailscaleMode.NeedsLogin), TailscaleAvailability.Ready, TailscaleBackendState.NeedsLogin)]
    [InlineData(nameof(TestTailscaleMode.NeedsApproval), TailscaleAvailability.Ready, TailscaleBackendState.NeedsMachineAuth)]
    [InlineData(nameof(TestTailscaleMode.Unreadable), TailscaleAvailability.Unavailable, null)]
    public async Task Modes_DescribeThisPcsTailscale(string modeName, TailscaleAvailability availability, TailscaleBackendState? state)
    {
        var mode = Enum.Parse<TestTailscaleMode>(modeName);
        var log = new TestLogger<TestTailscale>();
        var tailscale = new TestTailscale(new TestTailscaleSetting(mode), log);

        var snapshot = await tailscale.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(availability, snapshot.Availability);
        Assert.Equal(state, snapshot.Status?.BackendState);
        Assert.Equal(mode != TestTailscaleMode.Missing, snapshot.HasApp);
        var line = Assert.Single(log.Entries).Message;
        Assert.StartsWith("Tailscale checked (test switch " + mode + "): " + availability, line, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StatusFile_GoesThroughTheRealParser_AndTheLogHasNoNames()
    {
        var file = Path.Combine(Path.GetTempPath(), "RemoteView.Tests", Guid.NewGuid().ToString("N") + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await File.WriteAllTextAsync(file, StatusJson, TestContext.Current.CancellationToken);
        try
        {
            var log = new TestLogger<TestTailscale>();
            var tailscale = new TestTailscale(new TestTailscaleSetting(TestTailscaleMode.StatusFile, file), log);

            var snapshot = await tailscale.CheckAsync(TestContext.Current.CancellationToken);

            Assert.Equal(TailscaleAvailability.Ready, snapshot.Availability);
            Assert.Equal(TailscaleBackendState.Running, snapshot.Status!.BackendState);
            var peer = Assert.Single(snapshot.Status.Peers);
            Assert.Equal("rv-smoke.invalid", peer.DnsName);
            Assert.False(peer.IsOnline);
            var line = Assert.Single(log.Entries).Message;
            Assert.Equal("Tailscale checked (test switch StatusFile): Ready, Running, 1 devices (0 online)", line);
            Assert.DoesNotContain("rv-smoke", line, StringComparison.Ordinal);
            Assert.DoesNotContain("100.64", line, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task MissingFile_IsUnreadable()
    {
        var tailscale = new TestTailscale(
            new TestTailscaleSetting(TestTailscaleMode.StatusFile, Path.Combine(Path.GetTempPath(), "RemoteView.Tests", "rv-no-such-status.json")),
            new TestLogger<TestTailscale>());

        var snapshot = await tailscale.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(TailscaleAvailability.Unavailable, snapshot.Availability);
        Assert.Equal(TailscaleFailure.Unreadable, snapshot.Failure);
    }

    [Fact]
    public void OpenApp_OnlyLogs_AndIsFalseWhenMissing()
    {
        var log = new TestLogger<TestTailscale>();

        Assert.True(new TestTailscale(new TestTailscaleSetting(TestTailscaleMode.Stopped), log).OpenApp());
        Assert.False(new TestTailscale(new TestTailscaleSetting(TestTailscaleMode.Missing), log).OpenApp());

        Assert.Equal("Test Tailscale: the app would open", log.Entries[0].Message);
        Assert.Equal(2, log.Entries.Count);
    }

    /// <summary>The component check follows the switch: missing → not installed, otherwise installed (1.0.0.0); the PC's own is never probed.</summary>
    [Fact]
    public void ComponentCheck_FollowsTheTailscaleSwitch()
    {
        var real = new FakeComponentProbe();
        real.Set(RemoteComponent.Tailscale, true, "9.9.9.9");

        var missing = new TestComponentProbe(real, browser: null, new HashSet<RemoteComponent>(), new TestTailscaleSetting(TestTailscaleMode.Missing));
        var stopped = new TestComponentProbe(real, browser: null, new HashSet<RemoteComponent>(), new TestTailscaleSetting(TestTailscaleMode.Stopped));
        var off = new TestComponentProbe(real, browser: null, new HashSet<RemoteComponent>());

        Assert.False(missing.Probe(RemoteComponent.Tailscale).IsInstalled);
        Assert.Equal(new ComponentStatus(RemoteComponent.Tailscale, true, TestTailscale.Version), stopped.Probe(RemoteComponent.Tailscale));
        Assert.Equal(0, real.Probed.Count(component => component == RemoteComponent.Tailscale));
        Assert.Equal("9.9.9.9", off.Probe(RemoteComponent.Tailscale).Version);
    }

    [Theory]
    [InlineData(nameof(TestRdpHostMode.On), RemoteDesktopHostEdition.Supported, true)]
    [InlineData(nameof(TestRdpHostMode.Off), RemoteDesktopHostEdition.Supported, false)]
    [InlineData(nameof(TestRdpHostMode.Home), RemoteDesktopHostEdition.Home, false)]
    [InlineData(nameof(TestRdpHostMode.Unknown), RemoteDesktopHostEdition.Unknown, null)]
    public void RdpHostSwitch_IsAFixedAnswer(string modeName, RemoteDesktopHostEdition edition, bool? enabled)
    {
        var status = new TestRemoteDesktopHostProbe(Enum.Parse<TestRdpHostMode>(modeName)).Probe();

        Assert.Equal(edition, status.Edition);
        Assert.Equal(enabled, status.IsEnabled);
    }
}
#endif
