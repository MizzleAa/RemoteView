using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace RemoteView.Core.Tailscale;

/// <summary>
/// The only place that knows the shape of <c>tailscale status --json</c> (Tailscale's ipnstate.Status, ADR-0007,
/// docs/plans/VPN.md §5.1). The output is not a stable API, so the reading is lenient: unknown fields are ignored, and a
/// missing field or a field of another type keeps its default. Pure; never throws.
/// </summary>
public static class TailscaleStatusParser
{
    /// <summary>Longest input in characters. The same as the output limit of the process that produces it (Infrastructure).</summary>
    public const int MaxLength = 4 * 1024 * 1024;

    /// <summary>Deepest nesting accepted (the real output is about 5 levels deep).</summary>
    public const int MaxDepth = 64;

    /// <summary>Longest display name kept from a host name (characters).</summary>
    internal const int MaxNameLength = 64;

    /// <summary>Longest OS text kept (characters).</summary>
    internal const int MaxOsLength = 32;

    /// <summary>Most addresses kept for one device (Tailscale gives one IPv4 and one IPv6).</summary>
    internal const int MaxAddresses = 8;

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = MaxDepth };

    /// <summary>
    /// Reads <paramref name="json"/>. False when it is null, longer than <see cref="MaxLength"/>, not JSON, nested deeper
    /// than <see cref="MaxDepth"/> or not an object at the top. Read fields: <c>BackendState</c>, <c>Self</c>,
    /// <c>Peer[*]</c> (<c>HostName</c>, <c>DNSName</c>, <c>OS</c>, <c>TailscaleIPs</c>, <c>Online</c>, <c>Expired</c>,
    /// <c>LastSeen</c>, <c>ShareeNode</c>) and <c>CurrentTailnet.MagicDNSEnabled</c>. Never read (D11): <c>AuthURL</c>,
    /// <c>User</c>, <c>PublicKey</c>, <c>ID</c>, <c>Addrs</c>, <c>CurAddr</c>, <c>Relay</c>, <c>CapMap</c>,
    /// <c>Capabilities</c>, <c>sshHostKeys</c>, <c>Health</c>, <c>CertDomains</c>, <c>ClientVersion</c>,
    /// <c>CurrentTailnet.Name</c>, <c>MagicDNSSuffix</c>.
    /// </summary>
    public static bool TryParse(string? json, [NotNullWhen(true)] out TailscaleStatus? status)
    {
        status = null;
        if (json is null || json.Length > MaxLength)
        {
            return false;
        }

        // A byte order mark is not JSON; tolerate one at the start.
        var text = json.AsMemory();
        if (text.Span.StartsWith('﻿'))
        {
            text = text[1..];
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, Options);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // Not JSON, too deep, or invalid UTF-16 (lone surrogates). The message is never kept: it may quote the input.
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            status = new TailscaleStatus
            {
                BackendState = ReadBackendState(root),
                Self = TryGetObject(root, "Self", out var self) ? ReadDevice(self) : null,
                Peers = ReadPeers(root),
                MagicDnsEnabled = TryGetObject(root, "CurrentTailnet", out var tailnet) ? GetBoolean(tailnet, "MagicDNSEnabled") : null,
            };
            return true;
        }
    }

    /// <summary>
    /// Removes control, format and line or paragraph separator characters, trims white space and keeps at most
    /// <paramref name="maxLength"/> characters (never half of a surrogate pair). Empty for null.
    /// </summary>
    internal static string Clean(string? text, int maxLength)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(Math.Min(text.Length, maxLength));
        Span<char> units = stackalloc char[2];
        foreach (var rune in text.Trim().EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.Format
                or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                continue;
            }

            var length = rune.EncodeToUtf16(units);
            if (builder.Length + length > maxLength)
            {
                break;
            }

            builder.Append(units[..length]);
        }

        return builder.ToString().Trim();
    }

    /// <summary>Known states by name, case ignored. Numbers and combinations ("Running,Stopped") are not states.</summary>
    private static TailscaleBackendState ReadBackendState(JsonElement root)
    {
        var text = GetString(root, "BackendState");
        foreach (var state in (ReadOnlySpan<TailscaleBackendState>)
                 [
                     TailscaleBackendState.NoState,
                     TailscaleBackendState.NeedsLogin,
                     TailscaleBackendState.NeedsMachineAuth,
                     TailscaleBackendState.Stopped,
                     TailscaleBackendState.Starting,
                     TailscaleBackendState.Running,
                 ])
        {
            if (string.Equals(text, state.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return state;
            }
        }

        return TailscaleBackendState.Unknown;
    }

    /// <summary>The objects of the <c>Peer</c> map that describe a device, without the shared-in devices.</summary>
    private static IReadOnlyList<TailscaleDevice> ReadPeers(JsonElement root)
    {
        if (!TryGetObject(root, "Peer", out var map))
        {
            return [];
        }

        var peers = new List<TailscaleDevice>();
        foreach (var entry in map.EnumerateObject())
        {
            // The key is the device's node key: never read.
            if (entry.Value.ValueKind != JsonValueKind.Object || GetBoolean(entry.Value, "ShareeNode") == true)
            {
                continue;
            }

            if (ReadDevice(entry.Value) is { } device)
            {
                peers.Add(device);
            }
        }

        return [.. peers];
    }

    /// <summary>A device, or null when it has nothing to show it by (no DNS name, host name or address).</summary>
    private static TailscaleDevice? ReadDevice(JsonElement node)
    {
        var dnsName = TailscaleAddress.NormalizeDnsName(GetString(node, "DNSName"));
        var addresses = ReadAddresses(node);
        var name = dnsName is not null
            ? dnsName[..dnsName.IndexOf('.', StringComparison.Ordinal)]
            : Clean(GetString(node, "HostName"), MaxNameLength);
        if (name.Length == 0)
        {
            if (addresses.Count == 0)
            {
                return null;
            }

            name = addresses[0].ToString();
        }

        return new TailscaleDevice
        {
            Name = name,
            DnsName = dnsName,
            Addresses = addresses,
            Os = Clean(GetString(node, "OS"), MaxOsLength),
            IsOnline = GetBoolean(node, "Online") == true,
            IsExpired = GetBoolean(node, "Expired") == true,
            LastSeen = ReadLastSeen(node),
        };
    }

    /// <summary>The valid Tailscale addresses of <c>TailscaleIPs</c> (no duplicates, at most <see cref="MaxAddresses"/>), IPv4 first.</summary>
    private static IReadOnlyList<IPAddress> ReadAddresses(JsonElement node)
    {
        if (!node.TryGetProperty("TailscaleIPs", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var found = new List<IPAddress>();
        foreach (var item in list.EnumerateArray())
        {
            if (found.Count == MaxAddresses)
            {
                break;
            }

            var text = item.ValueKind == JsonValueKind.String ? GetString(item) : null;
            if (text is not null
                && TailscaleAddress.TryParseIp(text, allowBrackets: false, out var address)
                && TailscaleAddress.IsTailscaleIp(address)
                && !found.Contains(address))
            {
                found.Add(address);
            }
        }

        return [.. found.Where(static address => address.AddressFamily == AddressFamily.InterNetwork),
                .. found.Where(static address => address.AddressFamily != AddressFamily.InterNetwork)];
    }

    /// <summary>An RFC 3339 time in UTC; null when missing, unreadable or Go's zero time (0001-01-01: never seen).</summary>
    private static DateTimeOffset? ReadLastSeen(JsonElement node)
    {
        if (!node.TryGetProperty("LastSeen", out var value)
            || value.ValueKind != JsonValueKind.String
            || !value.TryGetDateTimeOffset(out var time))
        {
            return null;
        }

        var utc = time.ToUniversalTime();
        return utc.Year <= 1 ? null : utc;
    }

    private static bool TryGetObject(JsonElement parent, string name, out JsonElement value) =>
        parent.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;

    private static bool? GetBoolean(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    private static string? GetString(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? GetString(value) : null;

    /// <summary>The text of a string value, or null when it cannot be decoded.</summary>
    private static string? GetString(JsonElement value)
    {
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
