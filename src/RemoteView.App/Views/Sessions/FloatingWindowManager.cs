using Microsoft.Extensions.Logging;
using RemoteView.App.Sessions;

namespace RemoteView.App.Views.Sessions;

/// <summary>
/// The detached windows (LY-07, ARCHITECTURE §6.2): follows <see cref="SessionWorkspace.LayoutChanged"/> like the layout
/// host does for the main window — one <see cref="FloatingSessionWindow"/> per detached window of the layout, whose
/// <see cref="PaneView"/> takes its session views (from wherever they are: views are reparented, never recreated), and a
/// window the layout no longer has is cleared before it closes. UI thread only.
/// </summary>
public sealed class FloatingWindowManager
{
    private readonly SessionWorkspace _workspace;
    private readonly SessionViewRegistry _views;
    private readonly ILogger<FloatingWindowManager> _logger;
    private readonly Dictionary<Guid, FloatingSessionWindow> _windows = [];

    public FloatingWindowManager(SessionWorkspace workspace, SessionViewRegistry views, ILogger<FloatingWindowManager> logger)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(views);
        ArgumentNullException.ThrowIfNull(logger);
        _workspace = workspace;
        _views = views;
        _logger = logger;
        workspace.LayoutChanged += (_, _) => Sync();
    }

    /// <summary>The open detached windows.</summary>
    public IReadOnlyCollection<FloatingSessionWindow> Windows => _windows.Values;

    /// <summary>
    /// App exit, after every session was closed (their windows left the layout already): closes whatever detached window
    /// is still open, its session views taken out first.
    /// </summary>
    public void CloseAll()
    {
        foreach (var window in _windows.Values.ToList())
        {
            window.RemoveFromLayout();
        }

        _windows.Clear();
    }

    private void Sync()
    {
        foreach (var viewModel in _workspace.FloatingWindows)
        {
            if (_windows.TryGetValue(viewModel.Id, out var window))
            {
                window.Pane.SyncSessions();
                continue;
            }

            // The pane takes its session views before the window is shown: they are reparented into it as it appears.
            window = new FloatingSessionWindow(viewModel, new PaneView(viewModel.Pane, _views));
            _windows.Add(viewModel.Id, window);
            window.Pane.SyncSessions();
            window.Show();
            _logger.LogInformation("Detached window {WindowId} opened", viewModel.Id);
        }

        foreach (var id in _windows.Keys.Except(_workspace.FloatingWindows.Select(window => window.Id)).ToList())
        {
            var window = _windows[id];
            _windows.Remove(id);
            window.RemoveFromLayout();
            _logger.LogInformation("Detached window {WindowId} closed", id);
        }
    }
}
