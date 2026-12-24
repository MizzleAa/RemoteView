using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using RemoteView.App.GoogleRemote;
using RemoteView.App.Sessions;
using RemoteView.Core.Services;

namespace RemoteView.App.Tests;

/// <summary>
/// The pure rules of in-app sessions (GR.md §5.7, D10/D11): what a top-level navigation is, the one permission that is
/// granted, where a new window goes, the focus release key, the WebView2 settings, which failures count — and how the real
/// control turns WebView2's error and failure kinds into the boundary's own (nothing is loaded or started here).
/// </summary>
public sealed class WebViewPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("https://remotedesktop.google.com/access", nameof(WebViewNavigationKind.Allowed), GoogleRemotePage.DeviceList)]
    [InlineData("https://remotedesktop.google.com/access/session/rv-test-device-0001abcd?x=1", nameof(WebViewNavigationKind.Allowed), GoogleRemotePage.DeviceSession)]
    [InlineData("https://remotedesktop.google.com/support", nameof(WebViewNavigationKind.Allowed), GoogleRemotePage.OtherAllowed)]
    [InlineData("https://www.google.com/intl/ko/policies/", nameof(WebViewNavigationKind.Allowed), GoogleRemotePage.OtherAllowed)]
    [InlineData("https://accounts.google.com/v3/signin/identifier?continue=x", nameof(WebViewNavigationKind.SignIn), GoogleRemotePage.SignIn)]
    [InlineData("https://accounts.google.com/v3/signin/rejected", nameof(WebViewNavigationKind.SignInRejected), GoogleRemotePage.SignInRejected)]
    [InlineData("https://accounts.google.com/signin/rejected/", nameof(WebViewNavigationKind.SignInRejected), GoogleRemotePage.SignInRejected)]
    [InlineData("http://remotedesktop.google.com/access", nameof(WebViewNavigationKind.Outside), GoogleRemotePage.Outside)]
    [InlineData("https://login.contoso.test/saml", nameof(WebViewNavigationKind.Outside), GoogleRemotePage.Outside)]
    [InlineData("https://remotedesktop.google.com.contoso.test/access", nameof(WebViewNavigationKind.Outside), GoogleRemotePage.Outside)]
    [InlineData("about:blank", nameof(WebViewNavigationKind.Outside), GoogleRemotePage.Outside)]
    [InlineData("data:text/html,x", nameof(WebViewNavigationKind.Outside), GoogleRemotePage.Outside)]
    [InlineData("javascript:alert(1)", nameof(WebViewNavigationKind.Outside), GoogleRemotePage.Outside)]
    [InlineData("file:///C:/Windows/win.ini", nameof(WebViewNavigationKind.Outside), GoogleRemotePage.Outside)]
    public void Navigation_ClassifiesTheTopLevelPage(string uri, string kindName, GoogleRemotePage page)
    {
        var kind = Enum.Parse<WebViewNavigationKind>(kindName);
        var navigation = WebViewPolicy.Navigation(uri, isAppPage: false);

        Assert.Equal(kind, navigation.Kind);
        Assert.Equal(page, navigation.Page);
        Assert.Equal(kind == WebViewNavigationKind.Outside, navigation.Cancel);
    }

    /// <summary>The app's own about:blank is recognized before the page is classified (Classify calls it Outside).</summary>
    [Fact]
    public void Navigation_TheAppsOwnAboutBlank_IsTheAppPage()
    {
        var navigation = WebViewPolicy.Navigation("about:blank", isAppPage: true);
        Assert.Equal(WebViewNavigationKind.AppPage, navigation.Kind);
        Assert.False(navigation.Cancel);
        Assert.Equal(WebViewNavigationKind.AppPage, WebViewPolicy.Navigation("ABOUT:BLANK", isAppPage: true).Kind);

        // Only about:blank: anything else the app waits for is still classified.
        Assert.Equal(WebViewNavigationKind.Outside, WebViewPolicy.Navigation("https://login.contoso.test/", isAppPage: true).Kind);
        Assert.Equal(WebViewNavigationKind.Allowed, WebViewPolicy.Navigation(GoogleRemoteLink.AccessUrl, isAppPage: true).Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not an address")]
    public void Navigation_UnreadableAddress_IsOutside(string? uri)
    {
        var navigation = WebViewPolicy.Navigation(uri, isAppPage: false);
        Assert.Equal(WebViewNavigationKind.Outside, navigation.Kind);
        Assert.True(navigation.Cancel);
    }

    [Fact]
    public void Navigation_TellsTheLogTheHostOnly()
    {
        Assert.Equal("accounts.google.com", WebViewPolicy.Navigation("https://accounts.google.com/v3/signin/identifier?continue=secret#x", false).Host);
        Assert.Equal("data:", WebViewPolicy.Navigation("data:text/html,secret", false).Host);
        Assert.Equal("javascript:", WebViewPolicy.HostForLog("javascript:secret()"));
        Assert.Equal("(unreadable)", WebViewPolicy.HostForLog("secret text"));
        Assert.Equal("remotedesktop.google.com", WebViewPolicy.HostForLog(new Uri("https://REMOTEDESKTOP.google.com/access/session/secret?q=1")));
    }

    /// <summary>
    /// User decision 2026-12-21: the status screen names a page the session did not open by its host — the host name only
    /// (ASCII; punycode for an international name, so a look-alike shows as what it is), the value the log has. Never the
    /// user name, port, path, query or fragment; nothing for an address without a web host. An http address keeps
    /// "http://" in front: the app opens https only, and the bare name may be one it opens.
    /// </summary>
    [Theory]
    [InlineData("https://accounts.youtube.com.example.test/accounts/SetSID?rv-query-secret=1#rv-fragment", "accounts.youtube.com.example.test")]
    [InlineData("https://rv-user:rv-secret@login.contoso.test:8443/saml/rv-path-secret?rv-query-secret=1", "login.contoso.test")]
    [InlineData("https://LOGIN.Contoso.TEST/", "login.contoso.test")]
    [InlineData("https://www.youtube.com/watch?v=rv-query-secret", "www.youtube.com")]
    [InlineData("https://accounts.y\u043Eutube.com/accounts/SetSID", "accounts.xn--yutube-wqf.com")] // Cyrillic о
    [InlineData("http://remotedesktop.google.com/access?rv-query-secret=1", "http://remotedesktop.google.com")]
    [InlineData("HTTP://rv-user@Login.Contoso.Test:8080/rv-path-secret", "http://login.contoso.test")]
    [InlineData("about:blank", null)]
    [InlineData("data:text/html,rv-secret", null)]
    [InlineData("javascript:alert('rv-secret')", null)]
    [InlineData("file:///C:/rv-secret/x.html", null)]
    [InlineData("mailto:rv-test@example.invalid", null)]
    [InlineData("not an address", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void RefusedHost_IsTheHostNameOnly(string? uri, string? host)
    {
        var refused = WebViewPolicy.RefusedHost(uri);

        Assert.Equal(host, refused);
        if (refused is not null)
        {
            // The name the log has (after "http://" for an http address), and nothing that only the address had.
            Assert.EndsWith(WebViewPolicy.HostForLog(uri), refused, StringComparison.Ordinal);
            foreach (var hidden in new[] { "rv-user", "rv-secret", "8443", "8080", "SetSID", "rv-path-secret", "rv-query-secret", "rv-fragment", "?", "#", "@" })
            {
                Assert.DoesNotContain(hidden, refused, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    /// Review fix n6 of 2026-12-21: a host the app does open (the allow list), refused only for the port or the user name
    /// of the address, is not named — "remotedesktop.google.com 페이지는 앱 안에서 열지 않습니다" would be wrong — so the
    /// status screen says the general text. Not on the allow list, or http: named as before.
    /// </summary>
    [Theory]
    [InlineData("https://remotedesktop.google.com:8443/access/session/rv-test-device-0001abcd", null)]
    [InlineData("https://rv-user@remotedesktop.google.com/access", null)]
    [InlineData("https://rv-user:rv-secret@accounts.google.com:444/v3/signin/identifier", null)]
    [InlineData("https://accounts.youtube.com:8443/accounts/SetSID", null)]
    [InlineData("https://www.google.com:8080/", null)]
    [InlineData("https://remotedesktop.google.com/access", null)] // Not refused at all — and never named.
    [InlineData("https://login.contoso.test:8443/saml", "login.contoso.test")]
    [InlineData("https://rv-user@www.youtube.com/", "www.youtube.com")]
    [InlineData("http://remotedesktop.google.com:8080/access", "http://remotedesktop.google.com")]
    public void RefusedHost_AnAllowedHostRefusedForItsPortOrUserName_IsNotNamed(string uri, string? host) =>
        Assert.Equal(host, WebViewPolicy.RefusedHost(uri));

    /// <summary>
    /// Review fix m1 of 2026-12-21 ("항상 앱 안"): where a page's new window goes. A Chrome Remote Desktop device (its link
    /// normalizes — query and fragment dropped) is a new tab in the app; another http(s) page of that site opens nowhere
    /// (its kind for the log, the host only); anything else is the default browser's, by the M3 rules.
    /// </summary>
    [Theory]
    [InlineData("https://remotedesktop.google.com/access/session/rv-test-device-0001abcd?pli=1#x", nameof(WebViewNewWindowKind.CrdDevice), "https://remotedesktop.google.com/access/session/rv-test-device-0001abcd", GoogleRemotePage.DeviceSession)]
    [InlineData("https://REMOTEDESKTOP.google.com/access/session/rv-test-device-0001abcd/", nameof(WebViewNewWindowKind.CrdDevice), "https://remotedesktop.google.com/access/session/rv-test-device-0001abcd", GoogleRemotePage.DeviceSession)]
    [InlineData("https://remotedesktop.google.com/access", nameof(WebViewNewWindowKind.CrdPage), null, GoogleRemotePage.DeviceList)]
    [InlineData("https://remotedesktop.google.com/support", nameof(WebViewNewWindowKind.CrdPage), null, GoogleRemotePage.OtherAllowed)]
    [InlineData("http://remotedesktop.google.com/access/session/rv-test-device-0001abcd", nameof(WebViewNewWindowKind.CrdPage), null, GoogleRemotePage.Outside)]
    [InlineData("https://remotedesktop.google.com:8443/access/session/rv-test-device-0001abcd", nameof(WebViewNewWindowKind.CrdPage), null, GoogleRemotePage.Outside)]
    [InlineData("https://support.google.com/chrome/answer/1", nameof(WebViewNewWindowKind.Other), null, null)]
    [InlineData("https://remotedesktop.google.com.contoso.test/access/session/rv-test-device-0001abcd", nameof(WebViewNewWindowKind.Other), null, null)]
    [InlineData("javascript:alert(1)", nameof(WebViewNewWindowKind.Other), null, null)]
    [InlineData(null, nameof(WebViewNewWindowKind.Other), null, null)]
    public void NewWindow_CrdDeviceIsAnInAppTab_OtherCrdPagesNothing_OthersTheDefaultBrowser(string? uri, string kindName, string? deviceUrl, GoogleRemotePage? page)
    {
        var target = WebViewPolicy.NewWindow(uri);

        Assert.Equal(Enum.Parse<WebViewNewWindowKind>(kindName), target.Kind);
        Assert.Equal(deviceUrl, target.DeviceUrl);
        Assert.Equal(page, target.Page);
        Assert.Equal(target.Kind == WebViewNewWindowKind.Other ? null : "remotedesktop.google.com", target.Host);
    }

    /// <summary>D11: only https://remotedesktop.google.com (default port) may read the clipboard; everything else is denied.</summary>
    [Theory]
    [InlineData("https://remotedesktop.google.com/access/session/x", nameof(WebViewPermission.ClipboardRead), true)]
    [InlineData("https://RemoteDesktop.Google.com/", nameof(WebViewPermission.ClipboardRead), true)]
    [InlineData("https://remotedesktop.google.com/access", nameof(WebViewPermission.Other), false)]
    [InlineData("https://remotedesktop.google.com:444/access", nameof(WebViewPermission.ClipboardRead), false)]
    [InlineData("http://remotedesktop.google.com/access", nameof(WebViewPermission.ClipboardRead), false)]
    [InlineData("https://user@remotedesktop.google.com/access", nameof(WebViewPermission.ClipboardRead), false)]
    [InlineData("https://accounts.google.com/", nameof(WebViewPermission.ClipboardRead), false)]
    [InlineData("https://remotedesktop.google.com.contoso.test/", nameof(WebViewPermission.ClipboardRead), false)]
    [InlineData(null, nameof(WebViewPermission.ClipboardRead), false)]
    public void Permission_OnlyClipboardReadForTheCrdOrigin(string? uri, string permission, bool allowed) =>
        Assert.Equal(allowed, WebViewPolicy.AllowsPermission(uri, Enum.Parse<WebViewPermission>(permission)));

    /// <summary>D11 (review fix M3): only an https page goes to the default browser; nothing else opens anywhere.</summary>
    [Theory]
    [InlineData("https://support.google.com/chrome/?hl=ko", true)]
    [InlineData("http://support.google.com/", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///C:/Windows/win.ini", false)]
    [InlineData("https://user:secret@support.google.com/", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void ExternalOpen_OnlyHttps(string? uri, bool opens)
    {
        var decision = WebViewPolicy.ExternalOpen(uri, isUserInitiated: true, Now, lastOpened: null);
        Assert.Equal(opens, decision.Target is not null);
        Assert.Equal(opens ? WebViewExternalOpenRefusal.None : WebViewExternalOpenRefusal.NotHttps, decision.Refusal);
    }

    /// <summary>M3: a script on its own (window.open without a click or a key) never reaches the default browser.</summary>
    [Fact]
    public void ExternalOpen_OnlyWhatTheUserAskedFor()
    {
        var decision = WebViewPolicy.ExternalOpen("https://support.google.com/", isUserInitiated: false, Now, lastOpened: null);

        Assert.Null(decision.Target);
        Assert.Equal(WebViewExternalOpenRefusal.NotUserInitiated, decision.Refusal);
    }

    /// <summary>M3: at most one every two seconds per session (a clock that went back does not hold it up).</summary>
    [Fact]
    public void ExternalOpen_AtMostOneEveryTwoSeconds()
    {
        const string Page = "https://support.google.com/";
        Assert.Equal(TimeSpan.FromSeconds(2), WebViewPolicy.ExternalOpenInterval);

        Assert.Equal(WebViewExternalOpenRefusal.TooSoon, WebViewPolicy.ExternalOpen(Page, true, Now, lastOpened: Now).Refusal);
        Assert.Equal(WebViewExternalOpenRefusal.TooSoon, WebViewPolicy.ExternalOpen(Page, true, Now + TimeSpan.FromMilliseconds(1999), lastOpened: Now).Refusal);
        Assert.Equal(new Uri(Page), WebViewPolicy.ExternalOpen(Page, true, Now + TimeSpan.FromSeconds(2), lastOpened: Now).Target);
        Assert.Equal(new Uri(Page), WebViewPolicy.ExternalOpen(Page, true, Now - TimeSpan.FromMinutes(5), lastOpened: Now).Target);

        // The reasons come in this order: not https, not asked for, too soon.
        Assert.Equal(WebViewExternalOpenRefusal.NotHttps, WebViewPolicy.ExternalOpen("http://x.test/", false, Now, Now).Refusal);
        Assert.Equal(WebViewExternalOpenRefusal.NotUserInitiated, WebViewPolicy.ExternalOpen(Page, false, Now, Now).Refusal);
    }

    [Theory]
    [InlineData(Key.Left, ModifierKeys.Control | ModifierKeys.Alt, true)]
    [InlineData(Key.Right, ModifierKeys.Control | ModifierKeys.Alt, true)]
    [InlineData(Key.Left, ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift, false)]
    [InlineData(Key.Right, ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows, false)]
    [InlineData(Key.Left, ModifierKeys.Control, false)]
    [InlineData(Key.Left, ModifierKeys.Alt, false)]
    [InlineData(Key.Up, ModifierKeys.Control | ModifierKeys.Alt, false)]
    [InlineData(Key.Delete, ModifierKeys.Control | ModifierKeys.Alt, false)]
    public void FocusReleaseKey_IsCtrlAltLeftOrRight(Key key, ModifierKeys modifiers, bool releases) =>
        Assert.Equal(releases, WebViewPolicy.IsFocusReleaseKey(key, modifiers));

    /// <summary>
    /// D10: everything off before the first navigation — also the page's channels to the app (web messages, host objects,
    /// review fix n8); DevTools only when asked for (a Debug-only switch).
    /// </summary>
    [Fact]
    public void Options_TurnEverythingOff_ButDevToolsWhenAsked()
    {
        var options = WebViewPolicy.Options(devTools: false);
        Assert.Equal(new WebViewOptions(false, false, false, false, false, false, false, false, false, false, false), options);
        Assert.False(options.WebMessages);
        Assert.False(options.HostObjects);
        Assert.True(WebViewPolicy.Options(devTools: true).DevTools);
        Assert.Equal(options with { DevTools = true }, WebViewPolicy.Options(devTools: true));
    }

    [Fact]
    public void Failures_CanceledIsNone_AndOnlyTheBrowserProcessNeedsANewControl()
    {
        Assert.False(WebViewPolicy.IsPageFailure(WebPageFailure.Canceled));
        Assert.All(Enum.GetValues<WebPageFailure>().Where(failure => failure != WebPageFailure.Canceled), failure => Assert.True(WebViewPolicy.IsPageFailure(failure)));

        Assert.True(WebViewPolicy.EndsThePage(WebViewProcessFailure.BrowserProcessExited));
        Assert.True(WebViewPolicy.EndsThePage(WebViewProcessFailure.RenderProcessExited));
        Assert.True(WebViewPolicy.EndsThePage(WebViewProcessFailure.RenderProcessUnresponsive));
        Assert.False(WebViewPolicy.EndsThePage(WebViewProcessFailure.Other));
        Assert.Equal([WebViewProcessFailure.BrowserProcessExited], Enum.GetValues<WebViewProcessFailure>().Where(WebViewPolicy.NeedsNewControl));
    }

    /// <summary>The real control's mapping of WebView2's kinds (every value has an answer; the status screen can say each one).</summary>
    [Fact]
    public void WebViewControl_MapsWebView2ErrorsAndFailures()
    {
        Assert.Equal(WebPageFailure.Canceled, WebViewControl.Failure(CoreWebView2WebErrorStatus.OperationCanceled));
        Assert.Equal(WebPageFailure.Offline, WebViewControl.Failure(CoreWebView2WebErrorStatus.Disconnected));
        Assert.Equal(WebPageFailure.NameNotResolved, WebViewControl.Failure(CoreWebView2WebErrorStatus.HostNameNotResolved));
        Assert.Equal(WebPageFailure.CannotConnect, WebViewControl.Failure(CoreWebView2WebErrorStatus.ServerUnreachable));
        Assert.Equal(WebPageFailure.Timeout, WebViewControl.Failure(CoreWebView2WebErrorStatus.Timeout));
        Assert.Equal(WebPageFailure.ConnectionLost, WebViewControl.Failure(CoreWebView2WebErrorStatus.ConnectionReset));
        Assert.Equal(WebPageFailure.Certificate, WebViewControl.Failure(CoreWebView2WebErrorStatus.CertificateExpired));
        Assert.Equal(WebPageFailure.Authentication, WebViewControl.Failure(CoreWebView2WebErrorStatus.ValidProxyAuthenticationRequired));
        Assert.Equal(WebPageFailure.Other, WebViewControl.Failure(CoreWebView2WebErrorStatus.Unknown));
        Assert.All(Enum.GetValues<CoreWebView2WebErrorStatus>(), status => Assert.True(Enum.IsDefined(WebViewControl.Failure(status))));

        Assert.Equal(WebViewProcessFailure.BrowserProcessExited, WebViewControl.Failure(CoreWebView2ProcessFailedKind.BrowserProcessExited));
        Assert.Equal(WebViewProcessFailure.RenderProcessExited, WebViewControl.Failure(CoreWebView2ProcessFailedKind.RenderProcessExited));
        Assert.Equal(WebViewProcessFailure.RenderProcessUnresponsive, WebViewControl.Failure(CoreWebView2ProcessFailedKind.RenderProcessUnresponsive));
        Assert.Equal(WebViewProcessFailure.Other, WebViewControl.Failure(CoreWebView2ProcessFailedKind.GpuProcessExited));
        Assert.Equal(WebViewProcessFailure.Other, WebViewControl.Failure(CoreWebView2ProcessFailedKind.FrameRenderProcessExited));
    }

    /// <summary>
    /// Review fix M4: letting go of a closed browser's events throws (0x8007139F → InvalidOperationException, or a
    /// COMException); every other event is still let go of, and the WPF control is disposed and counted as gone anyway.
    /// </summary>
    [Fact]
    public void Teardown_GoesOnPastAClosedBrowser_AndAlwaysFinishes()
    {
        var ran = new List<string>();
        var failures = new List<Exception>();
        var finished = 0;

        WebViewControl.Teardown(
            [
                () => ran.Add("first"),
                () => throw new InvalidOperationException("closed", new COMException("gone", unchecked((int)0x8007139F))),
                () => throw new COMException("gone"),
                () => ran.Add("last"),
            ],
            () => finished++,
            failures.Add);

        Assert.Equal(["first", "last"], ran);
        Assert.Equal(2, failures.Count);
        Assert.Equal(1, finished);
    }

    /// <summary>M4: anything else that fails still ends in disposing the control — and is not swallowed.</summary>
    [Fact]
    public void Teardown_AnUnexpectedFailure_StillFinishes_AndIsRethrown()
    {
        var finished = 0;

        Assert.Throws<ArgumentException>(() => WebViewControl.Teardown([() => throw new ArgumentException("unexpected")], () => finished++, _ => { }));

        Assert.Equal(1, finished);
    }

    /// <summary>Review fix m6: when reading a navigation or deciding about it fails, the navigation is stopped (fail-closed).</summary>
    [Fact]
    public void NavigationDecision_IsFailClosed()
    {
        var failures = new List<Exception>();
        var allowed = new WebViewNavigationStartingEventArgs("https://remotedesktop.google.com/access", 1);

        Assert.False(WebViewControl.ShouldCancel(() => allowed, (_, _) => { }, this, failures.Add));
        Assert.False(WebViewControl.ShouldCancel(() => allowed, decide: null, this, failures.Add));
        Assert.True(WebViewControl.ShouldCancel(() => allowed, (_, e) => e.Cancel = true, this, failures.Add));
        Assert.Empty(failures);

        Assert.True(WebViewControl.ShouldCancel(() => allowed, (_, _) => throw new NullReferenceException(), this, failures.Add));
        Assert.True(WebViewControl.ShouldCancel(() => throw new COMException("unreadable"), (_, _) => { }, this, failures.Add));
        Assert.Equal(2, failures.Count);
    }

    /// <summary>
    /// D14: what loads WebView2 is never inlined into what starts with the app (the factory's control maker, the runtime
    /// calls of the environment provider) — the JIT would load Microsoft.Web.WebView2.* with the caller otherwise.
    /// </summary>
    [Fact]
    public void WebView2Calls_AreNeverInlined()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var maker = typeof(GoogleRemoteSessionFactory).GetMethod("NewWebViewControl", all);
        Assert.NotNull(maker);
        Assert.True(maker.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining), "GoogleRemoteSessionFactory.NewWebViewControl must be NoInlining.");

        var runtimeCalls = typeof(WebViewRuntime).GetMethods(all);
        Assert.Equal(["AvailableVersion", "BrowserVersion", "CreateEnvironmentAsync"], runtimeCalls.Select(method => method.Name).Order(StringComparer.Ordinal));
        Assert.All(runtimeCalls, method => Assert.True(method.MethodImplementationFlags.HasFlag(MethodImplAttributes.NoInlining), $"WebViewRuntime.{method.Name} must be NoInlining."));
    }
}
