using RemoteView.Core.Abstractions;

namespace RemoteView.App.Services;

/// <summary>
/// The browser the emergency Google Remote browser window (A, "브라우저로 열기") opens with (D16): <see cref="Browser"/> and
/// its executable (<see cref="Path"/>); both null when neither Edge nor Chrome was found.
/// </summary>
/// <param name="Browser">The browser that is used, or null when no usable browser was found.</param>
/// <param name="Path">The full path of its executable, or null when no usable browser was found.</param>
public readonly record struct BrowserSelection(BrowserKind? Browser, string? Path)
{
    public bool IsFound => Path is not null;

    /// <summary>
    /// D16, the automatic rule — the only one since the user decision of 2026-12-21 (docs/plans/GR.md §9: there is no
    /// browser setting any more): the default https handler when it is Edge or Chrome (and installed), otherwise Chrome,
    /// then Edge. Reads only the registry and files.
    /// </summary>
    public static BrowserSelection Choose(IComponentProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        if (probe.DefaultBrowser() is { } preferred && probe.FindBrowser(preferred) is { } defaultPath)
        {
            return new(preferred, defaultPath);
        }

        foreach (var browser in (ReadOnlySpan<BrowserKind>)[BrowserKind.Chrome, BrowserKind.Edge])
        {
            if (probe.FindBrowser(browser) is { } path)
            {
                return new(browser, path);
            }
        }

        return new(null, null);
    }
}
