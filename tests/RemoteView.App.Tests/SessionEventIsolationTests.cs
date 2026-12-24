using RemoteView.App.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// A failing SessionsChanged/LayoutChanged subscriber must not cut the cleanup order short
/// (layout → view → Dispose): the RDP control would stay alive after its tab is gone.
/// </summary>
public sealed class SessionEventIsolationTests
{
    [Fact]
    public async Task CloseAsync_SessionsChangedSubscriberThrows_StillDisposesTheSession()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        var session = app.Sessions.Sessions[0];
        app.Sessions.SessionsChanged += (_, _) => throw new InvalidOperationException("subscriber failure");

        await app.Sessions.CloseAsync(session);

        Assert.True(app.Rdp(session).IsDisposed);
        Assert.Empty(app.Sessions.Sessions);
    }

    [Fact]
    public async Task CloseAsync_LayoutChangedSubscriberThrows_StillDisposesTheSession()
    {
        var app = new TestApp();
        app.Sessions.Open(app.Quick("a.invalid"));
        app.Sessions.Open(app.Quick("b.invalid"));
        var first = app.Sessions.Sessions[0];
        app.Sessions.LayoutChanged += (_, _) => throw new InvalidOperationException("subscriber failure");

        await app.Sessions.CloseAsync(first);

        Assert.True(app.Rdp(first).IsDisposed);
        Assert.False(app.Rdp(app.Sessions.Sessions[0]).IsDisposed);
        Assert.Single(app.Sessions.Sessions);
    }

    [Fact]
    public void Open_SubscriberThrows_TheOtherSubscribersStillRun()
    {
        var app = new TestApp();
        var calls = 0;
        app.Sessions.SessionsChanged += (_, _) => throw new InvalidOperationException("subscriber failure");
        app.Sessions.SessionsChanged += (_, _) => calls++;

        app.Sessions.Open(app.Quick("a.invalid"));

        Assert.True(calls > 0);
        Assert.Single(app.Sessions.Sessions);
    }
}
