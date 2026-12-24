using System.Net;
using RemoteView.Core.Tailscale;

namespace RemoteView.Core.Tests;

/// <summary>
/// VP-01·VP-02 / docs/plans/VPN.md §5.1: reading <c>tailscale status --json</c>. The fixtures (Tailscale/*.json) are made
/// up: rv-test-* devices, the tailnet-test.ts.net tailnet, 100.64.0.x addresses, zero node keys, a fake login link.
/// </summary>
public sealed class TailscaleStatusParserTests
{
    private const string LoginLink = "https://login.tailscale.com/a/rv-test-0000";

    [Fact]
    public void Running_ReadsStateSelfPeersAndMagicDns()
    {
        var status = Parse("running.json");

        Assert.Equal(TailscaleBackendState.Running, status.BackendState);
        Assert.True(status.MagicDnsEnabled);
        Assert.Equal(
            new TailscaleDevice
            {
                Name = "rv-test-a",
                DnsName = "rv-test-a.tailnet-test.ts.net",
                Addresses = [IPAddress.Parse("100.64.0.11"), IPAddress.Parse("fd7a:115c:a1e0::b")],
                Os = "windows",
                IsOnline = true,
            },
            status.Self);
        Assert.Equal(
            [
                new TailscaleDevice
                {
                    Name = "rv-test-b",
                    DnsName = "rv-test-b.tailnet-test.ts.net",
                    Addresses = [IPAddress.Parse("100.64.0.12"), IPAddress.Parse("fd7a:115c:a1e0::c")],
                    Os = "windows",
                    IsOnline = true,
                },
                new TailscaleDevice
                {
                    Name = "rv-test-phone",
                    DnsName = "rv-test-phone.tailnet-test.ts.net",
                    Addresses = [IPAddress.Parse("100.64.0.13"), IPAddress.Parse("fd7a:115c:a1e0::d")],
                    Os = "android",
                    LastSeen = new DateTimeOffset(2026, 12, 20, 10, 15, 0, TimeSpan.Zero).AddTicks(1_234_567),
                },
                new TailscaleDevice
                {
                    Name = "rv-test-linux",
                    DnsName = "rv-test-linux.tailnet-test.ts.net",
                    Addresses = [IPAddress.Parse("100.64.0.14"), IPAddress.Parse("fd7a:115c:a1e0::e")],
                    Os = "linux",
                    IsOnline = true,
                },
                new TailscaleDevice
                {
                    Name = "rv-test-old",
                    DnsName = "rv-test-old.tailnet-test.ts.net",
                    Addresses = [IPAddress.Parse("100.64.0.16"), IPAddress.Parse("fd7a:115c:a1e0::10")],
                    Os = "windows",
                    IsExpired = true,
                    LastSeen = new DateTimeOffset(2026, 11, 30, 14, 0, 0, TimeSpan.Zero),
                },
            ],
            status.Peers);
        Assert.Equal(2, status.OnlinePeerCount);
    }

    [Fact]
    public void Running_DeviceHelpers_WindowsAndFirstIPv4()
    {
        var status = Parse("running.json");
        var phone = status.Peers.Single(peer => peer.Name == "rv-test-phone");

        Assert.True(status.Self!.IsWindows);
        Assert.False(phone.IsWindows);
        Assert.Equal(IPAddress.Parse("100.64.0.13"), phone.IPv4);
        Assert.Equal(TimeSpan.Zero, phone.LastSeen!.Value.Offset);
    }

    [Fact]
    public void SignedOut_ReadsTheStateOnly_NeverTheLoginLink()
    {
        var status = Parse("signed-out.json");

        Assert.Equal(TailscaleBackendState.NeedsLogin, status.BackendState);
        Assert.Empty(status.Peers);
        Assert.Null(status.MagicDnsEnabled);

        // This PC is known only by its host name (no DNS name or address yet).
        Assert.Equal(new TailscaleDevice { Name = "RV-TEST-A", Os = "windows" }, status.Self);
        AssertNoTextContains(status, LoginLink, "login.tailscale.com", "rv-test-0000", "health message");
    }

    [Theory]
    [InlineData("running.json")]
    [InlineData("signed-out.json")]
    [InlineData("stopped.json")]
    [InlineData("unknown-state.json")]
    [InlineData("odd-fields.json")]
    public void FieldsThatAreNeverRead_StayOutOfTheModel(string fixture)
    {
        var status = Parse(fixture);

        // Login link, account, keys, endpoints, ids, capabilities, health and the tailnet's own name are never read (D11).
        AssertNoTextContains(
            status,
            "login.tailscale.com",
            "rv-test-user",
            "example.invalid",
            "RV Test User",
            "nodekey:",
            "192.0.2.",
            "rv-test-id",
            "rv-test-capability",
            "health message",
            "rv-test-relay",
            "40000");
    }

    [Fact]
    public void Stopped_ReadsTheStateAndMagicDnsOff()
    {
        var status = Parse("stopped.json");

        Assert.Equal(TailscaleBackendState.Stopped, status.BackendState);
        Assert.False(status.MagicDnsEnabled);
        Assert.Empty(status.Peers);
        Assert.Equal("rv-test-a", status.Self!.Name);
        Assert.False(status.Self.IsOnline);
    }

    [Fact]
    public void UnknownState_IsUnknown_AndUnknownFieldsAreIgnored()
    {
        var status = Parse("unknown-state.json");

        Assert.Equal(TailscaleBackendState.Unknown, status.BackendState);
        Assert.True(status.MagicDnsEnabled);
        Assert.Equal("rv-test-a", status.Self!.Name);
        var peer = Assert.Single(status.Peers);
        Assert.Equal("rv-test-b", peer.Name);
        Assert.True(peer.IsOnline);
        Assert.Equal([IPAddress.Parse("100.64.0.12")], peer.Addresses);
    }

    [Theory]
    [InlineData("NoState", TailscaleBackendState.NoState)]
    [InlineData("NeedsLogin", TailscaleBackendState.NeedsLogin)]
    [InlineData("NeedsMachineAuth", TailscaleBackendState.NeedsMachineAuth)]
    [InlineData("Stopped", TailscaleBackendState.Stopped)]
    [InlineData("Starting", TailscaleBackendState.Starting)]
    [InlineData("Running", TailscaleBackendState.Running)]
    [InlineData("running", TailscaleBackendState.Running)]
    [InlineData("NEEDSMACHINEAUTH", TailscaleBackendState.NeedsMachineAuth)]
    [InlineData("Unknown", TailscaleBackendState.Unknown)]
    [InlineData("", TailscaleBackendState.Unknown)]
    [InlineData(" Running", TailscaleBackendState.Unknown)]
    [InlineData("6", TailscaleBackendState.Unknown)]
    [InlineData("Running,Stopped", TailscaleBackendState.Unknown)]
    [InlineData("InUseOtherUser", TailscaleBackendState.Unknown)]
    public void BackendState_KnownNamesOnly_CaseIgnored(string text, TailscaleBackendState expected)
    {
        Assert.True(TailscaleStatusParser.TryParse($$"""{ "BackendState": {{Quote(text)}} }""", out var status));

        Assert.Equal(expected, status.BackendState);
    }

    [Fact]
    public void ShareeNodes_AreLeftOut()
    {
        var status = Parse("running.json");

        Assert.DoesNotContain(status.Peers, peer => peer.Name == "rv-test-shared");
        Assert.DoesNotContain(status.Peers, peer => peer.Addresses.Contains(IPAddress.Parse("100.64.0.15")));
        Assert.Equal(4, status.Peers.Count);
    }

    [Fact]
    public void Addresses_OnlyValidTailscaleIps_IPv4First()
    {
        var status = Parse("odd-fields.json");
        var odd = status.Peers.Single(peer => peer.Name == "rv-test-odd");
        var v6Only = status.Peers.Single(peer => peer.Name == "rv-test-v6only");

        // Short, octal, hexadecimal, out-of-range, bracketed, zoned, mapped, padded, non-string and duplicate entries are dropped.
        Assert.Equal([IPAddress.Parse("100.64.0.20"), IPAddress.Parse("fd7a:115c:a1e0::20")], odd.Addresses);
        Assert.Equal(IPAddress.Parse("100.64.0.20"), odd.IPv4);
        Assert.Equal([IPAddress.Parse("fd7a:115c:a1e0::30")], v6Only.Addresses);
        Assert.Null(v6Only.IPv4);
    }

    [Fact]
    public void Addresses_AtMostEightPerDevice()
    {
        var ips = string.Join(", ", Enumerable.Range(1, 20).Select(i => $"\"100.64.1.{i}\""));

        Assert.True(TailscaleStatusParser.TryParse($$"""{ "Peer": { "k": { "HostName": "rv-test-many", "TailscaleIPs": [{{ips}}] } } }""", out var status));

        var peer = Assert.Single(status.Peers);
        Assert.Equal(Enumerable.Range(1, 8).Select(i => IPAddress.Parse($"100.64.1.{i}")), peer.Addresses);
    }

    [Fact]
    public void WrongTypes_KeepTheDefaults()
    {
        var status = Parse("odd-fields.json");

        Assert.Equal(TailscaleBackendState.Unknown, status.BackendState);
        Assert.Null(status.Self);
        Assert.Null(status.MagicDnsEnabled);

        var odd = status.Peers.Single(peer => peer.Name == "rv-test-odd");
        Assert.False(odd.IsOnline);
        Assert.False(odd.IsExpired);
        Assert.Null(odd.LastSeen);

        // "OS": 7 is no OS; "ShareeNode": "true" is no flag (the device stays); a device without a name is shown by its address.
        var byAddress = status.Peers.Single(peer => peer.Name == "100.64.0.40");
        Assert.Equal(string.Empty, byAddress.Os);
        Assert.True(byAddress.IsOnline);

        // "TailscaleIPs" as a string is no list.
        Assert.Empty(status.Peers.Single(peer => peer.Name == "RvTestOddName").Addresses);
    }

    [Fact]
    public void Devices_WithoutANameOrAddress_OrNotObjects_AreLeftOut()
    {
        var status = Parse("odd-fields.json");

        Assert.Equal(["rv-test-odd", "rv-test-v6only", "100.64.0.40", "RvTestOddName"], status.Peers.Select(peer => peer.Name));
    }

    [Fact]
    public void HostName_AndOs_AreCleanedAndCapped()
    {
        var status = Parse("odd-fields.json");

        // Control (BEL, LF, NUL, TAB) and format (RLO) characters are removed and the ends trimmed.
        Assert.Equal("RvTestOddName", status.Peers.Single(peer => peer.Name.StartsWith("Rv", StringComparison.Ordinal)).Name);
        var v6Only = status.Peers.Single(peer => peer.Name == "rv-test-v6only");
        Assert.Equal("macOS with a very long operating", v6Only.Os);
        Assert.Equal(TailscaleStatusParser.MaxOsLength, v6Only.Os.Length);
    }

    [Fact]
    public void HostName_LongerThanTheLimit_IsCut_WithoutSplittingASurrogatePair()
    {
        // 63 ASCII letters and then an emoji (two UTF-16 units) that would end at 65.
        var hostName = new string('a', TailscaleStatusParser.MaxNameLength - 1) + "\U0001F600" + "tail";

        Assert.True(TailscaleStatusParser.TryParse($$"""{ "Peer": { "k": { "HostName": {{Quote(hostName)}} } } }""", out var status));

        Assert.Equal(new string('a', TailscaleStatusParser.MaxNameLength - 1), Assert.Single(status.Peers).Name);
    }

    [Theory]
    [InlineData("rv-test-b.tailnet-test.ts.net.", "rv-test-b.tailnet-test.ts.net", "rv-test-b")]
    [InlineData("rv-test-b.tailnet-test.ts.net", "rv-test-b.tailnet-test.ts.net", "rv-test-b")]
    [InlineData("RV-Test-B.Tailnet-Test.TS.NET.", "rv-test-b.tailnet-test.ts.net", "rv-test-b")]
    [InlineData("rv-smoke.invalid", "rv-smoke.invalid", "rv-smoke")]
    [InlineData("a1.b2", "a1.b2", "a1")]
    [InlineData("rv-test-b", null, "fallback-host")]
    [InlineData("rv-test-b.", null, "fallback-host")]
    [InlineData("rv_test.tailnet-test.ts.net.", null, "fallback-host")]
    [InlineData("-rv.tailnet-test.ts.net.", null, "fallback-host")]
    [InlineData("rv-.tailnet-test.ts.net.", null, "fallback-host")]
    [InlineData("rv..tailnet-test.ts.net.", null, "fallback-host")]
    [InlineData(".rv.tailnet-test.ts.net", null, "fallback-host")]
    [InlineData("rv.tailnet-test.ts.net..", null, "fallback-host")]
    [InlineData("rv test.tailnet-test.ts.net", null, "fallback-host")]
    [InlineData("ｒｖ.tailnet-test.ts.net", null, "fallback-host")] // full-width "ｒｖ"
    [InlineData("rv-teſt.tailnet-test.ts.net", null, "fallback-host")] // long s
    [InlineData("", null, "fallback-host")]
    public void DnsName_OnlyAsciiHostLabels_WithoutTheTrailingDot(string dnsName, string? expected, string expectedName)
    {
        Assert.True(TailscaleStatusParser.TryParse(
            $$"""{ "Peer": { "k": { "HostName": "fallback-host", "DNSName": {{Quote(dnsName)}} } } }""",
            out var status));

        var peer = Assert.Single(status.Peers);
        Assert.Equal(expected, peer.DnsName);
        Assert.Equal(expectedName, peer.Name);
    }

    [Fact]
    public void DnsName_LengthLimits()
    {
        var label = new string('a', 63);
        var longest = string.Join('.', label, label, label, new string('b', 61));   // 253 characters
        var tooLong = longest + "b";
        var longLabel = new string('a', 64) + ".ts.net";

        Assert.Equal(253, longest.Length);
        Assert.Equal(longest, ParseDnsName(longest + "."));
        Assert.Null(ParseDnsName(tooLong));
        Assert.Null(ParseDnsName(longLabel));
    }

    [Fact]
    public void LastSeen_ZeroTimeIsNull()
    {
        var running = Parse("running.json");
        var odd = Parse("odd-fields.json");

        Assert.Null(running.Self!.LastSeen);
        Assert.Null(running.Peers.Single(peer => peer.Name == "rv-test-b").LastSeen);
        Assert.Null(odd.Peers.Single(peer => peer.Name == "rv-test-v6only").LastSeen);
        Assert.Equal(new DateTimeOffset(2026, 11, 30, 14, 0, 0, TimeSpan.Zero), running.Peers.Single(peer => peer.Name == "rv-test-old").LastSeen);
    }

    [Theory]
    [InlineData("\"2026-12-20T10:15:00Z\"", true)]
    [InlineData("\"0001-01-01T00:00:00Z\"", false)]
    [InlineData("\"0001-01-01T00:00:00+09:00\"", false)]
    [InlineData("\"yesterday\"", false)]
    [InlineData("1766225700", false)]
    [InlineData("null", false)]
    public void LastSeen_OnlyARealTime(string json, bool hasTime)
    {
        Assert.True(TailscaleStatusParser.TryParse($$"""{ "Peer": { "k": { "HostName": "rv-test-b", "LastSeen": {{json}} } } }""", out var status));

        Assert.Equal(hasTime, Assert.Single(status.Peers).LastSeen.HasValue);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("{")]
    [InlineData("{ \"BackendState\": \"Running\" } trailing")]
    [InlineData("{ \"BackendState\": \"Running\", }")]
    [InlineData("{ \"BackendState\": \"Running\" } // comment")]
    [InlineData("[]")]
    [InlineData("\"Running\"")]
    [InlineData("42")]
    [InlineData("null")]
    [InlineData("true")]
    public void NotJson_OrNotAnObject_IsFalse(string? json)
    {
        Assert.False(TailscaleStatusParser.TryParse(json, out var status));
        Assert.Null(status);
    }

    [Fact]
    public void InvalidUtf16_RawIsFalse_EscapedIsOneUnreadableValue()
    {
        // A raw lone surrogate is not text (built at run time: attribute data cannot hold one).
        var raw = "{ \"BackendState\": \"Run" + (char)0xD800 + "ning\" }";
        Assert.False(TailscaleStatusParser.TryParse(raw, out _));

        // Escaped, it is still JSON: only that value is unreadable, and no lone surrogate reaches the model.
        var escaped = """{ "BackendState": "Run\uD800ning", "Peer": { "k": { "HostName": "rv\uDC00test", "TailscaleIPs": ["100.64.0.12"] } } }""";
        Assert.True(TailscaleStatusParser.TryParse(escaped, out var status));
        Assert.Equal(TailscaleBackendState.Unknown, status.BackendState);
        var peer = Assert.Single(status.Peers);
        Assert.DoesNotContain(peer.Name, char.IsSurrogate);
        Assert.Equal([IPAddress.Parse("100.64.0.12")], peer.Addresses);
    }

    [Fact]
    public void EmptyObject_IsAnUnknownStatus()
    {
        Assert.True(TailscaleStatusParser.TryParse("{}", out var status));

        Assert.Equal(new TailscaleStatus(), status);
        Assert.Equal(TailscaleBackendState.Unknown, status.BackendState);
        Assert.Null(status.Self);
        Assert.Empty(status.Peers);
        Assert.Null(status.MagicDnsEnabled);
    }

    [Fact]
    public void ByteOrderMark_AtTheStart_IsTolerated()
    {
        Assert.True(TailscaleStatusParser.TryParse("﻿{ \"BackendState\": \"Stopped\" }", out var status));

        Assert.Equal(TailscaleBackendState.Stopped, status.BackendState);
    }

    [Fact]
    public void Length_UpToTheLimit_IsRead_OneMoreIsFalse()
    {
        var head = "{ \"BackendState\": \"Running\", \"Padding\": \"";
        var tail = "\" }";
        var atLimit = head + new string('x', TailscaleStatusParser.MaxLength - head.Length - tail.Length) + tail;
        var overLimit = head + new string('x', TailscaleStatusParser.MaxLength - head.Length - tail.Length + 1) + tail;

        Assert.Equal(TailscaleStatusParser.MaxLength, atLimit.Length);
        Assert.True(TailscaleStatusParser.TryParse(atLimit, out var status));
        Assert.Equal(TailscaleBackendState.Running, status.BackendState);
        Assert.False(TailscaleStatusParser.TryParse(overLimit, out _));
    }

    [Fact]
    public void Depth_UpToTheLimit_IsRead_DeeperIsFalse()
    {
        // The top-level object is depth 1.
        static string Nested(int depth) =>
            "{ \"BackendState\": \"Running\", \"Deep\": " + new string('[', depth - 1) + new string(']', depth - 1) + " }";

        Assert.True(TailscaleStatusParser.TryParse(Nested(TailscaleStatusParser.MaxDepth), out var status));
        Assert.Equal(TailscaleBackendState.Running, status.BackendState);
        Assert.False(TailscaleStatusParser.TryParse(Nested(TailscaleStatusParser.MaxDepth + 1), out _));
    }

    [Fact]
    public void ToString_HasNoNamesOrAddresses()
    {
        var status = Parse("running.json");
        var texts = new List<string> { status.ToString() };
        texts.AddRange(status.Peers.Select(peer => peer.ToString()));
        texts.Add(status.Self!.ToString());

        Assert.Equal("Running, 4 devices (2 online)", status.ToString());
        Assert.Equal("device (windows, online)", status.Self.ToString());
        Assert.Equal("device (other OS, offline)", status.Peers.Single(peer => peer.Name == "rv-test-phone").ToString());
        Assert.Equal("device (windows, offline, expired)", status.Peers.Single(peer => peer.Name == "rv-test-old").ToString());
        Assert.Equal("device (unknown OS, online)", new TailscaleDevice { Name = "rv-test-x", IsOnline = true }.ToString());
        foreach (var text in texts)
        {
            Assert.DoesNotContain("rv-test", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("tailnet-test", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("100.64.", text, StringComparison.Ordinal);
            Assert.DoesNotContain("fd7a", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("android", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Models_AreComparedByValue()
    {
        var first = Parse("running.json");
        var second = Parse("running.json");

        Assert.NotSame(first, second);
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.Equal(first.Peers[0], second.Peers[0]);
        Assert.NotEqual(first, first with { Peers = first.Peers.Skip(1).ToArray() });
        Assert.NotEqual(first.Peers[0], first.Peers[0] with { Addresses = first.Peers[0].Addresses.Reverse().ToArray() });
        Assert.NotEqual(first.Peers[0], first.Peers[0] with { IsOnline = false });
    }

    internal static TailscaleStatus Parse(string fixture)
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Tailscale", fixture));
        Assert.True(TailscaleStatusParser.TryParse(json, out var status));
        return status;
    }

    private static string? ParseDnsName(string dnsName)
    {
        Assert.True(TailscaleStatusParser.TryParse($$"""{ "Peer": { "k": { "HostName": "rv-test", "DNSName": {{Quote(dnsName)}} } } }""", out var status));
        return Assert.Single(status.Peers).DnsName;
    }

    private static string Quote(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    /// <summary>No text of the model (names, DNS names, OS, addresses, ToString) contains any of <paramref name="forbidden"/>.</summary>
    private static void AssertNoTextContains(TailscaleStatus status, params string[] forbidden)
    {
        var devices = status.Self is null ? status.Peers : [status.Self, .. status.Peers];
        var texts = new List<string> { status.ToString() };
        foreach (var device in devices)
        {
            texts.Add(device.Name);
            texts.Add(device.DnsName ?? string.Empty);
            texts.Add(device.Os);
            texts.Add(device.ToString());
            texts.AddRange(device.Addresses.Select(address => address.ToString()));
        }

        foreach (var text in texts)
        {
            foreach (var value in forbidden)
            {
                Assert.DoesNotContain(value, text, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
