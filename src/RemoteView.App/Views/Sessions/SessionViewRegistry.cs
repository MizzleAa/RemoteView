using System.Windows;
using System.Windows.Media;
using Microsoft.Extensions.Logging;
using RemoteView.App.Services;
using RemoteView.App.Sessions;

namespace RemoteView.App.Views.Sessions;

/// <summary>
/// One <see cref="SessionView"/> per session, created on first use and kept until the session closes: the layout host
/// and the detached windows move the same view between panes and windows, they never build a second one
/// (docs/ARCHITECTURE.md §6.2). UI thread only.
/// </summary>
public sealed class SessionViewRegistry(ILogger<SessionViewRegistry> logger) : ISessionViewRegistry
{
    private readonly Dictionary<Guid, SessionView> _views = [];

    public SessionView GetOrCreate(SessionViewModel session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!_views.TryGetValue(session.Id, out var view))
        {
            view = new SessionView(session);
            _views.Add(session.Id, view);
            logger.LogDebug("Session view created for {SessionId}", session.Id);
        }

        return view;
    }

    public SessionView? TryGet(Guid sessionId) => _views.GetValueOrDefault(sessionId);

    /// <summary>The session whose remote desktop has the keyboard focus, or null (<see cref="Focused"/>).</summary>
    public Guid? FindFocusedSession() =>
        Focused(_views.Select(entry => (entry.Key, entry.Value.RemoteHasFocus, entry.Value.IsVisible)));

    /// <summary>
    /// The one of <paramref name="views"/> that has the keyboard focus: one on screen first. An RDP window has it or not
    /// (Win32), but an in-app page counts as focused until its browser says otherwise — the page of a hidden tab must not
    /// stand in for the session the user really types into (re-review fix N1, docs/plans/GR.md §9.7). Null when none has it.
    /// </summary>
    internal static Guid? Focused(IEnumerable<(Guid SessionId, bool HasFocus, bool IsOnScreen)> views)
    {
        Guid? hidden = null;
        foreach (var (sessionId, hasFocus, isOnScreen) in views)
        {
            if (hasFocus && isOnScreen)
            {
                return sessionId;
            }

            if (hasFocus)
            {
                hidden ??= sessionId;
            }
        }

        return hidden;
    }

    public void Release(Guid sessionId)
    {
        if (_views.Remove(sessionId, out var view))
        {
            view.Detach();
            logger.LogDebug("Session view released for {SessionId}", sessionId);
        }
    }

    /// <summary>
    /// The pane the session is in, offset down and right by RV.Floating.CascadeOffset, with that pane's size plus the
    /// detached window's title bar and its hairline: the tabs appear just below and right of where they were, and the
    /// remote desktop keeps its size (physical pixels).
    /// </summary>
    public ScreenRect? SuggestDetachedBounds(Guid sessionId)
    {
        if (!_views.TryGetValue(sessionId, out var view) || FindPane(view) is not { ActualWidth: > 0, ActualHeight: > 0 } pane
            || PresentationSource.FromVisual(pane) is null)
        {
            return null;
        }

        var dpi = VisualTreeHelper.GetDpi(pane);
        var offset = (double)Application.Current.FindResource("RV.Floating.CascadeOffset");
        var chrome = FloatingSessionWindow.ChromeHeight;
        var topLeft = pane.PointToScreen(new Point(0, 0)); // Physical pixels.
        return new ScreenRect(
            (int)Math.Round(topLeft.X + (offset * dpi.DpiScaleX)),
            (int)Math.Round(topLeft.Y + ((offset - chrome) * dpi.DpiScaleY)),
            (int)Math.Round(pane.ActualWidth * dpi.DpiScaleX),
            (int)Math.Round((pane.ActualHeight + chrome) * dpi.DpiScaleY));
    }

    private static PaneView? FindPane(DependencyObject view)
    {
        for (var current = VisualTreeHelper.GetParent(view); current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is PaneView pane)
            {
                return pane;
            }
        }

        return null;
    }
}
