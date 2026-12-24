#if DEBUG
using Microsoft.Extensions.Logging;

namespace RemoteView.App.GoogleRemote;

/// <summary>
/// UI tests only (<see cref="TestSwitches.Browser"/>, Debug builds): browser windows that do not exist. No process is ever
/// started, so a UI test never opens a browser or a Google page. With <paramref name="findsWindow"/> the start "opens" one
/// new window right away (its handle is made up); otherwise no window ever appears. Bringing a window to the front and
/// closing it only log a line that the test counts. The real Win32 side is checked by hand (TESTING QA-40).
/// </summary>
internal sealed class TestExternalWindows(bool findsWindow, ILogger<TestExternalWindows> logger) : IExternalWindows
{
    private readonly HashSet<nint> _open = [];
    private nint _lastHandle = 0x7E57_0000;
    private nint? _starting;

    public bool Start(string executable, IReadOnlyList<string> arguments)
    {
        // Never the arguments: they hold the start address.
        logger.LogInformation("Test browser: started without a process ({Count} argument)", arguments.Count);
        if (findsWindow)
        {
            _lastHandle++;
            _starting = _lastHandle;
        }

        return true;
    }

    public IReadOnlySet<nint> Snapshot(string executableName) => new HashSet<nint>(_open);

    public IReadOnlyList<nint> FindNew(string executableName, IReadOnlySet<nint> before)
    {
        if (_starting is { } window)
        {
            _open.Add(window);
            _starting = null;
        }

        return [.. _open.Where(window => !before.Contains(window))];
    }

    public bool Track(string executableName, nint window) => _open.Contains(window);

    public void Forget(nint window)
    {
    }

    public bool IsAlive(nint window) => _open.Contains(window);

    public bool Activate(nint window)
    {
        logger.LogInformation("Test browser: window brought to the front");
        return _open.Contains(window);
    }

    public void RequestClose(nint window)
    {
        if (_open.Remove(window))
        {
            logger.LogInformation("Test browser: window closed");
        }
    }
}
#endif
