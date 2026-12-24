using System.Drawing;
using FlaUI.Core.WindowsAPI;

namespace RemoteView.UiTests;

/// <summary>
/// Someone or something else had the desktop when a UI test needed it: the input was not sent, or the picture was not kept.
/// It says nothing about the app — run the test again while nobody uses the PC.
/// </summary>
internal sealed class DesktopInterferenceException(string message) : Exception("[desktop interference] " + message);

/// <summary>
/// The one place where UI tests press real keys, move and press the real mouse, and copy pixels from the screen
/// (docs/TESTING.md §3 '입력 보호 장치'; <c>UiTestSafetyTests</c> keeps it the only one). The tests share the desktop
/// with the person at the PC — who may be working in a remote session, even in another RemoteView — so nothing may reach
/// a window that is not the app under test (its process, never its name or title):
/// <list type="bullet">
/// <item>Keys go out only while a window of the app is the foreground window, checked right before every SendInput call. Text
/// goes out one character at a time with that check in between; a chord is one call.</item>
/// <item>A mouse button goes down only where the top-level window under the point is the app's, checked right before the
/// press; the pointer's place and the press are one call. A drag also stays over the app (or a window of the tests
/// themselves, <see cref="DropCatcher"/>) all the way, so nobody else's window ever gets it.</item>
/// <item>When the check fails, the app's window is brought to the front once more — not while somebody types or clicks
/// elsewhere (their next keys would land in the app) — and when that does not help, nothing is sent and the test fails with
/// a <see cref="DesktopInterferenceException"/>.</item>
/// <item>Whatever is still pressed when something fails is released; a drag is released over the app, where it started.</item>
/// <item>A picture is taken only while the app is in front and no window of another process covers the area, and kept only
/// if that still holds afterwards.</item>
/// </list>
/// What is left: the moment (well under a millisecond) between a check and its SendInput call.
/// </summary>
internal sealed partial class GuardedInput
{
    /// <summary>How long nobody else may have used the mouse or keyboard before the app is brought back to the front.</summary>
    internal static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);

    /// <summary>How long to wait for that.</summary>
    internal static readonly TimeSpan QuietTimeout = TimeSpan.FromSeconds(30);

    /// <summary>How long Windows gets to bring a window to the front.</summary>
    private static readonly TimeSpan FrontTimeout = TimeSpan.FromSeconds(2);

    /// <summary>How long a picture waits for a window that came in front of the app to go (a notification does by itself).</summary>
    private static readonly TimeSpan ClearTimeout = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(50);

    /// <summary>The app takes input from its queue (what FlaUI waits after every input too).</summary>
    private static readonly TimeSpan InputTaken = TimeSpan.FromMilliseconds(100);

    /// <summary>One step of a drag, in pixels and time.</summary>
    private const int DragStep = 20;

    private static readonly TimeSpan DragStepTime = TimeSpan.FromMilliseconds(10);

    /// <summary>The first move of a drag: past the system's drag threshold, still on the element.</summary>
    private const int DragStart = 16;

    private static readonly TimeSpan DragStarts = TimeSpan.FromMilliseconds(150);

    /// <summary>The window under the pointer takes note of the drag before the drop.</summary>
    private static readonly TimeSpan DropSettles = TimeSpan.FromMilliseconds(300);

    private readonly IDesktop _desktop;
    private readonly int _app;
    private readonly int _tests;

    /// <summary>Keys and buttons that went down and did not come up yet, in that order.</summary>
    private readonly List<InputEvent> _held = [];

    /// <param name="desktop">Windows, or a simulated desktop.</param>
    /// <param name="app">The process under test: the only one that gets keys and clicks.</param>
    /// <param name="tests">The process of the tests: a drag may also pass over and end on its windows.</param>
    internal GuardedInput(IDesktop desktop, int app, int tests)
    {
        _desktop = desktop;
        _app = app;
        _tests = tests;
    }

    /// <summary>The guard for one app process on the real desktop.</summary>
    public static GuardedInput For(int appProcessId) => new(new WindowsDesktop(), appProcessId, Environment.ProcessId);

    /// <summary>True while the foreground window is one of the app's.</summary>
    public bool IsAppInFront => _desktop.ForegroundProcess == _app;

    /// <summary>
    /// Brings <paramref name="window"/> (with a modal it owns) to the front and tells whether the app has the foreground then.
    /// While somebody else types or clicks in another app it waits for a pause first.
    /// </summary>
    public bool BringToFront(IntPtr window)
    {
        if (_desktop.IsInFront(window))
        {
            return true;
        }

        if (!IsAppInFront && !WaitFor(() => _desktop.SinceOthersInput >= Quiet, QuietTimeout))
        {
            return false;
        }

        _desktop.Activate(window);
        return WaitFor(() => _desktop.IsInFront(window), FrontTimeout) || IsAppInFront;
    }

    /// <summary>Presses the keys in this order and releases them in reverse, as one call (Ctrl+N, or a single key).</summary>
    public void Press(IntPtr window, IReadOnlyList<VirtualKeyShort> keys)
    {
        RequireAppInFront(window, "the keys were not sent");
        Send([.. keys.Select(InputEvent.Down), .. keys.Reverse().Select(InputEvent.Up)]);
    }

    /// <summary>
    /// Types text into the app's focused element: one call per character, each only while the app still has the foreground.
    /// Once somebody else took it the rest is not sent (and the window is not fought for).
    /// </summary>
    public void Type(IntPtr window, string text)
    {
        RequireAppInFront(window, "the text was not sent");
        for (var index = 0; index < text.Length; index++)
        {
            if (index > 0 && !IsAppInFront)
            {
                throw new DesktopInterferenceException($"{Foreground()} took the foreground after {index} of {text.Length} characters; the rest was not sent.");
            }

            Send(_desktop.Strokes(text[index]));
        }
    }

    /// <summary>
    /// Runs <paramref name="focus"/>, which gives an element of the app the keyboard focus through UI Automation. That sends
    /// no input, but it brings the app to the front at once, even from under somebody who types elsewhere: so the app comes to
    /// the front the guarded way first.
    /// </summary>
    public void Focus(IntPtr window, Action focus)
    {
        RequireAppInFront(window, "the focus was not moved");
        focus();
    }

    /// <summary>Moves the pointer over the app (hover). Nothing is pressed.</summary>
    public void MoveTo(IntPtr window, Point point)
    {
        RequireAppInFront(window, "the pointer was not moved");
        RequireAppAt(window, point, "the pointer was not moved");
        Send([InputEvent.Move(point)]);
    }

    /// <summary>Clicks exactly at <paramref name="point"/>, with <paramref name="modifier"/> held when given (Ctrl+click).</summary>
    public void Click(IntPtr window, Point point, PointerButton button = PointerButton.Left, VirtualKeyShort? modifier = null)
    {
        MoveTo(window, point);

        // Again, right before the press: the hover took a moment.
        RequireAppInFront(window, "nothing was clicked");
        RequireAppAt(window, point, "nothing was clicked");
        InputEvent[] click = [InputEvent.Move(point), InputEvent.Press(button), InputEvent.Release(button)];
        Send(modifier is { } key ? [InputEvent.Down(key), .. click, InputEvent.Up(key)] : click);
    }

    /// <summary>
    /// Drags with the left button: pressed exactly at <paramref name="from"/>, past the drag threshold, then to
    /// <paramref name="to"/> and released exactly there. Every step must be over the app or a window of the tests.
    /// </summary>
    public void Drag(IntPtr window, Point from, Point to)
    {
        MoveTo(window, from);
        RequireAppInFront(window, "nothing was dragged");
        RequireAppAt(window, from, "nothing was dragged");
        try
        {
            Send([InputEvent.Move(from), InputEvent.Press(PointerButton.Left)]);
            var start = new Point(from.X + DragStart, from.Y);
            Step(start, DragStarts);
            var steps = Math.Max(1, (int)Math.Ceiling(double.Hypot(to.X - start.X, to.Y - start.Y) / DragStep));
            for (var step = 1; step <= steps; step++)
            {
                Step(new Point(start.X + ((to.X - start.X) * step / steps), start.Y + ((to.Y - start.Y) * step / steps)), DragStepTime);
            }

            _desktop.Wait(DropSettles);
            RequireOwnAt(to);
            Send([InputEvent.Move(to), InputEvent.Release(PointerButton.Left)]);
        }
        finally
        {
            // A drag that did not get to its end is released where it started, if the app is still there (a drop on its own
            // tab strip changes nothing) — not dropped on whatever is under the pointer now.
            ReleaseAll(from);
        }

        void Step(Point point, TimeSpan time)
        {
            RequireOwnAt(point);
            Send([InputEvent.Move(point)], time);
        }
    }

    /// <summary>
    /// Copies <paramref name="area"/> (physical pixels) of the app's <paramref name="window"/> from the screen, with what the
    /// app itself shows on top of it (modals, menus). Nobody else's window may be in the picture: checked before and after;
    /// a picture that fails the second check is thrown away unseen.
    /// </summary>
    /// <param name="activate">Bring the window to the front when needed; false: take the screen as it is, or fail.</param>
    public Bitmap Capture(IntPtr window, Rectangle area, bool activate = true)
    {
        for (var waited = TimeSpan.Zero; ; waited += Poll)
        {
            if (activate && Obstruction(window, area) is not null)
            {
                _ = BringToFront(window);
            }

            var problem = Obstruction(window, area);
            if (problem is null)
            {
                var picture = _desktop.Copy(area);
                problem = Obstruction(window, area);
                if (problem is null)
                {
                    return picture;
                }

                picture.Dispose();
            }

            if (!activate || waited >= ClearTimeout)
            {
                throw new DesktopInterferenceException($"{problem}; no picture was kept.");
            }

            _desktop.Wait(Poll);
        }
    }

    /// <summary>
    /// Releases every key and button that is still down (after a normal call there is none) — with the pointer moved back to
    /// <paramref name="at"/> in the same call when the app is there.
    /// </summary>
    public void ReleaseAll(Point? at = null)
    {
        if (_held.Count == 0)
        {
            return;
        }

        var releases = _held.AsEnumerable().Reverse().Select(held => held.Kind == InputKind.KeyDown ? InputEvent.Up(held.Key) : InputEvent.Release(held.Button)).ToList();
        if (at is { } point && _desktop.ProcessAt(point) == _app)
        {
            releases.Insert(0, InputEvent.Move(point));
        }

        _held.Clear();
        _ = _desktop.Send(releases);
    }

    /// <summary>
    /// After the app under test ended: the window that gets the foreground back may send input by itself within milliseconds
    /// (seen on 2026-12-24 when that was another RemoteView, with nobody at the PC). It does not count as somebody's input in
    /// the next test.
    /// </summary>
    public void AppEnded()
    {
        _desktop.Wait(InputTaken);
        _desktop.IgnoreLastInput();
    }

    /// <summary>What has the desktop now, for the message of a test that gave up waiting (process names only, no titles).</summary>
    public string Describe()
    {
        var since = _desktop.SinceOthersInput;
        var input = since < TimeSpan.FromMinutes(1) ? $"; the last input from outside the tests came {since.TotalSeconds:0} s ago" : string.Empty;
        return (IsAppInFront ? "The app is in front" : $"[desktop interference?] {Foreground()} is in front") + input;
    }

    private void RequireAppInFront(IntPtr window, string consequence)
    {
        if (IsAppInFront || (BringToFront(window) && IsAppInFront))
        {
            return;
        }

        throw new DesktopInterferenceException($"{Foreground()} keeps the foreground; {consequence}.");
    }

    private void RequireAppAt(IntPtr window, Point point, string consequence)
    {
        if (_desktop.ProcessAt(point) == _app)
        {
            return;
        }

        // Another app's window came over the point while one of the app still has the foreground (or a detached window covers
        // it): once more to the front, then judge.
        _ = BringToFront(window);
        if (_desktop.ProcessAt(point) is var process && process != _app)
        {
            throw new DesktopInterferenceException($"{Name(process)} is at {point}, not the app; {consequence}.");
        }
    }

    /// <summary>A drag goes on only over the app or a window of the tests; nobody else's window may get it.</summary>
    private void RequireOwnAt(Point point)
    {
        if (_desktop.ProcessAt(point) is var process && process != _app && process != _tests)
        {
            throw new DesktopInterferenceException($"{Name(process)} is at {point} on the way of the drag; it was not dropped.");
        }
    }

    /// <summary>Why the area is not only the app's right now, or null.</summary>
    private string? Obstruction(IntPtr window, Rectangle area)
    {
        if (!IsAppInFront)
        {
            return $"{Foreground()} has the foreground";
        }

        foreach (var candidate in _desktop.WindowsFrontToBack())
        {
            if (candidate.Handle == window)
            {
                return candidate.Bounds.Contains(area) ? null : $"The app's window at {candidate.Bounds} does not cover the area {area}";
            }

            if (candidate.ProcessId != _app && candidate.Bounds.IntersectsWith(area))
            {
                return $"{Name(candidate.ProcessId)} covers the app's window";
            }
        }

        return "The app's window is not on the screen";
    }

    /// <summary>
    /// Inserts the events in one call. When Windows takes only some of them, those that went down are released at once and
    /// the test ends.
    /// </summary>
    private void Send(IReadOnlyList<InputEvent> events, TimeSpan? then = null)
    {
        var sent = _desktop.Send(events);
        foreach (var input in events.Take(sent))
        {
            switch (input.Kind)
            {
                case InputKind.KeyDown or InputKind.ButtonDown:
                    _held.Add(input);
                    break;
                case InputKind.KeyUp:
                    _held.RemoveAll(held => held.Kind == InputKind.KeyDown && held.Key == input.Key);
                    break;
                case InputKind.ButtonUp:
                    _held.RemoveAll(held => held.Kind == InputKind.ButtonDown && held.Button == input.Button);
                    break;
            }
        }

        if (sent != events.Count)
        {
            ReleaseAll();
            throw new DesktopInterferenceException($"Windows took only {sent} of {events.Count} input events (another program blocks input?).");
        }

        _desktop.Wait(then ?? InputTaken);
    }

    private bool WaitFor(Func<bool> condition, TimeSpan timeout)
    {
        for (var waited = TimeSpan.Zero; waited < timeout; waited += Poll)
        {
            if (condition())
            {
                return true;
            }

            _desktop.Wait(Poll);
        }

        return condition();
    }

    private string Foreground() => _desktop.ForegroundProcess is var process && process == 0
        ? "Nothing (a locked desktop?)"
        : Name(process);

    /// <summary>A process by its executable's name and id; never a window title, which may tell what the person works on.</summary>
    private string Name(int process) => process == 0 ? "Nothing" : $"'{_desktop.ProcessName(process)}' (process {process})";
}

internal enum PointerButton
{
    Left,
    Right,
    Middle,
}

internal enum InputKind
{
    KeyDown,
    KeyUp,
    Move,
    ButtonDown,
    ButtonUp,
}

/// <summary>One event of a SendInput call.</summary>
internal readonly record struct InputEvent(InputKind Kind, VirtualKeyShort Key = default, PointerButton Button = default, Point Point = default)
{
    public static InputEvent Down(VirtualKeyShort key) => new(InputKind.KeyDown, Key: key);

    public static InputEvent Up(VirtualKeyShort key) => new(InputKind.KeyUp, Key: key);

    public static InputEvent Move(Point point) => new(InputKind.Move, Point: point);

    public static InputEvent Press(PointerButton button) => new(InputKind.ButtonDown, Button: button);

    public static InputEvent Release(PointerButton button) => new(InputKind.ButtonUp, Button: button);
}

/// <summary>A visible top-level window as the guard needs it (without its title: it may be somebody's own).</summary>
internal sealed record DesktopWindow(IntPtr Handle, int ProcessId, Rectangle Bounds);

/// <summary>What <see cref="GuardedInput"/> needs of Windows; its unit tests put a simulated desktop there.</summary>
internal interface IDesktop
{
    /// <summary>The process of the foreground window; 0 when there is none.</summary>
    int ForegroundProcess { get; }

    /// <summary>How long nobody but these tests used the mouse or keyboard.</summary>
    TimeSpan SinceOthersInput { get; }

    /// <summary>The last input so far does not count as somebody's.</summary>
    void IgnoreLastInput();

    /// <summary>True while <paramref name="window"/>, or the modal it owns, is the foreground window.</summary>
    bool IsInFront(IntPtr window);

    /// <summary>Asks Windows to make <paramref name="window"/> (or the modal it owns) the foreground window.</summary>
    void Activate(IntPtr window);

    /// <summary>The process of the top-level window that a click at <paramref name="point"/> would reach; 0 when none.</summary>
    int ProcessAt(Point point);

    /// <summary>The top-level windows that are on the screen, front to back.</summary>
    IReadOnlyList<DesktopWindow> WindowsFrontToBack();

    string ProcessName(int process);

    /// <summary>The key events that type <paramref name="character"/> on the current keyboard layout.</summary>
    IReadOnlyList<InputEvent> Strokes(char character);

    /// <summary>One SendInput call (Windows puts no other input between its events); returns how many events went in.</summary>
    int Send(IReadOnlyList<InputEvent> events);

    /// <summary>The pixels of the screen (physical coordinates).</summary>
    Bitmap Copy(Rectangle area);

    void Wait(TimeSpan time);
}
