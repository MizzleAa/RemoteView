#if DEBUG
using RemoteView.Core.Abstractions;

namespace RemoteView.App.Services;

/// <summary>
/// UI tests only (Debug builds, <see cref="TestSwitches.RdpHost"/>, docs/plans/VPN.md §5.7): whether this PC accepts
/// Remote Desktop connections, as the test says — so the settings' '외부 접속' snapshots never depend on the PC they run
/// on. The registry is never read.
/// </summary>
internal sealed class TestRemoteDesktopHostProbe(TestRdpHostMode mode) : IRemoteDesktopHostProbe
{
    /// <summary>The port every test value that has one uses.</summary>
    public const int Port = 3389;

    public RemoteDesktopHostStatus Probe() => mode switch
    {
        TestRdpHostMode.On => new("Windows 11 Pro", RemoteDesktopHostEdition.Supported, true, Port),
        TestRdpHostMode.Off => new("Windows 11 Pro", RemoteDesktopHostEdition.Supported, false, Port),
        TestRdpHostMode.Home => new("Windows 11 Home", RemoteDesktopHostEdition.Home, false, Port),
        _ => new(null, RemoteDesktopHostEdition.Unknown, null, null),
    };
}
#endif
