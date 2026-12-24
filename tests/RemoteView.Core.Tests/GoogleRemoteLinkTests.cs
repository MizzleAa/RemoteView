using System.Globalization;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

/// <summary>
/// GR-01/GR-04/GR-08: device links, the start address, page classification and the short id (docs/plans/GR.md §5.2).
/// Ids are made up (no real device). The format and the sign-in refusal paths are the pre-spike defaults (GR-S0); the
/// allowed hosts follow the sign-in observed on 2026-12-21 (S0-1).
/// </summary>
public sealed class GoogleRemoteLinkTests
{
    private const string Prefix = "https://remotedesktop.google.com/access/session/";
    private const string Id = "Dummy_Device-0123456789abcdef";
    private const string Link = Prefix + Id;

    [Fact]
    public void AccessUrl_IsTheDeviceListOfTheWebClient()
    {
        Assert.Equal("https://remotedesktop.google.com/access", GoogleRemoteLink.AccessUrl);
        Assert.Equal(GoogleRemotePage.DeviceList, GoogleRemoteLink.Classify(new Uri(GoogleRemoteLink.AccessUrl)));
    }

    [Theory]
    [InlineData(Link)]
    [InlineData(Link + "/")]
    [InlineData(Link + "?pin=0000&code=one-time")]
    [InlineData(Link + "#fragment")]
    [InlineData(Link + "/?a=1#b")]
    [InlineData("HTTPS://RemoteDesktop.Google.COM/access/session/" + Id)]
    [InlineData("  " + Link + "  ")]
    [InlineData("\r\n\t" + Link + "\r\n")]
    [InlineData("\u00A0" + Link + "\u3000")]
    [InlineData("\"" + Link + "\"")]
    [InlineData("'" + Link + "'")]
    [InlineData("<" + Link + ">")]
    [InlineData("\u201C" + Link + "\u201D")]
    [InlineData("\u2018" + Link + "\u2019")]
    [InlineData("\" <" + Link + "> \"")]
    public void TryNormalize_DeviceLink_IsNormalized(string text)
    {
        Assert.True(GoogleRemoteLink.TryNormalizeDeviceUrl(text, out var deviceUrl));
        Assert.Equal(Link, deviceUrl);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("_")]
    [InlineData("-")]
    [InlineData("AZaz09_-")]
    public void TryNormalize_IdCharacters_AreAccepted(string id)
    {
        Assert.True(GoogleRemoteLink.TryNormalizeDeviceUrl(Prefix + id, out var deviceUrl));
        Assert.Equal(Prefix + id, deviceUrl);
    }

    [Fact]
    public void TryNormalize_IdLength_AtMost128()
    {
        var longest = new string('a', GoogleRemoteLink.MaxIdLength);

        Assert.True(GoogleRemoteLink.TryNormalizeDeviceUrl(Prefix + longest, out var deviceUrl));
        Assert.Equal(Prefix + longest, deviceUrl);
        Assert.False(GoogleRemoteLink.TryNormalizeDeviceUrl(Prefix + longest + "a", out _));
    }

    [Fact]
    public void TryNormalize_TextLength_AtMost2048()
    {
        var atLimit = Link + "?q=" + new string('x', GoogleRemoteLink.MaxTextLength - Link.Length - 3);
        Assert.Equal(GoogleRemoteLink.MaxTextLength, atLimit.Length);

        Assert.True(GoogleRemoteLink.TryNormalizeDeviceUrl(atLimit, out var deviceUrl));
        Assert.Equal(Link, deviceUrl);
        Assert.False(GoogleRemoteLink.TryNormalizeDeviceUrl(atLimit + "x", out _));
        Assert.False(GoogleRemoteLink.TryNormalizeDeviceUrl(Link + new string(' ', GoogleRemoteLink.MaxTextLength), out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(Id)]
    [InlineData("http://remotedesktop.google.com/access/session/" + Id)]
    [InlineData("javascript:alert(1)//remotedesktop.google.com/access/session/" + Id)]
    [InlineData("file:///C:/access/session/" + Id)]
    [InlineData("ftp://remotedesktop.google.com/access/session/" + Id)]
    [InlineData("data:text/html,https://remotedesktop.google.com/access/session/" + Id)]
    [InlineData("chrome://remotedesktop.google.com/access/session/" + Id)]
    [InlineData("//remotedesktop.google.com/access/session/" + Id)]
    [InlineData("remotedesktop.google.com/access/session/" + Id)]
    [InlineData("https:/remotedesktop.google.com/access/session/" + Id)]
    [InlineData("https:///remotedesktop.google.com/access/session/" + Id)]
    [InlineData("https:\\\\remotedesktop.google.com\\access\\session\\" + Id)]
    [InlineData("https://evil.example.test/access/session/" + Id)]
    [InlineData("https://google.com/access/session/" + Id)]
    [InlineData("https://accounts.google.com/access/session/" + Id)]
    [InlineData("https://remotedesktop.google.com.evil.example.test/access/session/" + Id)]
    [InlineData("https://evil.example.test/?https://remotedesktop.google.com/access/session/" + Id)]
    [InlineData("https://remotedesktop.google.com./access/session/" + Id)]
    [InlineData("https://remotedesktop.g\u043E\u043Egle.com/access/session/" + Id)]
    [InlineData("https://remotede\u017Fktop.google.com/access/session/" + Id)]
    [InlineData("https://user@remotedesktop.google.com/access/session/" + Id)]
    [InlineData("https://remotedesktop.google.com@evil.example.test/access/session/" + Id)]
    [InlineData("https://remotedesktop.google.com:443/access/session/" + Id)]
    [InlineData("https://remotedesktop.google.com:8443/access/session/" + Id)]
    [InlineData("https://remotedesktop.google.com/support/session/" + Id)]
    [InlineData("https://remotedesktop.google.com/support")]
    [InlineData("https://remotedesktop.google.com/access")]
    [InlineData("https://remotedesktop.google.com/access/")]
    [InlineData("https://remotedesktop.google.com/access/session")]
    [InlineData("https://remotedesktop.google.com/access/session/")]
    [InlineData("https://remotedesktop.google.com/access/session//")]
    [InlineData("https://remotedesktop.google.com/access/session/" + Id + "/extra")]
    [InlineData("https://remotedesktop.google.com/access//session/" + Id)]
    [InlineData("https://remotedesktop.google.com/Access/Session/" + Id)]
    [InlineData("https://remotedesktop.google.com/access/session/../session/" + Id)]
    [InlineData("https://remotedesktop.google.com/access/session/a.b")]
    [InlineData("https://remotedesktop.google.com/access/session/a%41")]
    [InlineData("https://remotedesktop.google.com/access/session/a+b")]
    [InlineData("https://remotedesktop.google.com/access/session/a~b")]
    [InlineData("https://remotedesktop.google.com/access/session/장치")]
    [InlineData("https://remotedesktop.google.com/access/session/a b")]
    [InlineData("https://remotedesktop.google.com/access/session/a\tb")]
    [InlineData(Link + "?q=a b")]
    [InlineData(Link + "\u0000")]
    [InlineData(Link + "\n--user-data-dir=C:\\x")]
    [InlineData(Link + " --user-data-dir=C:\\x")]
    [InlineData("--app=" + Link)]
    [InlineData("\"" + Link)]
    [InlineData(Link + "\"")]
    [InlineData("<" + Link + "\"")]
    public void TryNormalize_RejectsOtherSchemesHostsAndPaths(string? text)
    {
        Assert.False(GoogleRemoteLink.TryNormalizeDeviceUrl(text, out var deviceUrl));
        Assert.Null(deviceUrl);
    }

    /// <summary>
    /// Invisible format characters (Unicode Cf) that copying from a page, a chat or a document adds (GR review n3),
    /// the bidirectional controls included. Escapes only: the source never contains the characters themselves.
    /// </summary>
    public static TheoryData<string> FormatCharacters => new()
    {
        "​", // zero width space
        "‌", // zero width non-joiner
        "‍", // zero width joiner
        "‎", // left-to-right mark
        "‏", // right-to-left mark
        "⁠", // word joiner
        "﻿", // zero width no-break space (byte order mark)
        "­", // soft hyphen
        "؜", // Arabic letter mark
        "‪", // left-to-right embedding
        "‫", // right-to-left embedding
        "‬", // pop directional formatting
        "‭", // left-to-right override
        "‮", // right-to-left override
        "⁦", // left-to-right isolate
        "⁧", // right-to-left isolate
        "⁨", // first strong isolate
        "⁩", // pop directional isolate
        "\U000E0001", // language tag: outside the BMP (a surrogate pair)
    };

    [Theory]
    [MemberData(nameof(FormatCharacters))]
    public void TryNormalize_FormatCharactersAtTheEnds_AreRemoved(string format)
    {
        Assert.Equal(UnicodeCategory.Format, CharUnicodeInfo.GetUnicodeCategory(format, 0));
        string[] texts =
        [
            format + Link,
            Link + format,
            format + format + Link + format + format,
            format + " " + Link + "\t" + format,
            "\"" + format + Link + format + "\"",
            format + "<" + Link + ">" + format,
            format + " “<" + format + Link + "/?code=one-time#x" + format + ">” " + format,
        ];

        foreach (var text in texts)
        {
            Assert.True(GoogleRemoteLink.TryNormalizeDeviceUrl(text, out var deviceUrl), Escape(text));
            Assert.Equal(Link, deviceUrl);
        }
    }

    [Theory]
    [MemberData(nameof(FormatCharacters))]
    public void TryNormalize_FormatCharactersInside_AreRejected(string format)
    {
        string[] texts =
        [
            "ht" + format + "tps://remotedesktop.google.com/access/session/" + Id,
            "https:" + format + "//remotedesktop.google.com/access/session/" + Id,
            "https://remote" + format + "desktop.google.com/access/session/" + Id,
            "https://remotedesktop.google.com" + format + "/access/session/" + Id,
            "https://remotedesktop.google.com/access/" + format + "session/" + Id,
            Prefix + format + Id,
            Prefix + "Dummy" + format + "_Device",
            Link + format + "/",
            Link + format + "?code=one-time",
            Link + "?code=" + format + "one-time",
            Link + "#" + format + "x",
            "<" + Link + ">" + format + "x",
            format + "\"" + Link + format + "x\"",
        ];

        foreach (var text in texts)
        {
            Assert.False(GoogleRemoteLink.TryNormalizeDeviceUrl(text, out var deviceUrl), Escape(text));
            Assert.Null(deviceUrl);
        }
    }

    [Theory]
    [InlineData("​")]
    [InlineData("﻿ ​\t⁠")]
    [InlineData("\"​\"")]
    [InlineData("<‮‬>")]
    [InlineData("​\"​<⁦⁩>​\"​")]
    public void TryNormalize_OnlyInvisibleCharacters_IsFalse(string text)
    {
        Assert.False(GoogleRemoteLink.TryNormalizeDeviceUrl(text, out var deviceUrl));
        Assert.Null(deviceUrl);
    }

    [Fact]
    public void TryNormalize_FormatCharacters_CountTowardsTheLengthLimit()
    {
        var padding = new string('​', GoogleRemoteLink.MaxTextLength - Link.Length);

        Assert.True(GoogleRemoteLink.TryNormalizeDeviceUrl(padding + Link, out var deviceUrl));
        Assert.Equal(Link, deviceUrl);
        Assert.False(GoogleRemoteLink.TryNormalizeDeviceUrl("​" + padding + Link, out _));
    }

    [Fact]
    public void ShortIdAndStartUrl_FollowTheSameRule()
    {
        var copied = "⁦​" + Link + "﻿⁩";

        Assert.Equal("89abcdef", GoogleRemoteLink.ShortId(copied));
        Assert.Equal(Link, GoogleRemoteLink.StartUrl(new GoogleRemoteSettings { DeviceUrl = copied }));
        Assert.Equal(GoogleRemoteLink.AccessUrl, GoogleRemoteLink.StartUrl(new GoogleRemoteSettings { DeviceUrl = Prefix + "Dummy​_Device" }));
        Assert.Throws<ArgumentException>(() => GoogleRemoteLink.ShortId(Prefix + "Dummy‮_Device"));
    }

    [Fact]
    public void TryNormalize_Result_IsOnlyThePrefixAndTheId_AndIsStable()
    {
        Assert.True(GoogleRemoteLink.TryNormalizeDeviceUrl("<" + Link + "/?code=one-time#x>", out var once));
        Assert.True(GoogleRemoteLink.TryNormalizeDeviceUrl(once, out var twice));

        Assert.Equal(Link, once);
        Assert.Equal(once, twice);
        Assert.DoesNotContain("code", once, StringComparison.Ordinal);
    }

    [Fact]
    public void StartUrl_DeviceLinkOrDeviceList()
    {
        Assert.Equal(Link, GoogleRemoteLink.StartUrl(new GoogleRemoteSettings { DeviceUrl = Link }));
        Assert.Equal(GoogleRemoteLink.AccessUrl, GoogleRemoteLink.StartUrl(new GoogleRemoteSettings()));
        Assert.Equal(GoogleRemoteLink.AccessUrl, GoogleRemoteLink.StartUrl(new GoogleRemoteSettings { Launch = GoogleRemoteLaunch.InApp }));
    }

    [Fact]
    public void StartUrl_NormalizesAStoredLink()
    {
        Assert.Equal(Link, GoogleRemoteLink.StartUrl(new GoogleRemoteSettings { DeviceUrl = " " + Link + "/?x=1 " }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("https://evil.example.test/")]
    [InlineData(Link + " --user-data-dir=C:\\x")]
    [InlineData("--headless")]
    public void StartUrl_StoredTextThatIsNoDeviceLink_OpensTheDeviceList(string stored)
    {
        // A hand-edited file never reaches a browser command line with anything but the two checked forms.
        Assert.Equal(GoogleRemoteLink.AccessUrl, GoogleRemoteLink.StartUrl(new GoogleRemoteSettings { DeviceUrl = stored }));
    }

    [Fact]
    public void StartUrl_NullSettings_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => GoogleRemoteLink.StartUrl(null!));
    }

    [Theory]
    [InlineData("https://remotedesktop.google.com/access", GoogleRemotePage.DeviceList)]
    [InlineData("https://remotedesktop.google.com/access/", GoogleRemotePage.DeviceList)]
    [InlineData("https://remotedesktop.google.com/access?pli=1", GoogleRemotePage.DeviceList)]
    [InlineData("https://REMOTEDESKTOP.google.com:443/access", GoogleRemotePage.DeviceList)]
    [InlineData(Link, GoogleRemotePage.DeviceSession)]
    [InlineData(Link + "/", GoogleRemotePage.DeviceSession)]
    [InlineData(Link + "?code=x#y", GoogleRemotePage.DeviceSession)]
    [InlineData("https://remotedesktop.google.com/", GoogleRemotePage.OtherAllowed)]
    [InlineData("https://remotedesktop.google.com/support", GoogleRemotePage.OtherAllowed)]
    [InlineData("https://remotedesktop.google.com/headless", GoogleRemotePage.OtherAllowed)]
    [InlineData("https://remotedesktop.google.com/access/session/", GoogleRemotePage.OtherAllowed)]
    [InlineData("https://remotedesktop.google.com/access/session/a.b", GoogleRemotePage.OtherAllowed)]
    [InlineData("https://accounts.google.com/", GoogleRemotePage.SignIn)]
    [InlineData("https://accounts.google.com/ServiceLogin?continue=https://remotedesktop.google.com/access", GoogleRemotePage.SignIn)]
    [InlineData("https://accounts.google.com/v3/signin/identifier?flowName=GlifWebSignIn", GoogleRemotePage.SignIn)]
    [InlineData("https://accounts.google.com/v3/signin/challenge/pwd", GoogleRemotePage.SignIn)]
    [InlineData("https://accounts.google.com/signin/rejected?rrk=46", GoogleRemotePage.SignInRejected)]
    [InlineData("https://accounts.google.com/v3/signin/rejected", GoogleRemotePage.SignInRejected)]
    [InlineData("https://accounts.google.com/signin/v2/deniedsigninrejected?flowName=x", GoogleRemotePage.SignInRejected)]
    [InlineData("https://accounts.google.com/Signin/Rejected/", GoogleRemotePage.SignInRejected)]
    [InlineData("https://accounts.google.com/signin/rejectedx", GoogleRemotePage.SignIn)]
    [InlineData("https://www.google.com/", GoogleRemotePage.OtherAllowed)]
    [InlineData("https://myaccount.google.com/security", GoogleRemotePage.OtherAllowed)]
    [InlineData("https://support.google.com/chrome/answer/1649523", GoogleRemotePage.OtherAllowed)]
    [InlineData("https://google.com/", GoogleRemotePage.OtherAllowed)]
    [InlineData("http://remotedesktop.google.com/access", GoogleRemotePage.Outside)]
    [InlineData("http://accounts.google.com/", GoogleRemotePage.Outside)]
    [InlineData("about:blank", GoogleRemotePage.Outside)]
    [InlineData("file:///C:/x.html", GoogleRemotePage.Outside)]
    [InlineData("data:text/html,hi", GoogleRemotePage.Outside)]
    [InlineData("https://evil.example.test/", GoogleRemotePage.Outside)]
    [InlineData("https://login.microsoftonline.com/common/oauth2", GoogleRemotePage.Outside)]
    [InlineData("https://evilgoogle.com/", GoogleRemotePage.Outside)]
    [InlineData("https://google.com.evil.example.test/", GoogleRemotePage.Outside)]
    [InlineData("https://remotedesktop.google.com.evil.example.test/access", GoogleRemotePage.Outside)]
    [InlineData("https://accounts.google.com.evil.example.test/", GoogleRemotePage.Outside)]
    [InlineData("https://remotedesktop.g\u043E\u043Egle.com/access", GoogleRemotePage.Outside)]
    [InlineData("https://user:pw@remotedesktop.google.com/access", GoogleRemotePage.Outside)]
    [InlineData("https://remotedesktop.google.com:8443/access", GoogleRemotePage.Outside)]
    [InlineData("https://192.0.2.1/access", GoogleRemotePage.Outside)]
    public void Classify_KnownPages(string url, GoogleRemotePage expected)
    {
        Assert.Equal(expected, GoogleRemoteLink.Classify(new Uri(url)));
    }

    /// <summary>
    /// GR-S0 S0-1, observed on 2026-12-21 (docs/spikes/GR-S0-results.md §3.1, GR.md §5.2): right after a personal
    /// account's Google sign-in the page passes through accounts.youtube.com to set the sign-in cookie. Exactly that host
    /// is part of the sign-in (case ignored, the default port is the same address). Other YouTube hosts, hosts below it
    /// and every look-alike stay outside: another name, http, another port, a user name, Cyrillic letters.
    /// </summary>
    [Theory]
    [InlineData("https://accounts.youtube.com/accounts/SetSID?ssdc=1&sidt=rv-test-token&pmpo=https%3A%2F%2Faccounts.google.com&continue=https%3A%2F%2Fremotedesktop.google.com%2Faccess", GoogleRemotePage.SignIn)]
    [InlineData("https://accounts.youtube.com/accounts/SetSID", GoogleRemotePage.SignIn)]
    [InlineData("https://accounts.youtube.com/", GoogleRemotePage.SignIn)]
    [InlineData("https://ACCOUNTS.YouTube.COM/accounts/SetSID", GoogleRemotePage.SignIn)]
    [InlineData("https://accounts.youtube.com:443/accounts/SetSID", GoogleRemotePage.SignIn)]
    [InlineData("https://www.youtube.com/", GoogleRemotePage.Outside)]
    [InlineData("https://youtube.com/accounts/SetSID", GoogleRemotePage.Outside)]
    [InlineData("https://consent.youtube.com/m?continue=https://accounts.youtube.com/", GoogleRemotePage.Outside)]
    [InlineData("https://m.youtube.com/", GoogleRemotePage.Outside)]
    [InlineData("https://rv.accounts.youtube.com/accounts/SetSID", GoogleRemotePage.Outside)]
    [InlineData("https://raccounts.youtube.com/accounts/SetSID", GoogleRemotePage.Outside)]
    [InlineData("https://accounts.youtube.com.example.com/accounts/SetSID", GoogleRemotePage.Outside)]
    [InlineData("https://accounts-youtube.com/accounts/SetSID", GoogleRemotePage.Outside)]
    [InlineData("https://accounts.youtube.co/accounts/SetSID", GoogleRemotePage.Outside)]
    [InlineData("https://accounts.youtube.com.evil.example.test/", GoogleRemotePage.Outside)]
    [InlineData("http://accounts.youtube.com/accounts/SetSID", GoogleRemotePage.Outside)]
    [InlineData("https://accounts.youtube.com:8443/accounts/SetSID", GoogleRemotePage.Outside)]
    [InlineData("https://user@accounts.youtube.com/accounts/SetSID", GoogleRemotePage.Outside)]
    [InlineData("https://user:pw@accounts.youtube.com/accounts/SetSID", GoogleRemotePage.Outside)]
    [InlineData("https://accounts.yоutube.com/accounts/SetSID", GoogleRemotePage.Outside)] // Cyrillic о
    [InlineData("https://аccounts.youtube.com/accounts/SetSID", GoogleRemotePage.Outside)] // Cyrillic а
    [InlineData("https://accounts.youtubе.com/accounts/SetSID", GoogleRemotePage.Outside)] // Cyrillic е
    public void Classify_SignInCookieHost_IsSignIn_OnlyThatExactHost(string url, GoogleRemotePage expected)
    {
        Assert.Equal(expected, GoogleRemoteLink.Classify(new Uri(url)));
    }

    [Fact]
    public void Classify_RelativeUri_IsOutside()
    {
        Assert.Equal(GoogleRemotePage.Outside, GoogleRemoteLink.Classify(new Uri("/access", UriKind.Relative)));
    }

    [Fact]
    public void Classify_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => GoogleRemoteLink.Classify(null!));
    }

    [Theory]
    [InlineData(Link, "89abcdef")]
    [InlineData(Prefix + "abcdefgh", "abcdefgh")]
    [InlineData(Prefix + "abc", "abc")]
    [InlineData(Prefix + "a", "a")]
    [InlineData(" <" + Link + "/?code=one-time#x> ", "89abcdef")]
    public void ShortId_IsTheEndOfTheId(string deviceUrl, string expected)
    {
        Assert.Equal(expected, GoogleRemoteLink.ShortId(deviceUrl));
    }

    [Theory]
    [InlineData("")]
    [InlineData(GoogleRemoteLink.AccessUrl)]
    [InlineData("https://evil.example.test/Dummy-Leak-Marker")]
    [InlineData("Dummy-Leak-Marker clipboard text")]
    public void ShortId_NotADeviceLink_ThrowsWithoutTheText(string text)
    {
        var ex = Assert.Throws<ArgumentException>(() => GoogleRemoteLink.ShortId(text));

        Assert.DoesNotContain("Dummy-Leak-Marker", ex.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("evil", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ShortId_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => GoogleRemoteLink.ShortId(null!));
    }

    [Fact]
    public void SettingsToString_ShowsOnlyTheShortId()
    {
        var text = new GoogleRemoteSettings { DeviceUrl = Link, Launch = GoogleRemoteLaunch.InApp }.ToString();
        var listText = new GoogleRemoteSettings().ToString();
        var invalidText = new GoogleRemoteSettings { DeviceUrl = "https://evil.example.test/Dummy-Leak-Marker" }.ToString();
        var nodeText = new ConnectionNode
        {
            Id = Guid.NewGuid(),
            Name = "home",
            Host = string.Empty,
            Protocol = ConnectionProtocol.GoogleRemote,
            GoogleRemote = new GoogleRemoteSettings { DeviceUrl = Link },
        }.ToString();

        Assert.Equal("GoogleRemoteSettings { Device = …89abcdef, Launch = InApp }", text);
        Assert.Equal("GoogleRemoteSettings { Device = device list, Launch = Browser }", listText);
        Assert.DoesNotContain("Dummy-Leak-Marker", invalidText, StringComparison.Ordinal);
        Assert.DoesNotContain(Id, nodeText, StringComparison.Ordinal);
        Assert.DoesNotContain("remotedesktop.google.com", nodeText, StringComparison.Ordinal);
    }

    /// <summary>Printable ASCII as is, every other character as \uXXXX (readable failure messages).</summary>
    private static string Escape(string text) => string.Concat(text.Select(c =>
        c is >= ' ' and <= '~' ? c.ToString() : "\\u" + ((int)c).ToString("X4", CultureInfo.InvariantCulture)));
}
