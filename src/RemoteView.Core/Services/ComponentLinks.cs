using RemoteView.Core.Abstractions;

namespace RemoteView.Core.Services;

/// <summary>
/// The official https pages that explain how to get each component (GR-06 D9, VP-01) and the official Tailscale guide to
/// Remote Desktop (VP-04). The App opens only these addresses in the default browser; it never downloads or runs an
/// installer itself.
/// </summary>
public static class ComponentLinks
{
    private static readonly Uri EdgePage = new("https://www.microsoft.com/edge");
    private static readonly Uri ChromePage = new("https://www.google.com/chrome/");
    private static readonly Uri WebView2Page = new("https://developer.microsoft.com/microsoft-edge/webview2/");

    // The host installer (MSI) is offered under "Set up remote access" of the web client.
    private static readonly Uri ChromeRemoteDesktopHostPage = new(GoogleRemoteLink.AccessUrl);

    // Tailscale's official download page (2026-12-21 user decision: offer it wherever Tailscale is missing).
    private static readonly Uri TailscalePage = new("https://tailscale.com/download");

    /// <summary>
    /// Tailscale's "Access remote desktops using Windows RDP" (docs/plans/VPN.md §5.2): no router ports, and the firewall
    /// rule that matters.
    /// </summary>
    public static Uri TailscaleRdpGuide { get; } = new("https://tailscale.com/kb/1095/secure-rdp-windows");

    /// <summary>The download or setup page of <paramref name="component"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="component"/> is not a defined value.</exception>
    public static Uri DownloadPage(RemoteComponent component) => component switch
    {
        RemoteComponent.Edge => EdgePage,
        RemoteComponent.Chrome => ChromePage,
        RemoteComponent.WebView2Runtime => WebView2Page,
        RemoteComponent.ChromeRemoteDesktopHost => ChromeRemoteDesktopHostPage,
        RemoteComponent.Tailscale => TailscalePage,
        _ => throw new ArgumentOutOfRangeException(nameof(component), component, "Unknown component."),
    };
}
