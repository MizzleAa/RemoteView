using RemoteView.Infrastructure.Tailscale;

namespace RemoteView.Infrastructure.Tests;

/// <summary>docs/plans/VPN.md §5.3: reading a service's state from the service control manager, read-only.</summary>
public sealed class WindowsServiceStatusTests
{
    [Fact]
    public void CurrentState_MapsToRunState()
    {
        // SERVICE_STATUS.dwCurrentState values (winsvc.h).
        (uint State, ServiceRunState Expected)[] cases =
        [
            (1, ServiceRunState.NotRunning), // SERVICE_STOPPED
            (2, ServiceRunState.Running), // SERVICE_START_PENDING
            (3, ServiceRunState.NotRunning), // SERVICE_STOP_PENDING
            (4, ServiceRunState.Running), // SERVICE_RUNNING
            (5, ServiceRunState.Running), // SERVICE_CONTINUE_PENDING
            (6, ServiceRunState.NotRunning), // SERVICE_PAUSE_PENDING
            (7, ServiceRunState.NotRunning), // SERVICE_PAUSED
            (0, ServiceRunState.Unknown),
            (8, ServiceRunState.Unknown),
            (uint.MaxValue, ServiceRunState.Unknown),
        ];

        Assert.All(cases, item => Assert.Equal(item.Expected, WindowsServiceStatus.FromCurrentState(item.State)));
    }

    [Fact]
    public void RunningAndUnknownServices()
    {
        // Read-only queries (SC_MANAGER_CONNECT, SERVICE_QUERY_STATUS) of this PC's service control manager: the RPC
        // service always runs, and a made-up name does not exist. No service is started, stopped or changed.
        var services = new WindowsServiceStatus();

        Assert.Equal(ServiceRunState.Running, services.GetState("RpcSs"));
        Assert.Equal(ServiceRunState.Unknown, services.GetState("RemoteView.Tests." + Guid.NewGuid().ToString("N")));
    }

    [Fact]
    public void EmptyName_Throws()
    {
        Assert.Throws<ArgumentException>(() => new WindowsServiceStatus().GetState(" "));
    }
}
