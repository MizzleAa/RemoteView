using RemoteView.App.Resources;
using RemoteView.App.ViewModels;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Sessions;
using RemoteView.Core.Tailscale;

namespace RemoteView.App.Tests;

/// <summary>
/// 'Tailscale 기기' (VP-02; DESIGN-SYSTEM §3.2 'Tailscale 기기 상세'; docs/plans/VPN.md D6, D7): one fresh check as it
/// opens; the account's devices (never this PC, never one without an address or name) online first, then Windows, then
/// by name, offline and signed-out devices saying so and still choosable; the MagicDNS name by default, the IP when
/// MagicDNS is off; and, without a list, the cause and what helps — for a missing Tailscale the official download page
/// and '외부 접속 준비' (user decision 2026-12-21).
/// </summary>
public sealed class TailscaleDevicesViewModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Opens_WithOneFreshCheck_AndTheRingUntilItAnswers()
    {
        var app = new TestApp();
        app.Tailscale.HoldChecks = true;

        var modal = app.CreateDevices();

        Assert.Equal("Modal.TailscaleDevices", modal.AutomationId);
        Assert.Equal(ModalSize.Small, modal.Size);
        Assert.Equal("Tailscale 기기", modal.Title);
        Assert.Equal("선택", modal.PrimaryText);
        Assert.Equal("취소", modal.SecondaryText);
        Assert.Equal([TimeSpan.Zero], app.Tailscale.Requests);
        Assert.True(modal.IsLoading);
        Assert.False(modal.ShowsList);
        Assert.False(modal.ShowsProblem);
        Assert.False(modal.PrimaryCommand.CanExecute(null));
        Assert.False(modal.RecheckCommand.CanExecute(null));

        app.Tailscale.Complete(TailscaleSamples.Running(TailscaleSamples.Device("rv-test-a", "100.64.0.11")));

        Assert.False(modal.IsLoading);
        Assert.True(modal.ShowsList);
        Assert.True(modal.PrimaryCommand.CanExecute(null));
        Assert.Equal("기기 1대", modal.FooterNote);
    }

    /// <summary>D7: online → Windows → name (case ignored); this PC is not a peer; a device with nothing to fill in is left out.</summary>
    [Fact]
    public void Running_ListsPeers_OnlineThenWindowsThenName_WithoutSelfOrSharees()
    {
        var app = new TestApp();
        var nothingToFill = new TailscaleDevice { Name = "rv-test-nothing", IsOnline = true, Os = "windows" };
        app.Tailscale.Snapshot = TailscaleSamples.Running(
            TailscaleSamples.Device("rv-test-c", "100.64.0.13", online: false),
            TailscaleSamples.Device("rv-test-phone", "100.64.0.14", os: "android"),
            TailscaleSamples.Device("RV-TEST-B", "100.64.0.12"),
            TailscaleSamples.Device("rv-test-d", "100.64.0.15", os: "linux"),
            TailscaleSamples.Device("rv-test-a", "100.64.0.11"),
            nothingToFill);

        var modal = app.CreateDevices();

        Assert.Equal(["rv-test-a", "RV-TEST-B", "rv-test-d", "rv-test-phone", "rv-test-c"], modal.Devices.Select(row => row.Name));
        Assert.DoesNotContain(modal.Devices, row => row.Name == TailscaleSamples.Self.Name);
        Assert.Same(modal.Devices[0], modal.SelectedDevice);
        Assert.Equal("기기 5대", modal.FooterNote);

        var phone = modal.Devices.Single(row => row.Name == "rv-test-phone");
        Assert.True(phone.IsMobile);
        Assert.Equal("Android · 100.64.0.14", phone.DetailText);
        Assert.Equal("Windows · 100.64.0.11", modal.Devices[0].DetailText);
        Assert.Equal("Linux · 100.64.0.15", modal.Devices[2].DetailText);
        Assert.False(modal.Devices[0].IsMobile);
    }

    [Fact]
    public void OfflineAndExpired_CanBeChosen_AndSaySo()
    {
        var app = new TestApp();
        app.Time.Now = Now;
        app.Tailscale.Snapshot = TailscaleSamples.Running(
            TailscaleSamples.Device("rv-test-a", "100.64.0.11"),
            TailscaleSamples.Device("rv-test-b", "100.64.0.12", online: false, lastSeen: new DateTimeOffset(2026, 12, 20, 23, 10, 0, TimeSpan.Zero)),
            TailscaleSamples.Device("rv-test-c", "100.64.0.13", online: false),
            TailscaleSamples.Device("rv-test-x", "100.64.0.19", online: false, expired: true));

        var modal = app.CreateDevices();

        var rows = modal.Devices.ToDictionary(row => row.Name);
        Assert.Equal(("온라인", SessionState.Connected), (rows["rv-test-a"].StatusText, rows["rv-test-a"].DotState));
        Assert.Equal(("오프라인 · 어제 23:10", SessionState.Idle), (rows["rv-test-b"].StatusText, rows["rv-test-b"].DotState));
        Assert.Equal(("오프라인", SessionState.Idle), (rows["rv-test-c"].StatusText, rows["rv-test-c"].DotState));
        Assert.Equal(("로그인 만료", SessionState.Error), (rows["rv-test-x"].StatusText, rows["rv-test-x"].DotState));

        foreach (var name in new[] { "rv-test-b", "rv-test-x" })
        {
            modal.SelectedDevice = rows[name];
            Assert.True(modal.PrimaryCommand.CanExecute(null));
        }
    }

    /// <summary>D6: the MagicDNS name by default, the IP when the user says so; MagicDNS off → only the IP, and the note says why.</summary>
    [Fact]
    public void AddressKind_NameByDefault_IpWhenMagicDnsIsOff()
    {
        var app = new TestApp();
        app.Tailscale.Snapshot = TailscaleSamples.Running(TailscaleSamples.Device("rv-test-a", "100.64.0.11"));
        var modal = app.CreateDevices();

        Assert.Equal(TailscaleAddressKind.Name, modal.AddressKind);
        Assert.True(modal.CanUseName);
        Assert.True(modal.CanUseIp);
        Assert.Equal("rv-test-a.tailnet-test.ts.net", modal.AddressPreview);
        Assert.Null(modal.AddressNote);

        modal.AddressKind = TailscaleAddressKind.Ip;
        Assert.Equal("100.64.0.11", modal.AddressPreview);

        var off = new TestApp();
        off.Tailscale.Snapshot = TailscaleSamples.Ready(TailscaleSamples.Status(TailscaleBackendState.Running, false, TailscaleSamples.Device("rv-test-a", "100.64.0.11")));
        var noMagicDns = off.CreateDevices();

        Assert.Equal(TailscaleAddressKind.Ip, noMagicDns.AddressKind);
        Assert.False(noMagicDns.CanUseName);
        Assert.Equal("100.64.0.11", noMagicDns.AddressPreview);
        Assert.Equal("MagicDNS가 꺼져 있어 IP 주소를 넣습니다.", noMagicDns.AddressNote);
        noMagicDns.AddressKind = TailscaleAddressKind.Name;
        Assert.Equal("100.64.0.11", noMagicDns.AddressPreview); // The name cannot be used: still the IP.
    }

    /// <summary>A device without a MagicDNS name gets its IP (while MagicDNS is on, the note names the device's own lack).</summary>
    [Fact]
    public void DeviceWithoutAName_GetsItsIp()
    {
        var app = new TestApp();
        app.Tailscale.Snapshot = TailscaleSamples.Running(
            TailscaleSamples.Device("rv-test-a", "100.64.0.11"),
            TailscaleSamples.Device("rv-test-b", "100.64.0.12", hasDnsName: false));
        var modal = app.CreateDevices();

        modal.SelectedDevice = modal.Devices.Single(row => row.Name == "rv-test-b");

        Assert.Equal(TailscaleAddressKind.Ip, modal.AddressKind);
        Assert.False(modal.CanUseName);
        Assert.Equal("100.64.0.12", modal.AddressPreview);
        Assert.Equal("이 기기는 MagicDNS 이름이 없어 IP 주소를 넣습니다.", modal.AddressNote);

        // Back on a device with a name, the user's choice (the name) applies again.
        modal.SelectedDevice = modal.Devices.Single(row => row.Name == "rv-test-a");
        Assert.Equal(TailscaleAddressKind.Name, modal.AddressKind);
    }

    /// <summary>D6: the name is the FQDN without the trailing dot, the IP is IPv4 first; [선택] gives both and closes.</summary>
    [Fact]
    public void Choose_GivesTheFqdnOrIp()
    {
        var dual = TailscaleSamples.Device("rv-test-a", "100.64.0.11") with
        {
            Addresses = [System.Net.IPAddress.Parse("fd7a:115c:a1e0::b"), System.Net.IPAddress.Parse("100.64.0.11")],
        };
        var v6Only = TailscaleSamples.Device("rv-test-six", "fd7a:115c:a1e0::6", hasDnsName: false);
        var nameOnly = new TailscaleDevice { Name = "rv-test-n", DnsName = "rv-test-n.tailnet-test.ts.net" };

        Assert.Equal("rv-test-a.tailnet-test.ts.net", TailscaleDevicesViewModel.Choose(dual, TailscaleAddressKind.Name));
        Assert.Equal("100.64.0.11", TailscaleDevicesViewModel.Choose(dual, TailscaleAddressKind.Ip));
        Assert.Equal("fd7a:115c:a1e0::6", TailscaleDevicesViewModel.Choose(v6Only, TailscaleAddressKind.Name));
        Assert.Equal("rv-test-n.tailnet-test.ts.net", TailscaleDevicesViewModel.Choose(nameOnly, TailscaleAddressKind.Ip));

        var app = new TestApp();
        app.Tailscale.Snapshot = TailscaleSamples.Running(TailscaleSamples.Device("rv-test-b", "100.64.0.12"), TailscaleSamples.Device("rv-test-a", "100.64.0.11"));
        var modal = app.CreateDevices();
        var closed = false;
        modal.CloseRequested += (_, _) => closed = true;
        modal.SelectedDevice = modal.Devices[1];
        modal.AddressKind = TailscaleAddressKind.Ip;

        modal.PrimaryCommand.Execute(null);

        Assert.True(closed);
        Assert.True(modal.Result);
        Assert.Equal("100.64.0.12", modal.ChosenAddress);
        Assert.Equal("rv-test-b", modal.ChosenName);
    }

    /// <summary>VP-02, DESIGN-SYSTEM §3.2 (the table under the list): every problem has its icon, title, text and buttons.</summary>
    [Theory]
    [MemberData(nameof(Problems))]
    public void Problems_ShowTheCauseAndActions(TailscaleSnapshot snapshot, TailscaleDevicesProblem problem, RemoteAccessRowState icon, string title, bool open, bool download, bool recheck)
    {
        var app = new TestApp();
        app.Tailscale.Snapshot = snapshot;

        var modal = app.CreateDevices();

        Assert.Equal(problem, modal.Problem);
        Assert.True(modal.ShowsProblem);
        Assert.False(modal.ShowsList);
        Assert.Equal(icon, modal.ProblemState);
        Assert.Equal(title, modal.ProblemTitle);
        Assert.False(string.IsNullOrWhiteSpace(modal.ProblemDetail));
        Assert.Equal(open, modal.ShowsOpenTailscale);
        Assert.Equal(download, modal.ShowsDownload);
        Assert.Equal(download, modal.ShowsGuide);
        Assert.Equal(recheck, modal.ShowsProblemRecheck);
        Assert.False(modal.PrimaryCommand.CanExecute(null));
        Assert.Null(modal.FooterNote);
        Assert.Empty(modal.Devices);
    }

    public static TheoryData<TailscaleSnapshot, TailscaleDevicesProblem, RemoteAccessRowState, string, bool, bool, bool> Problems => new()
    {
        { TailscaleSamples.NotInstalled, TailscaleDevicesProblem.NotInstalled, RemoteAccessRowState.Missing, "이 PC에 Tailscale이 없습니다", false, true, false },
        { TailscaleSamples.ServiceNotRunning, TailscaleDevicesProblem.ServiceNotRunning, RemoteAccessRowState.Attention, "Tailscale 서비스가 실행 중이 아닙니다", true, false, true },
        { TailscaleSamples.InState(TailscaleBackendState.Stopped), TailscaleDevicesProblem.Stopped, RemoteAccessRowState.Attention, "Tailscale이 꺼져 있습니다", true, false, true },
        { TailscaleSamples.InState(TailscaleBackendState.NeedsLogin), TailscaleDevicesProblem.NeedsLogin, RemoteAccessRowState.Attention, "Tailscale에 로그인해야 합니다", true, false, true },
        { TailscaleSamples.InState(TailscaleBackendState.NeedsMachineAuth), TailscaleDevicesProblem.NeedsApproval, RemoteAccessRowState.Attention, "관리자 승인을 기다리고 있습니다", true, false, true },
        { TailscaleSamples.InState(TailscaleBackendState.Starting), TailscaleDevicesProblem.Starting, RemoteAccessRowState.Attention, "Tailscale이 연결하는 중입니다", false, false, true },
        { TailscaleSamples.Unavailable, TailscaleDevicesProblem.Unreadable, RemoteAccessRowState.Attention, "Tailscale 상태를 읽지 못했습니다", false, false, true },
        { TailscaleSamples.InState(TailscaleBackendState.Unknown), TailscaleDevicesProblem.UnknownState, RemoteAccessRowState.Attention, "Tailscale 상태를 알 수 없습니다", true, false, true },
        { TailscaleSamples.Running(), TailscaleDevicesProblem.NoDevices, RemoteAccessRowState.Optional, "다른 기기가 없습니다", false, false, true },

        // Without the Tailscale app there is nothing to open.
        { TailscaleSamples.InState(TailscaleBackendState.Stopped, hasApp: false), TailscaleDevicesProblem.Stopped, RemoteAccessRowState.Attention, "Tailscale이 꺼져 있습니다", false, false, true },
    };

    /// <summary>
    /// User decision 2026-12-21: a missing Tailscale offers its official download page — the address to copy when the
    /// browser cannot open it — and '외부 접속 준비' (the settings at '외부 접속', over this modal).
    /// </summary>
    [Fact]
    public async Task NotInstalled_OffersTheDownloadPageAndTheGuide()
    {
        var app = new TestApp();
        app.UseRealModals();
        var modal = app.CreateDevices();
        Assert.Equal("두 PC 모두에 Tailscale을 설치하고 같은 계정으로 로그인하세요. 준비 순서와 보안 수칙은 [외부 접속 준비]에 있습니다.", modal.ProblemDetail);

        await modal.OpenDownloadCommand.ExecuteAsync(null);
        Assert.Equal([new Uri("https://tailscale.com/download")], app.Launcher.OpenedUrls);

        app.Launcher.Succeeds = false;
        await modal.OpenDownloadCommand.ExecuteAsync(null);
        var error = Assert.IsType<MessageViewModel>(Assert.Single(app.Dialogs.Shown));
        Assert.Equal("https://tailscale.com/download", error.Detail);
        Assert.Equal(Strings.Common_CopyAddress, error.SecondaryText);

        await modal.OpenGuideCommand.ExecuteAsync(null);
        var settings = Assert.IsType<SettingsViewModel>(app.Dialogs.Shown[^1]);
        Assert.Equal(SettingsSection.RemoteAccess, settings.SelectedSection);
        Assert.True(settings.RemoteAccess.HasLoaded);
    }

    [Fact]
    public async Task Recheck_ChecksAgain_AndShowsTheNewState()
    {
        var app = new TestApp();
        app.Tailscale.Snapshot = TailscaleSamples.InState(TailscaleBackendState.Stopped);
        var modal = app.CreateDevices();
        Assert.Equal(TailscaleDevicesProblem.Stopped, modal.Problem);

        app.Tailscale.Snapshot = TailscaleSamples.Running(TailscaleSamples.Device("rv-test-a", "100.64.0.11"));
        await modal.RecheckCommand.ExecuteAsync(null);

        Assert.Equal([TimeSpan.Zero, TimeSpan.Zero], app.Tailscale.Requests);
        Assert.Equal(TailscaleDevicesProblem.None, modal.Problem);
        Assert.True(modal.ShowsList);
        Assert.Equal("rv-test-a", modal.SelectedDevice?.Name);
    }

    /// <summary>
    /// Review fix m3: the gateway itself fails (a faulted task): '상태를 읽지 못함' with [다시 확인] — not an empty modal —
    /// and [다시 확인] neither throws nor shows an error; once the gateway answers again, the list is back.
    /// </summary>
    [Fact]
    public async Task GatewayFailure_ShowsUnreadable_AndRecheckWorks()
    {
        var app = new TestApp();
        app.Tailscale.Failure = new InvalidOperationException("rv-test: the gateway failed");

        var modal = app.CreateDevices();

        Assert.False(modal.IsLoading);
        Assert.Equal(TailscaleDevicesProblem.Unreadable, modal.Problem);
        Assert.True(modal.ShowsProblem);
        Assert.Equal("Tailscale 상태를 읽지 못했습니다", modal.ProblemTitle);
        Assert.True(modal.ShowsProblemRecheck);
        Assert.False(modal.ShowsOpenTailscale);
        Assert.False(modal.PrimaryCommand.CanExecute(null));

        await modal.RecheckCommand.ExecuteAsync(null);
        Assert.Equal(TailscaleDevicesProblem.Unreadable, modal.Problem);
        Assert.True(modal.RecheckCommand.CanExecute(null));
        Assert.Empty(app.Dialogs.Shown);
        Assert.Empty(app.Dialogs.Errors);

        app.Tailscale.Failure = null;
        app.Tailscale.Snapshot = TailscaleSamples.Running(TailscaleSamples.Device("rv-test-a", "100.64.0.11"));
        await modal.RecheckCommand.ExecuteAsync(null);
        Assert.True(modal.ShowsList);
        Assert.Equal(3, app.Tailscale.Requests.Count);
    }

    /// <summary>
    /// Review fix n6: [다시 확인] keeps what the user chose — the address kind, and the selected device when the new list
    /// still has it (same MagicDNS name or address, even when its state changed); otherwise the first row.
    /// </summary>
    [Fact]
    public async Task Recheck_KeepsTheChosenKindAndDevice()
    {
        var app = new TestApp();
        app.Tailscale.Snapshot = TailscaleSamples.Running(
            TailscaleSamples.Device("rv-test-a", "100.64.0.11"),
            TailscaleSamples.Device("rv-test-b", "100.64.0.12", online: false));
        var modal = app.CreateDevices();
        modal.SelectedDevice = modal.Devices.Single(row => row.Name == "rv-test-b");
        modal.AddressKind = TailscaleAddressKind.Ip;

        // rv-test-b came online (now first in the list): still selected, still its IP.
        app.Tailscale.Snapshot = TailscaleSamples.Running(
            TailscaleSamples.Device("rv-test-a", "100.64.0.11", online: false),
            TailscaleSamples.Device("rv-test-b", "100.64.0.12"));
        await modal.RecheckCommand.ExecuteAsync(null);

        Assert.Equal("rv-test-b", modal.SelectedDevice?.Name);
        Assert.Same(modal.Devices[0], modal.SelectedDevice);
        Assert.Equal(TailscaleAddressKind.Ip, modal.AddressKind);
        Assert.Equal("100.64.0.12", modal.AddressPreview);

        // The device is gone: the first row, and the chosen kind stays.
        app.Tailscale.Snapshot = TailscaleSamples.Running(TailscaleSamples.Device("rv-test-c", "100.64.0.13"));
        await modal.RecheckCommand.ExecuteAsync(null);
        Assert.Equal("rv-test-c", modal.SelectedDevice?.Name);
        Assert.Equal("100.64.0.13", modal.AddressPreview);
    }

    /// <summary>n6: a kind the user never chose follows MagicDNS on each check (off → the IP, on again → the name).</summary>
    [Fact]
    public async Task Recheck_DefaultKind_FollowsMagicDns_UntilTheUserChooses()
    {
        var app = new TestApp();
        var device = TailscaleSamples.Device("rv-test-a", "100.64.0.11");
        app.Tailscale.Snapshot = TailscaleSamples.Ready(TailscaleSamples.Status(TailscaleBackendState.Running, false, device));
        var modal = app.CreateDevices();
        Assert.Equal(TailscaleAddressKind.Ip, modal.AddressKind);

        app.Tailscale.Snapshot = TailscaleSamples.Running(device);
        await modal.RecheckCommand.ExecuteAsync(null);
        Assert.Equal(TailscaleAddressKind.Name, modal.AddressKind);
        Assert.Equal("rv-test-a.tailnet-test.ts.net", modal.AddressPreview);
    }

    [Theory]
    [InlineData("rv-test-a.tailnet-test.ts.net", "100.64.0.11", true)]
    [InlineData("rv-test-a.tailnet-test.ts.net", "100.64.0.99", true)]
    [InlineData(null, "100.64.0.11", true)]
    [InlineData("rv-test-other.tailnet-test.ts.net", "100.64.0.99", false)]
    [InlineData(null, "100.64.0.99", false)]
    public void IsSameDevice_SameNameOrAddress(string? otherDnsName, string otherIp, bool expected)
    {
        var device = TailscaleSamples.Device("rv-test-a", "100.64.0.11");
        var other = TailscaleSamples.Device("rv-test-renamed", otherIp, online: false) with { DnsName = otherDnsName };

        Assert.Equal(expected, TailscaleDevicesViewModel.IsSameDevice(device, other));
    }

    /// <summary>Review fix n2: a row's text has neither the device's name nor its address (a record would print every member).</summary>
    [Fact]
    public void Row_ToString_HasNoNameOrAddress()
    {
        var app = new TestApp();
        app.Tailscale.Snapshot = TailscaleSamples.Running(TailscaleSamples.Device("rv-test-a", "100.64.0.11"));
        var row = Assert.Single(app.CreateDevices().Devices);

        var text = row.ToString();

        Assert.Equal(row.Device.ToString(), text);
        Assert.DoesNotContain("rv-test", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("100.64.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("tailnet-test", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenTailscale_StartsTheApp_OrSaysItCouldNot()
    {
        var app = new TestApp();
        app.Tailscale.Snapshot = TailscaleSamples.InState(TailscaleBackendState.NeedsLogin);
        var modal = app.CreateDevices();

        await modal.OpenTailscaleCommand.ExecuteAsync(null);
        app.Tailscale.OpenAppResult = false;
        await modal.OpenTailscaleCommand.ExecuteAsync(null);

        Assert.Equal(2, app.Tailscale.OpenAppCalls);
        Assert.Equal("Tailscale을 열지 못했습니다", Assert.Single(app.Dialogs.Errors).Title);
    }

    /// <summary>D7: the device list is never kept — the modal has no store and no logger, and its rows only hold what the check said.</summary>
    [Fact]
    public void Modal_KeepsNoDeviceList_AndLogsNothing()
    {
        var parameters = typeof(TailscaleDevicesViewModel).GetConstructors().Single().GetParameters().Select(parameter => parameter.ParameterType).ToList();

        Assert.DoesNotContain(parameters, type => type.Name.Contains("Logger", StringComparison.Ordinal) || type.Name.Contains("Store", StringComparison.Ordinal) || type.Name.Contains("Settings", StringComparison.Ordinal));
    }
}

/// <summary>How the screens write a device's OS and the time it was last seen (VP-02, VP-03).</summary>
public sealed class TailscaleTextTests
{
    [Fact]
    public void LastSeen_TodayYesterdayThisYearOtherYear_InLocalTime()
    {
        var now = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        var seoul = TimeZoneInfo.CreateCustomTimeZone("rv-test+9", TimeSpan.FromHours(9), "rv-test+9", "rv-test+9");

        Assert.Equal("오늘 09:30", TailscaleText.LastSeen(new DateTimeOffset(2026, 12, 21, 9, 30, 0, TimeSpan.Zero), now, TimeZoneInfo.Utc));
        Assert.Equal("어제 23:10", TailscaleText.LastSeen(new DateTimeOffset(2026, 12, 20, 23, 10, 0, TimeSpan.Zero), now, TimeZoneInfo.Utc));
        Assert.Equal("12월 18일 08:05", TailscaleText.LastSeen(new DateTimeOffset(2026, 12, 18, 8, 5, 0, TimeSpan.Zero), now, TimeZoneInfo.Utc));
        Assert.Equal("2025-12-18", TailscaleText.LastSeen(new DateTimeOffset(2025, 12, 18, 8, 5, 0, TimeSpan.Zero), now, TimeZoneInfo.Utc));

        // 23:10 UTC on the 20th is 08:10 on the 21st in UTC+9: today there.
        Assert.Equal("오늘 08:10", TailscaleText.LastSeen(new DateTimeOffset(2026, 12, 20, 23, 10, 0, TimeSpan.Zero), now, seoul));
    }

    [Theory]
    [InlineData("windows", "Windows")]
    [InlineData("WINDOWS", "Windows")]
    [InlineData("linux", "Linux")]
    [InlineData("macOS", "macOS")]
    [InlineData("iOS", "iOS")]
    [InlineData("android", "Android")]
    [InlineData("freebsd", "freebsd")]
    [InlineData("", "OS 모름")]
    [InlineData(null, "OS 모름")]
    public void OsName_KnownNamesAndTheRest(string? os, string expected) => Assert.Equal(expected, TailscaleText.OsName(os));
}
