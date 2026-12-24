using System.Drawing;
using FlaUI.Core.WindowsAPI;

namespace RemoteView.UiTests;

/// <summary>
/// The rules of <see cref="GuardedInput"/> on a simulated desktop (no window, no real input — these run with the unit tests):
/// keys, clicks and drags reach the app under test only, nothing stays pressed after a failure, and a picture never holds
/// another app's window.
/// </summary>
public sealed class GuardedInputTests
{
    private const int App = 100;
    private const int Tests = 200;

    /// <summary>The person's own app — another RemoteView, for example: only its process tells it apart.</summary>
    private const int Theirs = 300;

    private static readonly IntPtr AppWindow = new(1);
    private static readonly IntPtr TheirWindow = new(2);
    private static readonly Rectangle AppBounds = new(100, 100, 800, 600);
    private static readonly Point InApp = new(300, 300);

    [Fact]
    public void Press_AppInFront_SendsTheChordInOneCall_ReleasedInReverse()
    {
        var desktop = new FakeDesktop();

        Guard(desktop).Press(AppWindow, [VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT, VirtualKeyShort.TAB]);

        Assert.Equal(
            [
                InputEvent.Down(VirtualKeyShort.CONTROL), InputEvent.Down(VirtualKeyShort.SHIFT), InputEvent.Down(VirtualKeyShort.TAB),
                InputEvent.Up(VirtualKeyShort.TAB), InputEvent.Up(VirtualKeyShort.SHIFT), InputEvent.Up(VirtualKeyShort.CONTROL),
            ],
            Assert.Single(desktop.Calls));
        Assert.Equal(0, desktop.Activations);
    }

    [Fact]
    public void Press_AnotherAppInFront_BringsTheAppBackFirst()
    {
        var desktop = new FakeDesktop { Front = TheirWindow };

        Guard(desktop).Press(AppWindow, [VirtualKeyShort.RETURN]);

        Assert.Equal(1, desktop.Activations);
        Assert.Equal(App, Assert.Single(desktop.FrontAtCalls));
    }

    [Fact]
    public void Input_AnotherAppKeepsTheForeground_NothingIsSent()
    {
        var desktop = new FakeDesktop { Front = TheirWindow, RefusesActivation = true };
        var guard = Guard(desktop);

        foreach (var input in new Action[]
        {
            () => guard.Press(AppWindow, [VirtualKeyShort.RETURN]),
            () => guard.Type(AppWindow, "secret"),
            () => guard.MoveTo(AppWindow, InApp),
            () => guard.Click(AppWindow, InApp),
            () => guard.Drag(AppWindow, InApp, new Point(500, 300)),
            () => guard.Focus(AppWindow, () => Assert.Fail("The focus was moved, which takes the foreground.")),
        })
        {
            var failure = Assert.Throws<DesktopInterferenceException>(input);
            Assert.Contains($"'app{Theirs}' (process {Theirs}) keeps the foreground", failure.Message, StringComparison.Ordinal);
        }

        Assert.Empty(desktop.Calls);
    }

    [Fact]
    public void Press_LockedDesktop_NothingIsSent()
    {
        var desktop = new FakeDesktop { Front = IntPtr.Zero, RefusesActivation = true };

        var failure = Assert.Throws<DesktopInterferenceException>(() => Guard(desktop).Press(AppWindow, [VirtualKeyShort.RETURN]));

        Assert.Contains("locked desktop", failure.Message, StringComparison.Ordinal);
        Assert.Empty(desktop.Calls);
    }

    /// <summary>Taking the window back while somebody types elsewhere would send their next keys into the app.</summary>
    [Fact]
    public void BringToFront_SomebodyTypesElsewhere_WaitsForAPause()
    {
        var desktop = new FakeDesktop { Front = TheirWindow, OthersInput = TimeSpan.FromSeconds(0) };

        Guard(desktop).Press(AppWindow, [VirtualKeyShort.RETURN]);

        Assert.True(desktop.OthersInputAtActivation >= GuardedInput.Quiet, $"Activated {desktop.OthersInputAtActivation} after somebody's input.");
        Assert.Single(desktop.Calls);
    }

    [Fact]
    public void BringToFront_SomebodyKeepsTyping_GivesUpWithoutTakingTheWindow()
    {
        var desktop = new FakeDesktop { Front = TheirWindow, OthersInput = TimeSpan.Zero, OthersKeepTyping = true };

        Assert.Throws<DesktopInterferenceException>(() => Guard(desktop).Press(AppWindow, [VirtualKeyShort.RETURN]));

        Assert.Equal(0, desktop.Activations);
        Assert.Empty(desktop.Calls);
        Assert.InRange(desktop.Now, GuardedInput.QuietTimeout, GuardedInput.QuietTimeout * 2);
    }

    /// <summary>UI Automation's SetFocus takes the foreground by itself: it runs only once the app came to the front in a pause.</summary>
    [Fact]
    public void Focus_SomebodyTypesElsewhere_WaitsForAPause_ThenRunsWithTheAppInFront()
    {
        var desktop = new FakeDesktop { Front = TheirWindow, OthersInput = TimeSpan.Zero };
        var frontWhenRun = new List<int>();

        Guard(desktop).Focus(AppWindow, () => frontWhenRun.Add(desktop.ForegroundProcess));

        Assert.Equal([App], frontWhenRun);
        Assert.True(desktop.OthersInputAtActivation >= GuardedInput.Quiet, $"Activated {desktop.OthersInputAtActivation} after somebody's input.");
        Assert.Empty(desktop.Calls);
    }

    /// <summary>The window that gets the foreground back sends input by itself a moment later: that is nobody at the keyboard.</summary>
    [Fact]
    public void AppEnded_TheInputOfTheWindowThatFollows_IsNotTakenForSomebodys()
    {
        var desktop = new FakeDesktop { Front = TheirWindow };
        desktop.OnWait = () =>
        {
            desktop.OthersInput = TimeSpan.Zero; // That input, once: when the guard gives it the time to come.
            desktop.OnWait = null;
        };

        Guard(desktop).AppEnded();

        Guard(desktop).Press(AppWindow, [VirtualKeyShort.RETURN]);
        Assert.True(desktop.Now < GuardedInput.Quiet, $"The next test waited {desktop.Now} for a pause of nobody.");
        Assert.DoesNotContain("outside the tests", Guard(desktop).Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void Type_ForegroundLostHalfway_TheRestIsNotSent()
    {
        var desktop = new FakeDesktop();
        desktop.OnCall = calls => desktop.Front = calls == 3 ? TheirWindow : desktop.Front;

        var failure = Assert.Throws<DesktopInterferenceException>(() => Guard(desktop).Type(AppWindow, "kb.contoso"));

        Assert.Contains("after 3 of 10 characters", failure.Message, StringComparison.Ordinal);
        Assert.Equal(3, desktop.Calls.Count);
        Assert.All(desktop.FrontAtCalls, process => Assert.Equal(App, process));
        Assert.Equal(0, desktop.Activations); // The window is not fought for in the middle of a text.
        AssertNothingHeld(desktop);
    }

    [Fact]
    public void Send_WindowsTakesOnlySomeOfTheKeys_TheyAreReleased()
    {
        var desktop = new FakeDesktop { TakesOnly = 2 }; // Ctrl and Shift went down, the rest did not go in.

        Assert.Throws<DesktopInterferenceException>(() => Guard(desktop).Press(AppWindow, [VirtualKeyShort.CONTROL, VirtualKeyShort.SHIFT, VirtualKeyShort.TAB]));

        Assert.Equal([InputEvent.Up(VirtualKeyShort.SHIFT), InputEvent.Up(VirtualKeyShort.CONTROL)], desktop.Calls[^1]);
        AssertNothingHeld(desktop);
    }

    [Fact]
    public void Click_OnTheApp_GoesThereFirst_ThenPressesAndReleasesInOneCall()
    {
        var desktop = new FakeDesktop();

        Guard(desktop).Click(AppWindow, InApp, PointerButton.Right, VirtualKeyShort.CONTROL);

        Assert.Equal([InputEvent.Move(InApp)], desktop.Calls[0]);
        Assert.Equal(
            [
                InputEvent.Down(VirtualKeyShort.CONTROL), InputEvent.Move(InApp), InputEvent.Press(PointerButton.Right),
                InputEvent.Release(PointerButton.Right), InputEvent.Up(VirtualKeyShort.CONTROL),
            ],
            desktop.Calls[1]);
        Assert.Equal(2, desktop.Calls.Count);
    }

    /// <summary>The app has the foreground, but another app's window (always on top) lies over the point.</summary>
    [Fact]
    public void Click_AnotherAppsWindowOverThePoint_IsNotSent()
    {
        var desktop = new FakeDesktop();
        desktop.Windows.Insert(0, new DesktopWindow(TheirWindow, Theirs, new Rectangle(250, 250, 200, 200)));

        var failure = Assert.Throws<DesktopInterferenceException>(() => Guard(desktop).Click(AppWindow, InApp));

        Assert.Contains($"(process {Theirs}) is at", failure.Message, StringComparison.Ordinal);
        Assert.Empty(desktop.Calls);
    }

    /// <summary>The window comes between the hover and the press: the press is checked again.</summary>
    [Fact]
    public void Click_AnotherAppsWindowComesAfterTheHover_IsNotPressed()
    {
        var desktop = new FakeDesktop();
        desktop.OnCall = _ => desktop.Windows.Insert(0, new DesktopWindow(TheirWindow, Theirs, new Rectangle(250, 250, 200, 200)));

        Assert.Throws<DesktopInterferenceException>(() => Guard(desktop).Click(AppWindow, InApp));

        Assert.DoesNotContain(desktop.Calls.SelectMany(call => call), input => input.Kind == InputKind.ButtonDown);
    }

    [Fact]
    public void Drag_WithinTheAppAndTheTestsWindow_PressesAndDropsExactlyThere()
    {
        var desktop = new FakeDesktop();
        desktop.Windows.Add(new DesktopWindow(new IntPtr(3), Tests, new Rectangle(880, 100, 300, 600)));
        var drop = new Point(1000, 400);

        Guard(desktop).Drag(AppWindow, InApp, drop);

        var buttons = desktop.Calls.Where(call => call.Any(input => input.Kind is InputKind.ButtonDown or InputKind.ButtonUp)).ToList();
        Assert.Equal([InputEvent.Move(InApp), InputEvent.Press(PointerButton.Left)], buttons[0]);
        Assert.Equal([InputEvent.Move(drop), InputEvent.Release(PointerButton.Left)], buttons[1]);
        Assert.Equal(2, buttons.Count);
        Assert.All(desktop.Calls.SelectMany(call => call).Where(input => input.Kind == InputKind.Move), move => Assert.NotEqual(0, desktop.ProcessAt(move.Point)));
    }

    /// <summary>Their window lies on the way: the drag stops before it and is released over the app, where it started.</summary>
    [Fact]
    public void Drag_AnotherAppsWindowOnTheWay_IsReleasedWhereItStarted()
    {
        var desktop = new FakeDesktop();
        desktop.Windows.Add(new DesktopWindow(TheirWindow, Theirs, new Rectangle(0, 0, 3000, 2000))); // Behind the app, beside it too.

        Assert.Throws<DesktopInterferenceException>(() => Guard(desktop).Drag(AppWindow, InApp, new Point(1000, 400)));

        Assert.All(desktop.Calls.SelectMany(call => call).Where(input => input.Kind == InputKind.Move), move => Assert.Equal(App, desktop.ProcessAt(move.Point)));
        Assert.Equal([InputEvent.Move(InApp), InputEvent.Release(PointerButton.Left)], desktop.Calls[^1]);
        AssertNothingHeld(desktop);
    }

    [Fact]
    public void Drag_TheAppIsGone_TheButtonIsStillReleased()
    {
        var desktop = new FakeDesktop();
        desktop.OnCall = calls =>
        {
            if (calls == 4)
            {
                desktop.Windows.Clear();
            }
        };

        Assert.Throws<DesktopInterferenceException>(() => Guard(desktop).Drag(AppWindow, InApp, new Point(700, 300)));

        Assert.Equal([InputEvent.Release(PointerButton.Left)], desktop.Calls[^1]);
        AssertNothingHeld(desktop);
    }

    [Fact]
    public void Capture_OnlyTheAppInTheArea_IsKept()
    {
        var desktop = new FakeDesktop();
        desktop.Windows.Insert(0, new DesktopWindow(new IntPtr(5), App, new Rectangle(200, 200, 300, 200))); // The app's own modal.
        desktop.Windows.Insert(0, new DesktopWindow(TheirWindow, Theirs, new Rectangle(900, 100, 400, 400))); // Beside it.
        desktop.Windows.Add(new DesktopWindow(new IntPtr(6), Theirs, new Rectangle(0, 0, 3000, 2000))); // Behind it.

        using var picture = Guard(desktop).Capture(AppWindow, Rectangle.Inflate(AppBounds, -1, -1));

        Assert.Equal(1, desktop.Copies);
    }

    /// <summary>A notification over the app: the picture waits until it is gone.</summary>
    [Fact]
    public void Capture_AnotherAppsWindowInTheArea_WaitsUntilItIsGone()
    {
        var desktop = new FakeDesktop();
        desktop.Windows.Insert(0, new DesktopWindow(TheirWindow, Theirs, new Rectangle(700, 600, 400, 200)));
        desktop.OnWait = () =>
        {
            if (desktop.Now >= TimeSpan.FromSeconds(5))
            {
                desktop.Windows.RemoveAll(window => window.ProcessId == Theirs);
            }
        };

        using var picture = Guard(desktop).Capture(AppWindow, AppBounds);

        Assert.Equal(1, desktop.Copies);
        Assert.True(desktop.Now >= TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Capture_AnotherAppsWindowStays_NothingIsCopied(bool activate)
    {
        var desktop = new FakeDesktop();
        desktop.Windows.Insert(0, new DesktopWindow(TheirWindow, Theirs, new Rectangle(700, 600, 400, 200)));

        var failure = Assert.Throws<DesktopInterferenceException>(() => Guard(desktop).Capture(AppWindow, AppBounds, activate));

        Assert.Contains("covers the app's window; no picture was kept", failure.Message, StringComparison.Ordinal);
        Assert.Equal(0, desktop.Copies);
    }

    /// <summary>Something came in front while the pixels were copied: that picture is dropped and the next one is clean.</summary>
    [Fact]
    public void Capture_AWindowComesWhileCopying_ThatPictureIsNotKept()
    {
        var desktop = new FakeDesktop();
        desktop.OnCopy = copies =>
        {
            if (copies == 1)
            {
                desktop.Windows.Insert(0, new DesktopWindow(TheirWindow, Theirs, new Rectangle(700, 600, 400, 200)));
            }
        };
        desktop.OnWait = () => desktop.Windows.RemoveAll(window => window.ProcessId == Theirs);

        using var picture = Guard(desktop).Capture(AppWindow, AppBounds);

        Assert.Equal(2, desktop.Copies);
        Assert.Equal(2, picture.Tag);
        Assert.ThrowsAny<Exception>(() => desktop.Pictures[0].Width); // Disposed, never handed out.
    }

    [Fact]
    public void Capture_ForADiagnosis_NeverTakesTheForeground()
    {
        var desktop = new FakeDesktop { Front = TheirWindow };

        Assert.Throws<DesktopInterferenceException>(() => Guard(desktop).Capture(AppWindow, AppBounds, activate: false));

        Assert.Equal(0, desktop.Activations);
        Assert.Equal(0, desktop.Copies);
    }

    [Fact]
    public void Capture_AreaBeyondTheWindow_IsNotTaken()
    {
        var desktop = new FakeDesktop();

        Assert.Throws<DesktopInterferenceException>(() => Guard(desktop).Capture(AppWindow, Rectangle.Inflate(AppBounds, 1, 1)));

        Assert.Equal(0, desktop.Copies);
    }

    /// <summary>
    /// The message of a test that gave up tells an interference from a defect: who is in front, and when input came that is not
    /// the tests' (somebody's, or a program's: Windows does not tell).
    /// </summary>
    [Fact]
    public void Describe_NamesTheProcessInFront_AndInputFromOutside()
    {
        var desktop = new FakeDesktop { Front = TheirWindow, OthersInput = TimeSpan.FromSeconds(4) };
        Assert.Equal($"[desktop interference?] 'app{Theirs}' (process {Theirs}) is in front; the last input from outside the tests came 4 s ago", Guard(desktop).Describe());

        desktop.Front = AppWindow;
        desktop.OthersInput = TimeSpan.FromMinutes(5);
        Assert.Equal("The app is in front", Guard(desktop).Describe());
    }

    private static GuardedInput Guard(FakeDesktop desktop) => new(desktop, App, Tests);

    /// <summary>Everything that went down came up again.</summary>
    private static void AssertNothingHeld(FakeDesktop desktop)
    {
        var held = new List<string>();
        foreach (var input in desktop.Taken)
        {
            var (name, down) = input.Kind switch
            {
                InputKind.KeyDown => (input.Key.ToString(), true),
                InputKind.KeyUp => (input.Key.ToString(), false),
                InputKind.ButtonDown => (input.Button.ToString(), true),
                InputKind.ButtonUp => (input.Button.ToString(), false),
                _ => (string.Empty, false),
            };
            if (down)
            {
                held.Add(name);
            }
            else
            {
                held.Remove(name);
            }
        }

        Assert.True(held.Count == 0, "Still down: " + string.Join(", ", held));
    }

    /// <summary>The app's window in front of the person's, a clock that only waiting moves, and a record of every call.</summary>
    private sealed class FakeDesktop : IDesktop
    {
        public List<DesktopWindow> Windows { get; } = [new(AppWindow, App, AppBounds)];

        public IntPtr Front { get; set; } = AppWindow;

        /// <summary>Windows keeps the foreground where it is.</summary>
        public bool RefusesActivation { get; init; }

        public int Activations { get; private set; }

        public TimeSpan OthersInput { get; set; } = TimeSpan.FromHours(1);

        public bool OthersKeepTyping { get; init; }

        public TimeSpan OthersInputAtActivation { get; private set; }

        /// <summary>How many events the first call takes (all when null).</summary>
        public int? TakesOnly { get; set; }

        public List<IReadOnlyList<InputEvent>> Calls { get; } = [];

        public List<InputEvent> Taken { get; } = [];

        public List<int> FrontAtCalls { get; } = [];

        /// <summary>After each call, with their number so far.</summary>
        public Action<int>? OnCall { get; set; }

        public Action? OnWait { get; set; }

        public Action<int>? OnCopy { get; set; }

        public int Copies => Pictures.Count;

        public List<Bitmap> Pictures { get; } = [];

        public TimeSpan Now { get; private set; }

        public int ForegroundProcess => Front == IntPtr.Zero ? 0 : Front == AppWindow ? App : Theirs;

        public TimeSpan SinceOthersInput => OthersInput;

        public void IgnoreLastInput() => OthersInput = TimeSpan.FromHours(1);

        public bool IsInFront(IntPtr window) => Front == window;

        public void Activate(IntPtr window)
        {
            Activations++;
            OthersInputAtActivation = OthersInput;
            if (!RefusesActivation)
            {
                Front = window;
            }
        }

        public int ProcessAt(Point point) => Windows.FirstOrDefault(window => window.Bounds.Contains(point))?.ProcessId ?? 0;

        public IReadOnlyList<DesktopWindow> WindowsFrontToBack() => [.. Windows];

        public string ProcessName(int process) => "app" + process;

        public IReadOnlyList<InputEvent> Strokes(char character) => [InputEvent.Down((VirtualKeyShort)character), InputEvent.Up((VirtualKeyShort)character)];

        public int Send(IReadOnlyList<InputEvent> events)
        {
            FrontAtCalls.Add(ForegroundProcess);
            Calls.Add(events);
            var taken = Math.Min(TakesOnly ?? events.Count, events.Count);
            TakesOnly = null;
            Taken.AddRange(events.Take(taken));
            OnCall?.Invoke(Calls.Count);
            return taken;
        }

        public Bitmap Copy(Rectangle area)
        {
            var picture = new Bitmap(1, 1);
            Pictures.Add(picture);
            picture.Tag = Pictures.Count;
            OnCopy?.Invoke(Pictures.Count);
            return picture;
        }

        public void Wait(TimeSpan time)
        {
            Now += time;
            OthersInput = OthersKeepTyping ? TimeSpan.Zero : OthersInput + time;
            OnWait?.Invoke();
        }
    }
}
