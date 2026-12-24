using RemoteView.Core.Services;

namespace RemoteView.Core.Model;

/// <summary>
/// The settings of a Google Remote connection (GR-01). Immutable. A Google Remote connection has no RDP settings and
/// inherits none from its folders.
/// </summary>
public sealed record GoogleRemoteSettings
{
    /// <summary>
    /// The device session link, normalized by <see cref="GoogleRemoteLink.TryNormalizeDeviceUrl"/>
    /// (<c>https://remotedesktop.google.com/access/session/&lt;id&gt;</c>). Null opens the device list.
    /// </summary>
    public string? DeviceUrl { get; init; }

    /// <summary>
    /// The way the connection was stored to open. A stored value the app never reads: since 2026-12-21 ("항상 앱 안",
    /// docs/plans/GR.md §9) every Google Remote connection opens in the app. It is kept as it is, so an older build reads
    /// the file it wrote; a connection the app saves stores <see cref="GoogleRemoteLaunch.InApp"/>.
    /// </summary>
    public GoogleRemoteLaunch Launch { get; init; } = GoogleRemoteLaunch.Browser;

    /// <summary>
    /// Safe for logs and debugger displays: the device link shows only the last characters of its id
    /// (<see cref="GoogleRemoteLink.ShortId"/>), never the whole link (GR-08, D10).
    /// </summary>
    public override string ToString() =>
        $"GoogleRemoteSettings {{ Device = {GoogleRemoteLink.DescribeForLog(DeviceUrl)}, Launch = {Launch} }}";
}
