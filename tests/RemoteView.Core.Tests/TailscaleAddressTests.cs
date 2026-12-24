using System.Net;
using RemoteView.Core.Tailscale;

namespace RemoteView.Core.Tests;

/// <summary>VP-03 / docs/plans/VPN.md D5: which hosts are Tailscale addresses, and which peer a host names.</summary>
public sealed class TailscaleAddressTests
{
    [Theory]
    [InlineData("100.64.0.0", true)]
    [InlineData("100.64.0.11", true)]
    [InlineData("100.100.100.100", true)]
    [InlineData("100.127.255.255", true)]
    [InlineData("100.63.255.255", false)]
    [InlineData("100.128.0.0", false)]
    [InlineData("101.64.0.1", false)]
    [InlineData("10.0.0.1", false)]
    [InlineData("192.168.0.10", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("fd7a:115c:a1e0::", true)]
    [InlineData("fd7a:115c:a1e0::b", true)]
    [InlineData("fd7a:115c:a1e0:ffff:ffff:ffff:ffff:ffff", true)]
    [InlineData("fd7a:115c:a1e1::", false)]
    [InlineData("fd7a:115c:a1df:ffff::", false)]
    [InlineData("fd7b:115c:a1e0::1", false)]
    [InlineData("fc7a:115c:a1e0::1", false)]
    [InlineData("::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("::ffff:100.64.0.1", false)]
    [InlineData("::100.64.0.1", false)]
    public void IsTailscaleIp_OnlyTheTwoRanges(string address, bool expected)
    {
        Assert.Equal(expected, TailscaleAddress.IsTailscaleIp(IPAddress.Parse(address)));
    }

    [Fact]
    public void IsTailscaleIp_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => TailscaleAddress.IsTailscaleIp(null!));
    }

    [Theory]
    [InlineData("100.64.0.11", true)]
    [InlineData("100.127.255.254", true)]
    [InlineData("fd7a:115c:a1e0::b", true)]
    [InlineData("FD7A:115C:A1E0::B", true)]
    [InlineData("fd7a:115c:a1e0:0:0:0:0:b", true)]
    [InlineData("[fd7a:115c:a1e0::b]", true)]
    [InlineData("rv-test-b.tailnet-test.ts.net", true)]
    [InlineData("RV-TEST-B.TAILNET-TEST.TS.NET", true)]
    [InlineData("rv-test-b.tailnet-test.ts.net.", true)]
    [InlineData("x.ts.net", true)]
    [InlineData("a.b.c.ts.net", true)]
    [InlineData("100.128.0.1", false)]
    [InlineData("100.63.0.1", false)]
    [InlineData("192.168.0.10", false)]
    [InlineData("fd7a:115c:a1e1::b", false)]
    [InlineData("::1", false)]
    [InlineData("fd7a:115c:a1e0::b%3", false)]
    [InlineData("[fd7a:115c:a1e0::b]:3389", false)]
    [InlineData("[fd7a:115c:a1e0::b", false)]
    [InlineData("[100.64.0.11]", false)]
    [InlineData("100.64.0.11:3389", false)]
    [InlineData("100.64.1", false)]
    [InlineData("1681915905", false)]
    [InlineData("0x64.0x40.0.1", false)]
    [InlineData("100.064.000.011", false)]
    [InlineData("ts.net", false)]
    [InlineData(".ts.net", false)]
    [InlineData("ts.net.", false)]
    [InlineData("evil-ts.net", false)]
    [InlineData("x.evil-ts.net", false)]
    [InlineData("x.ts.net.example.com", false)]
    [InlineData("x.ts.network", false)]
    [InlineData("x.ts.net..", false)]
    [InlineData("x..ts.net", false)]
    [InlineData("-x.ts.net", false)]
    [InlineData("x-.ts.net", false)]
    [InlineData("x_y.ts.net", false)]
    [InlineData("rv-test-b", false)]
    [InlineData("rv-test-b.local", false)]
    [InlineData("rv-smoke.invalid", false)]
    [InlineData("rv-test-b.tailnet-test.ｔｓ.net", false)] // full-width "ｔｓ"
    [InlineData("rv-test-b.tailnet-test.ts.nеt", false)] // Cyrillic "е"
    [InlineData("rv-teſt-b.ts.net", false)] // long s, upper case 'S'
    [InlineData("rv-test-b.tailnet-test.ts.net​", false)] // zero-width space
    [InlineData(" rv-test-b.tailnet-test.ts.net", false)]
    [InlineData("rv-test-b.tailnet-test.ts.net ", false)]
    [InlineData("rv-test-b .ts.net", false)]
    [InlineData(" 100.64.0.11", false)]
    [InlineData("100.64.0.11 ", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void LooksLikeTailscale_IpRangesAndTsNetNames(string? host, bool expected)
    {
        Assert.Equal(expected, TailscaleAddress.LooksLikeTailscale(host));
    }

    [Fact]
    public void LooksLikeTailscale_NameLengthLimits()
    {
        var label = new string('a', 63);
        var atLimit = string.Join('.', label, label, label, new string('b', 54)) + ".ts.net";
        var overLimit = string.Join('.', label, label, label, new string('b', 55)) + ".ts.net";

        Assert.Equal(253, atLimit.Length);
        Assert.Equal(254, overLimit.Length);
        Assert.True(TailscaleAddress.LooksLikeTailscale(atLimit));
        Assert.True(TailscaleAddress.LooksLikeTailscale(atLimit + "."));
        Assert.False(TailscaleAddress.LooksLikeTailscale(overLimit));
        Assert.False(TailscaleAddress.LooksLikeTailscale(new string('a', 64) + ".ts.net"));
    }

    [Theory]
    [InlineData("100.64.0.11", true)]
    [InlineData("100.64.0.0", true)]
    [InlineData("100.127.255.255", true)]
    [InlineData("100.128.0.1", false)]
    [InlineData("10.0.0.1", false)]
    [InlineData("100.64.1", false)]
    [InlineData("[100.64.0.11]", false)]
    [InlineData("fd7a:115c:a1e0::b", false)]
    [InlineData("[fd7a:115c:a1e0::b]", false)]
    [InlineData("rv-test-b.tailnet-test.ts.net", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsSharedRangeIPv4_OnlyIPv4Of100Dot64Slash10(string? host, bool expected)
    {
        Assert.Equal(expected, TailscaleAddress.IsSharedRangeIPv4(host));
    }

    [Theory]
    [InlineData("100.64.0.12", "rv-test-b")]
    [InlineData("fd7a:115c:a1e0::c", "rv-test-b")]
    [InlineData("FD7A:115C:A1E0:0:0:0:0:C", "rv-test-b")]
    [InlineData("[fd7a:115c:a1e0::c]", "rv-test-b")]
    [InlineData("rv-test-b.tailnet-test.ts.net", "rv-test-b")]
    [InlineData("RV-TEST-B.Tailnet-Test.TS.NET.", "rv-test-b")]
    [InlineData("100.64.0.13", "rv-test-phone")]
    [InlineData("rv-test-phone.tailnet-test.ts.net", "rv-test-phone")]
    [InlineData("rv-test-old.tailnet-test.ts.net", "rv-test-old")]
    [InlineData("rv-test-b", null)]
    [InlineData("rv-test-b.tailnet-test.ts.net.example.com", null)]
    [InlineData("rv-test-shared.other-tailnet-test.ts.net", null)]
    [InlineData("100.64.0.15", null)]
    [InlineData("100.64.0.11", null)]
    [InlineData("rv-test-a.tailnet-test.ts.net", null)]
    [InlineData("100.64.0.99", null)]
    [InlineData("100.064.000.012", null)]
    [InlineData("100.64.0.12:3389", null)]
    [InlineData("", null)]
    public void FindPeer_ByAddressOrDnsName(string host, string? expectedName)
    {
        // Shared-in devices (100.64.0.15) and this PC (100.64.0.11, rv-test-a) are not peers.
        var status = TailscaleStatusParserTests.Parse("running.json");

        Assert.Equal(expectedName, TailscaleAddress.FindPeer(status, host)?.Name);
    }

    [Fact]
    public void FindPeer_NullArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => TailscaleAddress.FindPeer(null!, "100.64.0.12"));
        Assert.Throws<ArgumentNullException>(() => TailscaleAddress.FindPeer(new TailscaleStatus(), null!));
    }
}
