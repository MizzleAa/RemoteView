using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using RemoteView.Core.Model;

namespace RemoteView.Core.Services;

/// <summary>What a top-level page of the Google Remote web client is (GR-03, D7, D11).</summary>
public enum GoogleRemotePage
{
    /// <summary>The device list: <c>https://remotedesktop.google.com/access</c>.</summary>
    DeviceList,

    /// <summary>A device session (PIN screen, then the remote desktop): <c>/access/session/&lt;id&gt;</c>.</summary>
    DeviceSession,

    /// <summary>
    /// A Google sign-in page (<c>accounts.google.com</c>), or the host the sign-in passes through to set its cookie
    /// (<c>accounts.youtube.com</c>): the user may have to type.
    /// </summary>
    SignIn,

    /// <summary>Google refused to sign in inside this browser (the embedded browser policy).</summary>
    SignInRejected,

    /// <summary>Another allowed https page: another page of the Chrome Remote Desktop site, or another Google page.</summary>
    OtherAllowed,

    /// <summary>Not https, or a host outside the allow list: an in-app session does not go there.</summary>
    Outside,
}

/// <summary>
/// The only place that knows the shape of Chrome Remote Desktop links (ADR-0006): device links, the start address, the
/// classification of pages and the short id for logs. Pure. The link format is the default until the GR-S0 spike
/// confirms it (docs/plans/GR.md §2.2 S0-2). The allowed hosts are partly confirmed: a personal account's sign-in was
/// observed on 2026-12-21 (S0-1, docs/spikes/GR-S0-results.md §3.1). The sign-in refusal paths are not observed yet.
/// When any of them changes, only this class changes.
/// </summary>
public static class GoogleRemoteLink
{
    /// <summary>The device list of the web client. Also the start address of a connection without a device link.</summary>
    public const string AccessUrl = "https://remotedesktop.google.com/access";

    /// <summary>Longest text <see cref="TryNormalizeDeviceUrl"/> looks at (spaces, quotes, query and fragment included).</summary>
    public const int MaxTextLength = 2048;

    /// <summary>Longest device id (S0-2 confirms the real shape).</summary>
    public const int MaxIdLength = 128;

    /// <summary>Characters of the id that <see cref="ShortId"/> keeps.</summary>
    public const int ShortIdLength = 8;

    private const string Scheme = "https";
    private const string CrdHost = "remotedesktop.google.com";
    private const string AccountsHost = "accounts.google.com";

    /// <summary>
    /// Right after the Google sign-in, the page passes through this host to set the sign-in cookie
    /// (<c>/accounts/SetSID</c>; observed on 2026-12-21, GR-S0 S0-1). Exactly this host: other YouTube hosts stay outside.
    /// </summary>
    private const string SignInCookieHost = "accounts.youtube.com";

    private const string GoogleDomain = "google.com";
    private const string AccessPath = "/access";
    private const string SessionPathPrefix = "/access/session/";
    private const string DeviceUrlPrefix = Scheme + "://" + CrdHost + SessionPathPrefix;

    /// <summary>
    /// Paths of <c>accounts.google.com</c> that say "this browser or app may not be secure".
    /// TENTATIVE: taken from public reports, never observed in WebView2. The personal account sign-in of 2026-12-21 was
    /// not refused (GR-S0 S0-1).
    /// </summary>
    private static readonly string[] SignInRejectedPaths =
    [
        "/signin/rejected",
        "/v3/signin/rejected",
        "/signin/v2/deniedsigninrejected",
    ];

    private static readonly (char Open, char Close)[] WrappingPairs =
    [
        ('"', '"'),
        ('\'', '\''),
        ('<', '>'),
        ('“', '”'), // “ ”
        ('‘', '’'), // ‘ ’
    ];

    /// <summary>
    /// Accepts only a device session link and returns it as
    /// <c>https://remotedesktop.google.com/access/session/&lt;id&gt;</c>: scheme https and host
    /// <c>remotedesktop.google.com</c> (ASCII, case ignored), no user name or port, path <c>/access/session/&lt;id&gt;</c>
    /// with an optional final <c>/</c>, id = <c>[A-Za-z0-9_-]{1,128}</c>. The query and the fragment are dropped (they
    /// are never kept or logged). Removed from both ends, repeatedly: white space, invisible format characters (Unicode
    /// Cf — zero-width spaces and joiners, direction marks, bidirectional embeddings, overrides and isolates, word
    /// joiner, byte order mark, soft hyphen, tags; copying from a page, a chat or a document adds them) and wrapping
    /// quotes or angle brackets. Anything else is false: other schemes (http, javascript:, file:), other hosts,
    /// <c>/support</c>, the device list, white space, control or format characters inside (the query and the fragment
    /// included), or a text longer than <see cref="MaxTextLength"/> (counted before anything is removed).
    /// </summary>
    public static bool TryNormalizeDeviceUrl(string? text, [NotNullWhen(true)] out string? deviceUrl)
    {
        deviceUrl = null;
        if (text is null || text.Length > MaxTextLength)
        {
            return false;
        }

        var link = Unwrap(text.AsSpan());
        foreach (var rune in link.EnumerateRunes())
        {
            if (IsInvisible(rune) || Rune.IsControl(rune))
            {
                return false;
            }
        }

        // scheme "://" authority path [? query] [# fragment]
        var schemeEnd = link.IndexOf("://".AsSpan(), StringComparison.Ordinal);
        if (schemeEnd < 0 || !EqualsAsciiIgnoreCase(link[..schemeEnd], Scheme))
        {
            return false;
        }

        var rest = link[(schemeEnd + 3)..];
        var end = rest.IndexOfAny('?', '#');
        if (end >= 0)
        {
            rest = rest[..end];
        }

        var pathStart = rest.IndexOf('/');
        if (pathStart < 0 || !EqualsAsciiIgnoreCase(rest[..pathStart], CrdHost))
        {
            return false;
        }

        if (!TryGetDeviceId(rest[pathStart..], out var id))
        {
            return false;
        }

        deviceUrl = DeviceUrlPrefix + id.ToString();
        return true;
    }

    /// <summary>
    /// Where a connection opens: its device link, or <see cref="AccessUrl"/> (the device list) when it has none. A stored
    /// link that does not normalize (a hand-edited file) also opens the device list, so a browser command line only
    /// ever gets one of these two checked forms.
    /// </summary>
    public static string StartUrl(GoogleRemoteSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return TryNormalizeDeviceUrl(settings.DeviceUrl, out var deviceUrl) ? deviceUrl : AccessUrl;
    }

    /// <summary>
    /// Classifies a top-level navigation of an in-app session (D7, D11). Only https on the default port without a user
    /// name is allowed: <c>remotedesktop.google.com</c> (device list, device session, other pages),
    /// <c>accounts.google.com</c> (sign-in, or the refusal page), <c>accounts.youtube.com</c> (the sign-in sets its cookie
    /// there — that exact host only), and any other <c>google.com</c> host. Everything else (including <c>about:blank</c>
    /// and every other YouTube host) is <see cref="GoogleRemotePage.Outside"/>. Hosts are compared as ASCII
    /// (<see cref="Uri.IdnHost"/>, case ignored), so a look-alike never matches.
    /// The allowed hosts are the ones a personal account's sign-in used on 2026-12-21 (GR-S0 S0-1, docs/plans/GR.md §5.2):
    /// a work account, or one in another country, may pass through hosts not seen yet. The refusal paths are still
    /// unobserved.
    /// </summary>
    public static GoogleRemotePage Classify(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri
            || !string.Equals(url.Scheme, Scheme, StringComparison.OrdinalIgnoreCase)
            || !url.IsDefaultPort
            || url.UserInfo.Length > 0)
        {
            return GoogleRemotePage.Outside;
        }

        // IdnHost is ASCII (punycode for international names), so a look-alike host never compares equal.
        var host = url.IdnHost;
        var path = url.AbsolutePath;
        if (EqualsAsciiIgnoreCase(host, CrdHost))
        {
            if (path is AccessPath or AccessPath + "/")
            {
                return GoogleRemotePage.DeviceList;
            }

            return TryGetDeviceId(path, out _) ? GoogleRemotePage.DeviceSession : GoogleRemotePage.OtherAllowed;
        }

        if (EqualsAsciiIgnoreCase(host, AccountsHost))
        {
            var trimmed = path.Length > 1 ? path.TrimEnd('/') : path;
            foreach (var rejected in SignInRejectedPaths)
            {
                if (string.Equals(trimmed, rejected, StringComparison.OrdinalIgnoreCase))
                {
                    return GoogleRemotePage.SignInRejected;
                }
            }

            return GoogleRemotePage.SignIn;
        }

        if (EqualsAsciiIgnoreCase(host, SignInCookieHost))
        {
            return GoogleRemotePage.SignIn;
        }

        return IsGoogleHost(host) ? GoogleRemotePage.OtherAllowed : GoogleRemotePage.Outside;
    }

    /// <summary>The last <see cref="ShortIdLength"/> characters of the device id (the whole id when shorter), for logs and the UI.</summary>
    /// <exception cref="ArgumentException"><paramref name="deviceUrl"/> is not a device link (the message never contains it).</exception>
    public static string ShortId(string deviceUrl)
    {
        ArgumentNullException.ThrowIfNull(deviceUrl);
        if (!TryNormalizeDeviceUrl(deviceUrl, out var normalized))
        {
            throw new ArgumentException("The text is not a Google Remote device link.", nameof(deviceUrl));
        }

        var id = normalized.AsSpan(DeviceUrlPrefix.Length);
        return id.Length <= ShortIdLength ? id.ToString() : id[^ShortIdLength..].ToString();
    }

    /// <summary>Log-safe description of a stored link: "device list", "…&lt;short id&gt;" or "invalid" (never the link itself).</summary>
    internal static string DescribeForLog(string? deviceUrl)
    {
        if (deviceUrl is null)
        {
            return "device list";
        }

        return TryNormalizeDeviceUrl(deviceUrl, out var normalized) ? "…" + ShortId(normalized) : "invalid";
    }

    /// <summary>Path <c>/access/session/&lt;id&gt;</c> or <c>/access/session/&lt;id&gt;/</c> with a valid id.</summary>
    private static bool TryGetDeviceId(ReadOnlySpan<char> path, out ReadOnlySpan<char> id)
    {
        id = default;
        if (!path.StartsWith(SessionPathPrefix.AsSpan(), StringComparison.Ordinal))
        {
            return false;
        }

        var candidate = path[SessionPathPrefix.Length..];
        if (candidate.EndsWith('/'))
        {
            candidate = candidate[..^1];
        }

        if (candidate.Length is 0 or > MaxIdLength)
        {
            return false;
        }

        foreach (var c in candidate)
        {
            if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            {
                return false;
            }
        }

        id = candidate;
        return true;
    }

    /// <summary>
    /// Removes surrounding white space and format characters and any number of wrapping quote or angle bracket pairs,
    /// in any nesting (<c>U+200B "&lt;U+2066 link U+2069&gt;" U+FEFF</c> gives the link).
    /// </summary>
    private static ReadOnlySpan<char> Unwrap(ReadOnlySpan<char> text)
    {
        text = TrimInvisible(text);
        var unwrapped = true;
        while (unwrapped && text.Length >= 2)
        {
            unwrapped = false;
            foreach (var (open, close) in WrappingPairs)
            {
                if (text[0] == open && text[^1] == close)
                {
                    text = TrimInvisible(text[1..^1]);
                    unwrapped = true;
                    break;
                }
            }
        }

        return text;
    }

    /// <summary>Removes white space and format characters (also outside the BMP, such as tags) from both ends.</summary>
    private static ReadOnlySpan<char> TrimInvisible(ReadOnlySpan<char> text)
    {
        while (Rune.DecodeFromUtf16(text, out var first, out var length) == OperationStatus.Done && IsInvisible(first))
        {
            text = text[length..];
        }

        while (Rune.DecodeLastFromUtf16(text, out var last, out var length) == OperationStatus.Done && IsInvisible(last))
        {
            text = text[..^length];
        }

        return text;
    }

    /// <summary>White space, or an invisible format character (Unicode general category Cf).</summary>
    private static bool IsInvisible(Rune rune) =>
        Rune.IsWhiteSpace(rune) || Rune.GetUnicodeCategory(rune) == UnicodeCategory.Format;

    /// <summary><c>google.com</c> or a host below it (ASCII).</summary>
    private static bool IsGoogleHost(string host) =>
        EqualsAsciiIgnoreCase(host, GoogleDomain)
        || (host.Length > GoogleDomain.Length + 1
            && host[^(GoogleDomain.Length + 1)] == '.'
            && EqualsAsciiIgnoreCase(host.AsSpan(host.Length - GoogleDomain.Length), GoogleDomain));

    /// <summary>
    /// Case-insensitive comparison that only accepts ASCII: a look-alike such as U+017F (long s, upper case 'S') never
    /// matches.
    /// </summary>
    private static bool EqualsAsciiIgnoreCase(ReadOnlySpan<char> value, string expected)
    {
        if (value.Length != expected.Length)
        {
            return false;
        }

        for (var i = 0; i < value.Length; i++)
        {
            if (!char.IsAscii(value[i]) || char.ToLowerInvariant(value[i]) != char.ToLowerInvariant(expected[i]))
            {
                return false;
            }
        }

        return true;
    }
}
