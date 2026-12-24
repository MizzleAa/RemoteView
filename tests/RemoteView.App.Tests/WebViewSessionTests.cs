using System.Windows;
using System.Windows.Input;
using Microsoft.Extensions.Logging;
using RemoteView.App.GoogleRemote;
using RemoteView.App.Sessions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Core.Sessions;

namespace RemoteView.App.Tests;

/// <summary>
/// The web control of an in-app session as a test drives it (GR.md §5.7): it records what the session asks for, in order
/// ("Initialize", "Navigate:&lt;address&gt;", "Focus", "Dispose"), and raises the events a WebView2 would — navigation ids
/// count up from 1 like WebView2's. It has no WPF element (unit tests run off an STA thread; the session never needs it).
/// </summary>
internal sealed class FakeWebViewControl : IWebViewControl
{
    private ulong _nextNavigation = 1;

    public event EventHandler<WebViewNavigationStartingEventArgs>? NavigationStarting;

    public event EventHandler? SourceChanged;

    public event EventHandler<WebViewNavigationCompletedEventArgs>? NavigationCompleted;

    public event EventHandler<WebViewProcessFailedEventArgs>? ProcessFailed;

    public event EventHandler<WebViewPermissionRequestedEventArgs>? PermissionRequested;

    public event EventHandler<WebViewNewWindowRequestedEventArgs>? NewWindowRequested;

    public event EventHandler<WebViewKeyEventArgs>? KeyDown;

    public event EventHandler? GotFocus;

    public event EventHandler? LostFocus;

    public event EventHandler? Lost;

    /// <summary>What the session asked for, in order.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>The settings the browser was started with.</summary>
    public WebViewOptions? Options { get; private set; }

    /// <summary>Set to hold the start of the browser until the test completes it; null: it starts at once.</summary>
    public TaskCompletionSource? Starting { get; set; }

    /// <summary>Thrown by the start of the browser.</summary>
    public Exception? StartFailure { get; set; }

    /// <summary>Navigate throws this (the browser is gone).</summary>
    public Exception? NavigateFailure { get; set; }

    /// <summary>Dispose throws this (after it was recorded): something unexpected while the control is let go of.</summary>
    public Exception? DisposeFailure { get; set; }

    public bool IsDisposed { get; private set; }

    public FrameworkElement Element => throw new InvalidOperationException("The fake control has no WPF element.");

    public string? Source { get; private set; }

    /// <summary>The addresses the session navigated to.</summary>
    public IEnumerable<string> Navigations => Calls.Where(call => call.StartsWith("Navigate:", StringComparison.Ordinal)).Select(call => call["Navigate:".Length..]);

    public Task InitializeAsync(WebViewOptions options)
    {
        Calls.Add("Initialize");
        Options = options;
        if (StartFailure is { } failure)
        {
            return Task.FromException(failure);
        }

        return Starting?.Task ?? Task.CompletedTask;
    }

    public void Navigate(string url)
    {
        Calls.Add("Navigate:" + url);
        if (NavigateFailure is { } failure)
        {
            throw failure;
        }
    }

    public void Focus() => Calls.Add("Focus");

    public void Dispose()
    {
        Calls.Add("Dispose");
        IsDisposed = true;
        if (DisposeFailure is { } failure)
        {
            throw failure;
        }
    }

    /// <summary>
    /// A top-level navigation starts (<paramref name="userInitiated"/>: a click or a key in the page); returns its id and
    /// whether the session cancelled it.
    /// </summary>
    public (ulong Id, bool Cancelled) Start(string uri, bool userInitiated = false)
    {
        var args = new WebViewNavigationStartingEventArgs(uri, _nextNavigation++, userInitiated);
        NavigationStarting?.Invoke(this, args);
        return (args.NavigationId, args.Cancel);
    }

    /// <summary>A server redirect of navigation <paramref name="id"/> to <paramref name="uri"/> (same id, like WebView2); whether it was cancelled.</summary>
    public bool Redirect(ulong id, string uri, bool userInitiated = false)
    {
        var args = new WebViewNavigationStartingEventArgs(uri, id, userInitiated, isRedirected: true);
        NavigationStarting?.Invoke(this, args);
        return args.Cancel;
    }

    public void Complete(ulong id, bool success = true, WebPageFailure failure = WebPageFailure.Other) =>
        NavigationCompleted?.Invoke(this, new WebViewNavigationCompletedEventArgs(id, success, success ? WebPageFailure.Other : failure));

    /// <summary>A whole navigation that succeeds (and the address it leaves).</summary>
    public ulong Load(string uri)
    {
        var (id, cancelled) = Start(uri);
        if (!cancelled)
        {
            ShowSource(uri);
        }

        Complete(id, success: !cancelled, failure: WebPageFailure.Canceled);
        return id;
    }

    public void ShowSource(string uri)
    {
        Source = uri;
        SourceChanged?.Invoke(this, EventArgs.Empty);
    }

    public void FailProcess(WebViewProcessFailure failure) => ProcessFailed?.Invoke(this, new WebViewProcessFailedEventArgs(failure, failure.ToString()));

    public bool? AskPermission(string? uri, WebViewPermission permission)
    {
        var args = new WebViewPermissionRequestedEventArgs(uri, permission, permission.ToString());
        PermissionRequested?.Invoke(this, args);
        return args.Allowed;
    }

    /// <summary>The page asks for a new window (<paramref name="userInitiated"/>: after a click or a key); whether the session handled it.</summary>
    public bool AskNewWindow(string? uri, bool userInitiated = true)
    {
        var args = new WebViewNewWindowRequestedEventArgs(uri, userInitiated);
        NewWindowRequested?.Invoke(this, args);
        return args.Handled;
    }

    public bool Press(Key key, ModifierKeys modifiers, bool isRepeat = false)
    {
        var args = new WebViewKeyEventArgs(key, modifiers, isRepeat);
        KeyDown?.Invoke(this, args);
        return args.Handled;
    }

    public void TakeFocus() => GotFocus?.Invoke(this, EventArgs.Empty);

    public void LoseFocus() => LostFocus?.Invoke(this, EventArgs.Empty);

    public void ShutDown() => Lost?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// GR-03, GR-04, GR-08 (docs/plans/GR.md §5.7): the in-app session over a fake web control — the settings before the first
/// navigation, the state of every kind of page (sign-in, refused sign-in, outside the allowed hosts, the web client), the
/// device link it captures, [다시 연결]'s order, the about:blank of [연결 끊기] and closing (and that the control is disposed
/// last, outside its own callback), the permission and new window rules, the focus release key and the focus, and the
/// browser failures. Nothing reaches Google: addresses are made up and never loaded.
/// </summary>
public sealed class WebViewSessionTests
{
    private const string Saved = "rv-test-device-0002efgh";
    private const string SignInPage = "https://accounts.google.com/v3/signin/identifier?continue=rv-query-secret&flowName=GlifWebSignIn";
    private const string RefusedPage = "https://accounts.google.com/v3/signin/rejected?rv-query-secret=1";
    private const string DeviceList = "https://remotedesktop.google.com/access";

    private sealed record Rig(WebViewSession Session, FakeWebViewControl Control, FakeSystemLauncher Launcher, ManualTimeProvider Time, QueuedSynchronizationContext Ui, TestLogger<WebViewSession> Log, List<SessionState> States)
    {
        /// <summary>Opens the session: the browser starts at once and navigates.</summary>
        public void Connect() => Session.Connect();
    }

    private static Rig Create(
        string? deviceId = Saved,
        string? runtime = "159.0.4402.55",
        string? startOverride = null,
        bool devTools = false,
        Action<FakeWebViewControl>? setUp = null)
    {
        var control = new FakeWebViewControl();
        setUp?.Invoke(control);
        var launcher = new FakeSystemLauncher();
        var time = new ManualTimeProvider();
        var ui = new QueuedSynchronizationContext();
        var log = new TestLogger<WebViewSession>();
        var connection = new TestApp().GoogleQuick(deviceId);
        var session = new WebViewSession(connection, _ => control, () => runtime, launcher, startOverride, devTools, time, ui, log);
        var states = new List<SessionState>();
        session.StateChanged += (_, _) => states.Add(session.State);
        return new Rig(session, control, launcher, time, ui, log, states);
    }

    /// <summary>GR-08: every setting is off before anything loads; the user agent is never touched (there is no option for it).</summary>
    [Fact]
    public void Settings_TurnOffPasswordAutosaveAutofillAcceleratorsAndDevTools()
    {
        var rig = Create();

        rig.Connect();

        Assert.Equal(["Initialize", "Navigate:" + TestApp.DeviceLink(Saved)], rig.Control.Calls);
        Assert.Equal(WebViewPolicy.Options(devTools: false), rig.Control.Options);
        Assert.False(rig.Control.Options!.PasswordAutosave);
        Assert.False(rig.Control.Options.GeneralAutofill);
        Assert.False(rig.Control.Options.BrowserAcceleratorKeys);
        Assert.False(rig.Control.Options.DevTools);
        Assert.False(rig.Control.Options.DefaultContextMenus);
        Assert.False(rig.Control.Options.StatusBar);
        Assert.False(rig.Control.Options.ZoomControl);
        Assert.False(rig.Control.Options.PinchZoom);
        Assert.False(rig.Control.Options.SwipeNavigation);
        Assert.False(rig.Control.Options.WebMessages); // n8: no channel from the page to the app.
        Assert.False(rig.Control.Options.HostObjects);
        Assert.Equal(SessionState.Connecting, rig.Session.State);
        Assert.Equal(GoogleRemoteLaunch.InApp, rig.Session.Launch);
        Assert.False(rig.Session.CanBringToFront);
        Assert.False(rig.Session.BringToFront());

        // DevTools only when the (Debug-only) switch asks for them.
        var debug = Create(devTools: true);
        debug.Connect();
        Assert.True(debug.Control.Options!.DevTools);
    }

    [Fact]
    public void Connect_WithoutALink_OpensTheDeviceList()
    {
        var rig = Create(deviceId: null);

        rig.Connect();

        Assert.Equal([DeviceList], rig.Control.Navigations);
        Assert.Null(rig.Session.DeviceUrl);
    }

    [Fact]
    public void NoRuntime_IsWebViewRuntimeMissing_AndNothingStarts()
    {
        var rig = Create(runtime: null);

        rig.Connect();

        Assert.Equal(SessionState.Error, rig.Session.State);
        Assert.Equal(GoogleRemoteProblem.WebViewRuntimeMissing, rig.Session.Problem);
        Assert.Empty(rig.Control.Calls);
        Assert.Equal([SessionState.Connecting, SessionState.Error], rig.States);
    }

    [Fact]
    public void TheBrowserCannotStart_IsWebViewFailed_WithoutTheMessage()
    {
        var rig = Create(setUp: control => control.StartFailure = new InvalidOperationException(@"C:\Users\someone\AppData\Local\RemoteView\WebView2 is locked"));

        rig.Connect();

        Assert.Equal(SessionState.Error, rig.Session.State);
        Assert.Equal(GoogleRemoteProblem.WebViewFailed, rig.Session.Problem);
        Assert.Equal(["Initialize"], rig.Control.Calls);
        Assert.DoesNotContain(rig.Log.Entries, entry => entry.Message.Contains("someone", StringComparison.Ordinal));
        Assert.All(rig.Log.Entries, entry => Assert.Null(entry.Exception));
    }

    /// <summary>The Google sign-in is LoggingOn (input needed, the page is shown); the web client is Connected.</summary>
    [Fact]
    public void SignInPage_IsLoggingOn_ThenTheWebClientIsConnected()
    {
        var rig = Create();
        rig.Connect();

        var (_, cancelled) = rig.Control.Start(SignInPage);
        Assert.False(cancelled);
        Assert.Equal(SessionState.LoggingOn, rig.Session.State);
        Assert.Null(rig.Session.ConnectedAt);

        rig.Control.Start("https://accounts.google.com/v3/signin/challenge/pwd"); // Still signing in: no new state.
        Assert.Equal([SessionState.Connecting, SessionState.LoggingOn], rig.States);

        rig.Control.Load(TestApp.DeviceLink(Saved));
        Assert.Equal(SessionState.Connected, rig.Session.State);
        Assert.Equal(rig.Time.Now, rig.Session.ConnectedAt);
        Assert.Equal(GoogleRemoteProblem.None, rig.Session.Problem);
        Assert.Equal([SessionState.Connecting, SessionState.LoggingOn, SessionState.Connected], rig.States);
    }

    /// <summary>D7: Google's refused sign-in page is SignInBlocked (not cancelled: it is Google's own page, kept hidden).</summary>
    [Fact]
    public void SignInRejectedPage_IsSignInBlocked()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Start(SignInPage);

        var (id, cancelled) = rig.Control.Start(RefusedPage);
        rig.Control.Complete(id);

        Assert.False(cancelled);
        Assert.Equal(SessionState.Error, rig.Session.State);
        Assert.Equal(GoogleRemoteProblem.SignInBlocked, rig.Session.Problem);
        Assert.False(rig.Session.NeedsNewSession);
    }

    /// <summary>
    /// D11: a page outside the allowed hosts (a company sign-in, any other site) is cancelled — UnsupportedPage, with the
    /// host the status screen names (the host only, "http://" in front of an http one; none for an address without a web
    /// host — user decision 2026-12-21 — and none for the app's own host refused only for its port or user name, review fix
    /// n6: its name would read as a host the app does not open).
    /// </summary>
    [Theory]
    [InlineData("https://login.contoso.test/saml/rv-path-secret?rv-query-secret=1", "login.contoso.test")]
    [InlineData("http://remotedesktop.google.com/access", "http://remotedesktop.google.com")] // Refused for being http: the screen says so.
    [InlineData("https://remotedesktop.google.com:8443/access", null)]
    [InlineData("https://rv-user@accounts.google.com/v3/signin/identifier", null)]
    [InlineData("about:blank", null)]
    [InlineData("data:text/html,rv", null)]
    [InlineData("javascript:alert(1)", null)]
    public void Navigation_OutsideTheAllowList_IsCancelled(string uri, string? refusedHost)
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Start(SignInPage);

        var (id, cancelled) = rig.Control.Start(uri);
        rig.Control.Complete(id, success: false, failure: WebPageFailure.Canceled);

        Assert.True(cancelled);
        Assert.Equal(GoogleRemoteProblem.UnsupportedPage, rig.Session.Problem);
        Assert.Equal(SessionState.Error, rig.Session.State);
        Assert.Equal(refusedHost, rig.Session.RefusedHost);

        // On the error screen nothing outside may load either (and the screen stays as it is).
        Assert.True(rig.Control.Start("https://login.contoso.test/next").Cancelled);
        Assert.False(rig.Control.Start("https://accounts.google.com/v3/signin/identifier").Cancelled);
        Assert.Equal(GoogleRemoteProblem.UnsupportedPage, rig.Session.Problem);
        Assert.Equal(refusedHost, rig.Session.RefusedHost);
    }

    /// <summary>
    /// GR-S0 S0-1 (observed 2026-12-21, docs/spikes/GR-S0-results.md §3.1): right after the Google sign-in the page passes
    /// through accounts.youtube.com to set the sign-in cookie. That is part of the sign-in (LoggingOn, not cancelled), so
    /// the sign-in goes on to the device list. Any other YouTube host is still outside.
    /// </summary>
    [Fact]
    public void SignInCookieHost_IsPartOfTheSignIn()
    {
        var rig = Create(deviceId: null);
        rig.Connect();
        rig.Control.Start(SignInPage);

        var (id, cancelled) = rig.Control.Start("https://accounts.youtube.com/accounts/SetSID?ssdc=1&sidt=rv-query-secret&continue=https%3A%2F%2Fremotedesktop.google.com%2Faccess");
        rig.Control.Complete(id);

        Assert.False(cancelled);
        Assert.Equal(SessionState.LoggingOn, rig.Session.State);
        Assert.Equal(GoogleRemoteProblem.None, rig.Session.Problem);
        rig.Control.Load(DeviceList);
        Assert.Equal(SessionState.Connected, rig.Session.State);
        Assert.Equal([SessionState.Connecting, SessionState.LoggingOn, SessionState.Connected], rig.States);
        Assert.DoesNotContain(rig.Log.Entries, entry => entry.Message.Contains("refused", StringComparison.Ordinal));

        var other = Create(deviceId: null);
        other.Connect();
        other.Control.Start(SignInPage);
        Assert.True(other.Control.Start("https://www.youtube.com/").Cancelled);
        Assert.Equal(GoogleRemoteProblem.UnsupportedPage, other.Session.Problem);
        Assert.Equal("www.youtube.com", other.Session.RefusedHost);
    }

    /// <summary>
    /// User decision 2026-12-21: the refused page's host lasts only while its error shows — [다시 연결] forgets it, and a
    /// later problem never shows a stale one.
    /// </summary>
    [Fact]
    public void RefusedHost_IsForgottenWhenTheSessionOpensAgain()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Start(SignInPage);
        Assert.True(rig.Control.Start("https://login.contoso.test/saml?rv-query-secret=1").Cancelled);
        Assert.Equal("login.contoso.test", rig.Session.RefusedHost);

        rig.Session.Reconnect();

        Assert.Equal(SessionState.Connecting, rig.Session.State);
        Assert.Equal(GoogleRemoteProblem.None, rig.Session.Problem);
        Assert.Null(rig.Session.RefusedHost);
        Assert.Equal(TestApp.DeviceLink(Saved), rig.Control.Navigations.Last()); // In the app again, the same control.
        Assert.Single(rig.Control.Calls, call => call == "Initialize");

        var (id, _) = rig.Control.Start(TestApp.DeviceLink(Saved));
        rig.Control.Complete(id, success: false, failure: WebPageFailure.Offline);
        Assert.Equal(GoogleRemoteProblem.NavigationFailed, rig.Session.Problem);
        Assert.Null(rig.Session.RefusedHost);
    }

    [Fact]
    public void FailedNavigation_IsNavigationFailed_WithWhatWentWrong()
    {
        var rig = Create();
        rig.Connect();

        var (id, _) = rig.Control.Start(TestApp.DeviceLink(Saved));
        Assert.Equal(SessionState.Connected, rig.Session.State);
        rig.Control.Complete(id, success: false, failure: WebPageFailure.NameNotResolved);

        Assert.Equal(SessionState.Error, rig.Session.State);
        Assert.Equal(GoogleRemoteProblem.NavigationFailed, rig.Session.Problem);
        Assert.Equal(WebPageFailure.NameNotResolved, rig.Session.PageFailure);
        Assert.Null(rig.Session.ConnectedAt);

        // [다시 연결] starts over (and forgets the failure).
        rig.Session.Reconnect();
        Assert.Equal(SessionState.Connecting, rig.Session.State);
        Assert.Null(rig.Session.PageFailure);
        Assert.Equal(GoogleRemoteProblem.None, rig.Session.Problem);
        Assert.Equal(["Initialize", "Navigate:" + TestApp.DeviceLink(Saved), "Navigate:" + TestApp.DeviceLink(Saved)], rig.Control.Calls);
    }

    /// <summary>A navigation that was replaced by another one (a click while loading) or stopped is no failure.</summary>
    [Fact]
    public void CanceledNavigation_IsNoFailure()
    {
        var rig = Create();
        rig.Connect();
        var (first, _) = rig.Control.Start(DeviceList);
        rig.Control.Start(TestApp.DeviceLink(Saved));

        rig.Control.Complete(first, success: false, failure: WebPageFailure.Canceled);

        Assert.Equal(SessionState.Connected, rig.Session.State);
        Assert.Equal(GoogleRemoteProblem.None, rig.Session.Problem);
    }

    /// <summary>GR-04: the device picked in the device list becomes the session's link (normalized: no query, no fragment).</summary>
    [Fact]
    public void DeviceChosen_CapturesTheNormalizedDeviceUrl()
    {
        var rig = Create(deviceId: null);
        rig.Connect();
        rig.Control.Load(DeviceList);
        Assert.Null(rig.Session.DeviceUrl);
        var raised = rig.States.Count;

        rig.Control.Load(TestApp.DeviceLink("rv-test-device-9999wxyz") + "?rv-query-secret=1#pin");

        Assert.Equal(TestApp.DeviceLink("rv-test-device-9999wxyz"), rig.Session.DeviceUrl);
        Assert.True(rig.States.Count > raised); // StateChanged follows the device.

        // Back at the device list: no device now (the editor of "연결 저장" keeps the saved one then).
        rig.Control.ShowSource(DeviceList);
        Assert.Null(rig.Session.DeviceUrl);

        // A device again; another page of the web client changes nothing.
        rig.Control.ShowSource(TestApp.DeviceLink("rv-test-device-7777abcd"));
        rig.Control.ShowSource("https://remotedesktop.google.com/support");
        Assert.Equal(TestApp.DeviceLink("rv-test-device-7777abcd"), rig.Session.DeviceUrl);
    }

    /// <summary>[다시 연결] (GR.md §5.7): the saved link first, else the device the page showed last, else the device list.</summary>
    [Fact]
    public void Reconnect_OpensTheSavedLink_ThenTheCapturedOne_ThenTheDeviceList()
    {
        var saved = Create(deviceId: Saved);
        saved.Connect();
        saved.Control.Load(TestApp.DeviceLink("rv-test-device-9999wxyz"));
        saved.Session.Reconnect();
        Assert.Equal(TestApp.DeviceLink(Saved), saved.Control.Navigations.Last());

        var captured = Create(deviceId: null);
        captured.Connect();
        captured.Control.Load(TestApp.DeviceLink("rv-test-device-9999wxyz"));
        captured.Control.ShowSource(DeviceList);
        captured.Session.Reconnect();
        Assert.Equal(TestApp.DeviceLink("rv-test-device-9999wxyz"), captured.Control.Navigations.Last());

        var list = Create(deviceId: null);
        list.Connect();
        list.Session.Reconnect();
        Assert.Equal([DeviceList, DeviceList], list.Control.Navigations);
        Assert.Single(list.Control.Calls, call => call == "Initialize"); // The browser starts once.
    }

    /// <summary>[연결 끊기]: Disconnecting while the app's about:blank loads (it is no Outside page), then Disconnected.</summary>
    [Fact]
    public void Disconnect_GoesToAboutBlank_ThenDisconnected()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));

        rig.Session.Disconnect();
        Assert.Equal(SessionState.Disconnecting, rig.Session.State);
        Assert.Equal("Navigate:about:blank", rig.Control.Calls[^1]);

        // A page that still navigates now is stopped.
        Assert.True(rig.Control.Start(DeviceList).Cancelled);

        var (id, cancelled) = rig.Control.Start("about:blank");
        Assert.False(cancelled);
        rig.Control.Complete(id);

        Assert.Equal(SessionState.Disconnected, rig.Session.State);
        Assert.Equal(GoogleRemoteProblem.None, rig.Session.Problem);
        Assert.Null(rig.Session.ConnectedAt);
        Assert.Equal(0, rig.Time.PendingTimers);
        Assert.False(rig.Control.IsDisposed);

        // [다시 연결] opens the device again in the same browser.
        rig.Session.Reconnect();
        Assert.Equal(TestApp.DeviceLink(Saved), rig.Control.Navigations.Last());
        Assert.Single(rig.Control.Calls, call => call == "Initialize");
    }

    /// <summary>
    /// Review fix m2: about:blank did not come and the page is still there — it asked whether to leave and the user stayed
    /// (beforeunload): the session goes on as it was instead of saying Disconnected over a live, hidden page. When the page
    /// leaves after all, its about:blank still ends the session.
    /// </summary>
    [Fact]
    public void Disconnect_ThePageStays_TheSessionGoesOn_UntilThePageLeaves()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));
        var connectedAt = rig.Session.ConnectedAt;

        rig.Session.Disconnect();
        rig.Time.Advance(WebViewSession.DisconnectTimeout);
        Assert.Equal(SessionState.Disconnecting, rig.Session.State); // The tick goes to the UI thread.
        rig.Ui.RunAll();

        Assert.Equal(SessionState.Connected, rig.Session.State);
        Assert.Equal(connectedAt, rig.Session.ConnectedAt);
        Assert.Contains(rig.Log.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("did not leave", StringComparison.Ordinal));

        // The user answers "leave" later: the app's about:blank arrives and the session ends.
        var (blank, cancelled) = rig.Control.Start("about:blank");
        Assert.False(cancelled);
        rig.Control.Complete(blank);
        Assert.Equal(SessionState.Disconnected, rig.Session.State);
        Assert.Null(rig.Session.ConnectedAt);
    }

    /// <summary>m2: a page that stays during the Google sign-in goes on signing in (the sign-in page is shown, so it can be answered).</summary>
    [Fact]
    public void Disconnect_DuringTheSignIn_ThePageStays_TheSignInGoesOn()
    {
        var rig = Create(deviceId: null);
        rig.Connect();
        rig.Control.Load(SignInPage);
        Assert.Equal(SessionState.LoggingOn, rig.Session.State);

        rig.Session.Disconnect();
        rig.Time.Advance(WebViewSession.DisconnectTimeout);
        rig.Ui.RunAll();

        Assert.Equal(SessionState.LoggingOn, rig.Session.State);
    }

    /// <summary>
    /// Re-review m2: [다시 연결] on a connected page, then [취소] while it connects. The progress screen hides the page, so
    /// a question it asks (whether to leave) cannot be answered: at the timeout the session ends — it never goes back to
    /// Connecting, where the next [취소] would only start the same wait again (a loop with no way out but closing the tab).
    /// A page that leaves later still lands on the app's about:blank.
    /// </summary>
    [Fact]
    public void Disconnect_WhileConnecting_ThePageStays_TheSessionEnds()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));
        rig.Session.Reconnect(); // The page is asked to go; it is still there (its question is hidden).
        Assert.Equal(SessionState.Connecting, rig.Session.State);

        rig.Session.Disconnect(); // [취소] on the connecting screen.
        Assert.Equal(SessionState.Disconnecting, rig.Session.State);
        rig.Time.Advance(WebViewSession.DisconnectTimeout);
        rig.Ui.RunAll();

        Assert.Equal(SessionState.Disconnected, rig.Session.State);
        Assert.DoesNotContain(SessionState.Connecting, rig.States.SkipWhile(state => state != SessionState.Disconnecting));
        Assert.Equal(0, rig.Time.PendingTimers);
        Assert.Contains(rig.Log.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("while connecting; the session ends", StringComparison.Ordinal));

        // The page leaves after all: its about:blank is the app's (not refused), and the session stays ended.
        var (blank, cancelled) = rig.Control.Start("about:blank");
        Assert.False(cancelled);
        rig.Control.Complete(blank);
        Assert.Equal(SessionState.Disconnected, rig.Session.State);
        Assert.Equal(GoogleRemoteProblem.None, rig.Session.Problem);

        // [다시 연결] works as usual.
        rig.Session.Reconnect();
        Assert.Equal(SessionState.Connecting, rig.Session.State);
        Assert.Equal(TestApp.DeviceLink(Saved), rig.Control.Navigations.Last());
    }

    /// <summary>m2: when the page is gone (about:blank) or its about:blank is on its way at the timeout, the session ended.</summary>
    [Fact]
    public void Disconnect_AtTheTimeout_ThePageIsGoneOrLeaving_IsDisconnected()
    {
        var gone = Create();
        gone.Connect();
        gone.Control.Load(TestApp.DeviceLink(Saved));
        gone.Session.Disconnect();
        gone.Control.ShowSource("about:blank"); // Its events were lost on the way.
        gone.Time.Advance(WebViewSession.DisconnectTimeout);
        gone.Ui.RunAll();
        Assert.Equal(SessionState.Disconnected, gone.Session.State);

        var leaving = Create();
        leaving.Connect();
        leaving.Control.Load(TestApp.DeviceLink(Saved));
        leaving.Session.Disconnect();
        leaving.Control.Start("about:blank"); // Started, not finished yet.
        leaving.Time.Advance(WebViewSession.DisconnectTimeout);
        leaving.Ui.RunAll();
        Assert.Equal(SessionState.Disconnected, leaving.Session.State);
    }

    /// <summary>[다시 연결] while the browser still starts: it is started once, and only the newest open navigates.</summary>
    [Fact]
    public async Task Reconnect_WhileTheBrowserStarts_StartsItOnce_AndOnlyTheNewestOpenNavigates()
    {
        var rig = Create(setUp: control => control.Starting = new TaskCompletionSource());
        rig.Connect();
        rig.Session.Reconnect();
        Assert.Equal(["Initialize"], rig.Control.Calls);

        rig.Control.Starting!.SetResult();
        await rig.Session.Opening;

        Assert.Equal(["Initialize", "Navigate:" + TestApp.DeviceLink(Saved)], rig.Control.Calls);
        Assert.Equal(SessionState.Connecting, rig.Session.State);
    }

    /// <summary>A browser that could not start is started again by [다시 연결] (the control allows a new start after a failure).</summary>
    [Fact]
    public void BrowserStartFailed_ReconnectStartsItAgain()
    {
        var rig = Create(setUp: control => control.StartFailure = new InvalidOperationException("rv-test"));
        rig.Connect();
        Assert.Equal(GoogleRemoteProblem.WebViewFailed, rig.Session.Problem);
        Assert.False(rig.Session.NeedsNewSession);

        rig.Control.StartFailure = null;
        rig.Session.Reconnect();

        Assert.Equal(["Initialize", "Initialize", "Navigate:" + TestApp.DeviceLink(Saved)], rig.Control.Calls);
        Assert.Equal(SessionState.Connecting, rig.Session.State);
    }

    /// <summary>Before the browser started, [연결 끊기] ends at once and the starting browser never navigates.</summary>
    [Fact]
    public void Disconnect_WhileTheBrowserStarts_EndsAtOnce()
    {
        var rig = Create(setUp: control => control.Starting = new TaskCompletionSource());
        rig.Connect();

        rig.Session.Disconnect();
        rig.Control.Starting!.SetResult();

        Assert.Equal(SessionState.Disconnected, rig.Session.State);
        Assert.Equal(["Initialize"], rig.Control.Calls);
    }

    /// <summary>
    /// Closing (tab, app exit): about:blank first, then — on the UI thread's next turn, never inside the control's own
    /// callback — the control is disposed and the close completes.
    /// </summary>
    [Fact]
    public async Task Close_GoesToAboutBlank_ThenDisposesTheControl()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));

        var close = rig.Session.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.Same(close, rig.Session.CloseAsync(TimeSpan.FromSeconds(5))); // Closing again returns the running close.
        Assert.Equal("Navigate:about:blank", rig.Control.Calls[^1]);
        Assert.False(close.IsCompleted);

        var (id, _) = rig.Control.Start("about:blank");
        rig.Control.Complete(id);
        Assert.False(rig.Control.IsDisposed); // Not inside the callback.
        rig.Ui.RunAll();
        await close;

        Assert.True(rig.Control.IsDisposed);
        Assert.Equal(["Initialize", "Navigate:" + TestApp.DeviceLink(Saved), "Navigate:about:blank", "Dispose"], rig.Control.Calls);
        Assert.Equal(SessionState.Disconnected, rig.Session.State);
        Assert.Equal(0, rig.Time.PendingTimers);

        rig.Session.Dispose();
        Assert.Single(rig.Control.Calls, call => call == "Dispose");
    }

    [Fact]
    public async Task Close_WithoutAnswer_DisposesAfterAShortWait()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));

        var close = rig.Session.CloseAsync(TimeSpan.FromSeconds(5));
        rig.Time.Advance(WebViewSession.CloseNavigationTimeout - TimeSpan.FromMilliseconds(1));
        rig.Ui.RunAll();
        Assert.False(rig.Control.IsDisposed);
        rig.Time.Advance(TimeSpan.FromMilliseconds(1));
        rig.Ui.RunAll();
        await close;

        Assert.True(rig.Control.IsDisposed);
        Assert.True(WebViewSession.CloseNavigationTimeout <= TimeSpan.FromSeconds(1)); // "시간 초과는 짧게"
    }

    [Fact]
    public async Task Close_BeforeTheBrowserStarted_DisposesAtOnce()
    {
        var rig = Create(runtime: null);
        rig.Connect();

        await rig.Session.CloseAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["Dispose"], rig.Control.Calls);
    }

    /// <summary>
    /// Re-review nit: something unexpected while the control is disposed still ends the close — an app exit waits for every
    /// close and must never wait forever. The failure itself is not swallowed (the UI thread's handler logs it).
    /// </summary>
    [Fact]
    public void Close_AnUnexpectedFailureWhileDisposing_StillEndsTheClose()
    {
        var rig = Create(setUp: control => control.DisposeFailure = new NotSupportedException("rv-test"));
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));

        var close = rig.Session.CloseAsync(TimeSpan.FromSeconds(5));
        var (id, _) = rig.Control.Start("about:blank");
        rig.Control.Complete(id);
        Assert.Throws<NotSupportedException>(rig.Ui.RunAll); // Disposing runs on the UI thread's next turn.

        Assert.True(close.IsCompletedSuccessfully);
        Assert.Equal(SessionState.Disconnected, rig.Session.State);
        Assert.Same(close, rig.Session.CloseAsync(TimeSpan.FromSeconds(5)));

        // Disposed while a close still waits for about:blank: that close ends too.
        var other = Create(setUp: control => control.DisposeFailure = new NotSupportedException("rv-test"));
        other.Connect();
        other.Control.Load(TestApp.DeviceLink(Saved));
        var waiting = other.Session.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.False(waiting.IsCompleted);
        Assert.Throws<NotSupportedException>(other.Session.Dispose);
        Assert.True(waiting.IsCompletedSuccessfully);
    }

    /// <summary>D11: only Chrome Remote Desktop may read the clipboard; nothing else is granted, and nothing is asked.</summary>
    [Fact]
    public void Permission_OnlyClipboardReadForTheCrdOrigin()
    {
        var rig = Create();
        rig.Connect();

        Assert.True(rig.Control.AskPermission("https://remotedesktop.google.com/access/session/" + Saved, WebViewPermission.ClipboardRead));
        Assert.False(rig.Control.AskPermission("https://remotedesktop.google.com/access", WebViewPermission.Other));
        Assert.False(rig.Control.AskPermission("https://accounts.google.com/v3/signin", WebViewPermission.ClipboardRead));
        Assert.False(rig.Control.AskPermission("https://remotedesktop.google.com:8443/access", WebViewPermission.ClipboardRead));
        Assert.False(rig.Control.AskPermission(null, WebViewPermission.ClipboardRead));

        var log = string.Join('\n', rig.Log.Entries.Select(entry => entry.Message));
        Assert.Contains("remotedesktop.google.com: allowed", log, StringComparison.Ordinal);
        Assert.DoesNotContain(Saved, log, StringComparison.Ordinal);
    }

    /// <summary>D11: a new window never opens in the app; an https page the user asked for goes to the default browser, anything else nowhere.</summary>
    [Fact]
    public void NewWindow_OpensOnlyHttpsInTheDefaultBrowser()
    {
        var rig = Create();
        rig.Connect();

        Assert.True(rig.Control.AskNewWindow("https://support.google.com/chrome/answer?rv-query-secret=1"));
        foreach (var other in new[] { "http://example.test/", "javascript:alert(1)", null })
        {
            rig.Time.Advance(WebViewPolicy.ExternalOpenInterval);
            Assert.True(rig.Control.AskNewWindow(other));
        }

        Assert.Equal(["https://support.google.com/chrome/answer?rv-query-secret=1"], rig.Launcher.OpenedUrls.Select(url => url.AbsoluteUri));
        Assert.DoesNotContain(rig.Log.Entries, entry => entry.Message.Contains("rv-query-secret", StringComparison.Ordinal));
    }

    /// <summary>
    /// Review fix m1 of 2026-12-21 ("항상 앱 안"): a Chrome Remote Desktop device the user asks for in a new window (a
    /// Ctrl+click or middle click in the device list) is handed to the workspace for a new tab in the app — after the
    /// callback returned, as a normalized link — and never to the default browser. The M3 rules hold: a script on its own,
    /// or a second one within two seconds, hands on nothing. The log has the short id only.
    /// </summary>
    [Fact]
    public void NewWindow_CrdDevice_AsksForAnInAppTab_NeverTheDefaultBrowser()
    {
        var rig = Create(deviceId: null);
        rig.Connect();
        rig.Control.Load(DeviceList);
        var requested = new List<string>();
        rig.Session.DeviceRequested += (_, e) => requested.Add(e.DeviceUrl);

        Assert.True(rig.Control.AskNewWindow(TestApp.DeviceLink("rv-test-device-6666abcd") + "?pli=1&rv-query-secret=1"));

        Assert.Empty(requested); // Not inside the control's callback.
        rig.Ui.RunAll();
        Assert.Equal([TestApp.DeviceLink("rv-test-device-6666abcd")], requested);
        Assert.Empty(rig.Launcher.OpenedUrls);
        Assert.Equal(SessionState.Connected, rig.Session.State);
        Assert.Null(rig.Session.DeviceUrl); // The page itself stays at the device list.

        Assert.True(rig.Control.AskNewWindow(TestApp.DeviceLink("rv-test-device-7777ijkl"))); // Within two seconds.
        rig.Time.Advance(WebViewPolicy.ExternalOpenInterval);
        Assert.True(rig.Control.AskNewWindow(TestApp.DeviceLink("rv-test-device-8888mnop"), userInitiated: false)); // A script.
        rig.Ui.RunAll();
        Assert.Single(requested);
        Assert.Empty(rig.Launcher.OpenedUrls);

        var log = string.Join('\n', rig.Log.Entries.Select(entry => entry.Message));
        Assert.Contains("asked for device …6666abcd in a new window", log, StringComparison.Ordinal);
        Assert.DoesNotContain("rv-test-device", log, StringComparison.Ordinal);
        Assert.DoesNotContain("rv-query-secret", log, StringComparison.Ordinal);

        // A closed session hands on nothing (a request posted before it closed included).
        rig.Time.Advance(WebViewPolicy.ExternalOpenInterval);
        Assert.True(rig.Control.AskNewWindow(TestApp.DeviceLink("rv-test-device-9999qrst")));
        _ = rig.Session.CloseAsync(TimeSpan.FromSeconds(1));
        rig.Ui.RunAll();
        Assert.Single(requested);
    }

    /// <summary>
    /// Review fix m1: another page of the Chrome Remote Desktop site asked for in a new window (the device list, its help)
    /// opens nowhere — one log line with its host and kind — while a page that has nothing to do with Google Remote still
    /// goes to the default browser (an ordinary link).
    /// </summary>
    [Fact]
    public void NewWindow_OtherCrdPage_OpensNothing_AndLogsHostAndPageOnly()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));
        var requested = 0;
        rig.Session.DeviceRequested += (_, _) => requested++;

        Assert.True(rig.Control.AskNewWindow("https://remotedesktop.google.com/access?rv-query-secret=1"));
        rig.Time.Advance(WebViewPolicy.ExternalOpenInterval);
        Assert.True(rig.Control.AskNewWindow("https://remotedesktop.google.com/support/rv-path-secret"));
        rig.Time.Advance(WebViewPolicy.ExternalOpenInterval);
        Assert.True(rig.Control.AskNewWindow("https://remotedesktop.google.com:8443/access/session/rv-test-device-6666abcd"));
        rig.Ui.RunAll();

        Assert.Empty(rig.Launcher.OpenedUrls);
        Assert.Equal(0, requested);
        var lines = rig.Log.Entries.Select(entry => entry.Message).Where(line => line.Contains("Chrome Remote Desktop site was not opened", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, lines.Count);
        Assert.Contains("(remotedesktop.google.com, DeviceList;", lines[0], StringComparison.Ordinal);
        Assert.Contains("(remotedesktop.google.com, OtherAllowed;", lines[1], StringComparison.Ordinal);
        Assert.Contains("(remotedesktop.google.com, Outside;", lines[2], StringComparison.Ordinal);
        var log = string.Join('\n', rig.Log.Entries.Select(entry => entry.Message));
        Assert.DoesNotContain("rv-query-secret", log, StringComparison.Ordinal);
        Assert.DoesNotContain("rv-path-secret", log, StringComparison.Ordinal);
        Assert.DoesNotContain("rv-test-device", log, StringComparison.Ordinal);

        rig.Time.Advance(WebViewPolicy.ExternalOpenInterval);
        Assert.True(rig.Control.AskNewWindow("https://support.google.com/chrome/answer/1"));
        Assert.Equal(["https://support.google.com/chrome/answer/1"], rig.Launcher.OpenedUrls.Select(url => url.AbsoluteUri));
        Assert.Equal(SessionState.Connected, rig.Session.State);
    }

    /// <summary>
    /// Re-review fix of 2026-12-24 (docs/plans/GR.md §9.7): a page of the Chrome Remote Desktop site opens nowhere, so it does
    /// not take the turn of what opens — a device, or an ordinary link, asked for right after it still opens. Such pages
    /// flood nothing either: one log line every two seconds, the ones between are only counted.
    /// </summary>
    [Fact]
    public void NewWindow_OtherCrdPage_TakesNoTurn_TheNextRequestStillOpens()
    {
        const string Help = "https://remotedesktop.google.com/support/rv-path-secret";
        var rig = Create(deviceId: null);
        rig.Connect();
        rig.Control.Load(DeviceList);
        var requested = new List<string>();
        rig.Session.DeviceRequested += (_, e) => requested.Add(e.DeviceUrl);

        Assert.True(rig.Control.AskNewWindow(Help));
        Assert.True(rig.Control.AskNewWindow(TestApp.DeviceLink("rv-test-device-6666abcd"))); // At once.
        rig.Ui.RunAll();
        Assert.Equal([TestApp.DeviceLink("rv-test-device-6666abcd")], requested);

        rig.Time.Advance(WebViewPolicy.ExternalOpenInterval);
        Assert.True(rig.Control.AskNewWindow(Help));
        Assert.True(rig.Control.AskNewWindow("https://support.google.com/chrome/answer/1"));
        Assert.Equal(["https://support.google.com/chrome/answer/1"], rig.Launcher.OpenedUrls.Select(url => url.AbsoluteUri));

        // What did open still has the two seconds to itself (M3).
        Assert.True(rig.Control.AskNewWindow(TestApp.DeviceLink("rv-test-device-7777ijkl")));
        rig.Ui.RunAll();
        Assert.Single(requested);

        for (var i = 0; i < 20; i++)
        {
            Assert.True(rig.Control.AskNewWindow(Help));
        }

        rig.Time.Advance(WebViewPolicy.ExternalOpenInterval);
        Assert.True(rig.Control.AskNewWindow(Help));
        var refused = rig.Log.Entries.Select(entry => entry.Message).Where(line => line.Contains("(remotedesktop.google.com, OtherAllowed;", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, refused.Count);
        Assert.Contains("; 21 dropped before it)", refused[^1], StringComparison.Ordinal); // The device, then twenty of them.
        Assert.DoesNotContain(rig.Log.Entries, entry => entry.Message.Contains("rv-path-secret", StringComparison.Ordinal));
        Assert.Single(requested);
        Assert.Single(rig.Launcher.OpenedUrls);
    }

    /// <summary>
    /// Review fix M3: a page that keeps calling window.open floods nothing — a script on its own opens nothing, and what
    /// the user asked for opens at most once every two seconds. The dropped ones are only counted in the log.
    /// </summary>
    [Fact]
    public void NewWindow_OnlyWhatTheUserAskedFor_AtMostOneEveryTwoSeconds()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));

        for (var i = 0; i < 20; i++)
        {
            Assert.True(rig.Control.AskNewWindow($"https://support.google.com/spam/{i}", userInitiated: false));
        }

        Assert.Empty(rig.Launcher.OpenedUrls);

        Assert.True(rig.Control.AskNewWindow("https://support.google.com/one"));
        Assert.True(rig.Control.AskNewWindow("https://support.google.com/two"));
        rig.Time.Advance(WebViewPolicy.ExternalOpenInterval - TimeSpan.FromMilliseconds(1));
        Assert.True(rig.Control.AskNewWindow("https://support.google.com/three"));
        rig.Time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(rig.Control.AskNewWindow("https://support.google.com/four"));

        Assert.Equal(["https://support.google.com/one", "https://support.google.com/four"], rig.Launcher.OpenedUrls.Select(url => url.AbsoluteUri));
        Assert.Equal(SessionState.Connected, rig.Session.State);

        // The log: the reason of the first one dropped, then counts only — no address, no line per request.
        var log = rig.Log.Entries.Select(entry => entry.Message).ToList();
        Assert.Single(log, line => line.Contains("NotUserInitiated", StringComparison.Ordinal));
        Assert.Contains(log, line => line.Contains("(20 dropped before it)", StringComparison.Ordinal));
        Assert.Contains(log, line => line.Contains("(2 dropped before it)", StringComparison.Ordinal));
        Assert.DoesNotContain(log, line => line.Contains("/spam/", StringComparison.Ordinal));
        Assert.True(log.Count < 15, $"{log.Count} log lines for 24 requests.");
    }

    /// <summary>
    /// Review fix m1: a link the user clicked in the connected web client that leads outside the allowed hosts opens in the
    /// default browser; the navigation is cancelled and the session goes on (no UnsupportedPage over the live page).
    /// </summary>
    [Fact]
    public void UserClickedLinkOutside_WhileConnected_OpensInTheDefaultBrowser_AndTheSessionGoesOn()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));
        var states = rig.States.Count;

        var (id, cancelled) = rig.Control.Start("https://www.example.test/help?rv-query-secret=1", userInitiated: true);
        rig.Control.Complete(id, success: false, failure: WebPageFailure.Canceled);

        Assert.True(cancelled);
        Assert.Equal(SessionState.Connected, rig.Session.State);
        Assert.Equal(GoogleRemoteProblem.None, rig.Session.Problem);
        Assert.Equal(states, rig.States.Count);
        Assert.Equal(["https://www.example.test/help?rv-query-secret=1"], rig.Launcher.OpenedUrls.Select(url => url.AbsoluteUri));
        Assert.DoesNotContain(rig.Log.Entries, entry => entry.Message.Contains("rv-query-secret", StringComparison.Ordinal));

        // Not https: nothing opens, the session still goes on (the click led nowhere).
        rig.Time.Advance(WebViewPolicy.ExternalOpenInterval);
        Assert.True(rig.Control.Start("http://www.example.test/", userInitiated: true).Cancelled);
        Assert.Equal(SessionState.Connected, rig.Session.State);
        Assert.Single(rig.Launcher.OpenedUrls);
    }

    /// <summary>m1: a page outside reached without a click (a script), or during the sign-in (a company sign-in), is still UnsupportedPage.</summary>
    [Fact]
    public void LeavingWithoutAClick_OrDuringTheSignIn_IsStillUnsupportedPage()
    {
        var script = Create();
        script.Connect();
        script.Control.Load(TestApp.DeviceLink(Saved));
        Assert.True(script.Control.Start("https://www.example.test/", userInitiated: false).Cancelled);
        Assert.Equal(GoogleRemoteProblem.UnsupportedPage, script.Session.Problem);
        Assert.Empty(script.Launcher.OpenedUrls);

        var signIn = Create();
        signIn.Connect();
        signIn.Control.Start(SignInPage);
        Assert.True(signIn.Control.Start("https://login.contoso.test/saml", userInitiated: true).Cancelled);
        Assert.Equal(GoogleRemoteProblem.UnsupportedPage, signIn.Session.Problem);
        Assert.Empty(signIn.Launcher.OpenedUrls);
    }

    /// <summary>
    /// D11 with the same navigation id: an allowed page that the server redirects outside is cancelled at the redirect (a
    /// click on it does not count: it is a redirect), and that navigation's failed completion is no NavigationFailed.
    /// </summary>
    [Fact]
    public void RedirectOutside_OfAnAllowedNavigation_IsCancelled_AndItsFailureIgnored()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));

        var (id, cancelled) = rig.Control.Start("https://support.google.com/redirect", userInitiated: true);
        Assert.False(cancelled);
        Assert.True(rig.Control.Redirect(id, "https://evil.example.test/landing?rv-query-secret=1", userInitiated: true));
        rig.Control.Complete(id, success: false, failure: WebPageFailure.ConnectionLost);

        Assert.Equal(SessionState.Error, rig.Session.State);
        Assert.Equal(GoogleRemoteProblem.UnsupportedPage, rig.Session.Problem);
        Assert.Null(rig.Session.PageFailure);
        Assert.Empty(rig.Launcher.OpenedUrls);
    }

    /// <summary>Ctrl+Alt+← / → gives the keyboard back: handled (the page never gets it), the release posted after the key.</summary>
    [Fact]
    public void FocusReleaseKey_IsHandled_AndReleasedAfterTheKeyCallback()
    {
        var rig = Create();
        rig.Connect();
        var released = 0;
        rig.Session.FocusReleased += (_, _) => released++;

        Assert.True(rig.Control.Press(Key.Left, ModifierKeys.Control | ModifierKeys.Alt));
        Assert.Equal(0, released);
        rig.Ui.RunAll();
        Assert.Equal(1, released);

        Assert.True(rig.Control.Press(Key.Right, ModifierKeys.Control | ModifierKeys.Alt, isRepeat: true)); // Handled, not released again.
        Assert.False(rig.Control.Press(Key.Left, ModifierKeys.Control));
        Assert.False(rig.Control.Press(Key.Left, ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift));
        Assert.False(rig.Control.Press(Key.C, ModifierKeys.Control));
        rig.Ui.RunAll();
        Assert.Equal(1, released);
    }

    [Fact]
    public void Focus_FollowsThePage_AndTheSessionGivesItOnceTheBrowserRuns()
    {
        var rig = Create(setUp: control => control.Starting = new TaskCompletionSource());

        rig.Session.FocusSession();
        Assert.DoesNotContain("Focus", rig.Control.Calls); // Nothing to focus yet.

        rig.Connect();
        rig.Control.Starting!.SetResult();
        rig.Session.FocusSession();
        Assert.Contains("Focus", rig.Control.Calls);

        rig.Control.TakeFocus();
        Assert.True(rig.Session.HasFocus);
        rig.Control.LoseFocus();
        Assert.False(rig.Session.HasFocus);
    }

    /// <summary>The browser process ended: WebViewFailed, and the control cannot be used again (a new session reconnects).</summary>
    [Fact]
    public void BrowserProcessExited_IsWebViewFailed_AndNeedsANewSession()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));

        rig.Control.FailProcess(WebViewProcessFailure.BrowserProcessExited);

        Assert.Equal(SessionState.Error, rig.Session.State);
        Assert.Equal(GoogleRemoteProblem.WebViewFailed, rig.Session.Problem);
        Assert.True(rig.Session.NeedsNewSession);

        var calls = rig.Control.Calls.Count;
        rig.Session.Reconnect(); // The workspace starts a new session instead.
        Assert.Equal(calls, rig.Control.Calls.Count);
        Assert.Equal(SessionState.Error, rig.Session.State);
    }

    /// <summary>
    /// Re-review nit (review fix m1): when the browser ends while the page has the keyboard, the error is raised while the
    /// page still counts as focused — the session view then moves the keyboard to the status screen — and only after that
    /// the page stops counting as focused. The same when WPF shut the control down.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BrowserEnded_TheErrorComesWhileThePageStillHasTheFocus(bool shutDown)
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));
        rig.Control.TakeFocus();
        bool? focusedAtTheError = null;
        rig.Session.StateChanged += (_, _) =>
        {
            if (rig.Session.State == SessionState.Error)
            {
                focusedAtTheError ??= rig.Session.HasFocus;
            }
        };

        if (shutDown)
        {
            rig.Control.ShutDown();
        }
        else
        {
            rig.Control.FailProcess(WebViewProcessFailure.BrowserProcessExited);
        }

        Assert.True(focusedAtTheError);
        Assert.False(rig.Session.HasFocus);
        Assert.True(rig.Session.NeedsNewSession);
    }

    [Fact]
    public void RendererEnded_IsWebViewFailed_ButReconnectsInPlace()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));

        rig.Control.FailProcess(WebViewProcessFailure.RenderProcessExited);

        Assert.Equal(GoogleRemoteProblem.WebViewFailed, rig.Session.Problem);
        Assert.False(rig.Session.NeedsNewSession);
        rig.Session.Reconnect();
        Assert.Equal(SessionState.Connecting, rig.Session.State);
        Assert.Equal(TestApp.DeviceLink(Saved), rig.Control.Navigations.Last());
    }

    [Fact]
    public void HelperProcessEnded_IsOnlyLogged()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));

        rig.Control.FailProcess(WebViewProcessFailure.Other);

        Assert.Equal(SessionState.Connected, rig.Session.State);
        Assert.Contains(rig.Log.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("helper process", StringComparison.Ordinal));
    }

    /// <summary>WPF shut the control down (the window it started in closed): WebViewFailed, a new session reconnects.</summary>
    [Fact]
    public void ControlShutDown_IsWebViewFailed_AndNeedsANewSession()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));

        rig.Control.ShutDown();

        Assert.Equal(GoogleRemoteProblem.WebViewFailed, rig.Session.Problem);
        Assert.True(rig.Session.NeedsNewSession);
        Assert.Contains(rig.Log.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("window it started in", StringComparison.Ordinal));
    }

    /// <summary>UI tests (REMOTEVIEW_TEST_GOOGLE_START): about:blank instead of Google, standing for the web client.</summary>
    [Fact]
    public void TestStartPage_IsAboutBlank_AndStandsForTheWebClient()
    {
        var rig = Create(startOverride: "about:blank");
        rig.Connect();

        Assert.Equal(["about:blank"], rig.Control.Navigations);
        var (id, cancelled) = rig.Control.Start("about:blank");
        Assert.False(cancelled);
        Assert.Equal(SessionState.Connected, rig.Session.State);
        rig.Control.Complete(id);
        Assert.Equal(SessionState.Connected, rig.Session.State);

        // A page that goes to about:blank by itself is no app page.
        Assert.True(rig.Control.Start("about:blank").Cancelled);
        Assert.Equal(GoogleRemoteProblem.UnsupportedPage, rig.Session.Problem);

        rig.Session.Reconnect();
        Assert.Equal(["about:blank", "about:blank"], rig.Control.Navigations);
    }

    /// <summary>
    /// Review fix n1: an about:blank the app asked for in an earlier open never counts for a new one — after [다시 연결] a
    /// page that goes to about:blank by itself is an ordinary page outside the allowed hosts.
    /// </summary>
    [Fact]
    public void AnEarlierOpensAboutBlank_IsForgottenAtTheNextOpen()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));
        rig.Session.Disconnect(); // Its about:blank never starts…
        rig.Control.FailProcess(WebViewProcessFailure.RenderProcessExited); // …the renderer ended instead.
        Assert.Equal(GoogleRemoteProblem.WebViewFailed, rig.Session.Problem);

        rig.Session.Reconnect();
        Assert.Equal(SessionState.Connecting, rig.Session.State);

        Assert.True(rig.Control.Start("about:blank").Cancelled);
        Assert.Equal(GoogleRemoteProblem.UnsupportedPage, rig.Session.Problem);
    }

    /// <summary>
    /// Review fix n2: WPF shut the control down while the tab closes (its about:blank will never come): the close finishes
    /// on the UI thread's next turn — not after the about:blank wait — and the page no longer counts as focused.
    /// </summary>
    [Fact]
    public async Task ControlShutDown_WhileClosing_FinishesTheCloseAtOnce()
    {
        var rig = Create();
        rig.Connect();
        rig.Control.Load(TestApp.DeviceLink(Saved));
        rig.Control.TakeFocus();
        Assert.True(rig.Session.HasFocus);

        var close = rig.Session.CloseAsync(TimeSpan.FromSeconds(5));
        rig.Control.ShutDown();
        Assert.False(rig.Session.HasFocus);
        rig.Ui.RunAll();
        await close;

        Assert.True(rig.Control.IsDisposed);
        Assert.True(rig.Session.NeedsNewSession);
        Assert.Equal(0, rig.Time.PendingTimers); // The about:blank wait is gone too.
        Assert.DoesNotContain(rig.Log.Entries, entry => entry.Level == LogLevel.Warning && entry.Message.Contains("window it started in", StringComparison.Ordinal));
    }

    /// <summary>GR-08: logs carry hosts, page kinds and the short device id — never an address, its path, query or fragment.</summary>
    [Fact]
    public void Logs_HaveNoAddressQueryOrFullDeviceId()
    {
        var rig = Create(deviceId: null);
        rig.Connect();
        rig.Control.Start(SignInPage);
        rig.Control.Load(TestApp.DeviceLink("rv-test-device-9999wxyz") + "?rv-query-secret=1#rv-fragment");
        rig.Control.AskPermission("https://remotedesktop.google.com/access?rv-query-secret=2", WebViewPermission.ClipboardRead);
        rig.Control.AskNewWindow("https://support.google.com/answer/1?rv-query-secret=3");
        rig.Control.Start("https://login.contoso.test/path/rv-path-secret?rv-query-secret=4");

        var log = string.Join('\n', rig.Log.Entries.Select(entry => entry.Message));
        Assert.Contains("…9999wxyz", log, StringComparison.Ordinal);
        Assert.Contains("login.contoso.test", log, StringComparison.Ordinal);
        foreach (var secret in new[] { "rv-test-device-9999", "rv-query-secret", "rv-fragment", "rv-path-secret", "/access/session", "signin/identifier", "continue=" })
        {
            Assert.DoesNotContain(secret, log, StringComparison.Ordinal);
        }
    }

    /// <summary>An app without a UI thread context (no dispatcher): nothing waits on the timer thread — the ends are at once.</summary>
    [Fact]
    public async Task WithoutAUiContext_DisconnectAndCloseEndAtOnce()
    {
        var control = new FakeWebViewControl();
        var time = new ManualTimeProvider();
        var session = new WebViewSession(
            new TestApp().GoogleQuick(), _ => control, () => "1", new FakeSystemLauncher(), null, false, time, null, new TestLogger<WebViewSession>());
        session.Connect();
        control.Load(TestApp.DeviceLink());

        session.Disconnect();
        Assert.Equal(SessionState.Disconnected, session.State);
        Assert.Equal(0, time.PendingTimers);

        session.Reconnect();
        await session.CloseAsync(TimeSpan.FromSeconds(5));
        Assert.True(control.IsDisposed);
        Assert.Equal(0, time.PendingTimers);
    }

    [Fact]
    public void Constructor_RefusesAnRdpConnection()
    {
        var rdp = new TestApp().Quick();
        Assert.Throws<ArgumentException>(() => new WebViewSession(
            rdp, _ => new FakeWebViewControl(), () => "1", new FakeSystemLauncher(), null, false, new ManualTimeProvider(), null, new TestLogger<WebViewSession>()));
    }
}
