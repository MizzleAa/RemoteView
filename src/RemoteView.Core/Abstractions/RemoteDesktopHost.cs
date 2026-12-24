namespace RemoteView.Core.Abstractions;

/// <summary>Whether this PC's Windows edition can accept Remote Desktop connections (VP-04, docs/plans/VPN.md §5.2).</summary>
public enum RemoteDesktopHostEdition
{
    /// <summary>The edition could not be read or is not one of the known families.</summary>
    Unknown,

    /// <summary>Pro, Enterprise, Education, IoT Enterprise or Server: Remote Desktop can be turned on.</summary>
    Supported,

    /// <summary>Home: it can connect to other PCs but cannot accept Remote Desktop connections (Google Remote can).</summary>
    Home,
}

/// <summary>Whether this PC can accept Remote Desktop connections (VP-04).</summary>
/// <param name="WindowsName">
/// For display, such as "Windows 11 Pro" (from build 22000 the registry's "Windows 10" is shown as "Windows 11"). Null when unknown.
/// </param>
/// <param name="Edition">The edition family.</param>
/// <param name="IsEnabled">
/// Remote Desktop accepts connections (<c>fDenyTSConnections</c> = 0; a policy value wins over the setting). Null when unknown.
/// </param>
/// <param name="Port">The listening port of RDP-Tcp (<c>PortNumber</c>, 1–65535). Null when unknown.</param>
public sealed record RemoteDesktopHostStatus(string? WindowsName, RemoteDesktopHostEdition Edition, bool? IsEnabled, int? Port);

/// <summary>
/// Checks whether this PC can accept Remote Desktop connections (Infrastructure's <c>RemoteDesktopHostProbe</c>). Reads the
/// registry only, never changes anything; a few milliseconds, synchronous, any thread, never throws (unreadable is unknown).
/// </summary>
public interface IRemoteDesktopHostProbe
{
    RemoteDesktopHostStatus Probe();
}
