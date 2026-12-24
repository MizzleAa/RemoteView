using System.Text.Json;
using System.Text.Json.Nodes;

namespace RemoteView.UiTests;

/// <summary>
/// Made-up outputs of <c>tailscale status --json</c> for the app's REMOTEVIEW_TEST_TAILSCALE switch (M8, docs/plans/VPN.md
/// §5.7): devices <c>rv-test-*</c> (and the smoke host's alias <c>rv-smoke.invalid</c>), the tailnet <c>tailnet-test.ts.net</c>,
/// addresses <c>100.64.0.x</c>. Written into the test's temporary data folder; never a real device, account or tailnet.
/// </summary>
internal static class TailscaleFixture
{
    public const string SelfName = "rv-test-self.tailnet-test.ts.net";

    /// <summary>When the offline devices were last seen (fixed, so the screens say the same in every run).</summary>
    public const string LastSeen = "2026-12-18T08:30:00Z";

    /// <summary>
    /// Connected, MagicDNS on: rv-test-home (Windows, online), rv-test-phone (Android, online), rv-test-office (Windows,
    /// offline). Returns the file's path (the value of the switch).
    /// </summary>
    public static string Running(string dataDirectory) => Write(
        dataDirectory,
        Peer("rv-test-home.tailnet-test.ts.net", "100.64.0.11", "windows", online: true),
        Peer("rv-test-phone.tailnet-test.ts.net", "100.64.0.13", "android", online: true),
        Peer("rv-test-office.tailnet-test.ts.net", "100.64.0.12", "windows", online: false));

    /// <summary>Connected, and the smoke host is an offline device (its alias <c>rv-smoke.invalid</c>): the offline hint.</summary>
    public static string SmokeHostOffline(string dataDirectory) => Write(
        dataDirectory,
        Peer("rv-smoke.invalid", "100.64.0.21", "windows", online: false),
        Peer("rv-test-home.tailnet-test.ts.net", "100.64.0.11", "windows", online: true));

    private static JsonObject Peer(string dnsName, string ip, string os, bool online) => new()
    {
        ["HostName"] = dnsName.Split('.')[0].ToUpperInvariant(),
        ["DNSName"] = dnsName + ".",
        ["TailscaleIPs"] = new JsonArray(ip),
        ["OS"] = os,
        ["Online"] = online,
        ["LastSeen"] = online ? "0001-01-01T00:00:00Z" : LastSeen,
    };

    private static string Write(string dataDirectory, params JsonObject[] peers)
    {
        var map = new JsonObject();
        for (var index = 0; index < peers.Length; index++)
        {
            map[$"nodekey:{index + 1:D64}"] = peers[index];
        }

        var status = new JsonObject
        {
            ["BackendState"] = "Running",
            ["Self"] = new JsonObject
            {
                ["HostName"] = "RV-TEST-SELF",
                ["DNSName"] = SelfName + ".",
                ["TailscaleIPs"] = new JsonArray("100.64.0.10"),
                ["OS"] = "windows",
                ["Online"] = true,
            },
            ["Peer"] = map,
            ["CurrentTailnet"] = new JsonObject { ["MagicDNSEnabled"] = true },
        };
        var path = Path.Combine(dataDirectory, "tailscale-status.json");
        File.WriteAllText(path, status.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return path;
    }
}
