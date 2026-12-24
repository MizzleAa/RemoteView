using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Services;
using RemoteView.Core.Sessions;
using RemoteView.Core.Tailscale;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>What the device modal fills in: the device's MagicDNS name (FQDN) or its IP address (VP-02, D6).</summary>
public enum TailscaleAddressKind
{
    Name,
    Ip,
}

/// <summary>Why the device modal shows no list (DESIGN-SYSTEM §3.2 'Tailscale 기기 상세', the table under the list).</summary>
public enum TailscaleDevicesProblem
{
    None,
    NotInstalled,
    ServiceNotRunning,
    Stopped,
    NeedsLogin,
    NeedsApproval,
    Starting,
    Unreadable,
    UnknownState,
    NoDevices,
}

/// <summary>
/// One row of the device list: the device, its state (a status dot and a caption: online, offline since …, signed out)
/// and "OS · IPv4". Shown on screen only — never stored or logged (D7).
/// </summary>
public sealed record TailscaleDeviceRow(TailscaleDevice Device, string StatusText, SessionState DotState, string DetailText, bool IsMobile)
{
    public string Name => Device.Name;

    /// <summary>
    /// The device's log-safe shape, "device (windows, online)" (review fix n2): never its name, address or the row's texts
    /// (a record would print them all). The list finds rows by <see cref="Name"/> as the user types, not by this.
    /// </summary>
    public override string ToString() => Device.ToString();
}

/// <summary>
/// 'Tailscale 기기' (VP-02, S; DESIGN-SYSTEM §3.2 'Tailscale 기기 상세'; docs/plans/VPN.md D6, D7, §5.5): the devices of this
/// PC's Tailscale account — without this PC and the devices shared in, online first, then Windows, then by name — with
/// their OS, IPv4 and state. Picking one gives <see cref="ChosenAddress"/> (its MagicDNS name by default, its IP when
/// MagicDNS is off or the device has no name, or when the user says so) and <see cref="ChosenName"/>; the caller fills its
/// field. Checks once when it opens and on [다시 확인] (which keeps the chosen kind and device, review fix n6). Without a
/// list it says why, with what helps: Tailscale missing → [다운로드 페이지] and [외부 접속 준비] (user decision 2026-12-21:
/// the settings' '외부 접속' over this modal; the editor and quick connect always offer this modal — review fix m4 — so
/// it is how a PC without Tailscale finds the download); a state of this PC → [Tailscale 열기] (when its app is
/// installed) and [다시 확인]; a gateway that fails → '상태를 읽지 못함' (review fix m3). Never changes Tailscale.
/// </summary>
public sealed partial class TailscaleDevicesViewModel : ModalViewModel
{
    /// <summary>What a failing gateway reads as: the state could not be read (review fix m3).</summary>
    private static readonly TailscaleSnapshot Unreadable = new(TailscaleAvailability.Unavailable, null, HasApp: false, Status: null, TailscaleFailure.Unreadable);

    private readonly ITailscaleStatus _tailscale;
    private readonly ISystemLauncher _launcher;
    private readonly IDialogService _dialogs;
    private readonly IClipboardText _clipboard;
    private readonly TimeProvider _time;

    /// <summary>The kind the user asked for (the radio); <see cref="AddressKind"/> falls back when the device lacks it.</summary>
    private TailscaleAddressKind _preferredKind = TailscaleAddressKind.Name;

    /// <summary>The user chose the kind: a check keeps it (review fix n6) instead of the default for MagicDNS on or off.</summary>
    private bool _kindChosen;

    /// <summary>The last check's <c>MagicDNSEnabled</c> (null: unknown, as on older versions).</summary>
    private bool? _magicDns;

    /// <summary>The last check could open the Tailscale app.</summary>
    private bool _hasApp;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsList), nameof(ShowsProblem))]
    [NotifyCanExecuteChangedFor(nameof(RecheckCommand))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(ShowsList), nameof(ShowsProblem), nameof(ProblemTitle), nameof(ProblemDetail), nameof(ProblemState),
        nameof(ShowsOpenTailscale), nameof(ShowsDownload), nameof(ShowsGuide), nameof(ShowsProblemRecheck))]
    private TailscaleDevicesProblem _problem;

    [ObservableProperty]
    private IReadOnlyList<TailscaleDeviceRow> _devices = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AddressKind), nameof(CanUseName), nameof(CanUseIp), nameof(AddressPreview), nameof(AddressNote))]
    private TailscaleDeviceRow? _selectedDevice;

    public TailscaleDevicesViewModel(
        ITailscaleStatus tailscale,
        ISystemLauncher launcher,
        IDialogService dialogs,
        IClipboardText clipboard,
        TimeProvider time)
        : base("Modal.TailscaleDevices", ModalSize.Small)
    {
        ArgumentNullException.ThrowIfNull(tailscale);
        ArgumentNullException.ThrowIfNull(launcher);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(time);
        _tailscale = tailscale;
        _launcher = launcher;
        _dialogs = dialogs;
        _clipboard = clipboard;
        _time = time;
        Title = Strings.TailscaleDevices_Title;
        PrimaryText = Strings.TailscaleDevices_Choose;
        SecondaryText = Strings.Common_Cancel;

        // VP-02: one fresh check as the modal opens (D4), shown as soon as it answers.
        _ = LoadAsync();
    }

    /// <summary>The list shows (a check answered with devices).</summary>
    public bool ShowsList => !IsLoading && Problem == TailscaleDevicesProblem.None;

    /// <summary>The reason, instead of the list.</summary>
    public bool ShowsProblem => !IsLoading && Problem != TailscaleDevicesProblem.None;

    /// <summary>
    /// What is filled in for the selected device: <see cref="TailscaleAddressKind.Name"/> as the user chose (the default
    /// while MagicDNS is not off), unless that device has no name — then its IP (and the other way round).
    /// </summary>
    public TailscaleAddressKind AddressKind
    {
        get => _preferredKind switch
        {
            TailscaleAddressKind.Name when !CanUseName && CanUseIp => TailscaleAddressKind.Ip,
            TailscaleAddressKind.Ip when !CanUseIp && CanUseName => TailscaleAddressKind.Name,
            _ => _preferredKind,
        };
        set
        {
            if (!Enum.IsDefined(value) || value == _preferredKind)
            {
                return;
            }

            _preferredKind = value;
            _kindChosen = true;
            OnPropertyChanged();
            OnPropertyChanged(nameof(AddressPreview));
        }
    }

    /// <summary>'기기 이름' can be chosen: MagicDNS is not off and the selected device has a name.</summary>
    public bool CanUseName => SelectedDevice?.Device.DnsName is not null && _magicDns != false;

    /// <summary>'IP 주소' can be chosen: the selected device has an address.</summary>
    public bool CanUseIp => SelectedDevice?.Device.Addresses.Count > 0;

    /// <summary>The value the field gets for the selected device (shown under the choice), or null.</summary>
    public string? AddressPreview => SelectedDevice is { } row ? Choose(row.Device, AddressKind) : null;

    /// <summary>Why the name cannot be filled in: MagicDNS is off, or the device has no MagicDNS name. Null otherwise.</summary>
    public string? AddressNote => SelectedDevice is null || CanUseName ? null
        : _magicDns == false ? Strings.TailscaleDevices_MagicDnsOff
        : Strings.TailscaleDevices_NoDnsName;

    /// <summary>After [선택]: the FQDN or IP to put into the field.</summary>
    public string? ChosenAddress { get; private set; }

    /// <summary>After [선택]: the device's name (the editor uses it when its name field is empty).</summary>
    public string? ChosenName { get; private set; }

    public string? ProblemTitle => Problem switch
    {
        TailscaleDevicesProblem.NotInstalled => Strings.TailscaleDevices_MissingTitle,
        TailscaleDevicesProblem.ServiceNotRunning => Strings.TailscaleDevices_ServiceStoppedTitle,
        TailscaleDevicesProblem.Stopped => Strings.TailscaleDevices_StoppedTitle,
        TailscaleDevicesProblem.NeedsLogin => Strings.TailscaleDevices_NeedsLoginTitle,
        TailscaleDevicesProblem.NeedsApproval => Strings.TailscaleDevices_NeedsApprovalTitle,
        TailscaleDevicesProblem.Starting => Strings.TailscaleDevices_StartingTitle,
        TailscaleDevicesProblem.Unreadable => Strings.TailscaleDevices_UnreadableTitle,
        TailscaleDevicesProblem.UnknownState => Strings.TailscaleDevices_UnknownTitle,
        TailscaleDevicesProblem.NoDevices => Strings.TailscaleDevices_NoDevicesTitle,
        _ => null,
    };

    public string? ProblemDetail => Problem switch
    {
        TailscaleDevicesProblem.NotInstalled => Strings.TailscaleDevices_MissingDetail,
        TailscaleDevicesProblem.ServiceNotRunning => Strings.TailscaleDevices_ServiceStoppedDetail,
        TailscaleDevicesProblem.Stopped => Strings.TailscaleDevices_StoppedDetail,
        TailscaleDevicesProblem.NeedsLogin => Strings.TailscaleDevices_NeedsLoginDetail,
        TailscaleDevicesProblem.NeedsApproval => Strings.TailscaleDevices_NeedsApprovalDetail,
        TailscaleDevicesProblem.Starting => Strings.TailscaleDevices_StartingDetail,
        TailscaleDevicesProblem.Unreadable => Strings.TailscaleDevices_UnreadableDetail,
        TailscaleDevicesProblem.UnknownState => Strings.TailscaleDevices_UnknownDetail,
        TailscaleDevicesProblem.NoDevices => Strings.TailscaleDevices_NoDevicesDetail,
        _ => null,
    };

    /// <summary>The problem's icon: ✖ missing, ○ no other device, ⚠ otherwise (DESIGN-SYSTEM §3.2).</summary>
    public RemoteAccessRowState ProblemState => Problem switch
    {
        TailscaleDevicesProblem.NotInstalled => RemoteAccessRowState.Missing,
        TailscaleDevicesProblem.NoDevices => RemoteAccessRowState.Optional,
        _ => RemoteAccessRowState.Attention,
    };

    /// <summary>[Tailscale 열기]: a state of this PC the Tailscale app changes, and its app is installed.</summary>
    public bool ShowsOpenTailscale => _hasApp && Problem is TailscaleDevicesProblem.ServiceNotRunning or TailscaleDevicesProblem.Stopped
        or TailscaleDevicesProblem.NeedsLogin or TailscaleDevicesProblem.NeedsApproval or TailscaleDevicesProblem.UnknownState;

    /// <summary>[다운로드 페이지]: Tailscale is not installed (user decision 2026-12-21).</summary>
    public bool ShowsDownload => Problem == TailscaleDevicesProblem.NotInstalled;

    /// <summary>[외부 접속 준비]: Tailscale is not installed — the steps and the security tips (user decision 2026-12-21).</summary>
    public bool ShowsGuide => Problem == TailscaleDevicesProblem.NotInstalled;

    /// <summary>The problem's own [다시 확인] (every problem but a missing Tailscale; the list has its own above it).</summary>
    public bool ShowsProblemRecheck => Problem is not (TailscaleDevicesProblem.None or TailscaleDevicesProblem.NotInstalled);

    /// <summary>
    /// The list's order (D7): online first, then Windows, then by name (case ignored). Devices with neither a MagicDNS name
    /// nor an address are left out: nothing could be filled in for them.
    /// </summary>
    internal static IReadOnlyList<TailscaleDevice> Order(IEnumerable<TailscaleDevice> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        return [.. devices
            .Where(device => device.DnsName is not null || device.Addresses.Count > 0)
            .OrderByDescending(device => device.IsOnline)
            .ThenByDescending(device => device.IsWindows)
            .ThenBy(device => device.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(device => device.Name, StringComparer.Ordinal)];
    }

    /// <summary>
    /// What a field gets for <paramref name="device"/> (D6): its MagicDNS name (FQDN without the trailing dot) for
    /// <see cref="TailscaleAddressKind.Name"/>, its IPv4 (else its first address) for <see cref="TailscaleAddressKind.Ip"/>;
    /// the other one when the device lacks the asked one. Null when it has neither.
    /// </summary>
    internal static string? Choose(TailscaleDevice device, TailscaleAddressKind kind)
    {
        ArgumentNullException.ThrowIfNull(device);
        var ip = (device.IPv4 ?? device.Addresses.FirstOrDefault())?.ToString();
        return kind == TailscaleAddressKind.Name ? device.DnsName ?? ip : ip ?? device.DnsName;
    }

    /// <summary>
    /// The same device in a newer check (review fix n6): the same MagicDNS name, or a Tailscale address in common — both
    /// are unique within a tailnet, while the shown name (its host name) is not.
    /// </summary>
    internal static bool IsSameDevice(TailscaleDevice device, TailscaleDevice other)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentNullException.ThrowIfNull(other);
        return (device.DnsName is { } name && string.Equals(name, other.DnsName, StringComparison.OrdinalIgnoreCase))
            || device.Addresses.Any(other.Addresses.Contains);
    }

    protected override bool CanRunPrimary() => ShowsList && AddressPreview is not null;

    /// <summary>[선택] (Enter, a double click): the selected device's address and name; the caller fills its field.</summary>
    protected override Task OnPrimaryAsync()
    {
        if (SelectedDevice is not { } row || AddressPreview is not { } address)
        {
            return Task.CompletedTask;
        }

        ChosenAddress = address;
        ChosenName = row.Device.Name;
        Close(true);
        return Task.CompletedTask;
    }

    partial void OnSelectedDeviceChanged(TailscaleDeviceRow? value) => PrimaryCommand.NotifyCanExecuteChanged();

    partial void OnIsLoadingChanged(bool value) => PrimaryCommand.NotifyCanExecuteChanged();

    partial void OnProblemChanged(TailscaleDevicesProblem value) => PrimaryCommand.NotifyCanExecuteChanged();

    private bool CanRecheck() => !IsLoading;

    /// <summary>
    /// One fresh check (D4): the list, or why there is none. A gateway that fails (anything but a cancellation) reads as
    /// '상태를 읽지 못함' with [다시 확인] (review fix m3) — never an empty modal, never an error from [다시 확인].
    /// </summary>
    private async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            TailscaleSnapshot snapshot;
            try
            {
                snapshot = await _tailscale.GetAsync(TimeSpan.Zero);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                snapshot = Unreadable;
            }

            Show(snapshot);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// The list (or the problem) of <paramref name="snapshot"/>. [다시 확인] keeps what the user chose (review fix n6): the
    /// address kind, and the selected device when the new list still has it (<see cref="IsSameDevice"/>); otherwise the
    /// first row and the default kind (the name unless MagicDNS is off).
    /// </summary>
    private void Show(TailscaleSnapshot snapshot)
    {
        var previous = SelectedDevice?.Device;
        _hasApp = snapshot.HasApp;
        _magicDns = snapshot.Status?.MagicDnsEnabled;
        var devices = snapshot is { Availability: TailscaleAvailability.Ready, Status: { BackendState: TailscaleBackendState.Running } status }
            ? Order(status.Peers)
            : [];
        Devices = [.. devices.Select(Row)];
        if (!_kindChosen)
        {
            _preferredKind = _magicDns == false ? TailscaleAddressKind.Ip : TailscaleAddressKind.Name;
        }

        SelectedDevice = (previous is null ? null : Devices.FirstOrDefault(row => IsSameDevice(row.Device, previous))) ?? Devices.FirstOrDefault();
        Problem = snapshot switch
        {
            { Availability: TailscaleAvailability.NotInstalled } => TailscaleDevicesProblem.NotInstalled,
            { Availability: TailscaleAvailability.ServiceNotRunning } => TailscaleDevicesProblem.ServiceNotRunning,
            { Availability: TailscaleAvailability.Ready, Status: { } ready } => ready.BackendState switch
            {
                TailscaleBackendState.Running => Devices.Count == 0 ? TailscaleDevicesProblem.NoDevices : TailscaleDevicesProblem.None,
                TailscaleBackendState.Stopped => TailscaleDevicesProblem.Stopped,
                TailscaleBackendState.NeedsLogin => TailscaleDevicesProblem.NeedsLogin,
                TailscaleBackendState.NeedsMachineAuth => TailscaleDevicesProblem.NeedsApproval,
                TailscaleBackendState.Starting or TailscaleBackendState.NoState => TailscaleDevicesProblem.Starting,
                _ => TailscaleDevicesProblem.UnknownState,
            },
            _ => TailscaleDevicesProblem.Unreadable,
        };
        FooterNote = Problem == TailscaleDevicesProblem.None
            ? string.Format(CultureInfo.CurrentCulture, Strings.TailscaleDevices_Count, Devices.Count)
            : null;
        OnPropertyChanged(nameof(AddressKind));
        OnPropertyChanged(nameof(CanUseName));
        OnPropertyChanged(nameof(AddressNote));
        OnPropertyChanged(nameof(AddressPreview));
        OnPropertyChanged(nameof(ShowsOpenTailscale));
    }

    /// <summary>The row of <paramref name="device"/>: signed out, online, or offline since when.</summary>
    private TailscaleDeviceRow Row(TailscaleDevice device)
    {
        var (status, dot) = device switch
        {
            { IsExpired: true } => (Strings.TailscaleDevices_Expired, SessionState.Error),
            { IsOnline: true } => (Strings.TailscaleDevices_Online, SessionState.Connected),
            { LastSeen: { } seen } => (
                string.Format(CultureInfo.CurrentCulture, Strings.TailscaleDevices_OfflineSince, TailscaleText.LastSeen(seen, _time.GetUtcNow(), _time.LocalTimeZone)),
                SessionState.Idle),
            _ => (Strings.TailscaleDevices_Offline, SessionState.Idle),
        };
        var address = (device.IPv4 ?? device.Addresses.FirstOrDefault())?.ToString() ?? Strings.TailscaleDevices_NoIp;
        var detail = string.Format(CultureInfo.CurrentCulture, Strings.TailscaleDevices_Detail, TailscaleText.OsName(device.Os), address);
        return new TailscaleDeviceRow(device, status, dot, detail, TailscaleText.IsMobile(device.Os));
    }

    /// <summary>[다시 확인]: a fresh check.</summary>
    [RelayCommand(CanExecute = nameof(CanRecheck))]
    private Task RecheckAsync() => LoadAsync();

    /// <summary>[Tailscale 열기]: the Tailscale app starts; an error when it cannot.</summary>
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

    /// <summary>[외부 접속 준비]: the settings at '외부 접속', over this modal (user decision 2026-12-21).</summary>
    [RelayCommand]
    private Task OpenGuideAsync() =>
        _dialogs.ShowModalAsync<SettingsViewModel>(settings => settings.SelectedSection = SettingsSection.RemoteAccess);
}
