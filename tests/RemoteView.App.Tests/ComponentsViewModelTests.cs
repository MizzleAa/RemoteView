using RemoteView.App.Resources;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.App.Tests;

/// <summary>
/// GR-06, D9, DESIGN-SYSTEM §3.2 '구성 요소 상세' (order and weight since GR.md §9, 2026-12-21 "항상 앱 안"): the WebView2
/// runtime first and the only needed component, the browsers (emergency "브라우저로 열기" only) and this PC's host optional;
/// every component's state, version and purpose, the official page of a missing one (opened only through the launcher,
/// never downloaded), [다시 확인] in the background, and the footer saying whether Google Remote opens in the app.
/// </summary>
public sealed class ComponentsViewModelTests
{
    [Fact]
    public void Rows_WebView2First_BrowsersAndHostOptional()
    {
        var app = new TestApp(); // WebView2, Edge and Chrome installed, Chrome is the default browser, no CRD host.

        var modal = app.CreateComponents();

        Assert.Equal("Modal.Components", modal.AutomationId);
        Assert.Equal(ModalSize.Small, modal.Size);
        Assert.Equal("필요한 구성 요소", modal.Title);
        Assert.Equal(
            [RemoteComponent.WebView2Runtime, RemoteComponent.Edge, RemoteComponent.Chrome, RemoteComponent.ChromeRemoteDesktopHost],
            modal.Rows.Select(row => row.Component));

        var runtime = modal.Rows[0];
        Assert.Equal("WebView2 런타임", runtime.Name);
        Assert.Equal(ComponentRowState.Installed, runtime.State);
        Assert.Equal("159.0.4402.55", runtime.VersionText);
        Assert.Equal("필수 — 앱 안에서 열 때", runtime.Purpose);
        Assert.False(runtime.ShowsLink);
        Assert.Equal("Modal.Components.Row.WebView2Runtime", runtime.AutomationId);

        var edge = modal.Rows[1];
        Assert.Equal("Microsoft Edge", edge.Name);
        Assert.Equal(ComponentRowState.Installed, edge.State);
        Assert.Equal("159.0.4402.55", edge.VersionText);
        Assert.Equal("선택 — 비상용 '브라우저로 열기'에만 필요", edge.Purpose);
        Assert.False(edge.ShowsLink);
        Assert.Null(edge.Note);
        Assert.Equal("Modal.Components.Row.Edge", edge.AutomationId);

        var chrome = modal.Rows[2];
        Assert.Equal("Google Chrome", chrome.Name);
        Assert.Equal(ComponentRowState.Installed, chrome.State);
        Assert.Equal("선택 — 비상용 '브라우저로 열기'에만 필요", chrome.Purpose);

        var host = modal.Rows[3];
        Assert.Equal("이 PC의 Chrome 원격 데스크톱 호스트", host.Name);
        Assert.Equal(ComponentRowState.Optional, host.State);
        Assert.Equal("없음", host.VersionText);
        Assert.Equal("선택 — 이 PC에 원격으로 접속하게 할 때만 필요", host.Purpose);
        Assert.Equal("설정 페이지 열기", host.LinkText);
        Assert.Equal("winget install Google.ChromeRemoteDesktopHost로도 설치할 수 있습니다.", host.Note);
        Assert.Equal("Modal.Components.Download.ChromeRemoteDesktopHost", host.LinkAutomationId);

        Assert.Equal("앱 안에서 열 수 있습니다", modal.FooterNote);
    }

    /// <summary>The WebView2 runtime is the needed component: missing, it is an error row with its page, and the footer says so.</summary>
    [Fact]
    public void RuntimeMissing_IsTheNeededRow_AndTheFooterSaysSo()
    {
        var app = new TestApp();
        app.Components.Set(RemoteComponent.WebView2Runtime, false);

        var modal = app.CreateComponents();

        var runtime = modal.Rows[0];
        Assert.Equal(RemoteComponent.WebView2Runtime, runtime.Component);
        Assert.Equal(ComponentRowState.Missing, runtime.State);
        Assert.Equal("없음", runtime.VersionText);
        Assert.Equal("다운로드 페이지", runtime.LinkText);
        Assert.Equal("Modal.Components.Download.WebView2Runtime", runtime.LinkAutomationId);
        Assert.Equal("앱 안에서 열 수 없습니다", modal.FooterNote);
    }

    /// <summary>
    /// M8 (docs/plans/VPN.md D3, 2nd step): the modal detects only the components it shows — Google Remote's. Tailscale has
    /// no row here (its row is in the settings' '외부 접속'), so neither opening nor [다시 확인] reads its keys.
    /// </summary>
    [Fact]
    public async Task Detect_ReadsOnlyTheComponentsItShows()
    {
        var app = new TestApp();

        var modal = app.CreateComponents();
        await modal.RecheckCommand.ExecuteAsync(null);

        Assert.DoesNotContain(RemoteComponent.Tailscale, app.Components.Probed);
        Assert.Equal(ComponentsViewModel.Shown.Order(), app.Components.Probed.Distinct().Order());
        Assert.Equal(ComponentsViewModel.Shown, modal.Rows.Select(row => row.Component));
    }

    [Fact]
    public void Footer_IsCloseWithRecheckThatKeepsTheModalOpen()
    {
        var modal = new TestApp().CreateComponents();

        Assert.Equal(Strings.Common_Close, modal.PrimaryText);
        Assert.Equal("다시 확인", modal.SecondaryText);
        Assert.Same(modal.RecheckCommand, modal.SecondaryCommand);
    }

    /// <summary>
    /// GR.md §9: neither browser is needed any more (only the emergency "브라우저로 열기" opens one) — missing ones are
    /// optional rows with their pages, never errors, and Google Remote still opens in the app. A browser an older build
    /// stored in the settings (here Edge) is not read: it is not needed either.
    /// </summary>
    [Fact]
    public void NeitherBrowser_BothAreOptional_WhateverTheOldSettingSaid()
    {
        var app = new TestApp();
        app.SettingsStore.Stored = new AppSettings { GoogleRemoteBrowser = BrowserPreference.Edge };
        app.Settings.Load();
        app.Components.Set(RemoteComponent.Edge, false);
        app.Components.Set(RemoteComponent.Chrome, false);

        var modal = app.CreateComponents();

        var browsers = modal.Rows.Where(row => row.Component is RemoteComponent.Edge or RemoteComponent.Chrome).ToList();
        Assert.Equal(2, browsers.Count);
        Assert.All(browsers, row =>
        {
            Assert.Equal(ComponentRowState.Optional, row.State);
            Assert.Equal("선택 — 비상용 '브라우저로 열기'에만 필요", row.Purpose);
            Assert.Equal("다운로드 페이지", row.LinkText);
        });
        Assert.DoesNotContain(modal.Rows, row => row.State == ComponentRowState.Missing);
        Assert.Equal("앱 안에서 열 수 있습니다", modal.FooterNote);
    }

    [Fact]
    public void InstalledWithoutAVersion_SaysInstalled()
    {
        var app = new TestApp();
        app.Components.Set(RemoteComponent.ChromeRemoteDesktopHost, true, version: null);

        var host = app.CreateComponents().Rows[^1];

        Assert.Equal(ComponentRowState.Installed, host.State);
        Assert.Equal("설치됨", host.VersionText);
        Assert.False(host.ShowsLink);
        Assert.Null(host.Note);
    }

    [Fact]
    public async Task Recheck_ProbesAgain()
    {
        var app = new TestApp();
        var modal = app.CreateComponents();
        var closeRequests = 0;
        modal.CloseRequested += (_, _) => closeRequests++;
        var probes = app.Components.ProbeCalls;
        app.Components.Set(RemoteComponent.WebView2Runtime, false);
        app.Components.Set(RemoteComponent.Chrome, false);
        app.Components.Set(RemoteComponent.ChromeRemoteDesktopHost, true, "160.0.8195.14");

        await modal.RecheckCommand.ExecuteAsync(null);

        Assert.True(app.Components.ProbeCalls > probes);
        Assert.Equal(ComponentRowState.Missing, modal.Rows[0].State);
        Assert.Equal(ComponentRowState.Optional, modal.Rows[2].State);
        Assert.Equal("160.0.8195.14", modal.Rows[3].VersionText);
        Assert.Equal("앱 안에서 열 수 없습니다", modal.FooterNote);
        Assert.Equal(0, closeRequests); // Still open: the modal was never asked to close.
        var logged = Assert.Single(app.ComponentsLog.Entries);
        Assert.Equal("Components checked again: in-app sessions can open: False; a browser window would open with Edge", logged.Message);
    }

    [Theory]
    [InlineData(RemoteComponent.WebView2Runtime)]
    [InlineData(RemoteComponent.Edge)]
    [InlineData(RemoteComponent.Chrome)]
    [InlineData(RemoteComponent.ChromeRemoteDesktopHost)]
    public async Task OpenDownload_OpensTheOfficialPageOnly(RemoteComponent component)
    {
        var app = new TestApp();
        app.Components.Set(component, false);
        var modal = app.CreateComponents();
        var row = modal.Rows.Single(candidate => candidate.Component == component);

        await modal.OpenDownloadCommand.ExecuteAsync(row);

        var url = Assert.Single(app.Launcher.OpenedUrls);
        Assert.Equal(ComponentLinks.DownloadPage(component), url);
        Assert.Equal(Uri.UriSchemeHttps, url.Scheme);
        Assert.Empty(app.Dialogs.Errors);
    }

    /// <summary>
    /// The default browser did not open the page: an error shows the address, and [주소 복사] (2a follow-up, GR-06) puts it
    /// on the clipboard without closing the error; the footer says whether that worked.
    /// </summary>
    [Fact]
    public async Task OpenDownload_Fails_ShowsTheAddressToCopy()
    {
        var app = new TestApp();
        app.Launcher.Succeeds = false;
        app.Components.Set(RemoteComponent.Chrome, false);
        var modal = app.CreateComponents();

        await modal.OpenDownloadCommand.ExecuteAsync(modal.Rows.Single(row => row.Component == RemoteComponent.Chrome));

        var error = Assert.IsType<MessageViewModel>(Assert.Single(app.Dialogs.Shown));
        Assert.Equal(MessageKind.Error, error.Kind);
        Assert.Equal("Modal.Error", error.AutomationId);
        Assert.Equal("페이지를 열 수 없습니다", error.Title);
        Assert.Equal("https://www.google.com/chrome/", error.Detail);
        Assert.Equal("주소 복사", error.SecondaryText);
        Assert.Equal(Strings.Common_OK, error.PrimaryText);

        var copy = error.SecondaryCommand;
        Assert.NotNull(copy);
        var closeRequests = 0;
        error.CloseRequested += (_, _) => closeRequests++;
        copy.Execute(null);

        Assert.Equal(["https://www.google.com/chrome/"], app.Clipboard.Written);
        Assert.Equal("주소를 복사했습니다", error.FooterNote);
        Assert.True(error.IsFooterNoteSuccess);
        Assert.Equal(0, closeRequests); // Still open: the modal was never asked to close (review fix 2b n6).

        app.Clipboard.WriteFails = true;
        copy.Execute(null);
        Assert.Equal("주소를 복사하지 못했습니다", error.FooterNote);
        Assert.False(error.IsFooterNoteSuccess);
        Assert.Equal(0, closeRequests);
    }

    /// <summary>The other messages keep their footer: their secondary button closes them.</summary>
    [Fact]
    public void OtherMessages_HaveNoCopyButton()
    {
        Assert.Null(MessageViewModel.Error("t", "m", "d").SecondaryCommand);
        Assert.Null(MessageViewModel.Error("t", "m", "d").SecondaryText);
        Assert.Null(MessageViewModel.Confirm("t", "m", "ok", isDanger: false).SecondaryCommand);
        Assert.Null(MessageViewModel.Info("t", "m").SecondaryCommand);
    }
}
