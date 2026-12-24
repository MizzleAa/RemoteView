#if DEBUG
using System.IO;
using RemoteView.Core.Abstractions;

namespace RemoteView.App.Services;

/// <summary>
/// UI tests only (Debug builds): the component check as the test switches describe it, over the real one.
/// <list type="bullet">
/// <item>
/// <see cref="TestSwitches.Browser"/> <c>fake</c> / <c>fake-nowindow</c>: Microsoft Edge is "installed" at a made-up path
/// (never started: the browser windows are simulated too) and is the default browser; Chrome is not found. <c>missing</c>:
/// neither browser is found.
/// </item>
/// <item>
/// <see cref="TestSwitches.Tailscale"/> (M8, docs/plans/VPN.md §5.7): Tailscale is not installed under <c>missing</c>, and
/// installed (version <see cref="TestTailscale.Version"/>) under every other value — the PC's own Tailscale is never read.
/// </item>
/// <item><see cref="TestSwitches.MissingComponents"/>: these components are reported as not installed.</item>
/// </list>
/// </summary>
internal sealed class TestComponentProbe(
    IComponentProbe inner,
    TestBrowserMode? browser,
    IReadOnlySet<RemoteComponent> missing,
    TestTailscaleSetting? tailscale = null) : IComponentProbe
{
    /// <summary>The made-up Edge of the fake browser modes (it is never started).</summary>
    public static readonly string FakeEdgePath = Path.Combine(AppContext.BaseDirectory, "test-browser", "msedge.exe");

    private const string FakeVersion = "100.0.0.0";

    public ComponentStatus Probe(RemoteComponent component)
    {
        if (missing.Contains(component) || (browser == TestBrowserMode.Missing && component is RemoteComponent.Edge or RemoteComponent.Chrome))
        {
            return new ComponentStatus(component, false, null);
        }

        if (browser is TestBrowserMode.Fake or TestBrowserMode.FakeNoWindow && component is RemoteComponent.Edge or RemoteComponent.Chrome)
        {
            return component == RemoteComponent.Edge
                ? new ComponentStatus(component, true, FakeVersion)
                : new ComponentStatus(component, false, null);
        }

        if (tailscale is { } setting && component == RemoteComponent.Tailscale)
        {
            return setting.Mode == TestTailscaleMode.Missing
                ? new ComponentStatus(component, false, null)
                : new ComponentStatus(component, true, TestTailscale.Version);
        }

        return inner.Probe(component);
    }

    public string? FindBrowser(BrowserKind browserKind)
    {
        if (missing.Contains(Component(browserKind)))
        {
            return null;
        }

        return browser switch
        {
            TestBrowserMode.Missing => null,
            TestBrowserMode.Fake or TestBrowserMode.FakeNoWindow => browserKind == BrowserKind.Edge ? FakeEdgePath : null,
            _ => inner.FindBrowser(browserKind),
        };
    }

    public BrowserKind? DefaultBrowser()
    {
        var preferred = browser switch
        {
            TestBrowserMode.Missing => null,
            TestBrowserMode.Fake or TestBrowserMode.FakeNoWindow => BrowserKind.Edge,
            _ => inner.DefaultBrowser(),
        };
        return preferred is { } kind && missing.Contains(Component(kind)) ? null : preferred;
    }

    private static RemoteComponent Component(BrowserKind browserKind) =>
        browserKind == BrowserKind.Edge ? RemoteComponent.Edge : RemoteComponent.Chrome;
}
#endif
