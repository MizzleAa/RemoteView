using RemoteView.Core.Sessions;

namespace RemoteView.Rdp.Tests;

public sealed class DisconnectClassifierTests
{
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(0, false)]
    [InlineData(4, false)]
    [InlineData(260, false)]
    [InlineData(2055, false)]
    public void IsNormal_OnlyReasonsOneToThree(int reason, bool normal) =>
        Assert.Equal(normal, DisconnectClassifier.IsNormal(reason));

    [Theory]
    [InlineData(1, 0, DisconnectKind.LocalUser)]
    [InlineData(1, 1, DisconnectKind.LocalUser)]
    [InlineData(2, 0, DisconnectKind.RemoteUser)]
    [InlineData(2, 12, DisconnectKind.RemoteUser)]
    [InlineData(3, 0, DisconnectKind.Server)]
    [InlineData(3, 3, DisconnectKind.Server)]
    [InlineData(3, 11, DisconnectKind.RemoteUser)]
    [InlineData(3, 12, DisconnectKind.RemoteUser)]
    public void Classify_NormalEndings(int reason, int extended, DisconnectKind kind) =>
        Assert.Equal(kind, DisconnectClassifier.Classify(reason, extended));

    [Theory]
    [InlineData(260)] // DNS name lookup failure (rv-smoke.invalid on this PC, 2026-12-18)
    [InlineData(264)] // connection timed out
    [InlineData(516)] // socket connect failed
    [InlineData(520)] // host not found
    [InlineData(772)] // send failed
    [InlineData(776)] // invalid IP address
    [InlineData(1028)] // recv failed
    [InlineData(1288)] // DNS lookup failed
    [InlineData(1540)] // gethostbyname failed
    [InlineData(1796)] // time-out occurred
    [InlineData(2052)] // bad IP address
    [InlineData(2308)] // socket closed
    public void Classify_NetworkReasons_AreNetwork(int reason) =>
        Assert.Equal(DisconnectKind.Network, DisconnectClassifier.Classify(reason, 0));

    [Theory]
    [InlineData(2055)] // logon failure
    [InlineData(2567)] // no such user
    [InlineData(2823)] // account disabled
    [InlineData(3335)] // account locked out
    [InlineData(3847)] // password expired
    [InlineData(4615)] // password must change
    [InlineData(6151)] // no authenticating authority
    [InlineData(6919)] // certificate expired
    [InlineData(8455)] // fresh credentials required
    [InlineData(0x2307)] // undocumented SSL_ERR_* code (low byte 0x07)
    public void Classify_SslErrorReasons_AreAuthentication(int reason) =>
        Assert.Equal(DisconnectKind.Authentication, DisconnectClassifier.Classify(reason, 0));

    [Theory]
    [InlineData(0, 768, DisconnectKind.Authentication)] // invalid credentials
    [InlineData(0, 9, DisconnectKind.Authentication)] // no remote logon right
    [InlineData(0, 10, DisconnectKind.Authentication)] // fresh credentials required
    [InlineData(0, 3, DisconnectKind.Server)] // idle time-out
    [InlineData(0, 5, DisconnectKind.Server)] // replaced by another connection
    [InlineData(0, 7, DisconnectKind.Server)] // server denied the connection
    [InlineData(0, 25, DisconnectKind.Server)] // shutdown
    [InlineData(0, 258, DisconnectKind.Server)] // no license
    [InlineData(0, 12, DisconnectKind.RemoteUser)] // logged off
    [InlineData(260, 7, DisconnectKind.Server)] // the extended reason wins
    public void Classify_ExtendedReason_TakesPrecedence(int reason, int extended, DisconnectKind kind) =>
        Assert.Equal(kind, DisconnectClassifier.Classify(reason, extended));

    [Theory]
    [InlineData(2056, DisconnectKind.Server)] // licensing failed
    [InlineData(2312, DisconnectKind.Server)] // licensing time-out
    [InlineData(0, DisconnectKind.Unknown)] // no information
    [InlineData(7, DisconnectKind.Unknown)] // low byte 0x07 alone is not an SSL error
    [InlineData(1032, DisconnectKind.Unknown)] // internal error
    [InlineData(3080, DisconnectKind.Unknown)] // decompression error
    public void Classify_OtherReasons(int reason, DisconnectKind kind) =>
        Assert.Equal(kind, DisconnectClassifier.Classify(reason, 0));

    [Fact]
    public void Classify_ProtocolErrorRange_UsesTheReason() =>
        Assert.Equal(DisconnectKind.Unknown, DisconnectClassifier.Classify(0, 4100));

    [Fact]
    public void Create_Error_KeepsWindowsDescription()
    {
        var info = DisconnectClassifier.Create(260, 0, "  원격 컴퓨터를 찾을 수 없습니다.\r\n", "내부 오류가 발생했습니다.");

        Assert.Equal(new DisconnectInfo(260, 0, DisconnectKind.Network, "원격 컴퓨터를 찾을 수 없습니다."), info);
    }

    [Fact]
    public void Create_NormalEndingWithGenericText_DropsTheMisleadingText()
    {
        var info = DisconnectClassifier.Create(1, 0, "내부 오류가 발생했습니다.", "내부 오류가 발생했습니다.");

        Assert.Equal(DisconnectKind.LocalUser, info.Kind);
        Assert.Equal(string.Empty, info.Description);
    }

    [Fact]
    public void Create_NormalEndingWithSpecificText_KeepsIt()
    {
        var info = DisconnectClassifier.Create(3, 3, "원격 컴퓨터에서 수행된 작업이 없어서 세션이 종료되었습니다.", "내부 오류가 발생했습니다.");

        Assert.Equal(DisconnectKind.Server, info.Kind);
        Assert.Equal("원격 컴퓨터에서 수행된 작업이 없어서 세션이 종료되었습니다.", info.Description);
    }

    [Fact]
    public void Create_ErrorWithGenericText_KeepsIt()
    {
        // 8455 has no specific Windows text; the generic one is still better than nothing for an error.
        var info = DisconnectClassifier.Create(8455, 0, "내부 오류가 발생했습니다.", null);

        Assert.Equal("내부 오류가 발생했습니다.", info.Description);
    }

    [Fact]
    public void Create_NoDescription_IsEmpty()
    {
        // 2055 (logon failure) returns an empty string from GetErrorDescription on 10.0.26100.
        var info = DisconnectClassifier.Create(2055, 0, null, null);

        Assert.Equal(DisconnectKind.Authentication, info.Kind);
        Assert.Equal(string.Empty, info.Description);
    }

    [Fact]
    public void FromFatalError_CarriesTheErrorCode() =>
        Assert.Equal(new DisconnectInfo(3, 0, DisconnectKind.Fatal, string.Empty), DisconnectClassifier.FromFatalError(3));
}
