using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;

namespace RemoteView.UiTests;

/// <summary>
/// One running RemoteView.App process driven through UI Automation. The data folder is always a temporary folder
/// (REMOTEVIEW_DATA_DIR), never %APPDATA%. Sessions only ever target <see cref="SmokeHost"/> (DNS fails at once; this
/// PC and real computers are never contacted). Real keys, mouse buttons and pictures of the screen go through one
/// <see cref="GuardedInput"/>: they reach this process only, or the test fails. Disposing closes the window (confirming the
/// exit question when sessions are open) and kills only this process if it hangs.
/// </summary>
internal sealed class AppSession : IDisposable
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>The only host UI tests connect to (reserved .invalid name: the connection fails with DNS error 260).</summary>
    public const string SmokeHost = "rv-smoke.invalid";

    private readonly Application _app;
    private readonly UIA3Automation _automation;
    private readonly GuardedInput _input;

    private AppSession(Application app, UIA3Automation automation, Window main, string dataDirectory)
    {
        _app = app;
        _automation = automation;
        _input = GuardedInput.For(app.ProcessId);
        Main = main;
        DataDirectory = dataDirectory;
    }

    public Window Main { get; }

    public string DataDirectory { get; }

    public static string AppExe => Metadata("RemoteView.AppExe");

    public static string RepoRoot => Metadata("RemoteView.RepoRoot");

    public static string ScreenshotDirectory => Path.Combine(RepoRoot, "artifacts", "screenshots");

    /// <summary>The app's clipboard test switch (GR step 2b, Debug builds).</summary>
    public const string ClipboardVariable = "REMOTEVIEW_TEST_CLIPBOARD";

    /// <summary>
    /// What the app's own clipboard holds unless a test says otherwise (review fix 2b m1): text that is no device link, so
    /// no test ever reads — or offers — whatever the person at the PC copied, and nothing depends on it.
    /// </summary>
    public const string NoDeviceLinkClipboard = "rv-ui: no device link";

    /// <summary>The app's in-app Google Remote start switch (GR step 3, Debug builds).</summary>
    public const string GoogleStartVariable = "REMOTEVIEW_TEST_GOOGLE_START";

    /// <summary>
    /// What the in-app Google Remote sessions open unless a test says otherwise (GR.md §9.4): about:blank, never Google.
    /// Every Google Remote connection opens in the app since 2026-12-21 ("항상 앱 안"), so any test that opens one — on
    /// purpose or not — stays away from Google.
    /// </summary>
    public const string BlankGoogleStart = "about:blank";

    /// <summary>The app's Tailscale test switch (M8 step 2a, Debug builds, docs/plans/VPN.md §5.7).</summary>
    public const string TailscaleVariable = "REMOTEVIEW_TEST_TAILSCALE";

    /// <summary>
    /// What this PC's Tailscale is unless a test says otherwise: not installed. So no UI test ever runs the PC's real
    /// Tailscale CLI — also on a PC that has one —, [Tailscale 기기] stays hidden and the <c>rv-smoke.invalid</c> sessions
    /// of the other tests get no Tailscale hint: their screens and snapshots stay as they were.
    /// </summary>
    public const string MissingTailscale = "missing";

    /// <summary>The app's Remote Desktop check test switch (M8 step 2a, Debug builds).</summary>
    public const string RdpHostVariable = "REMOTEVIEW_TEST_RDP_HOST";

    /// <summary>Windows 11 Pro with Remote Desktop on (port 3389) unless a test says otherwise: snapshots never depend on the PC.</summary>
    public const string RdpHostOn = "on";

    /// <param name="dataDirectory">The temporary data folder (REMOTEVIEW_DATA_DIR).</param>
    /// <param name="environment">
    /// More environment variables, for example the test switches (REMOTEVIEW_TEST_*). Without
    /// <see cref="ClipboardVariable"/> the app gets its own clipboard holding <see cref="NoDeviceLinkClipboard"/>; without
    /// <see cref="GoogleStartVariable"/> its in-app Google Remote sessions open <see cref="BlankGoogleStart"/>; without
    /// <see cref="TailscaleVariable"/> and <see cref="RdpHostVariable"/> Tailscale is missing and Remote Desktop on.
    /// </param>
    public static AppSession Launch(string dataDirectory, IReadOnlyDictionary<string, string>? environment = null)
    {
        Assert.True(File.Exists(AppExe), $"The app is not built: {AppExe}");
        var start = new ProcessStartInfo(AppExe)
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(AppExe)!,
        };
        start.Environment["REMOTEVIEW_DATA_DIR"] = dataDirectory;
        start.Environment[ClipboardVariable] = NoDeviceLinkClipboard;
        start.Environment[GoogleStartVariable] = BlankGoogleStart;
        start.Environment[TailscaleVariable] = MissingTailscale;
        start.Environment[RdpHostVariable] = RdpHostOn;
        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
        {
            start.Environment[name] = value;
        }
        var app = Application.Launch(start);
        var automation = new UIA3Automation();
        try
        {
            var main = app.GetMainWindow(automation, Timeout) ?? throw new InvalidOperationException("The main window did not appear.");
            var session = new AppSession(app, automation, main, dataDirectory);

            // While somebody works in another app, Windows leaves a new window behind theirs: start in front all the same, as
            // on an idle desktop. Only here — later on, an app that lost the foreground is something for the tests to notice.
            session.BringToFront(main);
            return session;
        }
        catch
        {
            if (!app.HasExited)
            {
                app.Kill();
            }

            app.Dispose();
            automation.Dispose();
            throw;
        }
    }

    /// <summary>A fresh empty data folder under %TEMP% (deleted by the caller).</summary>
    public static string NewDataDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "RemoteView.UiTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// Deletes a data folder, retrying for a while: the app's WebView2 browser processes — every Google Remote connection
    /// opens in the app since 2026-12-21 — let go of its WebView2 folder a moment after the app ended (they were started by
    /// the app and end on their own; nothing is killed).
    /// </summary>
    public static void DeleteDirectory(string path)
    {
        for (var attempt = 0; attempt < 40 && Directory.Exists(path); attempt++)
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(250);
            }
        }
    }

    public AutomationElement MainWindowElement() => _automation.FromHandle(Main.Properties.NativeWindowHandle.Value);

    /// <summary>Finds an element of the main window by automation id (waits for it).</summary>
    public AutomationElement Find(string automationId) => FindIn(MainWindowElement(), automationId);

    public AutomationElement FindIn(AutomationElement root, string automationId) =>
        Retry.WhileNull(() => root.FindFirstDescendant(cf => cf.ByAutomationId(automationId)), Timeout, throwOnTimeout: true,
            timeoutMessage: $"'{automationId}' was not found.").Result!;

    public AutomationElement? TryFind(AutomationElement root, string automationId) =>
        root.FindFirstDescendant(cf => cf.ByAutomationId(automationId));

    /// <summary>
    /// A real click exactly on <paramref name="element"/>, which nothing may cover: the pointer goes there, UI Automation must
    /// find the element (or a part of it) under it, then it is pressed and released in one go.
    /// <paramref name="modifier"/> is held meanwhile when given (Ctrl+click, Shift+click).
    /// </summary>
    /// <param name="window">The window of the app the element is in when it is not the main window or a modal over it.</param>
    public void Click(AutomationElement element, VirtualKeyShort? modifier = null, PointerButton button = PointerButton.Left, Window? window = null)
    {
        ArgumentNullException.ThrowIfNull(element);
        BringToFront(window ?? Main);
        var point = element.GetClickablePoint();
        _input.MoveTo(Handle(window ?? Main), point);
        AssertHitTarget(element, point);
        _input.Click(Handle(window ?? Main), point, button, modifier);
    }

    /// <summary>A real right click on <paramref name="element"/> (a row of the connection list): opens its context menu.</summary>
    public void RightClick(AutomationElement element) => Click(element, button: PointerButton.Right);

    /// <summary>
    /// A real left click at <paramref name="point"/> (physical pixels) of the main window: for what UI Automation does not
    /// tell apart, such as the middle of a web page.
    /// </summary>
    public void ClickAt(Point point) => _input.Click(Handle(Main), point);

    /// <summary>Moves the real pointer over <paramref name="element"/> of the main window (nothing is pressed).</summary>
    public void Hover(AutomationElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        _input.MoveTo(Handle(Main), element.GetClickablePoint());
    }

    /// <summary>
    /// Moves the real pointer to the empty middle of the title bar of <paramref name="window"/> (the main window when null): no
    /// hover effect or tooltip shows.
    /// </summary>
    public void ParkPointer(Window? window = null)
    {
        var bounds = (window ?? Main).BoundingRectangle;
        _input.MoveTo(Handle(window ?? Main), new Point(bounds.Left + (bounds.Width / 2), bounds.Top + 12));
    }

    /// <summary>
    /// A real mouse drag of <paramref name="grip"/> (a tab of <paramref name="window"/>, which is brought to the front):
    /// nothing may cover it, the press lands exactly on it, a first move passes the drag threshold, then the pointer goes to
    /// <paramref name="to"/> and is released there. The whole way must be over the app or a <see cref="DropCatcher"/>.
    /// </summary>
    public void Drag(Window window, AutomationElement grip, Point to)
    {
        ArgumentNullException.ThrowIfNull(grip);
        BringToFront(window);
        var from = grip.GetClickablePoint();
        _input.MoveTo(Handle(window), from);
        AssertHitTarget(grip, from);
        _input.Drag(Handle(window), from, to);
    }

    /// <summary>
    /// Real keys for the app's window in front: pressed in this order and released in reverse, in one go (a single key, or
    /// Ctrl+N). Never sent to another app's window: the test fails instead.
    /// </summary>
    public void Press(params VirtualKeyShort[] keys) => _input.Press(Handle(Main), keys);

    /// <summary>Types text with real keys into the focused element of the app (see <see cref="GuardedInput.Type"/>).</summary>
    public void Type(string text) => _input.Type(Handle(Main), text);

    /// <summary>
    /// Gives <paramref name="element"/> (of the main window or a modal over it) the keyboard focus through UI Automation,
    /// before real keys go to it.
    /// </summary>
    public void Focus(AutomationElement element)
    {
        ArgumentNullException.ThrowIfNull(element);
        _input.Focus(Handle(Main), element.Focus);
    }

    /// <summary>
    /// Fails unless UI Automation finds <paramref name="expected"/> (or an element inside it) at <paramref name="point"/>
    /// (physical pixels): nothing covers it, so a press there reaches it.
    /// </summary>
    private void AssertHitTarget(AutomationElement expected, Point point)
    {
        var hit = _automation.FromPoint(point);
        var found = hit;
        for (var level = 0; found is not null && level < 4; level++, found = found.Parent)
        {
            if (found.Equals(expected))
            {
                return;
            }
        }

        // Names only of the app's own elements: anything else may be the work of the person at the PC.
        var process = hit?.Properties.ProcessId.ValueOrDefault ?? 0;
        var what = process == _app.ProcessId ? $"'{hit?.Properties.Name.ValueOrDefault}' ({hit?.Properties.AutomationId.ValueOrDefault})" : $"an element of process {process}";
        Assert.Fail($"'{expected.Name}' ({expected.Properties.AutomationId.ValueOrDefault}) is not under the pointer target {point}: {what} is.");
    }

    private static IntPtr Handle(Window window) => window.Properties.NativeWindowHandle.Value;

    /// <summary>
    /// Finds an element of the main window by its UI Automation name (waits for it). Also reaches into hosted Win32
    /// windows, for example the RDP host panel named by the app ("원격 화면: …").
    /// </summary>
    public AutomationElement WaitForName(string name) =>
        Retry.WhileNull(() => MainWindowElement().FindFirstDescendant(cf => cf.ByName(name)), Timeout, throwOnTimeout: true,
            timeoutMessage: $"No element named '{name}' was found.").Result!;

    /// <summary>
    /// Fails unless the form in the scroll viewer <paramref name="scrollViewerId"/> of <paramref name="modal"/> fits
    /// without scrolling: the viewer cannot scroll vertically (its ScrollPattern), it lies inside the modal, and every field
    /// of <paramref name="fieldIds"/> lies inside the viewer. IsOffscreen cannot tell this: WPF reports it from IsVisible
    /// only, so a field scrolled out of a ScrollViewer still reads "on screen". Waits first until every field has an area
    /// (a field that was just shown has none before the next layout pass), then checks once.
    /// </summary>
    public void AssertFitsWithoutScrolling(Window modal, string scrollViewerId, IEnumerable<string> fieldIds, string what)
    {
        ArgumentNullException.ThrowIfNull(modal);
        ArgumentNullException.ThrowIfNull(fieldIds);
        var fields = fieldIds.Select(id => (Id: id, Element: FindIn(modal, id))).ToList();
        Assert.NotEmpty(fields);
        WaitUntil(() => fields.All(field => HasArea(field.Element.BoundingRectangle)), $"{what}: every field to be laid out");

        var viewer = FindIn(modal, scrollViewerId);
        var scroll = viewer.Patterns.Scroll.PatternOrDefault;
        Assert.True(scroll is not null, $"{what}: '{scrollViewerId}' has no scroll pattern.");
        var area = viewer.BoundingRectangle;
        Assert.True(HasArea(area), $"{what}: '{scrollViewerId}' has no area on screen.");
        Assert.True(modal.BoundingRectangle.Contains(area), $"{what}: the scroll area {area} is not inside the modal {modal.BoundingRectangle}.");
        Assert.False(
            scroll.VerticallyScrollable.Value,
            $"{what}: the form scrolls — only {scroll.VerticalViewSize.Value:0.#}% of it is in view.");

        area.Inflate(1, 1); // Element bounds are rounded to whole pixels.
        foreach (var (id, element) in fields)
        {
            var bounds = element.BoundingRectangle;
            Assert.True(area.Contains(bounds), $"{what}: '{id}' at {bounds} is not inside the scroll area {area}.");
        }
    }

    private static bool HasArea(Rectangle bounds) => bounds.Width > 0 && bounds.Height > 0;

    /// <summary>Elements with this automation id that are on screen (collapsed tabs and hidden screens are skipped).</summary>
    public static IReadOnlyList<AutomationElement> Visible(AutomationElement root, string automationId) =>
        [.. root.FindAllDescendants(cf => cf.ByAutomationId(automationId)).Where(element => !element.IsOffscreen)];

    public IReadOnlyList<AutomationElement> Visible(string automationId) => Visible(MainWindowElement(), automationId);

    /// <summary>Quick connect (CM-06) to the smoke host. Refuses any other address: UI tests never reach a real computer.</summary>
    public void QuickConnect(string address = SmokeHost)
    {
        Assert.Equal(SmokeHost, address);
        var modal = OpenFromSidebar("Sidebar.QuickConnect", "Modal.QuickConnect");
        SetText(FindIn(modal, "Modal.QuickConnect.Address"), address);
        Invoke(FindIn(modal, "Modal.Primary"));
        WaitForClosed("Modal.QuickConnect");
    }

    /// <summary>The app's log so far (it is open for writing; read with sharing).</summary>
    public string ReadLog()
    {
        var logs = Path.Combine(DataDirectory, "logs");
        if (!Directory.Exists(logs))
        {
            return string.Empty;
        }

        var text = new System.Text.StringBuilder();
        foreach (var file in Directory.GetFiles(logs, "*.log").Order(StringComparer.Ordinal))
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            text.Append(reader.ReadToEnd());
        }

        return text.ToString();
    }

    /// <summary>How many log lines contain <paramref name="text"/>.</summary>
    public int CountInLog(string text) =>
        ReadLog().Split(Environment.NewLine).Count(line => line.Contains(text, StringComparison.Ordinal));

    public bool HasExited => _app.HasExited;

    /// <summary>Closes the main window like its ✕ button (the app may ask first). Returns at once.</summary>
    public void RequestClose() => MainWindowElement().Patterns.Window.Pattern.Close();

    /// <summary>
    /// A window of the app with this automation id (modal, scrim), or null. Owned WPF windows can appear either as
    /// desktop children or under their owner window in the UI Automation tree, so both places are searched.
    /// </summary>
    public Window? TopLevel(string automationId)
    {
        foreach (var window in _app.GetAllTopLevelWindows(_automation))
        {
            if (window.Properties.AutomationId.ValueOrDefault == automationId)
            {
                return window;
            }

            var owned = window.FindFirstDescendant(cf => cf.ByControlType(ControlType.Window).And(cf.ByAutomationId(automationId)));
            if (owned is not null)
            {
                return owned.AsWindow();
            }
        }

        return null;
    }

    public Window WaitForModal(string automationId) =>
        Retry.WhileNull(() => TopLevel(automationId), Timeout, throwOnTimeout: true, timeoutMessage: $"Modal '{automationId}' did not open.").Result!;

    /// <summary>
    /// An item of an open menu of the app (⋯ or a context menu). Menus are popups: top-level windows of their own under
    /// the desktop, not inside the modal that opened them.
    /// </summary>
    public AutomationElement FindMenuItem(string automationId) =>
        Retry.WhileNull(
            () => _automation.GetDesktop()
                .FindAllChildren(cf => cf.ByProcessId(_app.ProcessId))
                .Select(root => root.FindFirstDescendant(cf => cf.ByAutomationId(automationId)))
                .FirstOrDefault(item => item is not null),
            Timeout,
            throwOnTimeout: true,
            timeoutMessage: $"Menu item '{automationId}' was not found.").Result!;

    /// <summary>True while a menu of the app shows an item with this automation id (no waiting).</summary>
    public bool IsMenuItemShown(string automationId) =>
        _automation.GetDesktop()
            .FindAllChildren(cf => cf.ByProcessId(_app.ProcessId))
            .Any(root => root.FindFirstDescendant(cf => cf.ByAutomationId(automationId)) is { IsOffscreen: false });

    /// <summary>
    /// The detached session windows of the app (LY-07): unowned top-level windows named "FloatingWindow". A window that
    /// closes while it is read (UI Automation then throws) is no longer one of them.
    /// </summary>
    public IReadOnlyList<Window> FloatingWindows() =>
        [.. _app.GetAllTopLevelWindows(_automation).Where(window =>
        {
            try
            {
                return window.Properties.AutomationId.ValueOrDefault == "FloatingWindow" && !window.IsOffscreen;
            }
            catch (COMException)
            {
                return false;
            }
        })];

    /// <summary>Waits until exactly one detached window is open and returns it.</summary>
    public Window WaitForFloatingWindow() =>
        Retry.WhileNull(() => FloatingWindows() is [var only] ? only : null, Timeout, throwOnTimeout: true, timeoutMessage: "No detached window opened.").Result!;

    /// <summary>Finds an element by its UI Automation name under <paramref name="root"/> (also inside hosted Win32 windows).</summary>
    public static AutomationElement WaitForName(AutomationElement root, string name) =>
        Retry.WhileNull(() => root.FindFirstDescendant(cf => cf.ByName(name)), Timeout, throwOnTimeout: true,
            timeoutMessage: $"No element named '{name}' was found.").Result!;

    /// <summary>
    /// Brings this window of the app to the top and to the foreground (a detached window, or the main window when a
    /// detached one covers it). A modal it owns stays on top of it and keeps the activation.
    /// </summary>
    public void BringToFront(Window window) => _ = _input.BringToFront(Handle(window));

    /// <summary>Saves the area of <paramref name="window"/> (a detached window with what is on top of it) like <see cref="Capture"/>.</summary>
    public string CaptureWindow(Window window, string name)
    {
        BringToFront(window);
        ParkPointer(window);
        Thread.Sleep(450); // Entrance animations settle.

        // Leave out the 1px window border drawn by Windows: it is semi-transparent and shows the windows behind the app
        // (stray colored dots along the edges that are not part of the UI).
        using var picture = ReadScreen(window, Rectangle.Inflate(window.BoundingRectangle, -1, -1));
        Assert.False(
            IsBlank(picture),
            $"The screenshot '{name}' is blank: the desktop is probably locked or the display is off. " +
            "UI snapshots need an unlocked interactive session.");
        Directory.CreateDirectory(ScreenshotDirectory);
        var path = Path.Combine(ScreenshotDirectory, name + ".png");
        picture.Save(path, ImageFormat.Png);
        return path;
    }

    /// <summary>
    /// The pixels of <paramref name="area"/> (physical pixels, inside <paramref name="window"/>) as they are on the screen, the
    /// window in front. Never with another app's window in them: the test fails instead (<see cref="GuardedInput.Capture"/>).
    /// </summary>
    public Bitmap ReadScreen(Window window, Rectangle area) => _input.Capture(Handle(window), area);

    /// <summary>The work area (physical pixels) of the monitor that shows most of <paramref name="window"/>.</summary>
    public static Rectangle WorkAreaOf(Window window)
    {
        var bounds = window.BoundingRectangle;
        var rect = new Native.Rect { Left = bounds.Left, Top = bounds.Top, Right = bounds.Right, Bottom = bounds.Bottom };
        var info = new Native.MonitorInfo { Size = Marshal.SizeOf<Native.MonitorInfo>() };
        Assert.True(Native.GetMonitorInfo(Native.MonitorFromRect(ref rect, 2), ref info), "The monitor of the window was not found.");
        return Rectangle.FromLTRB(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom);
    }

    public void WaitForClosed(string automationId) =>
        WaitUntil(() => TopLevel(automationId) is null, $"modal '{automationId}' to close");

    public void WaitUntil(Func<bool> condition, string what)
    {
        if (Retry.WhileFalse(condition, Timeout).Result)
        {
            return;
        }

        Assert.Fail($"Timed out waiting for {what}. {_input.Describe()}. {KeepFailurePicture()}");
    }

    /// <summary>
    /// Keeps a picture of the main window for diagnosis (artifacts/screenshots/failure-*.png), as it is — but only when the app
    /// is in front and nothing else is in the picture: never the rest of the screen, which belongs to the person at the PC.
    /// </summary>
    private string KeepFailurePicture()
    {
        try
        {
            var main = Handle(Main);
            using var picture = _input.Capture(main, Rectangle.Inflate(MainWindowElement().BoundingRectangle, -1, -1), activate: false);
            Directory.CreateDirectory(ScreenshotDirectory);
            var path = Path.Combine(ScreenshotDirectory, $"failure-{DateTime.Now:HHmmss}.png");
            picture.Save(path, ImageFormat.Png);
            return "Picture: " + path;
        }
        catch (Exception ex) when (ex is DesktopInterferenceException or COMException or InvalidOperationException or TimeoutException
            or FlaUI.Core.Exceptions.PropertyNotSupportedException)
        {
            return "No picture: " + ex.Message;
        }
    }

    /// <summary>
    /// Waits for the app's warning that it uses a clipboard of its own (a Debug build honors the switch): call it before
    /// anything that opens a modal reading the clipboard, so a build that ignores the switch never reads the real one.
    /// </summary>
    public void WaitForOwnClipboard() =>
        WaitUntil(() => CountInLog($"Test switch {ClipboardVariable} is on") == 1, "the app's own clipboard (a Debug build of the app)");

    /// <summary>Waits until the element with this automation id has the keyboard focus (a modal is active and ready for keys).</summary>
    public void WaitForFocus(string automationId) =>
        WaitUntil(
            () =>
            {
                try
                {
                    return _automation.FocusedElement()?.Properties.AutomationId.ValueOrDefault == automationId;
                }
                catch (COMException)
                {
                    return false;
                }
            },
            $"keyboard focus on '{automationId}'");

    /// <summary>Waits until <paramref name="window"/> is the foreground (active) window.</summary>
    public void WaitForForeground(Window window)
    {
        var handle = window.Properties.NativeWindowHandle.Value;
        WaitUntil(() => Native.GetForegroundWindow() == handle, $"'{window.Properties.AutomationId.ValueOrDefault}' to become active");
    }

    public static void Invoke(AutomationElement element)
    {
        Assert.True(element.IsEnabled, $"'{element.Properties.AutomationId.ValueOrDefault}' is disabled.");
        element.AsButton().Invoke();
    }

    public static void SetText(AutomationElement element, string text) => element.Patterns.Value.Pattern.SetValue(text);

    public static void Select(AutomationElement element) => element.Patterns.SelectionItem.Pattern.Select();

    /// <summary>
    /// Opens a combo box, selects the item with <paramref name="itemAutomationId"/> (or, when the id is not set on the
    /// items, the item named <paramref name="itemName"/>) and closes it again. UI Automation only (no real input).
    /// </summary>
    public static void SelectComboItem(AutomationElement combo, string? itemAutomationId = null, string? itemName = null)
    {
        ArgumentNullException.ThrowIfNull(combo);
        Assert.True(itemAutomationId is not null || itemName is not null, "Name the item to select.");

        // The pattern itself, not FlaUI's ComboBox: that one clicks some combo boxes with the real mouse to close them.
        var box = combo.Patterns.ExpandCollapse.Pattern;
        box.Expand();
        try
        {
            var item = Retry.WhileNull(
                () => itemAutomationId is not null
                    ? combo.FindFirstDescendant(cf => cf.ByAutomationId(itemAutomationId))
                    : combo.FindFirstDescendant(cf => cf.ByName(itemName!).And(cf.ByControlType(ControlType.ListItem))),
                Timeout,
                throwOnTimeout: true,
                timeoutMessage: $"Combo item '{itemAutomationId ?? itemName}' was not found.").Result!;
            item.Patterns.SelectionItem.Pattern.Select();
        }
        finally
        {
            box.Collapse();
        }

        Retry.WhileFalse(
            () => combo.Patterns.Selection.Pattern.Selection.Value.Any(selected =>
                itemAutomationId is not null ? selected.Properties.AutomationId.ValueOrDefault == itemAutomationId : selected.Name == itemName),
            Timeout,
            throwOnTimeout: true,
            timeoutMessage: $"Combo item '{itemAutomationId ?? itemName}' was not selected.");
    }

    /// <summary>Opens a modal from a sidebar button and waits for it.</summary>
    public Window OpenFromSidebar(string sidebarId, string modalId)
    {
        Invoke(Find(sidebarId));
        return WaitForModal(modalId);
    }

    /// <summary>Closes a modal through its secondary button (Cancel / Close) and waits until it is gone.</summary>
    public void CloseModal(Window modal)
    {
        var id = modal.Properties.AutomationId.Value;
        Invoke(FindIn(modal, "Modal.Secondary"));
        WaitForClosed(id);
    }

    /// <summary>
    /// Saves the main window area (with any modal and scrim on top) to artifacts/screenshots/&lt;name&gt;.png after
    /// entrance animations settled. Nothing of another app may be in the picture (<see cref="ReadScreen"/>).
    /// </summary>
    public string Capture(string name) => CaptureWindow(Main, name);

    /// <summary>
    /// Closes the app normally (answering the exit question of SS-11 when sessions are open); kills this process only
    /// if it does not exit.
    /// </summary>
    public void Close()
    {
        if (_app.HasExited)
        {
            return;
        }

        try
        {
            RequestClose();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or FlaUI.Core.Exceptions.PatternNotSupportedException)
        {
            // The window is already going away.
        }

        var exited = Retry.WhileFalse(
            () =>
            {
                if (_app.HasExited)
                {
                    return true;
                }

                if (TopLevel("Modal.Confirm") is { } confirm && TryFind(confirm, "Modal.Primary") is { IsEnabled: true } yes)
                {
                    yes.AsButton().Invoke();
                }

                return _app.HasExited;
            },
            Timeout,
            TimeSpan.FromMilliseconds(250),
            ignoreException: true).Result;
        if (!exited)
        {
            _app.Kill();
        }
    }

    public void Dispose()
    {
        try
        {
            _input.ReleaseAll(); // Nothing is down after a normal call; a test that failed half-way leaves no key behind.
            Close();
        }
        finally
        {
            if (!_app.HasExited)
            {
                _app.Kill();
            }

            _app.Dispose();
            _automation.Dispose();
            _input.AppEnded();
        }
    }

    /// <summary>True when a grid of samples has a single color (a locked desktop captures as solid black).</summary>
    private static bool IsBlank(Bitmap bitmap)
    {
        var first = bitmap.GetPixel(0, 0);
        for (var x = 0; x < bitmap.Width; x += Math.Max(1, bitmap.Width / 32))
        {
            for (var y = 0; y < bitmap.Height; y += Math.Max(1, bitmap.Height / 32))
            {
                if (bitmap.GetPixel(x, y) != first)
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static string Metadata(string key) =>
        typeof(AppSession).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == key).Value!;
}

/// <summary>
/// Reading and sizing windows. Input, the foreground window and the screen's pixels are not here: only
/// <see cref="GuardedInput"/> reaches those.
/// </summary>
internal static class Native
{
    public const uint SwpNoMove = 0x0002;
    public const uint SwpNoZOrder = 0x0004;
    public const uint SwpNoActivate = 0x0010;

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static extern IntPtr MonitorFromRect(ref Rect rect, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    public struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }
}

/// <summary>Physical-pixel coordinates for UI Automation and screen capture on any display scale.</summary>
internal static class DpiAwareness
{
    private static readonly IntPtr PerMonitorAwareV2 = new(-4);

    [ModuleInitializer]
    internal static void Initialize() => _ = SetProcessDpiAwarenessContext(PerMonitorAwareV2);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
}
