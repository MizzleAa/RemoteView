namespace RemoteView.Core.Model;

/// <summary>App theme. (Name it with an alias in WPF code: System.Windows.ThemeMode also exists.)</summary>
public enum ThemeMode
{
    System = 0,
    Light = 1,
    Dark = 2,
}

/// <summary>App settings (<c>settings.json</c>).</summary>
public sealed class AppSettings
{
    public const int MaxRecentConnections = 10;

    public ThemeMode Theme { get; set; } = ThemeMode.System;

    /// <summary>Most recent first, at most <see cref="MaxRecentConnections"/>, no duplicates.</summary>
    public List<Guid> RecentConnectionIds { get; set; } = [];

    /// <summary>
    /// An older build's way new Google Remote connections and quick connections opened (GR-07, D4). Stored only: the app
    /// never reads it since 2026-12-21 ("항상 앱 안", docs/plans/GR.md §9 — every connection opens in the app) and keeps
    /// it for that build (<see cref="Clone"/> copies it). Default: a browser window.
    /// </summary>
    public GoogleRemoteLaunch GoogleRemoteDefaultLaunch { get; set; } = GoogleRemoteLaunch.Browser;

    /// <summary>
    /// An older build's browser for Google Remote browser windows (GR-07, D16). Stored only: the app never reads it since
    /// 2026-12-21 (the emergency browser window always picks automatically) and keeps it for that build. Default: automatic.
    /// </summary>
    public BrowserPreference GoogleRemoteBrowser { get; set; } = BrowserPreference.Auto;

    /// <summary>
    /// A copy with every setting (the recent list is a new list). Use it for snapshots that are written in the
    /// background, so a setting added later is never dropped by a hand-written copy.
    /// </summary>
    public AppSettings Clone() => new()
    {
        Theme = Theme,
        RecentConnectionIds = [.. RecentConnectionIds],
        GoogleRemoteDefaultLaunch = GoogleRemoteDefaultLaunch,
        GoogleRemoteBrowser = GoogleRemoteBrowser,
    };

    /// <summary>Moves (or inserts) <paramref name="connectionId"/> to the front and trims the list.</summary>
    public void AddRecentConnection(Guid connectionId)
    {
        if (connectionId == Guid.Empty)
        {
            throw new ArgumentException("Connection id must not be empty.", nameof(connectionId));
        }

        RecentConnectionIds.Remove(connectionId);
        RecentConnectionIds.Insert(0, connectionId);
        TrimRecentConnections();
    }

    /// <summary>Removes <paramref name="connectionId"/> (for example after the connection was deleted).</summary>
    public bool RemoveRecentConnection(Guid connectionId) => RecentConnectionIds.Remove(connectionId);

    /// <summary>
    /// Removes empty ids and duplicates (keeping the first) and keeps at most <see cref="MaxRecentConnections"/>.
    /// The list instance is kept (edited in place).
    /// </summary>
    public void TrimRecentConnections()
    {
        var seen = new HashSet<Guid>();
        RecentConnectionIds.RemoveAll(id => id == Guid.Empty || !seen.Add(id));
        if (RecentConnectionIds.Count > MaxRecentConnections)
        {
            RecentConnectionIds.RemoveRange(MaxRecentConnections, RecentConnectionIds.Count - MaxRecentConnections);
        }
    }
}
