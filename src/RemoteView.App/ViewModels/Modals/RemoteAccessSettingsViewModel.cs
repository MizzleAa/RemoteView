using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Services;
using RemoteView.Core.Tailscale;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>How a row of the '이 PC' card reads: icon and color together (DESIGN-SYSTEM §1-3, §3.2 '설정 외부 접속').</summary>
public enum RemoteAccessRowState
{
    /// <summary>✔ Ready: a filled check in the connected color.</summary>
    Ok,

    /// <summary>⚠ Something to do: a filled warning in the connecting color.</summary>
    Attention,

    /// <summary>✖ Needed and missing: a filled error icon in the error color.</summary>
    Missing,

    /// <summary>○ Optional and off (or unknown): an empty circle in the secondary text color.</summary>
    Optional,
}

/// <summary>A step of '준비 순서' (VP-04): its number, its text, and the fixed page it links to when it has one.</summary>
public sealed record RemoteAccessStep(
    int Number,
    string Text,
    string? LinkText = null,
    ICommand? LinkCommand = null,
    object? LinkParameter = null,
    string? LinkAutomationId = null)
{
    public string NumberText => Number.ToString(CultureInfo.CurrentCulture);

    public bool HasLink => LinkText is not null;
}

/// <summary>
/// Settings → 외부 접속 (VP-01, VP-04; DESIGN-SYSTEM §3.2 '설정 외부 접속'; docs/plans/VPN.md §5.5): the '이 PC' card —
/// this PC's Tailscale (installed, its version, its state, this PC's Tailscale name, the devices of the account) and
/// whether it accepts Remote Desktop connections (edition, on or off, port) — then '준비 순서' and '보안 수칙' (user
/// decision 2026-12-21) with their fixed links. Nothing is checked until the section opens the first time
/// (<see cref="EnsureLoadedAsync"/>: the registry rows at once, the Tailscale state after its check); [다시 확인] checks
/// again. Tailscale missing → [다운로드 페이지] (the official page; when the browser cannot open it, the address with
/// [주소 복사]); installed → [Tailscale 열기] (the app starts it, nothing else). The app reads only: it never changes
/// Tailscale or a system setting. Core contracts only (MVVM boundary).
/// </summary>
public sealed partial class RemoteAccessSettingsViewModel : ObservableObject
{
    private readonly ITailscaleStatus _tailscale;
    private readonly IComponentProbe _probe;
    private readonly IRemoteDesktopHostProbe _rdpHost;
    private readonly ISystemLauncher _launcher;
    private readonly IDialogService _dialogs;
    private readonly IClipboardText _clipboard;

    /// <summary>The settings closed: a check that answers later changes nothing.</summary>
    private bool _detached;

    private Task? _loaded;

    /// <summary>A Tailscale check runs: [다시 확인] is dimmed.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RecheckCommand))]
    private bool _isChecking;

    /// <summary>Tailscale is installed and its first check has not answered yet: "확인하는 중…" with a ring.</summary>
    [ObservableProperty]
    private bool _isTailscalePending;

    [ObservableProperty]
    private RemoteAccessRowState _tailscaleState = RemoteAccessRowState.Optional;

    /// <summary>The installed version, "설치됨" when it is unknown, "없음" when missing.</summary>
    [ObservableProperty]
    private string _tailscaleVersion = string.Empty;

    /// <summary>"상태 · 설명" (also the row's accessible status).</summary>
    [ObservableProperty]
    private string _tailscaleText = string.Empty;

    /// <summary>"같은 계정의 기기 n대(온라인 m대)" when connected; null otherwise.</summary>
    [ObservableProperty]
    private string? _tailscaleDevicesText;

    /// <summary>[Tailscale 열기]: Tailscale is installed with its app.</summary>
    [ObservableProperty]
    private bool _showsOpenTailscale;

    /// <summary>[다운로드 페이지]: Tailscale is not installed.</summary>
    [ObservableProperty]
    private bool _showsTailscaleDownload;

    [ObservableProperty]
    private RemoteAccessRowState _rdpHostState = RemoteAccessRowState.Optional;

    /// <summary>"Windows 11 Pro" (or "—" when unknown), on the right of the row.</summary>
    [ObservableProperty]
    private string _rdpHostWindows = string.Empty;

    [ObservableProperty]
    private string _rdpHostText = string.Empty;

    /// <summary>[원격 데스크톱 설정 열기]: Remote Desktop is off or unknown on a PC that is not Home.</summary>
    [ObservableProperty]
    private bool _showsRdpSettings;

    public RemoteAccessSettingsViewModel(
        ITailscaleStatus tailscale,
        IComponentProbe probe,
        IRemoteDesktopHostProbe rdpHost,
        ISystemLauncher launcher,
        IDialogService dialogs,
        IClipboardText clipboard)
    {
        ArgumentNullException.ThrowIfNull(tailscale);
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(rdpHost);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(clipboard);
        _tailscale = tailscale;
        _probe = probe;
        _rdpHost = rdpHost;
        _launcher = launcher;
        _dialogs = dialogs;
        _clipboard = clipboard;
        Steps =
        [
            new(1, Strings.RemoteAccess_Step1, Strings.Components_Download, OpenDownloadCommand, null, "Modal.Settings.RemoteAccess.Guide.Download"),
            new(2, Strings.RemoteAccess_Step2, Strings.RemoteAccess_OpenRdpSettings, OpenWindowsSettingsCommand, WindowsSettingsPage.RemoteDesktop, "Modal.Settings.RemoteAccess.Guide.RdpSettings"),
            new(3, Strings.RemoteAccess_Step3, Strings.RemoteAccess_OpenPowerSettings, OpenWindowsSettingsCommand, WindowsSettingsPage.PowerAndSleep, "Modal.Settings.RemoteAccess.Guide.PowerSettings"),
            new(4, Strings.RemoteAccess_Step4),
            new(5, Strings.RemoteAccess_Step5),
            new(6, Strings.RemoteAccess_Step6),
            new(7, Strings.RemoteAccess_Step7),
        ];
    }

    /// <summary>'준비 순서' (VP-04).</summary>
    public IReadOnlyList<RemoteAccessStep> Steps { get; }

    /// <summary>'보안 수칙' (user decision 2026-12-21): the sign-in account's two-step verification, a strong Windows password, official installs with updates, removing unused devices.</summary>
    public IReadOnlyList<string> SecurityTips { get; } =
    [
        Strings.RemoteAccess_Security1, Strings.RemoteAccess_Security2, Strings.RemoteAccess_Security3, Strings.RemoteAccess_Security4,
    ];

    /// <summary>The section was opened (the first check started).</summary>
    public bool HasLoaded => _loaded is not null;

    /// <summary>
    /// The first time the section opens (VP-01: never at startup): the Remote Desktop row and whether Tailscale is installed
    /// at once (registry and files, milliseconds), then one Tailscale check. Later calls return that first load.
    /// </summary>
    public Task EnsureLoadedAsync()
    {
        if (_loaded is { } loaded)
        {
            return loaded;
        }

        ShowRdpHost(_rdpHost.Probe());
        var installed = _probe.Probe(RemoteComponent.Tailscale);
        if (installed.IsInstalled)
        {
            IsTailscalePending = true;
            TailscaleState = RemoteAccessRowState.Optional;
            TailscaleVersion = installed.Version ?? Strings.Components_Installed;
            TailscaleText = Strings.RemoteAccess_Checking;
            TailscaleDevicesText = null;
            ShowsOpenTailscale = false;
            ShowsTailscaleDownload = false;
        }
        else
        {
            ShowTailscale(new TailscaleSnapshot(TailscaleAvailability.NotInstalled, null, false, null));
        }

        _loaded = CheckAsync();
        OnPropertyChanged(nameof(HasLoaded));
        return _loaded;
    }

    /// <summary>The settings closed: a check that answers later is not shown.</summary>
    public void Detach() => _detached = true;

    /// <summary>The Tailscale row for <paramref name="snapshot"/> (DESIGN-SYSTEM §3.2 table): icon, version, text, links.</summary>
    internal void ShowTailscale(TailscaleSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        IsTailscalePending = false;
        TailscaleVersion = snapshot.Version ?? (snapshot.IsInstalled ? Strings.Components_Installed : Strings.Components_Missing);
        ShowsTailscaleDownload = !snapshot.IsInstalled;
        ShowsOpenTailscale = snapshot.IsInstalled && snapshot.HasApp;
        TailscaleDevicesText = null;
        (TailscaleState, TailscaleText) = snapshot.Availability switch
        {
            TailscaleAvailability.NotInstalled => (RemoteAccessRowState.Missing, Strings.RemoteAccess_TailscaleMissing),
            TailscaleAvailability.ServiceNotRunning => (RemoteAccessRowState.Attention, Strings.RemoteAccess_TailscaleServiceStopped),
            TailscaleAvailability.Ready when snapshot.Status is { } status => Ready(status),
            _ => (RemoteAccessRowState.Attention, Strings.RemoteAccess_TailscaleUnreadable),
        };
    }

    /// <summary>The Remote Desktop row (DESIGN-SYSTEM §3.2 table): always optional — only a PC that is reached needs it.</summary>
    internal void ShowRdpHost(RemoteDesktopHostStatus host)
    {
        ArgumentNullException.ThrowIfNull(host);
        RdpHostWindows = host.WindowsName ?? Strings.SessionInfo_NoValue;
        (RdpHostState, RdpHostText, ShowsRdpSettings) = host switch
        {
            { Edition: RemoteDesktopHostEdition.Home } => (RemoteAccessRowState.Optional, Strings.RemoteAccess_RdpHome, false),
            { IsEnabled: true, Port: { } port } => (RemoteAccessRowState.Ok, string.Format(CultureInfo.CurrentCulture, Strings.RemoteAccess_RdpOn, port), false),
            { IsEnabled: true } => (RemoteAccessRowState.Ok, Strings.RemoteAccess_RdpOnNoPort, false),
            { IsEnabled: false } => (RemoteAccessRowState.Optional, Strings.RemoteAccess_RdpOff, true),
            _ => (RemoteAccessRowState.Optional, Strings.RemoteAccess_RdpUnknown, true),
        };
    }

    private (RemoteAccessRowState, string) Ready(TailscaleStatus status)
    {
        switch (status.BackendState)
        {
            case TailscaleBackendState.Running:
                TailscaleDevicesText = string.Format(CultureInfo.CurrentCulture, Strings.RemoteAccess_TailscaleDevices, status.Peers.Count, status.OnlinePeerCount);
                return (RemoteAccessRowState.Ok, RunningText(status));
            case TailscaleBackendState.Stopped:
                return (RemoteAccessRowState.Attention, Strings.RemoteAccess_TailscaleStopped);
            case TailscaleBackendState.NeedsLogin:
                return (RemoteAccessRowState.Attention, Strings.RemoteAccess_TailscaleNeedsLogin);
            case TailscaleBackendState.NeedsMachineAuth:
                return (RemoteAccessRowState.Attention, Strings.RemoteAccess_TailscaleNeedsApproval);
            case TailscaleBackendState.Starting or TailscaleBackendState.NoState:
                return (RemoteAccessRowState.Attention, Strings.RemoteAccess_TailscaleStarting);
            default:
                return (RemoteAccessRowState.Attention, Strings.RemoteAccess_TailscaleUnknownState);
        }
    }

    /// <summary>
    /// "연결됨 · 이 PC의 Tailscale 이름: {FQDN}"; its address when it has no MagicDNS name or MagicDNS is off (review fix n7:
    /// the other PCs cannot find the name then); or "연결됨".
    /// </summary>
    private static string RunningText(TailscaleStatus status) =>
        status.Self?.DnsName is { } name && status.MagicDnsEnabled != false
            ? string.Format(CultureInfo.CurrentCulture, Strings.RemoteAccess_TailscaleRunningName, name)
        : (status.Self?.IPv4 ?? status.Self?.Addresses.FirstOrDefault()) is { } address
            ? string.Format(CultureInfo.CurrentCulture, Strings.RemoteAccess_TailscaleRunningAddress, address)
        : Strings.RemoteAccess_TailscaleRunning;

    private bool CanRecheck() => !IsChecking;

    /// <summary>
    /// One fresh check (never a reused result), shown when it answers — unless the settings closed meanwhile. A gateway
    /// that fails (anything but a cancellation) reads as '상태를 읽지 못함' (review fix m3): never a ring that keeps
    /// spinning, never an error that reaches the app's handler from [다시 확인].
    /// </summary>
    private async Task CheckAsync()
    {
        IsChecking = true;
        try
        {
            TailscaleSnapshot snapshot;
            try
            {
                snapshot = await _tailscale.GetAsync(TimeSpan.Zero);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                snapshot = Unreadable();
            }

            if (!_detached)
            {
                ShowTailscale(snapshot);
            }
        }
        finally
        {
            IsChecking = false;
        }
    }

    /// <summary>
    /// The row when the gateway itself failed (review fix m3): '상태를 읽지 못함' for an installed Tailscale — without
    /// [Tailscale 열기], whether its app exists is not known — and '없음' when the registry says it is not installed
    /// (that needs no check).
    /// </summary>
    private TailscaleSnapshot Unreadable()
    {
        var installed = _probe.Probe(RemoteComponent.Tailscale);
        return installed.IsInstalled
            ? new TailscaleSnapshot(TailscaleAvailability.Unavailable, installed.Version, HasApp: false, Status: null, TailscaleFailure.Unreadable)
            : new TailscaleSnapshot(TailscaleAvailability.NotInstalled, null, HasApp: false, Status: null);
    }

    /// <summary>[다시 확인]: both rows again — the user may just have installed Tailscale or turned Remote Desktop on.</summary>
    [RelayCommand(CanExecute = nameof(CanRecheck))]
    private Task RecheckAsync()
    {
        if (_loaded is null)
        {
            return EnsureLoadedAsync();
        }

        ShowRdpHost(_rdpHost.Probe());
        return CheckAsync();
    }

    /// <summary>[Tailscale 열기]: the Tailscale app starts (turning it on and signing in happen there). An error when it cannot.</summary>
    [RelayCommand]
    private async Task OpenTailscaleAsync()
    {
        if (!_tailscale.OpenApp())
        {
            await _dialogs.ShowErrorAsync(Strings.RemoteAccess_OpenTailscaleFailedTitle, Strings.RemoteAccess_OpenTailscaleFailedMessage);
        }
    }

    /// <summary>[다운로드 페이지]: Tailscale's official download page (the address to copy when the browser cannot open it).</summary>
    [RelayCommand]
    private Task OpenDownloadAsync() =>
        OfficialPage.OpenAsync(_launcher, _dialogs, _clipboard, ComponentLinks.DownloadPage(RemoteComponent.Tailscale));

    /// <summary>"Tailscale 공식 안내: Windows 원격 데스크톱".</summary>
    [RelayCommand]
    private Task OpenRdpGuideAsync() => OfficialPage.OpenAsync(_launcher, _dialogs, _clipboard, ComponentLinks.TailscaleRdpGuide);

    /// <summary>[원격 데스크톱 설정 열기] / [전원 설정 열기]: a fixed page of the Windows Settings app; where to go when it cannot open.</summary>
    [RelayCommand]
    private async Task OpenWindowsSettingsAsync(WindowsSettingsPage page)
    {
        if (!_launcher.OpenSettingsPage(page))
        {
            await _dialogs.ShowErrorAsync(
                Strings.RemoteAccess_SettingsFailedTitle,
                Strings.RemoteAccess_SettingsFailedMessage,
                page == WindowsSettingsPage.PowerAndSleep ? Strings.RemoteAccess_SettingsPathPower : Strings.RemoteAccess_SettingsPathRemoteDesktop);
        }
    }
}
