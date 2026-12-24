using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>
/// Quick connect (CM-06, GR-05, S): <c>host[:port]</c> plus an optional user name, using the global defaults (RDP) — or a
/// Google Remote device link, which opens Google Remote in the app (D13; always in the app since the user decision of
/// 2026-12-21, docs/plans/GR.md §9). Any other web address is refused ("Google 원격 장치 링크가 아닙니다"), and a device
/// link pasted without its <c>https://</c> gets the hint to paste the whole link (whether such a link is accepted is Core's
/// <c>GoogleRemoteLink</c>). [Google 원격 장치 목록] opens Google Remote without a link. A device link the clipboard holds
/// when the modal opens is offered once, as soon as the clipboard was read after the modal showed (GR-04, review fix A4;
/// the clipboard is never logged). [Tailscale 기기] fills the address with a device of this PC's Tailscale account
/// (VP-02) — it only fills it: Enter or [연결] connects. It is always there (review fix m4): on a PC without Tailscale its
/// modal says how to install it.
/// </summary>
public sealed partial class QuickConnectViewModel : ModalViewModel
{
    /// <summary>What a device link copied without its scheme starts with (the CRD web client's host and a slash).</summary>
    private const string CrdHostPrefix = "remotedesktop.google.com/";

    private readonly ICatalogService _catalog;
    private readonly ISessionWorkspace _workspace;
    private readonly IDialogService _dialogs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDeviceLink), nameof(Hint), nameof(ShowsClipboardOffer))]
    private string _address = string.Empty;

    [ObservableProperty]
    private string _userName = string.Empty;

    [ObservableProperty]
    private bool _isUserNameVisible;

    public QuickConnectViewModel(
        ICatalogService catalog,
        ISessionWorkspace workspace,
        IClipboardText clipboard,
        IDialogService dialogs)
        : base("Modal.QuickConnect", ModalSize.Small)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(dialogs);
        _catalog = catalog;
        _workspace = workspace;
        _dialogs = dialogs;
        Title = Strings.QuickConnect_Title;
        PrimaryText = Strings.Common_Connect;

        // Read once, after the modal showed (the read may wait for the clipboard's owner): only a device link is kept
        // (normalized); any other text is dropped at once (GR-08).
        _ = OfferClipboardLinkAsync(clipboard);
    }

    /// <summary>The address is a Google Remote device link: no user name (the Google pages ask for everything).</summary>
    public bool IsDeviceLink => GoogleRemoteLink.TryNormalizeDeviceUrl(Address, out _);

    /// <summary>
    /// The line under the address: who asks for the password (Windows, or the Google pages for a device link), or — for a
    /// device link without its <c>https://</c> — to paste the whole link (review fix n4).
    /// </summary>
    public string Hint => IsDeviceLink ? Strings.QuickConnect_GoogleHint
        : IsDeviceLinkWithoutScheme(Address) ? Strings.QuickConnect_DeviceLinkWithoutScheme
        : Strings.QuickConnect_Hint;

    /// <summary>A Tailscale device was picked and the address filled: the view moves the keyboard focus to the address.</summary>
    public event EventHandler? TailscaleDevicePicked;

    /// <summary>The device link the clipboard held when the modal opened (normalized), or null — also until it was read.</summary>
    public string? ClipboardDeviceUrl { get; private set; }

    /// <summary>[클립보드의 링크 사용]: the clipboard held a device link that the address does not hold yet.</summary>
    public bool ShowsClipboardOffer =>
        ClipboardDeviceUrl is { } link && !(GoogleRemoteLink.TryNormalizeDeviceUrl(Address, out var current) && current == link);

    /// <summary>
    /// Builds the connection for <paramref name="address"/> (null when it is neither a host address nor a device link).
    /// A Google Remote device link opens in the app under the name "Google 원격 · {short id}" (never the whole link). For a
    /// host address the user name, when given, is passed to the Windows credential prompt; the password is always asked
    /// when connecting.
    /// </summary>
    public static ResolvedConnection? CreateConnection(SettingsSet defaults, string? address, string? userName)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        if (GoogleRemoteLink.TryNormalizeDeviceUrl(address, out var deviceUrl))
        {
            var name = string.Format(CultureInfo.CurrentCulture, Strings.QuickConnect_GoogleName, GoogleRemoteLink.ShortId(deviceUrl));
            return InheritanceResolver.ResolveGoogleRemoteQuickConnect(
                defaults,
                name,
                new GoogleRemoteSettings { DeviceUrl = deviceUrl, Launch = GoogleRemoteLaunch.InApp });
        }

        if (!HostAddressParser.TryParse(address, out var parsed))
        {
            return null;
        }

        var connection = InheritanceResolver.ResolveForQuickConnect(defaults, parsed.Host, parsed.Port);
        var user = userName?.Trim();
        return string.IsNullOrEmpty(user)
            ? connection
            : connection with { Credentials = new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = user } };
    }

    /// <summary>
    /// GR-05 [Google 원격 장치 목록]: Google Remote without a device link (the device list, where the user picks one), named
    /// "Google 원격", in the app.
    /// </summary>
    public static ResolvedConnection CreateDeviceList(SettingsSet defaults)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        return InheritanceResolver.ResolveGoogleRemoteQuickConnect(
            defaults,
            Strings.QuickConnect_GoogleDeviceListName,
            new GoogleRemoteSettings { DeviceUrl = null, Launch = GoogleRemoteLaunch.InApp });
    }

    /// <summary>The text looks like a web address (a scheme such as https://): it can only be a device link.</summary>
    public static bool IsWebAddress(string? text) => text?.Contains("://", StringComparison.Ordinal) == true;

    /// <summary>
    /// The text starts like a Google Remote link without its scheme ("remotedesktop.google.com/access/session/…", review
    /// fix n4): the user copied the address bar's text without "https://". Not a host address either.
    /// </summary>
    public static bool IsDeviceLinkWithoutScheme(string? text) =>
        text?.TrimStart().StartsWith(CrdHostPrefix, StringComparison.OrdinalIgnoreCase) == true;

    protected override bool CanRunPrimary() => !string.IsNullOrWhiteSpace(Address);

    protected override Task OnPrimaryAsync()
    {
        var connection = CreateConnection(_catalog.Catalog.Defaults, Address, IsDeviceLink ? null : UserName);
        if (connection is null)
        {
            SetError(
                nameof(Address),
                IsDeviceLinkWithoutScheme(Address) ? Strings.QuickConnect_DeviceLinkWithoutScheme
                : IsWebAddress(Address) ? Strings.QuickConnect_NotDeviceLink
                : Strings.QuickConnect_AddressInvalid);
            return Task.CompletedTask;
        }

        _workspace.Open(connection);
        Close(true);
        return Task.CompletedTask;
    }

    partial void OnAddressChanged(string value)
    {
        ClearErrors(nameof(Address));
        PrimaryCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void ShowUserName() => IsUserNameVisible = true;

    /// <summary>[클립보드의 링크 사용]: the copied device link becomes the address (Enter then connects).</summary>
    [RelayCommand]
    private void UseClipboardLink()
    {
        if (ClipboardDeviceUrl is { } link)
        {
            Address = link;
        }
    }

    /// <summary>
    /// [Tailscale 기기] (VP-02, D6): the device modal over this one; a picked device's MagicDNS name or IP becomes the
    /// address. Nothing connects: Enter or [연결] does. Cancelled: nothing changes.
    /// </summary>
    [RelayCommand]
    private async Task PickTailscaleDeviceAsync()
    {
        TailscaleDevicesViewModel? picker = null;
        if (!await _dialogs.ShowModalAsync<TailscaleDevicesViewModel>(vm => picker = vm) || picker?.ChosenAddress is not { } address)
        {
            return;
        }

        Address = address;
        TailscaleDevicePicked?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>[Google 원격 장치 목록]: opens the device list in the app, and closes.</summary>
    [RelayCommand]
    private void OpenDeviceList()
    {
        _workspace.Open(CreateDeviceList(_catalog.Catalog.Defaults));
        Close(true);
    }

    /// <summary>GR-04: the clipboard's device link, once it was read (after the modal showed); the offer appears then.</summary>
    private async Task OfferClipboardLinkAsync(IClipboardText clipboard)
    {
        var text = await clipboard.TryGetTextAsync();
        ClipboardDeviceUrl = GoogleRemoteLink.TryNormalizeDeviceUrl(text, out var link) ? link : null;
        OnPropertyChanged(nameof(ClipboardDeviceUrl));
        OnPropertyChanged(nameof(ShowsClipboardOffer));
    }
}
