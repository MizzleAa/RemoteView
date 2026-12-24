using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

public sealed class HostAddressParserTests
{
    [Theory]
    [InlineData("web-01", "web-01", 3389)]
    [InlineData("  web-01.example.test  ", "web-01.example.test", 3389)]
    [InlineData("web-01:3390", "web-01", 3390)]
    [InlineData("web_01:1", "web_01", 1)]
    [InlineData("web-01:65535", "web-01", 65535)]
    [InlineData("web-01:080", "web-01", 80)]
    [InlineData("192.0.2.10", "192.0.2.10", 3389)]
    [InlineData("192.0.2.10:3390", "192.0.2.10", 3390)]
    [InlineData("[::1]:3390", "::1", 3390)]
    [InlineData("[::1]", "::1", 3389)]
    [InlineData("[2001:db8::10]:3389", "2001:db8::10", 3389)]
    [InlineData("[fe80::1%3]:3390", "fe80::1%3", 3390)]
    [InlineData("::1", "::1", 3389)]
    [InlineData("2001:db8::10", "2001:db8::10", 3389)]
    [InlineData("서버-01:3390", "서버-01", 3390)]
    public void TryParse_ValidInput_ReturnsHostAndPort(string input, string host, int port)
    {
        Assert.True(HostAddressParser.TryParse(input, out var address));
        Assert.Equal(new HostAddress(host, port), address);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("web-01:")]
    [InlineData(":3389")]
    [InlineData("web-01:0")]
    [InlineData("web-01:65536")]
    [InlineData("web-01:123456")]
    [InlineData("web-01:+80")]
    [InlineData("web-01:-1")]
    [InlineData("web-01:33a")]
    [InlineData("web 01")]
    [InlineData("web-01:3389:1")]
    [InlineData("user@web-01")]
    [InlineData("web/01")]
    [InlineData("[::1")]
    [InlineData("[::1]:")]
    [InlineData("[::1]x")]
    [InlineData("[::1]:0")]
    [InlineData("[::1]:65536")]
    [InlineData("[]:3389")]
    [InlineData("[web-01]:3389")]
    [InlineData("[192.0.2.10]:3389")]
    [InlineData("[[::1]]:3389")]
    [InlineData(".")]
    [InlineData("-:3389")]
    [InlineData("..._")]
    [InlineData("web\t01")]
    public void TryParse_InvalidInput_ReturnsFalse(string? input)
    {
        Assert.False(HostAddressParser.TryParse(input, out var address));
        Assert.Equal(default, address);
    }

    [Fact]
    public void TryParse_HostLongerThanLimit_ReturnsFalse()
    {
        Assert.True(HostAddressParser.TryParse(new string('a', HostAddressParser.MaxHostLength), out _));
        Assert.False(HostAddressParser.TryParse(new string('a', HostAddressParser.MaxHostLength + 1), out _));
    }

    [Theory]
    [InlineData("web-01", 3389, "web-01")]
    [InlineData("web-01", 3390, "web-01:3390")]
    [InlineData("::1", 3389, "::1")]
    [InlineData("::1", 3390, "[::1]:3390")]
    public void Format_OmitsDefaultPortAndBracketsIPv6(string host, int port, string expected)
    {
        Assert.Equal(expected, HostAddressParser.Format(host, port));
        Assert.Equal(expected, new HostAddress(host, port).ToString());
    }

    [Theory]
    [InlineData("web-01:3390")]
    [InlineData("[2001:db8::10]:3390")]
    [InlineData("192.0.2.10")]
    public void Format_RoundTripsThroughTryParse(string input)
    {
        Assert.True(HostAddressParser.TryParse(input, out var address));
        Assert.True(HostAddressParser.TryParse(address.ToString(), out var reparsed));
        Assert.Equal(address, reparsed);
    }
}
