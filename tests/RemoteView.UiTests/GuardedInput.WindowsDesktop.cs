using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using FlaUI.Core.WindowsAPI;

namespace RemoteView.UiTests;

internal sealed partial class GuardedInput
{
    /// <summary>
    /// The real desktop. Private on purpose: no test reaches SendInput, the foreground window or the screen's pixels except
    /// through the guard.
    /// </summary>
    private sealed class WindowsDesktop : IDesktop
    {
        private const uint InputMouse = 0;
        private const uint InputKeyboard = 1;
        private const uint KeyExtended = 0x0001;
        private const uint KeyIsUp = 0x0002;
        private const uint MouseMove = 0x0001;
        private const uint MouseLeftDown = 0x0002;
        private const uint MouseLeftUp = 0x0004;
        private const uint MouseRightDown = 0x0008;
        private const uint MouseRightUp = 0x0010;
        private const uint MouseMiddleDown = 0x0020;
        private const uint MouseMiddleUp = 0x0040;
        private const uint MouseVirtualDesk = 0x4000;
        private const uint MouseAbsolute = 0x8000;
        private const int VirtualScreenLeft = 76;
        private const int VirtualScreenTop = 77;
        private const int VirtualScreenWidth = 78;
        private const int VirtualScreenHeight = 79;
        private const uint RootWindow = 2;
        private const int Restore = 9;
        private const int Cloaked = 14;

        /// <summary>An input time this close to the last input of the tests is that input (ms).</summary>
        private const int SameInput = 20;

        /// <summary>
        /// The keys of the arrow cluster: without this flag Windows takes them for the numpad's, and with NumLock on lifts
        /// Shift for them (Shift+↓ would arrive as a plain ↓).
        /// </summary>
        private static readonly HashSet<VirtualKeyShort> Extended =
        [
            VirtualKeyShort.UP, VirtualKeyShort.DOWN, VirtualKeyShort.LEFT, VirtualKeyShort.RIGHT, VirtualKeyShort.HOME, VirtualKeyShort.END,
            VirtualKeyShort.PRIOR, VirtualKeyShort.NEXT, VirtualKeyShort.INSERT, VirtualKeyShort.DELETE,
        ];

        // Shared by all guards of the test process: the tests run one at a time, and the PC has one mouse and keyboard.
        // Input up to _ownInput is not somebody else's.
        private static uint? _ownInput;
        private static uint? _othersInput;

        private delegate bool WindowCallback(IntPtr window, IntPtr parameter);

        public int ForegroundProcess => ProcessOf(GetForegroundWindow());

        public TimeSpan SinceOthersInput
        {
            get
            {
                NoteOthersInput();
                return _othersInput is { } tick ? TimeSpan.FromMilliseconds(unchecked(GetTickCount() - tick)) : TimeSpan.MaxValue;
            }
        }

        public void IgnoreLastInput() => _ownInput = LastInputTime() ?? _ownInput;

        public bool IsInFront(IntPtr window)
        {
            var foreground = GetForegroundWindow();
            return foreground != IntPtr.Zero && (foreground == window || foreground == GetLastActivePopup(window));
        }

        public void Activate(IntPtr window)
        {
            if (IsIconic(window))
            {
                _ = ShowWindow(window, Restore);
            }

            // Windows lets only the process that made the last input choose the foreground window. A mouse event that neither
            // moves nor presses anything makes this process that one: the window in front gets nothing from it, and its
            // input queue is left alone (AttachThreadInput would tie the tests to the user's app for a moment).
            NoteOthersInput();
            _ = SendInput(1, [new Input { Type = InputMouse }], Marshal.SizeOf<Input>());
            _ownInput = GetTickCount();
            _ = SetForegroundWindow(GetLastActivePopup(window));
        }

        public int ProcessAt(Point point)
        {
            // The window of a page belongs to the browser's process; its top-level window is the app's.
            var window = WindowFromPoint(point);
            return window == IntPtr.Zero ? 0 : ProcessOf(GetAncestor(window, RootWindow));
        }

        public IReadOnlyList<DesktopWindow> WindowsFrontToBack()
        {
            var windows = new List<DesktopWindow>();
            _ = EnumWindows(
                (window, _) =>
                {
                    if (IsWindowVisible(window) && !IsIconic(window) && !IsCloaked(window) && GetWindowRect(window, out var rect)
                        && rect.Right > rect.Left && rect.Bottom > rect.Top)
                    {
                        windows.Add(new DesktopWindow(window, ProcessOf(window), Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom)));
                    }

                    return true;
                },
                IntPtr.Zero);
            return windows;
        }

        public string ProcessName(int process)
        {
            try
            {
                using var found = Process.GetProcessById(process);
                return found.ProcessName;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return "?"; // Gone meanwhile.
            }
        }

        public IReadOnlyList<InputEvent> Strokes(char character)
        {
            var code = VkKeyScan(character);
            if (code == -1)
            {
                throw new ArgumentException($"The keyboard has no key for '{character}'.", nameof(character));
            }

            VirtualKeyShort[] modifiers =
            [
                .. (code & 0x100) != 0 ? [VirtualKeyShort.SHIFT] : Array.Empty<VirtualKeyShort>(),
                .. (code & 0x200) != 0 ? [VirtualKeyShort.CONTROL] : Array.Empty<VirtualKeyShort>(),
                .. (code & 0x400) != 0 ? [VirtualKeyShort.ALT] : Array.Empty<VirtualKeyShort>(),
            ];
            var key = (VirtualKeyShort)(code & 0xFF);
            return [.. modifiers.Select(InputEvent.Down), InputEvent.Down(key), InputEvent.Up(key), .. modifiers.Reverse().Select(InputEvent.Up)];
        }

        public int Send(IReadOnlyList<InputEvent> events)
        {
            NoteOthersInput();
            Input[] inputs = [.. events.Select(ToInput)];
            var sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
            _ownInput = GetTickCount();
            return (int)sent;
        }

        public Bitmap Copy(Rectangle area) => FlaUI.Core.Capturing.Capture.Rectangle(area).Bitmap;

        public void Wait(TimeSpan time) => Thread.Sleep(time);

        /// <summary>Remembers when somebody else last used the mouse or keyboard, before an input of the tests hides it.</summary>
        private static void NoteOthersInput()
        {
            if (LastInputTime() is { } last && (_ownInput is not { } own || unchecked((int)(last - own)) > SameInput))
            {
                _othersInput = last;
            }
        }

        /// <summary>When the mouse or keyboard was last used, by anybody or any program (in the time of GetTickCount).</summary>
        private static uint? LastInputTime()
        {
            var last = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
            return GetLastInputInfo(ref last) ? last.Time : null;
        }

        private static int ProcessOf(IntPtr window)
        {
            if (window == IntPtr.Zero)
            {
                return 0;
            }

            _ = GetWindowThreadProcessId(window, out var process);
            return (int)process;
        }

        /// <summary>Windows of other virtual desktops and suspended store apps count as visible but are not on the screen.</summary>
        private static bool IsCloaked(IntPtr window) =>
            DwmGetWindowAttribute(window, Cloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0;

        private static Input ToInput(InputEvent input) => input.Kind switch
        {
            InputKind.KeyDown or InputKind.KeyUp => new Input
            {
                Type = InputKeyboard,
                Keyboard = new KeyboardInput
                {
                    VirtualKey = (ushort)input.Key,
                    Flags = (Extended.Contains(input.Key) ? KeyExtended : 0) | (input.Kind == InputKind.KeyUp ? KeyIsUp : 0),
                },
            },
            InputKind.Move => ToMove(input.Point),
            _ => new Input
            {
                Type = InputMouse,
                Mouse = new MouseInput
                {
                    Flags = (input.Button, input.Kind) switch
                    {
                        (PointerButton.Left, InputKind.ButtonDown) => MouseLeftDown,
                        (PointerButton.Left, _) => MouseLeftUp,
                        (PointerButton.Right, InputKind.ButtonDown) => MouseRightDown,
                        (PointerButton.Right, _) => MouseRightUp,
                        (_, InputKind.ButtonDown) => MouseMiddleDown,
                        _ => MouseMiddleUp,
                    },
                },
            },
        };

        /// <summary>Absolute coordinates are normalized to 0…65535 over the virtual desktop (all monitors, physical pixels).</summary>
        private static Input ToMove(Point point) => new()
        {
            Type = InputMouse,
            Mouse = new MouseInput
            {
                Dx = (int)Math.Round((point.X - GetSystemMetrics(VirtualScreenLeft)) * 65535.0 / Math.Max(1, GetSystemMetrics(VirtualScreenWidth) - 1)),
                Dy = (int)Math.Round((point.Y - GetSystemMetrics(VirtualScreenTop)) * 65535.0 / Math.Max(1, GetSystemMetrics(VirtualScreenHeight) - 1)),
                Flags = MouseMove | MouseAbsolute | MouseVirtualDesk,
            },
        };

        [DllImport("user32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint SendInput(uint count, Input[] inputs, int size);

        [DllImport("user32.dll", EntryPoint = "VkKeyScanW")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern short VkKeyScan([MarshalAs(UnmanagedType.U2)] char character);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetLastInputInfo(ref LastInput info);

        [DllImport("kernel32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint GetTickCount();

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int GetSystemMetrics(int index);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr GetLastActivePopup(IntPtr window);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr WindowFromPoint(Point point);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr GetAncestor(IntPtr window, uint kind);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumWindows(WindowCallback callback, IntPtr parameter);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr window, out Native.Rect rect);

        [DllImport("dwmapi.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);

        [StructLayout(LayoutKind.Sequential)]
        private struct LastInput
        {
            public uint Size;
            public uint Time;
        }

        /// <summary>INPUT (x64): the mouse member is the largest of the union, so the size is right for both.</summary>
        [StructLayout(LayoutKind.Explicit)]
        private struct Input
        {
            [FieldOffset(0)]
            public uint Type;

            [FieldOffset(8)]
            public MouseInput Mouse;

            [FieldOffset(8)]
            public KeyboardInput Keyboard;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            public int Dx;
            public int Dy;
            public uint MouseData;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardInput
        {
            public ushort VirtualKey;
            public ushort ScanCode;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }
    }
}
