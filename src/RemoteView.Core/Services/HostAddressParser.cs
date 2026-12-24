using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using RemoteView.Core.Model;

namespace RemoteView.Core.Services;

/// <summary>A host (name, IPv4 or IPv6 without brackets) and a port.</summary>
public readonly record struct HostAddress(string Host, int Port)
{
    public override string ToString() => HostAddressParser.Format(Host, Port);
}

/// <summary>
/// Parses <c>host[:port]</c> input (quick connect). IPv6 with a port must use brackets: <c>[::1]:3390</c>.
/// An unbracketed IPv6 address (<c>::1</c>) is accepted but cannot carry a port.
/// </summary>
public static class HostAddressParser
{
    public const int MinPort = 1;
    public const int MaxPort = 65535;
    public const int MaxHostLength = 255;

    public static bool TryParse([NotNullWhen(true)] string? input, out HostAddress address)
    {
        address = default;
        if (input is null)
        {
            return false;
        }

        var text = input.Trim();
        if (text.Length == 0)
        {
            return false;
        }

        string host;
        var port = ConnectionNode.DefaultPort;
        if (text[0] == '[')
        {
            var close = text.IndexOf(']', StringComparison.Ordinal);
            if (close < 0)
            {
                return false;
            }

            host = text[1..close];
            if (!IsIPv6(host))
            {
                return false;
            }

            var rest = text[(close + 1)..];
            if (rest.Length > 0 && (rest[0] != ':' || !TryParsePort(rest[1..], out port)))
            {
                return false;
            }
        }
        else
        {
            var first = text.IndexOf(':', StringComparison.Ordinal);
            var last = text.LastIndexOf(':');
            if (first < 0)
            {
                host = text;
            }
            else if (first == last)
            {
                host = text[..first];
                if (!TryParsePort(text[(first + 1)..], out port))
                {
                    return false;
                }
            }
            else
            {
                // Several colons without brackets: only a bare IPv6 address (default port) is valid.
                host = text;
            }
        }

        if (!IsValidHost(host))
        {
            return false;
        }

        address = new HostAddress(host, port);
        return true;
    }

    /// <summary>
    /// True for a host name (letters, digits, '-', '.', '_' with at least one letter or digit), an IPv4 address
    /// or an IPv6 address without brackets.
    /// </summary>
    public static bool IsValidHost([NotNullWhen(true)] string? host)
    {
        if (string.IsNullOrEmpty(host) || host.Length > MaxHostLength)
        {
            return false;
        }

        if (host.Contains(':', StringComparison.Ordinal))
        {
            return IsIPv6(host);
        }

        var hasLetterOrDigit = false;
        foreach (var ch in host)
        {
            if (char.IsLetterOrDigit(ch))
            {
                hasLetterOrDigit = true;
            }
            else if (ch is not ('-' or '.' or '_'))
            {
                return false;
            }
        }

        return hasLetterOrDigit;
    }

    public static bool IsValidPort(int port) => port is >= MinPort and <= MaxPort;

    /// <summary>Formats for display: the port is omitted when it is 3389; IPv6 gets brackets when a port is shown.</summary>
    public static string Format(string host, int port)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (port == ConnectionNode.DefaultPort)
        {
            return host;
        }

        return host.Contains(':', StringComparison.Ordinal)
            ? string.Create(CultureInfo.InvariantCulture, $"[{host}]:{port}")
            : string.Create(CultureInfo.InvariantCulture, $"{host}:{port}");
    }

    private static bool TryParsePort(string text, out int port)
    {
        port = 0;
        if (text.Length is 0 or > 5)
        {
            return false;
        }

        foreach (var ch in text)
        {
            if (ch is < '0' or > '9')
            {
                return false;
            }
        }

        port = int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        return IsValidPort(port);
    }

    private static bool IsIPv6(string host) =>
        host.Contains(':', StringComparison.Ordinal) &&
        host.AsSpan().IndexOfAny('[', ']') < 0 &&
        IPAddress.TryParse(host, out var address) &&
        address.AddressFamily == AddressFamily.InterNetworkV6;
}
