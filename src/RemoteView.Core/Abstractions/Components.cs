namespace RemoteView.Core.Abstractions;

/// <summary>
/// A program RemoteView uses: what Google Remote may need (GR-06, D9) and Tailscale for external access (VP-01,
/// docs/plans/VPN.md D3). New values go at the end.
/// </summary>
public enum RemoteComponent
{
    /// <summary>Microsoft Edge: a browser for browser windows (A); its engine also powers WebView2.</summary>
    Edge,

    /// <summary>Google Chrome: a browser for browser windows (A).</summary>
    Chrome,

    /// <summary>The WebView2 runtime: needed only for in-app sessions (B).</summary>
    WebView2Runtime,

    /// <summary>The Chrome Remote Desktop host on this PC (optional: only to reach this PC from elsewhere).</summary>
    ChromeRemoteDesktopHost,

    /// <summary>
    /// Tailscale, the VPN for external access (VP-01): installed when its service is registered. Shown in the settings'
    /// 'External access' section, not in the Google Remote components modal (D3).
    /// </summary>
    Tailscale,
}

/// <summary>A browser that can open Google Remote in a browser window (D16).</summary>
public enum BrowserKind
{
    Edge,
    Chrome,
}

/// <summary>Whether a component is installed, and its version when it is known.</summary>
/// <param name="Component">The component.</param>
/// <param name="IsInstalled">True when it was found.</param>
/// <param name="Version">"major.minor.build.revision" when it is known, otherwise null (always null when not installed).</param>
public sealed record ComponentStatus(RemoteComponent Component, bool IsInstalled, string? Version);

/// <summary>
/// Finds the components on this PC (implemented by Infrastructure's ComponentProbe). Reads only the registry and files:
/// no network, no installer, a few milliseconds. Callable from any thread; it never throws for a missing or unreadable
/// key or file (that is "not installed").
/// </summary>
public interface IComponentProbe
{
    /// <summary>Installed or not, with the version.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="component"/> is not a defined value.</exception>
    ComponentStatus Probe(RemoteComponent component);

    /// <summary>The full path of the browser's executable, or null when it is not installed.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="browser"/> is not a defined value.</exception>
    string? FindBrowser(BrowserKind browser);

    /// <summary>The default https handler when it is Edge or Chrome, otherwise (another browser, or unknown) null.</summary>
    BrowserKind? DefaultBrowser();
}
