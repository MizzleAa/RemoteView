using System.Runtime.InteropServices;
using RemoteView.App.Sessions;

namespace RemoteView.App.Interop;

/// <summary>
/// The few Win32 calls the shell needs (scrim placement over a window, modal centering, clicks into sessions, where a
/// detached window opens and whether a tab was dropped outside the app), the browser windows of Google Remote
/// (GoogleRemote/ExternalWindows: list, bring to the front, ask to close) and the cloaked start window of the in-app
/// browsers (GoogleRemote/WebViewStartWindow).
/// </summary>
internal static partial class NativeMethods
{
    public const int WmClose = 0x0010;
    public const int WmParentNotify = 0x0210;
    public const int WmLButtonDown = 0x0201;
    public const int WmRButtonDown = 0x0204;
    public const int WmMButtonDown = 0x0207;
    public const int WmXButtonDown = 0x020B;
    public const int WmPointerDown = 0x0246;

    public const int GwlExStyle = -20;
    public const long WsExToolWindow = 0x00000080;
    public const long WsExNoActivate = 0x08000000;

    public const uint SwpNoSize = 0x0001;
    public const uint SwpNoMove = 0x0002;
    public const uint SwpNoZOrder = 0x0004;
    public const uint SwpNoActivate = 0x0010;
    public const uint SwpNoOwnerZOrder = 0x0200;

    /// <summary>GetWindow: the owner window.</summary>
    public const uint GwOwner = 4;

    /// <summary>ShowWindow: restore a minimized window.</summary>
    public const int SwRestore = 9;

    private const int DwmwaExtendedFrameBounds = 9;
    private const int DwmwaCloak = 13;
    private const uint MonitorDefaultToNearest = 2;
    private const uint GaRoot = 2;

    /// <summary>The visible bounds of a window in physical pixels (without the invisible resize borders).</summary>
    public static bool TryGetVisibleBounds(IntPtr hwnd, out Rect bounds)
    {
        if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out bounds, Marshal.SizeOf<Rect>()) == 0)
        {
            return true;
        }

        return GetWindowRect(hwnd, out bounds);
    }

    /// <summary>The window rectangle in physical pixels (what SetWindowPos positions).</summary>
    public static bool TryGetWindowRect(IntPtr hwnd, out Rect rect) => GetWindowRect(hwnd, out rect);

    /// <summary>
    /// Cloaks a top-level window of this process (DWMWA_CLOAK): DWM never draws it and it is in no task switcher, even
    /// while it is shown. True when DWM took it.
    /// </summary>
    public static bool Cloak(IntPtr hwnd)
    {
        var cloak = 1;
        return DwmSetWindowAttribute(hwnd, DwmwaCloak, ref cloak, sizeof(int)) == 0;
    }

    /// <summary>The cursor position in physical pixels.</summary>
    public static bool TryGetCursor(out CursorPoint cursor) => GetCursorPos(out cursor);

    /// <summary>
    /// LY-07: whether a window of this process is under the screen point (physical pixels) — the top-level window that
    /// would receive a click there, so a window of another app covering ours counts as outside.
    /// </summary>
    public static bool IsOwnWindowAt(CursorPoint point)
    {
        var hwnd = WindowFromPoint(point);
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var root = GetAncestor(hwnd, GaRoot);
        _ = GetWindowThreadProcessId(root == IntPtr.Zero ? hwnd : root, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    /// <summary>
    /// Moves <paramref name="rect"/> (physical pixels) into the work area of the monitor it is (mostly) on, shrinking it
    /// when it is larger than that area: a detached window never opens under the taskbar or off screen.
    /// </summary>
    public static ScreenRect FitToWorkArea(ScreenRect rect)
    {
        var bounds = new Rect { Left = rect.Left, Top = rect.Top, Right = rect.Left + rect.Width, Bottom = rect.Top + rect.Height };
        return FitToMonitor(rect, MonitorFromRect(ref bounds, MonitorDefaultToNearest));
    }

    /// <summary>
    /// Like <see cref="FitToWorkArea(ScreenRect)"/>, but into the work area of the monitor under <paramref name="point"/>:
    /// a tab dropped near a monitor's edge opens on that monitor (moved in so it fits, over the drop point), not on the
    /// neighboring monitor that a window of its size would mostly cover.
    /// </summary>
    public static ScreenRect FitToWorkArea(ScreenRect rect, CursorPoint point) =>
        FitToMonitor(rect, MonitorFromPoint(point, MonitorDefaultToNearest));

    /// <summary>The monitor's work area from Win32; the fitting itself is <see cref="ScreenRect.FitInto"/> (unit tested).</summary>
    private static ScreenRect FitToMonitor(ScreenRect rect, IntPtr monitor)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            return rect;
        }

        var work = info.Work;
        return rect.FitInto(new ScreenRect(work.Left, work.Top, work.Width, work.Height));
    }

    /// <summary>Every top-level window of the desktop, in z-order (EnumWindows).</summary>
    public static unsafe List<IntPtr> TopLevelWindows()
    {
        var windows = new List<IntPtr>();
        var handle = GCHandle.Alloc(windows);
        try
        {
            _ = EnumWindows(&CollectWindow, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return windows;
    }

    /// <summary>The id of the process that owns <paramref name="hwnd"/> (0 when it is gone).</summary>
    public static uint WindowProcessId(IntPtr hwnd)
    {
        _ = GetWindowThreadProcessId(hwnd, out var processId);
        return processId;
    }

    /// <summary>EnumWindows callback: adds each window to the list behind <paramref name="state"/>; 1 = go on.</summary>
    [UnmanagedCallersOnly]
    private static int CollectWindow(IntPtr hwnd, IntPtr state)
    {
        if (GCHandle.FromIntPtr(state).Target is List<IntPtr> windows)
        {
            windows.Add(hwnd);
        }

        return 1;
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool EnumWindows(delegate* unmanaged<IntPtr, IntPtr, int> callback, IntPtr state);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindowVisible(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial IntPtr GetWindow(IntPtr hwnd, uint command);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool ShowWindow(IntPtr hwnd, int command);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetForegroundWindow(IntPtr hwnd);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsIconic(IntPtr hwnd);

    /// <summary>The window that owns the clipboard (it put the data there), or 0. Does not open the clipboard.</summary>
    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial IntPtr GetClipboardOwner();

    [LibraryImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect value, int size);

    [LibraryImport("dwmapi.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [LibraryImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetCursorPos(out CursorPoint point);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr WindowFromPoint(CursorPoint point);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr MonitorFromRect(ref Rect rect, uint flags);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial IntPtr MonitorFromPoint(CursorPoint point, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    public struct CursorPoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public readonly int Width => Right - Left;

        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }
}
