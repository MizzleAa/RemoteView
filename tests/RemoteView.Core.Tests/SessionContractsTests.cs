using System.Reflection;
using RemoteView.Core.Model;
using RemoteView.Core.Sessions;

namespace RemoteView.Core.Tests;

/// <summary>
/// D12 / docs/plans/GR.md §5.3: the common session contract and its two kinds. The RDP contract keeps every member it
/// had (only the shared ones moved to <see cref="IRemoteSession"/>), so the Rdp project compiles unchanged.
/// </summary>
public sealed class SessionContractsTests
{
    [Fact]
    public void RemoteSession_HasTheSharedMembers()
    {
        Assert.Equal(
            ["CloseAsync", "Connect", "ConnectedAt", "ConnectionId", "Disconnect", "DisplayName", "FocusReleased", "FocusSession", "Id", "Reconnect", "State", "StateChanged", "UpdateDisplay"],
            DeclaredMemberNames(typeof(IRemoteSession)));
        Assert.Contains(typeof(IDisposable), typeof(IRemoteSession).GetInterfaces());
    }

    [Fact]
    public void RdpSession_IsARemoteSession_WithOnlyTheRdpMembers()
    {
        Assert.Contains(typeof(IRemoteSession), typeof(IRdpSession).GetInterfaces());
        Assert.Equal(
            ["FullScreenChanged", "Host", "IsFullScreen", "LastDisconnect", "MinimizeRequested", "RemoteSize", "RemoteSizeChanged", "SendCtrlAltDel", "SetFullScreen"],
            DeclaredMemberNames(typeof(IRdpSession)));
    }

    [Fact]
    public void GoogleRemoteSession_IsARemoteSession()
    {
        Assert.Contains(typeof(IRemoteSession), typeof(IGoogleRemoteSession).GetInterfaces());
        Assert.DoesNotContain(typeof(IRdpSession), typeof(IGoogleRemoteSession).GetInterfaces());
        Assert.Equal(
            ["BringToFront", "CanBringToFront", "DeviceUrl", "Launch", "Problem"],
            DeclaredMemberNames(typeof(IGoogleRemoteSession)));
        Assert.Equal(typeof(GoogleRemoteLaunch), typeof(IGoogleRemoteSession).GetProperty(nameof(IGoogleRemoteSession.Launch))!.PropertyType);
        Assert.Equal(typeof(IGoogleRemoteSession), typeof(IGoogleRemoteSessionFactory).GetMethod(nameof(IGoogleRemoteSessionFactory.Create))!.ReturnType);
    }

    [Fact]
    public void GoogleRemoteProblem_Values()
    {
        Assert.Equal(
            ["None", "BrowserMissing", "LaunchFailed", "WindowClosed", "WebViewRuntimeMissing", "WebViewFailed", "NavigationFailed", "SignInBlocked", "UnsupportedPage"],
            Enum.GetNames<GoogleRemoteProblem>());
        Assert.Equal(0, (int)GoogleRemoteProblem.None);
    }

    /// <summary>Properties, methods and events declared on the interface itself (accessors folded into their member), sorted.</summary>
    private static string[] DeclaredMemberNames(Type type) =>
        [.. type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(member => member is not MethodInfo { IsSpecialName: true })
            .Select(member => member.Name)
            .Distinct()
            .Order(StringComparer.Ordinal)];
}
