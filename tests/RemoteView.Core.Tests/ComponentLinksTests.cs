using RemoteView.Core.Abstractions;
using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

/// <summary>
/// GR-06 / D9 and VP-01: the App opens only these fixed official https pages (docs/plans/GR.md §5.2 table,
/// docs/plans/VPN.md §5.2).
/// </summary>
public sealed class ComponentLinksTests
{
    [Theory]
    [InlineData(RemoteComponent.Edge, "https://www.microsoft.com/edge")]
    [InlineData(RemoteComponent.Chrome, "https://www.google.com/chrome/")]
    [InlineData(RemoteComponent.WebView2Runtime, "https://developer.microsoft.com/microsoft-edge/webview2/")]
    [InlineData(RemoteComponent.ChromeRemoteDesktopHost, "https://remotedesktop.google.com/access")]
    [InlineData(RemoteComponent.Tailscale, "https://tailscale.com/download")]
    public void DownloadPages_AreOfficialHttpsPages(RemoteComponent component, string expected)
    {
        var page = ComponentLinks.DownloadPage(component);

        Assert.Equal(expected, page.OriginalString);
        Assert.True(page.IsAbsoluteUri);
        Assert.Equal(Uri.UriSchemeHttps, page.Scheme);
        Assert.True(page.IsDefaultPort);
        Assert.Empty(page.UserInfo);
        Assert.Empty(page.Query);
        Assert.Empty(page.Fragment);
        Assert.Contains(page.IdnHost, (string[])["www.microsoft.com", "www.google.com", "developer.microsoft.com", "remotedesktop.google.com", "tailscale.com"]);
    }

    /// <summary>2026-12-21 user decision: where Tailscale is missing, the App offers its official download page.</summary>
    [Fact]
    public void Tailscale_DownloadPage_IsTheOfficialPage()
    {
        var page = ComponentLinks.DownloadPage(RemoteComponent.Tailscale);

        Assert.Equal(new Uri("https://tailscale.com/download"), page);
        Assert.Equal("tailscale.com", page.IdnHost);
        Assert.Equal("/download", page.AbsolutePath);
        Assert.Same(page, ComponentLinks.DownloadPage(RemoteComponent.Tailscale));
    }

    [Fact]
    public void DownloadPages_CoverEveryComponent()
    {
        Assert.All(Enum.GetValues<RemoteComponent>(), component => Assert.NotNull(ComponentLinks.DownloadPage(component)));
    }

    [Fact]
    public void DownloadPage_UnknownComponent_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => ComponentLinks.DownloadPage((RemoteComponent)99));
    }

    /// <summary>VP-04 / docs/plans/VPN.md §5.2: Tailscale's own guide to Remote Desktop, a fixed official https page.</summary>
    [Fact]
    public void TailscaleRdpGuide_IsTheOfficialKb()
    {
        var page = ComponentLinks.TailscaleRdpGuide;

        Assert.Equal("https://tailscale.com/kb/1095/secure-rdp-windows", page.OriginalString);
        Assert.True(page.IsAbsoluteUri);
        Assert.Equal(Uri.UriSchemeHttps, page.Scheme);
        Assert.Equal("tailscale.com", page.IdnHost);
        Assert.True(page.IsDefaultPort);
        Assert.Empty(page.UserInfo);
        Assert.Empty(page.Query);
        Assert.Empty(page.Fragment);
        Assert.Same(page, ComponentLinks.TailscaleRdpGuide);
    }
}
