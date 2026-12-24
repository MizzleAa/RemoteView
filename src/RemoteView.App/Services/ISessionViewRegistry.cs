using RemoteView.App.Sessions;

namespace RemoteView.App.Services;

/// <summary>
/// Owns the view of each session (its WindowsFormsHost and status screen). The views are created on demand by the
/// layout host and never recreated while the session lives (docs/ARCHITECTURE.md §6.2).
/// </summary>
public interface ISessionViewRegistry
{
    /// <summary>
    /// Detaches the RDP host control from the session's WindowsFormsHost and disposes the view. Call after the
    /// session's view left the layout and before the session is disposed (the session disposes its host control).
    /// </summary>
    void Release(Guid sessionId);

    /// <summary>
    /// LY-07 "새 창으로 분리": where a detached window for this session opens when no drop point is given — over the pane
    /// the session leaves, a little down and to the right, with that pane's size (physical pixels). Null when the
    /// session is not on screen (the window then picks a default place). Call before the session moves.
    /// </summary>
    ScreenRect? SuggestDetachedBounds(Guid sessionId);
}
