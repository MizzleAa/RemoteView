using System.IO;
using System.Text.RegularExpressions;

namespace RemoteView.App.Tests;

/// <summary>
/// What the UI tests may touch on the PC of the person who runs them (docs/TESTING.md §3), checked in their sources.
/// <list type="bullet">
/// <item>'입력 보호 장치': they share the desktop with that person, so real keys, mouse buttons and pictures of the screen go
/// through one guard (<c>tests/RemoteView.UiTests/GuardedInput*.cs</c>), which refuses every window that is not the app under
/// test. No other test source reaches them: not FlaUI's Keyboard, Mouse and Capture, not the FlaUI elements that click or
/// type inside (found by following the calls of FlaUI.Core 5.0), not Win32 or WinForms. The simulated desktop of
/// <c>GuardedInputTests</c> checks what the guard does; this checks that nothing goes around it.</item>
/// <item>The app starts in one place, always with a temporary data folder, a clipboard of its own, about:blank instead of
/// Google and no Tailscale.</item>
/// </list>
/// </summary>
public sealed class UiTestSafetyTests
{
    private const string Input =
        @"FlaUI\.Core\.Input\b" +
        @"|\b(Keyboard|Mouse|Touch|Pen)\.\w" +
        @"|\b(SendInput|SendKeyInput|keybd_event|mouse_event|SetCursorPos|SetPhysicalCursorPos|InjectTouchInput|InjectSyntheticPointerInput)\b" +
        @"|\b(PostMessage|SendMessage|SendNotifyMessage|PostThreadMessage)\w*\(" +
        @"|\b(SetForegroundWindow|BringWindowToTop|SwitchToThisWindow|AttachThreadInput|SetActiveWindow)\b" +
        @"|\bSendKeys\.(Send|SendWait|Flush)\b|\bCursor\.Position\b" +
        @"|\.(Click|RightClick)\(\s*(moveMouse:\s*)?(true|false)?\s*\)" +
        @"|\.(DoubleClick|RightDoubleClick|SlideHorizontally|SlideVertically|SmallIncrement|SmallDecrement|SetForeground)\(" +
        @"|\.As(TextBox|ComboBox|Spinner|Slider|Thumb|DateTimePicker|MenuItem|Menu|HorizontalScrollBar|VerticalScrollBar)\(\)";

    private const string Screen =
        @"FlaUI\.Core\.Capturing\b" +
        @"|\bCapture\.(Rectangle|Screen|MainScreen|Element|ElementRectangle|ScreensWithElement)\(" +
        @"|\b(CopyFromScreen|BitBlt|StretchBlt|PrintWindow)\b" +
        @"|\.(CaptureToFile|CaptureWpf)\(|\.Capture\(\)";

    /// <summary>
    /// UI Automation's SetFocus sends nothing but brings the app to the front by itself (measured on 2026-12-24), also from
    /// under somebody who types elsewhere. Called or handed on; <c>app.Focus(element)</c> goes through the guard.
    /// </summary>
    private const string Focus = @"\.(Focus|FocusNative)(\(\)|\s*[,;)])";

    /// <summary>The guard itself.</summary>
    private static readonly string[] Guard = ["GuardedInput.cs", "GuardedInput.WindowsDesktop.cs"];

    [Fact]
    public void RealInput_IsSentByTheGuardOnly()
    {
        Assert.Empty(Violations(Input, Guard));
        Assert.Contains(Matches("tests/RemoteView.UiTests", Input), match => match.StartsWith("GuardedInput.WindowsDesktop.cs", StringComparison.Ordinal));
    }

    /// <summary>
    /// The one exception is run by hand against a real server (TESTING.md §4) and copies its own window:
    /// <c>RdpRealServerTests</c> of the Rdp layer.
    /// </summary>
    [Fact]
    public void TheScreen_IsCopiedByTheGuardOnly()
    {
        Assert.Empty(Violations(Screen, [.. Guard, "RdpRealServerTests.cs"]));
        Assert.Contains(Matches("tests/RemoteView.UiTests", Screen), match => match.StartsWith("GuardedInput.WindowsDesktop.cs", StringComparison.Ordinal));
    }

    /// <summary>The app comes to the front for the keyboard focus the guarded way too: not while somebody types elsewhere.</summary>
    [Fact]
    public void TheFocus_IsMovedThroughTheGuardOnly()
    {
        var moved = Assert.Single(Matches("tests/RemoteView.UiTests", Focus));
        Assert.StartsWith("AppSession.cs:", moved, StringComparison.Ordinal);
        Assert.EndsWith("_input.Focus(Handle(Main), element.Focus);", moved, StringComparison.Ordinal);
    }

    /// <summary>
    /// The guard for the real desktop is made in one place, for the process that <c>AppSession</c> started: no test lets it
    /// loose on another one. (The real desktop itself is a private class of the guard.)
    /// </summary>
    [Fact]
    public void TheGuard_IsMadeForTheLaunchedProcessOnly()
    {
        var made = Assert.Single(Matches("tests", @"\bGuardedInput\.For\("));
        Assert.StartsWith("AppSession.cs:", made, StringComparison.Ordinal);
        Assert.EndsWith("_input = GuardedInput.For(app.ProcessId);", made, StringComparison.Ordinal);
    }

    /// <summary>
    /// PRD §3.8 'VP 공통' ("자동 테스트는 실제 Tailscale을 쓰지 않는다"), GR.md §9.4, TESTING.md §3: one method starts the app, and
    /// what it always sets comes before what a test adds — so a test that forgets a switch still never uses the person's data
    /// folder, clipboard, Google page or Tailscale.
    /// </summary>
    [Fact]
    public void TheApp_StartsInOnePlace_WithTheSafeDefaults()
    {
        var starts = Matches("tests/RemoteView.UiTests", @"\bApplication\.(Launch|LaunchStoreApp|Attach|AttachOrLaunch)\(|\bProcess\.Start\(|\bnew ProcessStartInfo\(");
        Assert.Equal(["AppSession.cs"], starts.Select(match => match.Split(':')[0]).Distinct());

        var session = string.Join('\n', SourceTree.Lines("tests", "RemoteView.UiTests", "AppSession.cs"));
        var tests = session.IndexOf("foreach (var (name, value) in environment", StringComparison.Ordinal);
        Assert.True(tests > 0, "AppSession.Launch adds the switches of the test.");
        foreach (var (variable, value) in new[]
        {
            ("\"REMOTEVIEW_DATA_DIR\"", "dataDirectory"), ("ClipboardVariable", "NoDeviceLinkClipboard"), ("GoogleStartVariable", "BlankGoogleStart"),
            ("TailscaleVariable", "MissingTailscale"), ("RdpHostVariable", "RdpHostOn"),
        })
        {
            var at = session.IndexOf($"start.Environment[{variable}] = {value};", StringComparison.Ordinal);
            Assert.True(at > 0 && at < tests, $"AppSession.Launch sets {variable} before the switches of the test.");
        }

        Assert.Contains("BlankGoogleStart = \"about:blank\";", session, StringComparison.Ordinal);
        Assert.Contains("MissingTailscale = \"missing\";", session, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("using FlaUI.Core.Input;", true)]
    [InlineData("app.Keys(() => Keyboard.Type(VirtualKeyShort.RETURN));", true)]
    [InlineData("FlaUI.Core.Input.Mouse.Position = point;", true)]
    [InlineData("[DllImport(\"user32.dll\", EntryPoint = \"SendInput\")]", true)]
    [InlineData("Native.SetForegroundWindow(target);", true)]
    [InlineData("SendKeys.SendWait(\"{ENTER}\");", true)]
    [InlineData("button.Click();", true)]
    [InlineData("button.Click(moveMouse: true);", true)]
    [InlineData("row.DoubleClick();", true)]
    [InlineData("combo.AsComboBox().Collapse();", true)]
    [InlineData("box.AsTextBox().Text = \"x\";", true)]
    [InlineData("app.Click(row, VirtualKeyShort.SHIFT);", false)]
    [InlineData("app.Press(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_N);", false)]
    [InlineData("AppSession.Invoke(button);", false)]
    [InlineData("Keyboard = Core.Model.KeyboardHook.Remote,", false)]
    [InlineData("public void SendKeys(int[] scanCodes, bool[] keyUp)", false)]
    public void TheInputRule_MatchesWhatSendsRealInput(string code, bool matches) => Assert.Equal(matches, Regex.IsMatch(code, Input));

    [Theory]
    [InlineData("using var image = FlaUI.Core.Capturing.Capture.Rectangle(area);", true)]
    [InlineData("using var screen = Capture.MainScreen();", true)]
    [InlineData("graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);", true)]
    [InlineData("window.CaptureToFile(path);", true)]
    [InlineData("app.Capture(\"empty-state-light\");", false)]
    [InlineData("using var picture = app.ReadScreen(window, area);", false)]
    [InlineData("<see cref=\"GuardedInput.Capture\"/>", false)]
    public void TheScreenRule_MatchesWhatCopiesTheScreen(string code, bool matches) => Assert.Equal(matches, Regex.IsMatch(code, Screen));

    [Theory]
    [InlineData("row.Focus();", true)]
    [InlineData("app.Find(button).Focus();", true)]
    [InlineData("list.FocusNative();", true)]
    [InlineData("Run(row.Focus);", true)]
    [InlineData("app.Focus(row);", false)]
    [InlineData("app.WaitForFocus(\"Modal.ConnectionList.Search\");", false)]
    [InlineData("vm.Activate(focus: false);", false)]
    public void TheFocusRule_MatchesWhatMovesTheFocus(string code, bool matches) => Assert.Equal(matches, Regex.IsMatch(code, Focus));

    private static List<string> Violations(string rule, string[] allowed) =>
        [.. Matches("tests", rule).Where(match => !allowed.Contains(match.Split(':')[0]))];

    /// <summary>"File.cs:line: code" of the code lines (no comments) that match; this file only names what it forbids.</summary>
    private static List<string> Matches(string directory, string rule)
    {
        var matches = new List<string>();
        var files = SourceTree.Files(directory, "*.cs").Where(file => Path.GetFileName(file) != nameof(UiTestSafetyTests) + ".cs").ToList();
        Assert.True(files.Count > 10, $"Only {files.Count} sources were found in {directory}: the folder was not read.");
        foreach (var file in files)
        {
            var number = 0;
            foreach (var line in File.ReadLines(file))
            {
                number++;
                var code = line.TrimStart();
                if (code.StartsWith("//", StringComparison.Ordinal))
                {
                    continue;
                }

                code = code.Split(" // ", 2)[0];
                if (Regex.IsMatch(code, rule))
                {
                    matches.Add($"{Path.GetFileName(file)}:{number}: {code}");
                }
            }
        }

        return matches;
    }
}
