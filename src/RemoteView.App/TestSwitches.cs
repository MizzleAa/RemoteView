using RemoteView.Core.Abstractions;

namespace RemoteView.App;

/// <summary>How <see cref="TestSwitches.Browser"/> simulates the browser of Google Remote browser windows.</summary>
internal enum TestBrowserMode
{
    /// <summary><c>fake</c>: no process; a new browser window is "found" right after the start.</summary>
    Fake,

    /// <summary><c>fake-nowindow</c>: no process; no new window is ever found (the untracked placeholder).</summary>
    FakeNoWindow,

    /// <summary><c>missing</c>: neither Edge nor Chrome is found (the BrowserMissing error screen).</summary>
    Missing,
}

/// <summary>What <see cref="TestSwitches.GoogleStart"/> makes an in-app Google Remote session do (it never opens Google).</summary>
internal enum TestGoogleStart
{
    /// <summary><c>about:blank</c> (and any other value): every in-app session opens about:blank, which stands for the web client.</summary>
    Blank,

    /// <summary><c>signin-blocked</c>: after about:blank, the session is told that Google refused the sign-in (a simulated page, never loaded).</summary>
    SignInBlocked,

    /// <summary><c>navigation-failed</c>: after about:blank, a simulated page fails to open (the network is gone).</summary>
    NavigationFailed,

    /// <summary><c>window-close</c>: after about:blank, the page itself calls <c>window.close()</c> (review fix M2: nothing closes).</summary>
    WindowClose,

    /// <summary>
    /// <c>external-scheme</c>: after about:blank, a frame of the page asks to open another app (<c>mailto:</c>, review fix
    /// m7: refused without a prompt).
    /// </summary>
    ExternalScheme,
}

/// <summary>What <see cref="TestSwitches.Tailscale"/> says this PC's Tailscale is (docs/plans/VPN.md §5.7).</summary>
internal enum TestTailscaleMode
{
    /// <summary><c>missing</c>: not installed (nothing is checked or started).</summary>
    Missing,

    /// <summary><c>service-stopped</c>: installed, its service is not running.</summary>
    ServiceStopped,

    /// <summary><c>stopped</c>: running and signed in, turned off.</summary>
    Stopped,

    /// <summary><c>needs-login</c>: running, signed out.</summary>
    NeedsLogin,

    /// <summary><c>needs-approval</c>: running, waiting for an administrator of the tailnet.</summary>
    NeedsApproval,

    /// <summary><c>unreadable</c> (and any value that is not one of these): installed, its status cannot be read.</summary>
    Unreadable,

    /// <summary>A path to a JSON file: installed and running, the file is the output of <c>tailscale status --json</c>.</summary>
    StatusFile,
}

/// <summary>The value of <see cref="TestSwitches.Tailscale"/>: the mode, and the status file of <see cref="TestTailscaleMode.StatusFile"/>.</summary>
internal sealed record TestTailscaleSetting(TestTailscaleMode Mode, string? StatusFile = null);

/// <summary>What <see cref="TestSwitches.RdpHost"/> says about this PC's Remote Desktop (VP-04).</summary>
internal enum TestRdpHostMode
{
    /// <summary><c>on</c>: Windows 11 Pro, Remote Desktop on, port 3389.</summary>
    On,

    /// <summary><c>off</c>: Windows 11 Pro, Remote Desktop off.</summary>
    Off,

    /// <summary><c>home</c>: Windows 11 Home (it cannot accept Remote Desktop connections).</summary>
    Home,

    /// <summary><c>unknown</c> (and any other value): nothing could be read.</summary>
    Unknown,
}

/// <summary>
/// Switches that only UI tests set, as environment variables of the app process. They are read once at startup and
/// never make the app reach a computer. Debug builds only (review fix m3): a Release build ignores them, so a variable
/// left in a user's environment can never change how the app works. verify.ps1 runs the UI tests on the Debug build;
/// the app logs a warning at startup while a switch is on.
/// </summary>
internal static class TestSwitches
{
    /// <summary>The environment variable of <see cref="HostProbe"/>.</summary>
    public const string HostProbeVariable = "REMOTEVIEW_TEST_HOST_PROBE";

    /// <summary>The environment variable of <see cref="FileDialogScript"/>.</summary>
    public const string FileDialogScriptVariable = "REMOTEVIEW_TEST_FILE_DIALOG";

    /// <summary>The environment variable of <see cref="ImportHold"/>.</summary>
    public const string ImportHoldVariable = "REMOTEVIEW_TEST_IMPORT_HOLD";

    /// <summary>The environment variable of <see cref="Browser"/>.</summary>
    public const string BrowserVariable = "REMOTEVIEW_TEST_BROWSER";

    /// <summary>The environment variable of <see cref="MissingComponents"/>.</summary>
    public const string ComponentsVariable = "REMOTEVIEW_TEST_COMPONENTS";

    /// <summary>The environment variable of <see cref="Clipboard"/>.</summary>
    public const string ClipboardVariable = "REMOTEVIEW_TEST_CLIPBOARD";

    /// <summary>The environment variable of <see cref="GoogleStart"/>.</summary>
    public const string GoogleStartVariable = "REMOTEVIEW_TEST_GOOGLE_START";

    /// <summary>The environment variable of <see cref="AssemblyLog"/>.</summary>
    public const string AssemblyLogVariable = "REMOTEVIEW_TEST_ASSEMBLY_LOG";

    /// <summary>The environment variable of <see cref="WebViewDevTools"/>.</summary>
    public const string WebViewDevToolsVariable = "REMOTEVIEW_TEST_DEVTOOLS";

    /// <summary>The environment variable of <see cref="WebViewStartHold"/>.</summary>
    public const string WebViewStartHoldVariable = "REMOTEVIEW_TEST_WEBVIEW_HOLD";

    /// <summary>The environment variable of <see cref="Tailscale"/>.</summary>
    public const string TailscaleVariable = "REMOTEVIEW_TEST_TAILSCALE";

    /// <summary>The environment variable of <see cref="RdpHost"/>.</summary>
    public const string RdpHostVariable = "REMOTEVIEW_TEST_RDP_HOST";

    /// <summary>
    /// The Tailscale switch is on with Tailscale installed (any mode but <c>missing</c>): session hints then count hosts that
    /// end with <c>.invalid</c> as Tailscale addresses too, so a UI test makes a hint screen with <c>rv-smoke.invalid</c>
    /// and never looks up a real <c>ts.net</c> name. Off under <c>missing</c> — the default of every UI test — so the error
    /// screens of the other UI tests (all <c>rv-smoke.invalid</c>) stay as they were (VPN.md §5.7, 2nd step).
    /// </summary>
    public static bool TailscaleAliasesInvalidHosts => Tailscale is { Mode: not TestTailscaleMode.Missing };

#if DEBUG
    /// <summary>
    /// <c>REMOTEVIEW_TEST_HOST_PROBE=1</c> (ROADMAP M0 V1): sessions never connect (they stay Idle) and show their RDP host
    /// panel instead of the connecting screen, so a UI test can check that the WindowsFormsHost is drawn opaque over the
    /// window backdrop (no Mica showing through the GDI-drawn session window).
    /// </summary>
    public static bool HostProbe { get; } = IsOn(HostProbeVariable);

    /// <summary>
    /// <c>REMOTEVIEW_TEST_FILE_DIALOG=&lt;answer file&gt;</c> (M4 step 6): the file dialogs do not open; each one reads its
    /// answer from that file (one path per line, written by the UI test before it clicks) and deletes it. No file means
    /// "cancelled". Null when the switch is off.
    /// </summary>
    public static string? FileDialogScript { get; } = NonEmpty(Environment.GetEnvironmentVariable(FileDialogScriptVariable));

    /// <summary>
    /// <c>REMOTEVIEW_TEST_IMPORT_HOLD=&lt;release file&gt;</c> (M4 step 6b): an mRemoteNG import holds at its first
    /// decryption progress (0 of n passwords) until that file exists or the import is cancelled, so a UI test can capture
    /// the progress step and press its [취소] (<see cref="Services.HeldMremoteNgImporter"/>). Null when the switch is off.
    /// </summary>
    public static string? ImportHold { get; } = NonEmpty(Environment.GetEnvironmentVariable(ImportHoldVariable));

    /// <summary>
    /// <c>REMOTEVIEW_TEST_BROWSER=fake|fake-nowindow|missing</c> (GR step 2a): Google Remote browser windows are simulated —
    /// no browser process is ever started and no Google page is opened (<see cref="GoogleRemote.TestExternalWindows"/>,
    /// <see cref="Services.TestComponentProbe"/>). Any other value counts as <c>missing</c> (it never starts a browser).
    /// Null when the switch is off.
    /// </summary>
    public static TestBrowserMode? Browser { get; } = ParseBrowser(Environment.GetEnvironmentVariable(BrowserVariable));

    /// <summary>
    /// <c>REMOTEVIEW_TEST_COMPONENTS=missing:Chrome,WebView2Runtime</c> (GR step 2a): the component check reports these
    /// components (<see cref="RemoteComponent"/> names, case ignored) as not installed. Null when the switch is off.
    /// </summary>
    public static IReadOnlySet<RemoteComponent>? MissingComponents { get; } = ParseComponents(Environment.GetEnvironmentVariable(ComponentsVariable));

    /// <summary>
    /// <c>REMOTEVIEW_TEST_CLIPBOARD=&lt;text&gt;</c> (GR step 2b): the app uses a clipboard of its own that starts with this
    /// text (<see cref="Services.TestClipboardText"/>), so a UI test can offer a made-up device link — or no link — without
    /// reading or writing the system clipboard of the person at the PC. Null when the switch is off.
    /// </summary>
    public static string? Clipboard { get; } = NonEmpty(Environment.GetEnvironmentVariable(ClipboardVariable));

    /// <summary>
    /// <c>REMOTEVIEW_TEST_GOOGLE_START=about:blank|signin-blocked|navigation-failed|window-close|external-scheme</c> (GR step
    /// 3): in-app Google Remote sessions open about:blank instead of Google, so a UI test checks the WebView2 hosting
    /// (moves, opacity, the status screens) without reaching Google; <c>signin-blocked</c> and <c>navigation-failed</c>
    /// then simulate those outcomes, <c>window-close</c> has the about:blank page call <c>window.close()</c>, and
    /// <c>external-scheme</c> has a frame of it ask to open another app (<see cref="GoogleRemote.WebViewTestControl"/>).
    /// Any other value counts as <c>about:blank</c>. Null when the switch is off.
    /// </summary>
    public static TestGoogleStart? GoogleStart { get; } = ParseGoogleStart(Environment.GetEnvironmentVariable(GoogleStartVariable));

    /// <summary>
    /// <c>REMOTEVIEW_TEST_WEBVIEW_HOLD=&lt;release file&gt;</c> (GR step 3, re-review m3): the start of every in-app browser
    /// holds right after WebView2 made it — while its control still counts as starting — until that file exists (at most
    /// two minutes), so a UI test can close the tab in that moment (<see cref="GoogleRemote.WebViewControl"/>). Null when
    /// the switch is off.
    /// </summary>
    public static string? WebViewStartHold { get; } = NonEmpty(Environment.GetEnvironmentVariable(WebViewStartHoldVariable));

    /// <summary>
    /// <c>REMOTEVIEW_TEST_ASSEMBLY_LOG=1</c> (GR step 3): every assembly the app loads is logged by name, so a UI test checks
    /// that starting the app, RDP and browser window sessions never load Microsoft.Web.WebView2.* (only an in-app session does).
    /// </summary>
    public static bool AssemblyLog { get; } = IsOn(AssemblyLogVariable);

    /// <summary><c>REMOTEVIEW_TEST_DEVTOOLS=1</c> (GR step 3): the in-app sessions' DevTools are on (always off otherwise).</summary>
    public static bool WebViewDevTools { get; } = IsOn(WebViewDevToolsVariable);

    /// <summary>
    /// <c>REMOTEVIEW_TEST_TAILSCALE=missing|service-stopped|stopped|needs-login|needs-approval|unreadable|&lt;JSON file&gt;</c>
    /// (M8 step 2a, docs/plans/VPN.md §5.7): this PC's Tailscale is described by the test (<see cref="Services.TestTailscale"/>)
    /// — no process is ever started and the real Tailscale of the PC is never read. A path names a file with the output of
    /// <c>tailscale status --json</c> (it goes through the real parser); any other value counts as <c>unreadable</c>. The
    /// component check follows it (<see cref="Services.TestComponentProbe"/>). Null when the switch is off.
    /// </summary>
    public static TestTailscaleSetting? Tailscale { get; } = ParseTailscale(Environment.GetEnvironmentVariable(TailscaleVariable));

    /// <summary>
    /// <c>REMOTEVIEW_TEST_RDP_HOST=on|off|home|unknown</c> (M8 step 2a): what this PC's Remote Desktop check says
    /// (<see cref="Services.TestRemoteDesktopHostProbe"/>), so a snapshot never depends on the PC it runs on. Any other
    /// value counts as <c>unknown</c>. Null when the switch is off.
    /// </summary>
    public static TestRdpHostMode? RdpHost { get; } = ParseRdpHost(Environment.GetEnvironmentVariable(RdpHostVariable));

    private static bool IsOn(string name) => Environment.GetEnvironmentVariable(name) == "1";

    private static TestTailscaleSetting? ParseTailscale(string? value)
    {
        if (NonEmpty(value)?.Trim() is not { } text)
        {
            return null;
        }

        return text.ToUpperInvariant() switch
        {
            "MISSING" => new(TestTailscaleMode.Missing),
            "SERVICE-STOPPED" => new(TestTailscaleMode.ServiceStopped),
            "STOPPED" => new(TestTailscaleMode.Stopped),
            "NEEDS-LOGIN" => new(TestTailscaleMode.NeedsLogin),
            "NEEDS-APPROVAL" => new(TestTailscaleMode.NeedsApproval),

            // A file the UI test wrote (its temporary data folder); a name that is no file reads as unreadable.
            _ when System.IO.Path.IsPathFullyQualified(text) => new(TestTailscaleMode.StatusFile, text),
            _ => new(TestTailscaleMode.Unreadable),
        };
    }

    private static TestRdpHostMode? ParseRdpHost(string? value) => NonEmpty(value)?.Trim().ToUpperInvariant() switch
    {
        null => null,
        "ON" => TestRdpHostMode.On,
        "OFF" => TestRdpHostMode.Off,
        "HOME" => TestRdpHostMode.Home,
        _ => TestRdpHostMode.Unknown,
    };

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static TestGoogleStart? ParseGoogleStart(string? value) => NonEmpty(value)?.Trim().ToUpperInvariant() switch
    {
        null => null,
        "SIGNIN-BLOCKED" => TestGoogleStart.SignInBlocked,
        "NAVIGATION-FAILED" => TestGoogleStart.NavigationFailed,
        "WINDOW-CLOSE" => TestGoogleStart.WindowClose,
        "EXTERNAL-SCHEME" => TestGoogleStart.ExternalScheme,
        _ => TestGoogleStart.Blank,
    };

    private static TestBrowserMode? ParseBrowser(string? value) => NonEmpty(value)?.Trim().ToUpperInvariant() switch
    {
        null => null,
        "FAKE" => TestBrowserMode.Fake,
        "FAKE-NOWINDOW" => TestBrowserMode.FakeNoWindow,
        _ => TestBrowserMode.Missing,
    };

    private static HashSet<RemoteComponent>? ParseComponents(string? value)
    {
        const string Prefix = "missing:";
        if (NonEmpty(value) is not { } text || !text.Trim().StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var components = new HashSet<RemoteComponent>();
        foreach (var name in text.Trim()[Prefix.Length..].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Enum.TryParse<RemoteComponent>(name, ignoreCase: true, out var component) && Enum.IsDefined(component))
            {
                components.Add(component);
            }
        }

        return components;
    }
#else
    /// <summary>Always off in Release builds (see the class remarks).</summary>
    public static bool HostProbe => false;

    /// <summary>Always off in Release builds (see the class remarks).</summary>
    public static string? FileDialogScript => null;

    /// <summary>Always off in Release builds (see the class remarks).</summary>
    public static string? ImportHold => null;

    /// <summary>Always off in Release builds (see the class remarks).</summary>
    public static TestBrowserMode? Browser => null;

    /// <summary>Always off in Release builds (see the class remarks).</summary>
    public static IReadOnlySet<RemoteComponent>? MissingComponents => null;

    /// <summary>Always off in Release builds (see the class remarks).</summary>
    public static string? Clipboard => null;

    /// <summary>Always off in Release builds (see the class remarks).</summary>
    public static TestGoogleStart? GoogleStart => null;

    /// <summary>Always off in Release builds (see the class remarks).</summary>
    public static bool AssemblyLog => false;

    /// <summary>Always off in Release builds (see the class remarks).</summary>
    public static bool WebViewDevTools => false;

    /// <summary>Always off in Release builds (see the class remarks).</summary>
    public static string? WebViewStartHold => null;

    /// <summary>Always off in Release builds (see the class remarks).</summary>
    public static TestTailscaleSetting? Tailscale => null;

    /// <summary>Always off in Release builds (see the class remarks).</summary>
    public static TestRdpHostMode? RdpHost => null;
#endif
}
