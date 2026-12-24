using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Services;
using RemoteView.Core.Tailscale;

namespace RemoteView.App.Tests;

/// <summary>
/// Settings → 외부 접속 (VP-01, VP-04; DESIGN-SYSTEM §3.2 '설정 외부 접속'; user decision 2026-12-21): nothing is checked
/// until the section opens; this PC's Tailscale row per state (icon, version, text, links — the official download page
/// when it is missing, with the address to copy when the browser cannot open it); the Remote Desktop row per edition and
/// switch; the fixed links of '준비 순서'; the security tips; [다시 확인]; [Tailscale 열기].
/// </summary>
public sealed class RemoteAccessSettingsViewModelTests
{
    /// <summary>VP-01 "앱 시작 때는 확인하지 않고 섹션을 처음 열 때 한다": opening the settings checks nothing; the section does once.</summary>
    [Fact]
    public void ChecksOnlyWhenTheSectionOpens()
    {
        var app = new TestApp();
        var settings = app.CreateSettings();

        Assert.Empty(app.Tailscale.Requests);
        Assert.Equal(0, app.RdpHost.Probes);
        Assert.DoesNotContain(RemoteComponent.Tailscale, app.Components.Probed);
        Assert.False(settings.RemoteAccess.HasLoaded);

        settings.SelectedSection = SettingsSection.Shortcuts;
        settings.SelectedSection = SettingsSection.RemoteAccess;
        settings.SelectedSection = SettingsSection.About;
        settings.SelectedSection = SettingsSection.RemoteAccess;

        Assert.Equal([TimeSpan.Zero], app.Tailscale.Requests);
        Assert.Equal(1, app.RdpHost.Probes);
        Assert.True(settings.RemoteAccess.HasLoaded);
    }

    /// <summary>The first paint: the registry rows at once, the Tailscale state once its check answers ("확인하는 중…" meanwhile).</summary>
    [Fact]
    public void FirstPaint_RegistryRowsAtOnce_TheTailscaleStateAfterItsCheck()
    {
        var app = new TestApp();
        app.Components.Set(RemoteComponent.Tailscale, true, "1.80.2.0");
        app.Tailscale.HoldChecks = true;
        var section = Section(app);

        _ = section.EnsureLoadedAsync();

        Assert.True(section.IsTailscalePending);
        Assert.True(section.IsChecking);
        Assert.False(section.RecheckCommand.CanExecute(null));
        Assert.Equal("확인하는 중…", section.TailscaleText);
        Assert.Equal("1.80.2.0", section.TailscaleVersion);
        Assert.False(section.ShowsOpenTailscale);
        Assert.False(section.ShowsTailscaleDownload);
        Assert.Equal("Windows 11 Pro", section.RdpHostWindows);
        Assert.Equal(RemoteAccessRowState.Ok, section.RdpHostState);

        app.Tailscale.Complete(TailscaleSamples.Running(TailscaleSamples.Device("rv-test-a", "100.64.0.11")));

        Assert.False(section.IsTailscalePending);
        Assert.False(section.IsChecking);
        Assert.True(section.RecheckCommand.CanExecute(null));
        Assert.Equal(RemoteAccessRowState.Ok, section.TailscaleState);
        Assert.Equal("연결됨 · 이 PC의 Tailscale 이름: rv-test-self.tailnet-test.ts.net", section.TailscaleText);
        Assert.Equal("같은 계정의 기기 1대(온라인 1대)", section.TailscaleDevicesText);
    }

    /// <summary>VP-01, DESIGN-SYSTEM §3.2 'Tailscale 행' table: every availability and state has its icon, text and link.</summary>
    [Theory]
    [MemberData(nameof(TailscaleRows))]
    public void TailscaleRow_PerAvailabilityAndState(TailscaleSnapshot snapshot, RemoteAccessRowState state, string text, string version, bool open, bool download)
    {
        var app = new TestApp();
        app.Components.Set(RemoteComponent.Tailscale, snapshot.IsInstalled, snapshot.Version);
        app.Tailscale.Snapshot = snapshot;
        var section = Section(app);

        _ = section.EnsureLoadedAsync();

        Assert.Equal(state, section.TailscaleState);
        Assert.Equal(text, section.TailscaleText);
        Assert.Equal(version, section.TailscaleVersion);
        Assert.Equal(open, section.ShowsOpenTailscale);
        Assert.Equal(download, section.ShowsTailscaleDownload);
        Assert.False(section.IsTailscalePending);
        if (snapshot.Status?.BackendState != TailscaleBackendState.Running)
        {
            Assert.Null(section.TailscaleDevicesText);
        }
    }

    public static TheoryData<TailscaleSnapshot, RemoteAccessRowState, string, string, bool, bool> TailscaleRows => new()
    {
        { TailscaleSamples.NotInstalled, RemoteAccessRowState.Missing, "없음 · 두 PC 모두에 필요합니다.", "없음", false, true },
        { TailscaleSamples.ServiceNotRunning, RemoteAccessRowState.Attention, "서비스가 실행 중이 아님 · Tailscale을 시작하거나 PC를 다시 시작하세요.", "1.80.2.0", true, false },
        { TailscaleSamples.Unavailable, RemoteAccessRowState.Attention, "상태를 읽지 못함 · Tailscale이 응답하지 않습니다. 다른 Windows 계정이 Tailscale을 쓰고 있으면 읽을 수 없습니다.", "1.80.2.0", true, false },
        { TailscaleSamples.InState(TailscaleBackendState.Stopped), RemoteAccessRowState.Attention, "꺼져 있음 · Tailscale 앱에서 켜세요.", "1.80.2.0", true, false },
        { TailscaleSamples.InState(TailscaleBackendState.NeedsLogin), RemoteAccessRowState.Attention, "로그인 필요 · Tailscale 앱에서 로그인하세요. 두 PC가 같은 계정이어야 합니다.", "1.80.2.0", true, false },
        { TailscaleSamples.InState(TailscaleBackendState.NeedsMachineAuth), RemoteAccessRowState.Attention, "관리자 승인 대기 · Tailscale 관리 콘솔에서 이 기기를 승인하세요.", "1.80.2.0", true, false },
        { TailscaleSamples.InState(TailscaleBackendState.Starting), RemoteAccessRowState.Attention, "연결하는 중 · 잠시 뒤 [다시 확인]을 누르세요.", "1.80.2.0", true, false },
        { TailscaleSamples.InState(TailscaleBackendState.NoState), RemoteAccessRowState.Attention, "연결하는 중 · 잠시 뒤 [다시 확인]을 누르세요.", "1.80.2.0", true, false },
        { TailscaleSamples.InState(TailscaleBackendState.Unknown), RemoteAccessRowState.Attention, "알 수 없는 상태 · Tailscale 앱에서 상태를 확인하세요.", "1.80.2.0", true, false },
        { TailscaleSamples.Running(), RemoteAccessRowState.Ok, "연결됨 · 이 PC의 Tailscale 이름: rv-test-self.tailnet-test.ts.net", "1.80.2.0", true, false },

        // No app (only the service and the CLI): nothing to open.
        { TailscaleSamples.InState(TailscaleBackendState.Stopped, hasApp: false), RemoteAccessRowState.Attention, "꺼져 있음 · Tailscale 앱에서 켜세요.", "1.80.2.0", false, false },

        // Installed with an unknown version.
        { new TailscaleSnapshot(TailscaleAvailability.ServiceNotRunning, null, true, null), RemoteAccessRowState.Attention, "서비스가 실행 중이 아님 · Tailscale을 시작하거나 PC를 다시 시작하세요.", "설치됨", true, false },
    };

    /// <summary>Connected: this PC's MagicDNS name, its address when it has none, or just "연결됨"; and the devices of the account.</summary>
    [Fact]
    public void Running_NamesThisPc_AndCountsTheDevices()
    {
        var app = new TestApp();
        app.Components.Set(RemoteComponent.Tailscale, true, TailscaleSamples.Version);
        var peers = new[]
        {
            TailscaleSamples.Device("rv-test-a", "100.64.0.11"),
            TailscaleSamples.Device("rv-test-b", "100.64.0.12", online: false),
            TailscaleSamples.Device("rv-test-phone", "100.64.0.13", os: "android"),
        };
        var section = Section(app);

        app.Tailscale.Snapshot = TailscaleSamples.Ready(new TailscaleStatus { BackendState = TailscaleBackendState.Running, Self = TailscaleSamples.Device("rv-test-self", "100.64.0.10", hasDnsName: false), Peers = peers });
        _ = section.EnsureLoadedAsync();
        Assert.Equal("연결됨 · 이 PC의 Tailscale 주소: 100.64.0.10", section.TailscaleText);
        Assert.Equal("같은 계정의 기기 3대(온라인 2대)", section.TailscaleDevicesText);

        app.Tailscale.Snapshot = TailscaleSamples.Ready(new TailscaleStatus { BackendState = TailscaleBackendState.Running, Peers = peers });
        section.RecheckCommand.Execute(null);
        Assert.Equal("연결됨", section.TailscaleText);
        Assert.Equal(RemoteAccessRowState.Ok, section.TailscaleState);
    }

    /// <summary>
    /// Review fix n7: with MagicDNS off the other PCs cannot find this PC's name — the row gives its Tailscale address
    /// instead; MagicDNS unknown (older versions) keeps the name.
    /// </summary>
    [Fact]
    public void Running_MagicDnsOff_GivesThisPcsAddress()
    {
        var app = new TestApp();
        app.Components.Set(RemoteComponent.Tailscale, true, TailscaleSamples.Version);
        var section = Section(app);

        app.Tailscale.Snapshot = TailscaleSamples.Ready(TailscaleSamples.Status(TailscaleBackendState.Running, false));
        _ = section.EnsureLoadedAsync();
        Assert.Equal("연결됨 · 이 PC의 Tailscale 주소: 100.64.0.10", section.TailscaleText);

        app.Tailscale.Snapshot = TailscaleSamples.Ready(TailscaleSamples.Status(TailscaleBackendState.Running, null));
        section.RecheckCommand.Execute(null);
        Assert.Equal("연결됨 · 이 PC의 Tailscale 이름: rv-test-self.tailnet-test.ts.net", section.TailscaleText);
    }

    /// <summary>
    /// Review fix m3: the gateway itself fails (a faulted task). The row reads '상태를 읽지 못함' — no ring left spinning,
    /// no [Tailscale 열기] (whether its app exists is unknown) — and [다시 확인] works again without an error; a PC the
    /// registry says has no Tailscale keeps '없음'.
    /// </summary>
    [Fact]
    public async Task GatewayFailure_ReadsAsUnreadable_NeverSpins()
    {
        var app = new TestApp();
        app.Components.Set(RemoteComponent.Tailscale, true, TailscaleSamples.Version);
        app.Tailscale.Failure = new InvalidOperationException("rv-test: the gateway failed");
        var settings = app.CreateSettings();
        var section = settings.RemoteAccess;

        settings.SelectedSection = SettingsSection.RemoteAccess;
        await section.EnsureLoadedAsync();

        Assert.False(section.IsTailscalePending);
        Assert.False(section.IsChecking);
        Assert.Equal(RemoteAccessRowState.Attention, section.TailscaleState);
        Assert.Equal("상태를 읽지 못함 · Tailscale이 응답하지 않습니다. 다른 Windows 계정이 Tailscale을 쓰고 있으면 읽을 수 없습니다.", section.TailscaleText);
        Assert.Equal(TailscaleSamples.Version, section.TailscaleVersion);
        Assert.False(section.ShowsOpenTailscale);
        Assert.False(section.ShowsTailscaleDownload);
        Assert.True(section.RecheckCommand.CanExecute(null));

        await section.RecheckCommand.ExecuteAsync(null);
        Assert.Equal(RemoteAccessRowState.Attention, section.TailscaleState);
        Assert.Empty(app.Dialogs.Errors);

        // Not installed (the registry says so): '없음' stays, with the download page.
        var missing = new TestApp();
        missing.Tailscale.Failure = new InvalidOperationException("rv-test: the gateway failed");
        var missingSection = Section(missing);
        await missingSection.EnsureLoadedAsync();
        Assert.Equal(RemoteAccessRowState.Missing, missingSection.TailscaleState);
        Assert.Equal("없음 · 두 PC 모두에 필요합니다.", missingSection.TailscaleText);
        Assert.True(missingSection.ShowsTailscaleDownload);
    }

    /// <summary>VP-04, DESIGN-SYSTEM §3.2 '원격 데스크톱 받기 행' table: Pro on/off, Home, unknown — always optional.</summary>
    [Theory]
    [MemberData(nameof(RdpHostRows))]
    public void RdpHostRow_ProOnOffHomeUnknown(RemoteDesktopHostStatus host, RemoteAccessRowState state, string windows, string text, bool settingsLink)
    {
        var app = new TestApp();
        app.RdpHost.Status = host;
        var section = Section(app);

        _ = section.EnsureLoadedAsync();

        Assert.Equal(state, section.RdpHostState);
        Assert.Equal(windows, section.RdpHostWindows);
        Assert.Equal(text, section.RdpHostText);
        Assert.Equal(settingsLink, section.ShowsRdpSettings);
    }

    public static TheoryData<RemoteDesktopHostStatus, RemoteAccessRowState, string, string, bool> RdpHostRows => new()
    {
        { new("Windows 11 Pro", RemoteDesktopHostEdition.Supported, true, 3389), RemoteAccessRowState.Ok, "Windows 11 Pro", "켜짐 · 다른 PC가 이 PC에 RDP로 접속할 수 있습니다(포트 3389).", false },
        { new("Windows 11 Pro", RemoteDesktopHostEdition.Supported, true, null), RemoteAccessRowState.Ok, "Windows 11 Pro", "켜짐 · 다른 PC가 이 PC에 RDP로 접속할 수 있습니다.", false },
        { new("Windows 11 Pro", RemoteDesktopHostEdition.Supported, false, 3389), RemoteAccessRowState.Optional, "Windows 11 Pro", "꺼짐 · 이 PC에 접속하게 하려면 켜세요. 접속하기만 할 PC면 필요 없습니다.", true },
        { new("Windows 11 Home", RemoteDesktopHostEdition.Home, false, 3389), RemoteAccessRowState.Optional, "Windows 11 Home", "Home 에디션 · 이 PC는 RDP로 접속받을 수 없습니다(접속하기는 됩니다). 이 PC에 접속하려면 Google 원격을 쓰세요.", false },
        { new(null, RemoteDesktopHostEdition.Unknown, null, null), RemoteAccessRowState.Optional, "—", "확인하지 못함", true },
    };

    /// <summary>[다시 확인]: both rows again, with a fresh Tailscale check (never a reused result).</summary>
    [Fact]
    public void Recheck_ChecksBothRowsAgain()
    {
        var app = new TestApp();
        var section = Section(app);
        _ = section.EnsureLoadedAsync();
        Assert.Equal(RemoteAccessRowState.Missing, section.TailscaleState);

        app.Components.Set(RemoteComponent.Tailscale, true, TailscaleSamples.Version);
        app.Tailscale.Snapshot = TailscaleSamples.InState(TailscaleBackendState.NeedsLogin);
        app.RdpHost.Status = new("Windows 11 Pro", RemoteDesktopHostEdition.Supported, false, 3389);
        section.RecheckCommand.Execute(null);

        Assert.Equal([TimeSpan.Zero, TimeSpan.Zero], app.Tailscale.Requests);
        Assert.Equal(2, app.RdpHost.Probes);
        Assert.Equal(RemoteAccessRowState.Attention, section.TailscaleState);
        Assert.True(section.ShowsOpenTailscale);
        Assert.False(section.ShowsTailscaleDownload);
        Assert.Equal(RemoteAccessRowState.Optional, section.RdpHostState);
        Assert.True(section.ShowsRdpSettings);
    }

    /// <summary>A check that answers after the settings closed changes nothing.</summary>
    [Fact]
    public void AnswerAfterTheSettingsClosed_IsNotShown()
    {
        var app = new TestApp();
        app.Components.Set(RemoteComponent.Tailscale, true, TailscaleSamples.Version);
        app.Tailscale.HoldChecks = true;
        var settings = app.CreateSettings();
        settings.SelectedSection = SettingsSection.RemoteAccess;

        settings.OnClosed();
        app.Tailscale.Complete(TailscaleSamples.Running());

        Assert.True(settings.RemoteAccess.IsTailscalePending);
        Assert.Equal("확인하는 중…", settings.RemoteAccess.TailscaleText);
    }

    /// <summary>
    /// User decision 2026-12-21: where Tailscale is missing, its official download page — and when the default browser
    /// cannot open it, the address with [주소 복사].
    /// </summary>
    [Fact]
    public async Task Download_OpensTheOfficialPage_OrOffersTheAddressToCopy()
    {
        var app = new TestApp();
        var section = Section(app);
        _ = section.EnsureLoadedAsync();
        Assert.True(section.ShowsTailscaleDownload);

        await section.OpenDownloadCommand.ExecuteAsync(null);
        Assert.Equal(new Uri("https://tailscale.com/download"), Assert.Single(app.Launcher.OpenedUrls));
        Assert.Equal(ComponentLinks.DownloadPage(RemoteComponent.Tailscale), app.Launcher.OpenedUrls[0]);
        Assert.Empty(app.Dialogs.Shown);

        app.Launcher.Succeeds = false;
        await section.OpenDownloadCommand.ExecuteAsync(null);

        var error = Assert.IsType<MessageViewModel>(Assert.Single(app.Dialogs.Shown));
        Assert.Equal("https://tailscale.com/download", error.Detail);
        Assert.Equal("주소 복사", error.SecondaryText);
        error.SecondaryCommand!.Execute(null);
        Assert.Equal(["https://tailscale.com/download"], app.Clipboard.Written);
    }

    /// <summary>VP-04: every link is a fixed page — the download page, Tailscale's RDP guide and the two Windows settings pages.</summary>
    [Fact]
    public async Task Links_AreTheFixedPages()
    {
        var app = new TestApp();
        var section = Section(app);

        var download = section.Steps[0];
        var remoteDesktop = section.Steps[1];
        var power = section.Steps[2];
        Assert.Equal("다운로드 페이지", download.LinkText);
        Assert.Equal("Modal.Settings.RemoteAccess.Guide.Download", download.LinkAutomationId);
        Assert.Equal("원격 데스크톱 설정 열기", remoteDesktop.LinkText);
        Assert.Equal(WindowsSettingsPage.RemoteDesktop, remoteDesktop.LinkParameter);
        Assert.Equal("Modal.Settings.RemoteAccess.Guide.RdpSettings", remoteDesktop.LinkAutomationId);
        Assert.Equal("전원 설정 열기", power.LinkText);
        Assert.Equal(WindowsSettingsPage.PowerAndSleep, power.LinkParameter);
        Assert.Equal("Modal.Settings.RemoteAccess.Guide.PowerSettings", power.LinkAutomationId);
        Assert.All(section.Steps.Skip(3), step => Assert.False(step.HasLink));

        download.LinkCommand!.Execute(download.LinkParameter);
        remoteDesktop.LinkCommand!.Execute(remoteDesktop.LinkParameter);
        power.LinkCommand!.Execute(power.LinkParameter);
        await section.OpenRdpGuideCommand.ExecuteAsync(null);

        Assert.Equal(
            [new Uri("https://tailscale.com/download"), new Uri("https://tailscale.com/kb/1095/secure-rdp-windows")],
            app.Launcher.OpenedUrls);
        Assert.Equal(ComponentLinks.TailscaleRdpGuide, app.Launcher.OpenedUrls[1]);
        Assert.Equal([WindowsSettingsPage.RemoteDesktop, WindowsSettingsPage.PowerAndSleep], app.Launcher.OpenedSettingsPages);
    }

    /// <summary>A Windows settings page that cannot open: where to go by hand (no address to copy — it is not a web page).</summary>
    [Fact]
    public async Task WindowsSettingsPage_Fails_SaysWhereToGo()
    {
        var app = new TestApp();
        app.Launcher.Succeeds = false;
        var section = Section(app);

        await section.OpenWindowsSettingsCommand.ExecuteAsync(WindowsSettingsPage.RemoteDesktop);
        await section.OpenWindowsSettingsCommand.ExecuteAsync(WindowsSettingsPage.PowerAndSleep);

        Assert.Equal(
            [
                ("Windows 설정을 열 수 없습니다", "Windows 설정 앱을 열지 못했습니다. 시작 메뉴에서 설정을 열고 아래 위치로 가세요.", (string?)"설정 → 시스템 → 원격 데스크톱"),
                ("Windows 설정을 열 수 없습니다", "Windows 설정 앱을 열지 못했습니다. 시작 메뉴에서 설정을 열고 아래 위치로 가세요.", "설정 → 시스템 → 전원(또는 전원 및 배터리)"),
            ],
            app.Dialogs.Errors);
    }

    /// <summary>VP-04 '준비 순서': seven steps in order — both PCs, Remote Desktop, sleep and unattended mode, firewall, the device picker, Microsoft accounts, key expiry.</summary>
    [Fact]
    public void Guide_HasTheSevenSteps()
    {
        var section = Section(new TestApp());

        Assert.Equal([1, 2, 3, 4, 5, 6, 7], section.Steps.Select(step => step.Number));
        Assert.Equal("두 PC 모두에 Tailscale을 설치하고 같은 계정으로 로그인합니다.", section.Steps[0].Text);
        Assert.Contains("'무인 실행(Run unattended)'", section.Steps[2].Text, StringComparison.Ordinal);
        Assert.Contains("'방화벽에서 앱 허용'", section.Steps[3].Text, StringComparison.Ordinal);
        Assert.Contains("[Tailscale 기기]", section.Steps[4].Text, StringComparison.Ordinal);
        Assert.Contains("PIN이 아니라 Microsoft 계정 암호", section.Steps[5].Text, StringComparison.Ordinal);
        Assert.StartsWith("(선택)", section.Steps[6].Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// User decision 2026-12-21: '외부 접속 준비' has the security tips — two-step verification of the sign-in account, a
    /// strong Windows password on the PC that is reached, official installs with automatic updates, removing unused
    /// devices — and the official Tailscale RDP guide.
    /// </summary>
    [Fact]
    public void SecurityTips_AreInTheGuide()
    {
        var section = Section(new TestApp());

        Assert.Equal(
            [
                "Tailscale에 로그인하는 계정(Google·Microsoft 등)에 2단계 인증을 켭니다. 그 계정이 두 PC로 들어가는 열쇠입니다.",
                "접속받는 PC의 Windows 계정에는 길고 추측하기 어려운 암호를 씁니다.",
                "Tailscale은 공식 사이트(tailscale.com)에서만 받고, 자동 업데이트를 켜 둡니다.",
                "쓰지 않는 기기는 Tailscale 관리 페이지에서 지웁니다.",
            ],
            section.SecurityTips);
        Assert.Equal("보안 수칙", Strings.RemoteAccess_SecurityTitle);
        Assert.Equal("Tailscale 공식 안내: Windows 원격 데스크톱", Strings.RemoteAccess_RdpGuideLink);
    }

    /// <summary>[Tailscale 열기] starts the app through the gateway (which forgets its last result); an error when it cannot.</summary>
    [Fact]
    public async Task OpenTailscale_StartsTheApp_OrSaysItCouldNot()
    {
        var app = new TestApp();
        var section = Section(app);

        await section.OpenTailscaleCommand.ExecuteAsync(null);
        Assert.Equal(1, app.Tailscale.OpenAppCalls);
        Assert.Empty(app.Dialogs.Errors);

        app.Tailscale.OpenAppResult = false;
        await section.OpenTailscaleCommand.ExecuteAsync(null);

        var error = Assert.Single(app.Dialogs.Errors);
        Assert.Equal("Tailscale을 열지 못했습니다", error.Title);
        Assert.Empty(app.Tailscale.Requests); // Opening the app checks nothing by itself.
    }

    private static RemoteAccessSettingsViewModel Section(TestApp app) =>
        new(app.Tailscale, app.Components, app.RdpHost, app.Launcher, app.Dialogs, app.Clipboard);
}
