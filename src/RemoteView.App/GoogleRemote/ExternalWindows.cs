using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Microsoft.Extensions.Logging;
using RemoteView.App.Interop;

namespace RemoteView.App.GoogleRemote;

/// <summary>
/// <see cref="IExternalWindows"/> with Win32 (Interop/NativeMethods). Only windows a session tracks are remembered, with
/// the process they belonged to when tracking began, so a handle that Windows later gives to another window is never
/// activated or closed; any other handle reads as gone (fail-closed, review fix A1). UI thread only.
/// </summary>
internal sealed class ExternalWindows(ILogger<ExternalWindows> logger) : IExternalWindows
{
    /// <summary>Tracked window → the process id it had when tracking began (tracked windows only, review fix n1).</summary>
    private readonly Dictionary<nint, uint> _owners = [];

    public bool Start(string executable, IReadOnlyList<string> arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executable);
        ArgumentNullException.ThrowIfNull(arguments);
        // In its own folder: a browser that starts now must not keep the app's folder busy as its working directory.
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(executable) ?? string.Empty,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            // A browser that is already running takes the window over and this process ends at once (that is fine).
            using var process = Process.Start(start);
            return process is not null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // The message names the executable only, never the arguments (the device link).
            logger.LogWarning(ex, "The browser {Executable} could not be started", Path.GetFileName(executable));
            return false;
        }
    }

    public IReadOnlySet<nint> Snapshot(string executableName) => Windows(executableName).Keys.ToHashSet();

    public IReadOnlyList<nint> FindNew(string executableName, IReadOnlySet<nint> before)
    {
        ArgumentNullException.ThrowIfNull(before);
        return [.. Windows(executableName).Keys.Where(window => !before.Contains(window))];
    }

    public bool Track(string executableName, nint window)
    {
        // Still one of that browser's visible top-level windows: remember the process it belongs to now.
        if (window == 0 || !Windows(executableName).TryGetValue(window, out var processId))
        {
            return false;
        }

        _owners[window] = processId;
        return true;
    }

    public void Forget(nint window) => _owners.Remove(window);

    public bool IsAlive(nint window)
    {
        // Fail-closed: a handle that no session tracks is never alive, so it is never activated or closed.
        if (window != 0 && _owners.TryGetValue(window, out var owner)
            && NativeMethods.IsWindow(window) && NativeMethods.WindowProcessId(window) == owner)
        {
            return true;
        }

        _owners.Remove(window);
        return false;
    }

    public bool Activate(nint window)
    {
        if (!IsAlive(window))
        {
            return false;
        }

        if (NativeMethods.IsIconic(window))
        {
            _ = NativeMethods.ShowWindow(window, NativeMethods.SwRestore);
        }

        // Allowed: the user just pressed a button of this app, so it may hand the foreground on.
        return NativeMethods.SetForegroundWindow(window);
    }

    public void RequestClose(nint window)
    {
        if (IsAlive(window) && !NativeMethods.PostMessage(window, NativeMethods.WmClose, 0, 0))
        {
            logger.LogWarning("The browser window could not be asked to close");
        }

        _owners.Remove(window);
    }

    /// <summary>The visible, unowned, non-tool top-level windows of the processes named like the executable, with their process ids.</summary>
    private static Dictionary<nint, uint> Windows(string executableName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executableName);
        var windows = new Dictionary<nint, uint>();
        var processIds = ProcessIds(Path.GetFileNameWithoutExtension(executableName));
        if (processIds.Count == 0)
        {
            return windows;
        }

        foreach (var window in NativeMethods.TopLevelWindows())
        {
            if (!NativeMethods.IsWindowVisible(window)
                || NativeMethods.GetWindow(window, NativeMethods.GwOwner) != 0
                || ((long)NativeMethods.GetWindowLongPtr(window, NativeMethods.GwlExStyle) & NativeMethods.WsExToolWindow) != 0)
            {
                continue;
            }

            var processId = NativeMethods.WindowProcessId(window);
            if (processIds.Contains(processId))
            {
                windows[window] = processId;
            }
        }

        return windows;
    }

    private static HashSet<uint> ProcessIds(string processName)
    {
        var ids = new HashSet<uint>();
        Process[] processes;
        try
        {
            processes = Process.GetProcessesByName(processName);
        }
        catch (InvalidOperationException)
        {
            return ids;
        }

        foreach (var process in processes)
        {
            using (process)
            {
                ids.Add((uint)process.Id);
            }
        }

        return ids;
    }
}
