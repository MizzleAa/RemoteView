using RemoteView.Core.Sessions;

namespace RemoteView.Rdp.Tests;

/// <summary>
/// The host panel carries no UI text (review fix R7): the App names it from its localized strings through
/// <see cref="IRdpSessionView.HostControl"/>, which must not recreate the handle (that would drop a connection).
/// </summary>
public sealed class RdpHostPanelTests
{
    [Fact]
    public void HostControl_HasNoBuiltInName_AndTheAppCanNameItWithoutRecreatingTheHandle() => StaThread.Run(() =>
    {
        var logs = new CapturingLoggerFactory();
        var factory = new RdpSessionFactory(new FakeCredentialProtector(), logs);
        using IRdpSession session = factory.Create(TestConnections.Default());
        var host = ((IRdpSessionView)session).HostControl;
        Assert.Null(host.AccessibleName);
        var handle = host.Handle;

        host.AccessibleName = "원격 화면: web-01";
        host.AccessibleDescription = TestConnections.SmokeHost;

        Assert.Equal(handle, host.Handle);
        Assert.Equal("원격 화면: web-01", host.AccessibleName);
        Assert.Equal(1, logs.Count("Rdp host handle created"));
        Assert.Equal(0, logs.Count("Rdp host handle destroyed"));
    });
}
