using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace RemoteView.Core.Tailscale;

/// <summary>
/// Tailscale address rules (docs/plans/VPN.md D5). Pure. The judgment only decides whether to show a hint; it never blocks
/// a connection. Short names such as <c>home-pc</c> are not judged (the device picker always fills a full name or an IP).
/// </summary>
public static class TailscaleAddress
{
    /// <summary>The MagicDNS domain of every tailnet.</summary>
    internal const string TsNetSuffix = ".ts.net";

    /// <summary>Longest DNS name (without the trailing dot).</summary>
    internal const int MaxDnsNameLength = 253;

    /// <summary>Longest DNS label.</summary>
    internal const int MaxLabelLength = 63;

    /// <summary>fd7a:115c:a1e0::/48, the first 6 bytes.</summary>
    private static readonly byte[] IPv6Prefix = [0xfd, 0x7a, 0x11, 0x5c, 0xa1, 0xe0];

    private static readonly SearchValues<char> IPv6Characters = SearchValues.Create("0123456789abcdefABCDEF:.");

    /// <summary>The address is in 100.64.0.0/10 or fd7a:115c:a1e0::/48 (an IPv4-mapped IPv6 address is not).</summary>
    public static bool IsTailscaleIp(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        Span<byte> bytes = stackalloc byte[16];
        if (!address.TryWriteBytes(bytes, out var written))
        {
            return false;
        }

        return address.AddressFamily switch
        {
            // 100.64.0.0/10: the first octet is 100 and the top two bits of the second are 01 (64–127).
            AddressFamily.InterNetwork => written == 4 && bytes[0] == 100 && (bytes[1] & 0xC0) == 0x40,
            AddressFamily.InterNetworkV6 => written == 16 && bytes[..IPv6Prefix.Length].SequenceEqual(IPv6Prefix),
            _ => false,
        };
    }

    /// <summary>
    /// The host (no port) looks like a Tailscale address (D5): an address of <see cref="IsTailscaleIp"/> (IPv4 in
    /// canonical dotted-decimal form, IPv6 optionally in brackets), or a name <c>&lt;label&gt;[.…].ts.net</c> with at least
    /// one label before <c>.ts.net</c> (ASCII letters, digits and hyphens, case ignored, a trailing dot allowed). Empty
    /// text, white space anywhere and look-alike (non-ASCII) characters are false.
    /// </summary>
    public static bool LooksLikeTailscale(string? host)
    {
        if (string.IsNullOrEmpty(host))
        {
            return false;
        }

        if (TryParseIp(host, allowBrackets: true, out var address))
        {
            return IsTailscaleIp(address);
        }

        var name = NormalizeDnsName(host);
        return name is not null && name.EndsWith(TsNetSuffix, StringComparison.Ordinal);
    }

    /// <summary>
    /// The host is an IPv4 address in 100.64.0.0/10. That range is also the carrier-grade NAT range of internet providers
    /// and companies, so such a host may not be a Tailscale device at all (D5).
    /// </summary>
    public static bool IsSharedRangeIPv4(string? host) =>
        !string.IsNullOrEmpty(host)
        && TryParseIp(host, allowBrackets: false, out var address)
        && address.AddressFamily == AddressFamily.InterNetwork
        && IsTailscaleIp(address);

    /// <summary>
    /// The peer of <paramref name="status"/> that <paramref name="host"/> names: one of its addresses equals the host's
    /// address (compared as addresses, so the IPv6 spelling does not matter), or its DNS name equals the host's name (case
    /// and a trailing dot ignored). Null when there is none. This PC (<see cref="TailscaleStatus.Self"/>) is not a peer.
    /// </summary>
    public static TailscaleDevice? FindPeer(TailscaleStatus status, string host)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(host);
        return status.Peers.FirstOrDefault(peer => Names(peer, host));
    }

    /// <summary><paramref name="host"/> is one of the device's addresses or its DNS name (the rules of <see cref="FindPeer"/>).</summary>
    internal static bool Names(TailscaleDevice? device, string host)
    {
        if (device is null || host.Length == 0)
        {
            return false;
        }

        if (TryParseIp(host, allowBrackets: true, out var address))
        {
            return device.Addresses.Contains(address);
        }

        var name = NormalizeDnsName(host);
        return name is not null && string.Equals(device.DnsName, name, StringComparison.Ordinal);
    }

    /// <summary>
    /// An IP address as a host or as Tailscale prints it. IPv4 only in canonical dotted-decimal form:
    /// <see cref="IPAddress.TryParse(string?, out IPAddress?)"/> also takes short, octal, hexadecimal and integer forms
    /// ("100.64.1", "0x64.64.0.1", "1681915905"), which are refused here. IPv6 without a zone (<c>%</c>) and, only when
    /// <paramref name="allowBrackets"/>, inside one pair of brackets.
    /// </summary>
    internal static bool TryParseIp(string text, bool allowBrackets, [NotNullWhen(true)] out IPAddress? address)
    {
        address = null;
        if (text.Length == 0)
        {
            return false;
        }

        var value = text;
        var bracketed = value[0] == '[';
        if (bracketed)
        {
            if (!allowBrackets || value.Length < 2 || value[^1] != ']')
            {
                return false;
            }

            value = value[1..^1];
        }

        if (value.Contains(':', StringComparison.Ordinal))
        {
            // Hexadecimal digits, colons and the dots of an embedded IPv4 part only: no zone, brackets or white space.
            if (value.AsSpan().ContainsAnyExcept(IPv6Characters)
                || !IPAddress.TryParse(value, out var v6)
                || v6.AddressFamily != AddressFamily.InterNetworkV6
                || v6.ScopeId != 0)
            {
                return false;
            }

            address = v6;
            return true;
        }

        // An IPv4 address never has brackets.
        if (bracketed
            || !IPAddress.TryParse(value, out var v4)
            || v4.AddressFamily != AddressFamily.InterNetwork
            || !string.Equals(v4.ToString(), value, StringComparison.Ordinal))
        {
            return false;
        }

        address = v4;
        return true;
    }

    /// <summary>
    /// <paramref name="name"/> as a lower-case DNS name without the trailing dot: at least two labels of ASCII letters,
    /// digits and hyphens (1–63 characters each, no hyphen at either end), at most 253 characters. Null otherwise
    /// (white space, underscores, non-ASCII characters, empty labels).
    /// </summary>
    internal static string? NormalizeDnsName(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var text = name.EndsWith('.') ? name[..^1] : name;
        if (text.Length is 0 or > MaxDnsNameLength)
        {
            return null;
        }

        var labels = 0;
        var labelStart = 0;
        for (var i = 0; i <= text.Length; i++)
        {
            if (i < text.Length && text[i] != '.')
            {
                if (!char.IsAsciiLetterOrDigit(text[i]) && text[i] != '-')
                {
                    return null;
                }

                continue;
            }

            var length = i - labelStart;
            if (length is 0 or > MaxLabelLength || text[labelStart] == '-' || text[i - 1] == '-')
            {
                return null;
            }

            labels++;
            labelStart = i + 1;
        }

        return labels >= 2 ? text.ToLowerInvariant() : null;
    }
}
