using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.App.ViewModels.Modals.Editor;

public enum EditorSection
{
    Basic,
    Display,
    Resources,
    Security,
}

/// <summary>A folder choice: <see cref="Id"/> null is the top level.</summary>
public sealed record FolderOption(Guid? Id, string Label);

/// <summary>
/// New/edit connection (CM-01, GR-01, M). The kind (RDP | Google 원격) is chosen for a new connection only (D2); an
/// existing connection — or a session being saved — keeps its own and shows it read-only.
/// <list type="bullet">
/// <item>
/// RDP: the basic section is enough to connect; its credentials can inherit, ask, be typed in or use a profile (CM-07,
/// <see cref="CredentialsSectionViewModel"/>); display, local resources and security can inherit from the parent folder
/// or the defaults (CM-08). A stored password is never decrypted: it is kept, replaced by a newly typed one (protected
/// with <see cref="ICredentialProtector"/> on save) or removed.
/// </item>
/// <item>
/// Google 원격: one section — name, device link (empty opens the device list; a link the user copied is offered once,
/// GR-04), a notice when the WebView2 runtime is missing, folder and description. No way of opening to choose: every
/// Google Remote connection opens in the app (user decision 2026-12-21, docs/plans/GR.md §9; it is saved as
/// <see cref="GoogleRemoteLaunch.InApp"/>). No credentials: Google pages ask for everything.
/// </item>
/// </list>
/// Validation comes from Core's <see cref="ConnectionValidator"/>; the catalog normalizes the device link.
/// </summary>
public sealed partial class ConnectionEditorViewModel : ModalViewModel
{
    private static readonly HashSet<string> TrackedProperties =
    [
        nameof(Name), nameof(Host), nameof(PortText), nameof(SelectedFolder), nameof(Description), nameof(Protocol),
        nameof(DeviceUrlText),
    ];

    private readonly ICatalogService _catalogService;
    private readonly IDialogService _dialogs;
    private readonly IComponentProbe _probe;
    private readonly IClipboardText _clipboard;
    private readonly IReadOnlyList<SectionItem<EditorSection>> _rdpSections;
    private readonly IReadOnlyList<SectionItem<EditorSection>> _googleSections;
    private readonly HashSet<string> _touched = new(StringComparer.Ordinal);
    private ConnectionNode? _original;
    private Guid _id = Guid.NewGuid();
    private bool _showAllErrors;
    private int _loading;
    private ConnectionProtocol _protocol = ConnectionProtocol.Rdp;

    /// <summary>The kind is the one of a session being saved ("연결 저장"): it cannot be chosen.</summary>
    private bool _isProtocolFixed;

    private bool _clipboardRead;

    [ObservableProperty]
    private EditorSection _selectedSection = EditorSection.Basic;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _host = string.Empty;

    [ObservableProperty]
    private string _portText = ConnectionNode.DefaultPort.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    private FolderOption? _selectedFolder;

    [ObservableProperty]
    private string _description = string.Empty;

    /// <summary>Google 원격: the device link as typed (empty opens the device list). The catalog normalizes it on save.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsClipboardOffer))]
    private string _deviceUrlText = string.Empty;

    /// <summary>Google 원격: "이 PC에 WebView2 런타임이 없습니다." when the WebView2 runtime is missing; null otherwise.</summary>
    [ObservableProperty]
    private string? _missingComponentNotice;

    public ConnectionEditorViewModel(
        ICatalogService catalogService,
        ICredentialProtector protector,
        IDialogService dialogs,
        IComponentProbe probe,
        IClipboardText clipboard)
        : base("Modal.ConnectionEditor", ModalSize.Medium)
    {
        _catalogService = catalogService;
        _dialogs = dialogs;
        _probe = probe;
        _clipboard = clipboard;
        Title = Strings.Editor_NewTitle;
        PrimaryText = Strings.Common_Save;
        SecondaryText = Strings.Common_Cancel;
        var basic = new SectionItem<EditorSection>(EditorSection.Basic, Strings.Editor_Section_Basic, "Modal.ConnectionEditor.Section.Basic");
        _rdpSections =
        [
            basic,
            new(EditorSection.Display, Strings.Editor_Section_Display, "Modal.ConnectionEditor.Section.Display"),
            new(EditorSection.Resources, Strings.Editor_Section_Resources, "Modal.ConnectionEditor.Section.Resources"),
            new(EditorSection.Security, Strings.Editor_Section_Security, "Modal.ConnectionEditor.Section.Security"),
        ];
        _googleSections = [basic];
        Credentials = new CredentialsSectionViewModel(catalogService, protector, dialogs, AutomationId);
        Display = new DisplaySectionViewModel { AutomationPrefix = AutomationId + ".Display" };
        Resources = new ResourcesSectionViewModel { AutomationPrefix = AutomationId + ".Resources" };
        Security = new SecuritySectionViewModel { AutomationPrefix = AutomationId + ".Security" };
        Credentials.Edited += OnSectionEdited;
        Display.Edited += OnSectionEdited;
        Resources.Edited += OnSectionEdited;
        Security.Edited += OnSectionEdited;
        Folders = BuildFolderOptions();
        _selectedFolder = Folders[0];
        RefreshInherited();
    }

    /// <summary>The left navigation: four sections for RDP, only '기본' for Google 원격 (the view then hides it).</summary>
    public IReadOnlyList<SectionItem<EditorSection>> Sections => IsGoogleRemote ? _googleSections : _rdpSections;

    public IReadOnlyList<FolderOption> Folders { get; private set; }

    public CredentialsSectionViewModel Credentials { get; }

    public DisplaySectionViewModel Display { get; }

    public ResourcesSectionViewModel Resources { get; }

    public SecuritySectionViewModel Security { get; }

    public bool IsNew => _original is null;

    /// <summary>The saved connection's id after a positive result.</summary>
    public Guid? SavedConnectionId { get; private set; }

    /// <summary>
    /// RDP or Google 원격 (GR-01). Only a new connection can change it (D2): for an existing connection, or a session being
    /// saved, a new value is ignored.
    /// </summary>
    public ConnectionProtocol Protocol
    {
        get => _protocol;
        set
        {
            if (CanChangeProtocol && Enum.IsDefined(value) && value != _protocol)
            {
                SetProtocol(value);
            }
        }
    }

    public bool IsGoogleRemote => _protocol == ConnectionProtocol.GoogleRemote;

    /// <summary>The kind can be chosen (a new connection, not a session being saved): the view shows the RDP | Google 원격 choice.</summary>
    public bool CanChangeProtocol => _original is null && !_isProtocolFixed;

    /// <summary>The kind is fixed and is Google 원격: the view says so read-only where the choice would be.</summary>
    public bool ShowsProtocolText => !CanChangeProtocol && IsGoogleRemote;

    /// <summary>"Google 원격" (or "RDP").</summary>
    public string ProtocolText => IsGoogleRemote ? Strings.Protocol_GoogleRemote : Strings.Protocol_Rdp;

    /// <summary>The left navigation is shown for RDP only (Google 원격 has one section).</summary>
    public bool ShowsNavigation => !IsGoogleRemote;

    public string NamePlaceholder => IsGoogleRemote ? Strings.Editor_GoogleNamePlaceholder : Strings.Editor_NamePlaceholder;

    /// <summary>
    /// The hint under the device link: a new connection is told how to get a link in the app (quick connect's device list,
    /// then "연결 저장"). For a connection that exists, or a session being saved, that way would only make a second connection
    /// (re-review fix N5, docs/plans/GR.md §9.7): just what an empty link means.
    /// </summary>
    public string DeviceUrlHint => CanChangeProtocol ? Strings.Editor_DeviceUrlHint : Strings.Editor_DeviceUrlHintExisting;

    /// <summary>
    /// A Google Remote device link the clipboard held (normalized) when the Google Remote form first showed, or null —
    /// also until the clipboard was read (right after the form is on screen). The clipboard is read once; any other text
    /// is dropped at once and never kept or logged (GR-04, GR-08).
    /// </summary>
    public string? ClipboardDeviceUrl { get; private set; }

    /// <summary>
    /// [Tailscale 기기] next to the host (VP-02, DESIGN-SYSTEM §3.2 '편집기·빠른 연결의 [Tailscale 기기]'): every RDP
    /// connection, whether this PC has Tailscale or not (review fix m4 — nothing is detected here): without it the device
    /// modal says how to install it ([다운로드 페이지], [외부 접속 준비]).
    /// </summary>
    public bool ShowsTailscalePicker => !IsGoogleRemote;

    /// <summary>A Tailscale device was picked and the host filled: the view moves the keyboard focus to the host field.</summary>
    public event EventHandler? TailscaleDevicePicked;

    /// <summary>[클립보드의 링크 사용] next to the device link: a copied link that the field does not hold yet.</summary>
    public bool ShowsClipboardOffer =>
        IsGoogleRemote && ClipboardDeviceUrl is { } link
        && !(GoogleRemoteLink.TryNormalizeDeviceUrl(DeviceUrlText, out var current) && current == link);

    /// <summary>Sets up a new connection in <paramref name="parentId"/> (null = top level).</summary>
    public void InitializeNew(Guid? parentId)
    {
        Loading(() =>
        {
            _original = null;
            _isProtocolFixed = false;
            _id = Guid.NewGuid();
            Title = Strings.Editor_NewTitle;
            Folders = BuildFolderOptions();
            OnPropertyChanged(nameof(Folders));
            SelectedFolder = Folders.FirstOrDefault(f => f.Id == ValidParent(parentId)) ?? Folders[0];
            LoadGoogleRemote(null);
            SetProtocol(ConnectionProtocol.Rdp);
            LoadSections(SettingsOverrides.Empty);
        });
    }

    /// <summary>
    /// A new connection prefilled from an open session ("연결 저장" for a quick connection), of the session's kind. RDP:
    /// name, host, port and user name (asked when connecting). Google 원격: name and the device the session shows
    /// (<c>SessionWorkspace.ConnectionToSave</c>). The fields count as unsaved changes, so closing without saving asks
    /// first. No password is copied.
    /// </summary>
    public void InitializeFromConnection(ResolvedConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        InitializeNew(null);
        Title = Strings.Editor_SaveSessionTitle;

        // The session belongs to the saved connection afterwards: it keeps its kind.
        _isProtocolFixed = true;
        if (connection.Protocol == ConnectionProtocol.GoogleRemote)
        {
            // Settings missing on a Google Remote connection mean the defaults (the device list), never an RDP form.
            var google = connection.GoogleRemote ?? new GoogleRemoteSettings();
            Loading(() =>
            {
                LoadGoogleRemote(null);
                SetProtocol(ConnectionProtocol.GoogleRemote);
            });
            Name = connection.Name;
            DeviceUrlText = google.DeviceUrl ?? string.Empty;
            return;
        }

        NotifyProtocolDisplay();
        Name = connection.Name;
        Host = connection.Host;
        PortText = connection.Port.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(connection.Credentials.UserName))
        {
            Credentials.Choice = CredentialChoice.Prompt;
            Credentials.UserName = connection.Credentials.UserName;
            Credentials.Domain = connection.Credentials.Domain ?? string.Empty;
        }
    }

    /// <summary>Loads an existing connection (its kind cannot change).</summary>
    /// <exception cref="ArgumentException">The id is not a connection of the catalog.</exception>
    public void InitializeEdit(Guid connectionId)
    {
        if (_catalogService.Catalog.Find(connectionId) is not ConnectionNode node)
        {
            throw new ArgumentException($"Connection {connectionId} was not found.", nameof(connectionId));
        }

        Loading(() =>
        {
            _original = node;
            _isProtocolFixed = false;
            _id = node.Id;
            Title = Strings.Editor_EditTitle;
            Folders = BuildFolderOptions();
            OnPropertyChanged(nameof(Folders));
            Name = node.Name;
            Host = node.Host;
            PortText = node.Port.ToString(CultureInfo.InvariantCulture);
            Description = node.Description ?? string.Empty;
            SelectedFolder = Folders.FirstOrDefault(f => f.Id == node.ParentId) ?? Folders[0];
            LoadGoogleRemote(node.GoogleRemote?.DeviceUrl);
            SetProtocol(node.Protocol);
            LoadSections(node.Settings ?? SettingsOverrides.Empty);
        });
    }

    /// <summary>
    /// Builds the node from the fields. RDP: a newly typed password is protected with <see cref="ICredentialProtector"/>
    /// (when <paramref name="protectPassword"/>); a stored one is kept as is (never decrypted); groups this editor does
    /// not show (experience, gateway) are kept. Google 원격: the device link as typed (the catalog normalizes it), no RDP
    /// settings, and <see cref="GoogleRemoteLaunch.InApp"/> — also for a connection stored as a browser window by an older
    /// build (it opens in the app anyway; the app never reads the stored way, docs/plans/GR.md §9).
    /// </summary>
    public ConnectionNode BuildNode(bool protectPassword = true)
    {
        if (IsGoogleRemote)
        {
            return new ConnectionNode
            {
                Id = _id,
                ParentId = SelectedFolder?.Id,
                Name = Name.Trim(),
                Host = string.Empty,
                Port = ConnectionNode.DefaultPort,
                Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
                Order = _original?.Order ?? 0,
                Settings = SettingsOverrides.Empty,
                Protocol = ConnectionProtocol.GoogleRemote,
                GoogleRemote = new GoogleRemoteSettings
                {
                    DeviceUrl = string.IsNullOrWhiteSpace(DeviceUrlText) ? null : DeviceUrlText.Trim(),
                    Launch = GoogleRemoteLaunch.InApp,
                },
            };
        }

        var port = TryParsePort(PortText, out var parsed) ? parsed : _original?.Port ?? ConnectionNode.DefaultPort;
        var baseSettings = _original?.Settings ?? SettingsOverrides.Empty;
        return new ConnectionNode
        {
            Id = _id,
            ParentId = SelectedFolder?.Id,
            Name = Name.Trim(),
            Host = Host.Trim(),
            Port = port,
            Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
            Order = _original?.Order ?? 0,
            Settings = baseSettings with
            {
                Credentials = Credentials.Build(protectPassword),
                Display = Display.Build(),
                Resources = Resources.Build(),
                Security = Security.Build(),
            },
        };
    }

    /// <summary>Validates every field. Shows all errors when <paramref name="showAll"/>; returns true when valid.</summary>
    public bool Validate(bool showAll)
    {
        _showAllErrors |= showAll;
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!IsGoogleRemote)
        {
            AddRdpParseErrors(errors);
        }

        foreach (var error in ConnectionValidator.Validate(BuildNode(protectPassword: false)))
        {
            var key = error.Field switch
            {
                ValidationFields.Port => nameof(PortText),
                ValidationFields.GoogleRemoteDeviceUrl => nameof(DeviceUrlText),
                _ => error.Field,
            };
            errors.TryAdd(key, ValidationMessages.For(error));
        }

        ShowError(nameof(Name), errors.GetValueOrDefault(ValidationFields.Name));
        ShowError(nameof(Host), errors.GetValueOrDefault(ValidationFields.Host));
        ShowError(nameof(PortText), errors.GetValueOrDefault(nameof(PortText)));
        ShowError(nameof(DeviceUrlText), errors.GetValueOrDefault(nameof(DeviceUrlText)));

        // The profile choice is checked once the user tries to save (choosing "프로필" with no profile yet is not an error).
        Credentials.ReportError(_showAllErrors ? errors.GetValueOrDefault(ValidationFields.CredentialsProfile) : null);
        Display.ReportError(nameof(DisplaySectionViewModel.WidthText), errors.GetValueOrDefault(ValidationFields.DisplayWidth));
        Display.ReportError(nameof(DisplaySectionViewModel.HeightText), errors.GetValueOrDefault(ValidationFields.DisplayHeight));
        return errors.Count == 0;
    }

    public override void OnClosed()
    {
        // Drop the typed plaintext as soon as the modal is gone.
        Credentials.ClearTypedPassword();
    }

    /// <summary>Saving is impossible while the connection file is read-only.</summary>
    protected override bool CanRunPrimary() => !_catalogService.IsReadOnly;

    protected override async Task OnPrimaryAsync()
    {
        if (!IsGoogleRemote)
        {
            SplitPortFromHost();
        }

        if (!Validate(showAll: true))
        {
            SelectedSection = IsGoogleRemote || HasErrors || Credentials.HasErrors ? EditorSection.Basic : EditorSection.Display;
            return;
        }

        var node = BuildNode(protectPassword: true);
        Credentials.ClearTypedPassword();
        var catalog = _catalogService.Catalog;
        var stored = _original is null ? catalog.AddConnection(node) : (ConnectionNode)catalog.Update(node);
        SavedConnectionId = stored.Id;
        IsDirty = false;
        await _catalogService.SaveAsync();
        Close(true);
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading > 0 || e.PropertyName is not { } name || !TrackedProperties.Contains(name))
        {
            return;
        }

        IsDirty = true;
        _touched.Add(name);
        if (name == nameof(SelectedFolder))
        {
            RefreshInherited();
        }

        Validate(showAll: false);
    }

    private static bool TryParsePort(string text, out int port) =>
        int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port);

    /// <summary>[클립보드의 링크 사용]: the copied device link goes into the field.</summary>
    [RelayCommand]
    private void UseClipboardLink()
    {
        if (ClipboardDeviceUrl is { } link)
        {
            DeviceUrlText = link;
        }
    }

    /// <summary>
    /// [Tailscale 기기] (VP-02, D6): the device modal over this one. A picked device fills the host — its MagicDNS name or
    /// IP — and, when the name is still empty, the name; the port stays. Cancelled: nothing changes.
    /// </summary>
    [RelayCommand]
    private async Task PickTailscaleDeviceAsync()
    {
        if (IsGoogleRemote)
        {
            return;
        }

        TailscaleDevicesViewModel? picker = null;
        if (!await _dialogs.ShowModalAsync<TailscaleDevicesViewModel>(vm => picker = vm) || picker?.ChosenAddress is not { } address)
        {
            return;
        }

        Host = address;
        if (string.IsNullOrWhiteSpace(Name) && picker.ChosenName is { Length: > 0 } name)
        {
            Name = name;
        }

        TailscaleDevicePicked?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>[구성 요소 확인] on the notice: the components modal over this one; the notice follows what it finds.</summary>
    [RelayCommand]
    private async Task ShowComponentsAsync()
    {
        await _dialogs.ShowModalAsync<ComponentsViewModel>();
        RefreshComponents();
    }

    /// <summary>The port field and the fixed resolution must be numbers (RDP).</summary>
    private void AddRdpParseErrors(Dictionary<string, string> errors)
    {
        if (!TryParsePort(PortText, out _))
        {
            errors[nameof(PortText)] = Strings.Validation_Number;
        }

        var sizeParsed = Display.TryGetSize(out _, out _);
        if (Display.IsEditable && Display.IsFixed && !sizeParsed)
        {
            if (!DisplaySectionViewModel.TryParse(Display.WidthText, out _))
            {
                errors[ValidationFields.DisplayWidth] = Strings.Validation_Number;
            }

            if (!DisplaySectionViewModel.TryParse(Display.HeightText, out _))
            {
                errors[ValidationFields.DisplayHeight] = Strings.Validation_Number;
            }
        }
    }

    /// <summary>Switches the form to <paramref name="protocol"/> (no checks: the callers decide whether it may change).</summary>
    private void SetProtocol(ConnectionProtocol protocol)
    {
        if (protocol == ConnectionProtocol.GoogleRemote)
        {
            // Google 원격 has the basic section only.
            SelectedSection = EditorSection.Basic;
        }

        if (!SetProperty(ref _protocol, protocol, nameof(Protocol)))
        {
            NotifyProtocolDisplay();
            return;
        }

        NotifyProtocolDisplay();
        if (IsGoogleRemote)
        {
            _ = ReadClipboardOnceAsync();
        }

        RefreshComponents();
    }

    private void NotifyProtocolDisplay()
    {
        OnPropertyChanged(nameof(IsGoogleRemote));
        OnPropertyChanged(nameof(Sections));
        OnPropertyChanged(nameof(CanChangeProtocol));
        OnPropertyChanged(nameof(ShowsProtocolText));
        OnPropertyChanged(nameof(ProtocolText));
        OnPropertyChanged(nameof(ShowsNavigation));
        OnPropertyChanged(nameof(NamePlaceholder));
        OnPropertyChanged(nameof(DeviceUrlHint));
        OnPropertyChanged(nameof(ShowsClipboardOffer));
        OnPropertyChanged(nameof(ShowsTailscalePicker));
    }

    /// <summary>
    /// The Google 원격 field of a connection (or of a new one: no link). Call it before <see cref="SetProtocol"/>, which
    /// checks the WebView2 runtime once the form is Google 원격.
    /// </summary>
    private void LoadGoogleRemote(string? deviceUrl) => DeviceUrlText = deviceUrl ?? string.Empty;

    /// <summary>
    /// GR-04: the clipboard is read once, when the Google 원격 form first shows — after the modal (or the form) is on
    /// screen (review fix A4: the read may wait for the clipboard's owner); the offer appears then. Only a device link is
    /// kept (normalized); any other text is dropped at once and never logged (GR-08).
    /// </summary>
    private async Task ReadClipboardOnceAsync()
    {
        if (_clipboardRead)
        {
            return;
        }

        _clipboardRead = true;
        var text = await _clipboard.TryGetTextAsync();
        ClipboardDeviceUrl = GoogleRemoteLink.TryNormalizeDeviceUrl(text, out var link) ? link : null;
        OnPropertyChanged(nameof(ClipboardDeviceUrl));
        OnPropertyChanged(nameof(ShowsClipboardOffer));
    }

    /// <summary>
    /// The notice under the device link: the WebView2 runtime every Google Remote connection opens with (the browsers are
    /// only for the emergency "브라우저로 열기"). Registry and files only (milliseconds); RDP never checks.
    /// </summary>
    private void RefreshComponents() =>
        MissingComponentNotice = IsGoogleRemote && !_probe.Probe(RemoteComponent.WebView2Runtime).IsInstalled
            ? Strings.Editor_MissingWebView2
            : null;

    /// <summary>"server:3390" or "[fe80::1]:3390" typed into the host field: move the port to the port field.</summary>
    private void SplitPortFromHost()
    {
        var host = Host.Trim();
        if (HostAddressParser.IsValidHost(host) || !HostAddressParser.TryParse(host, out var address))
        {
            return;
        }

        Host = address.Host;
        PortText = address.Port.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Loads every section from the node's own groups and what the selected folder passes down.</summary>
    private void LoadSections(SettingsOverrides own)
    {
        var inherited = ResolveInherited();
        var values = inherited.Values;
        Credentials.Load(own.Credentials, values.Credentials, inherited.Origins[SettingsGroup.Credentials]);
        Display.Load(own.Display, values.Display, inherited.Origins[SettingsGroup.Display]);
        Resources.Load(own.Resources, values.Resources, inherited.Origins[SettingsGroup.Resources]);
        Security.Load(own.Security, values.Security, inherited.Origins[SettingsGroup.Security]);
    }

    private void ShowError(string propertyName, string? message) =>
        SetError(propertyName, _showAllErrors || _touched.Contains(propertyName) ? message : null);

    private void OnSectionEdited(object? sender, EventArgs e)
    {
        if (_loading > 0)
        {
            return;
        }

        IsDirty = true;
        Validate(showAll: false);
    }

    /// <summary>What a node in the selected folder inherits (profiles not expanded: the editor shows them as profiles).</summary>
    private InheritedSettings ResolveInherited() => _catalogService.Catalog.ResolveInherited(SelectedFolder?.Id);

    private void RefreshInherited()
    {
        var inherited = ResolveInherited();
        var values = inherited.Values;
        Credentials.SetInherited(values.Credentials, inherited.Origins[SettingsGroup.Credentials]);
        Display.SetInherited(values.Display, inherited.Origins[SettingsGroup.Display]);
        Resources.SetInherited(values.Resources, inherited.Origins[SettingsGroup.Resources]);
        Security.SetInherited(values.Security, inherited.Origins[SettingsGroup.Security]);
    }

    private Guid? ValidParent(Guid? parentId) =>
        parentId is Guid id && _catalogService.Catalog.Find(id) is FolderNode ? id : null;

    private List<FolderOption> BuildFolderOptions()
    {
        var options = new List<FolderOption> { new(null, Strings.Editor_RootFolder) };
        var catalog = _catalogService.Catalog;
        void Walk(Guid? parentId, string prefix)
        {
            foreach (var folder in catalog.GetChildren(parentId).OfType<FolderNode>())
            {
                var label = prefix.Length == 0 ? folder.Name : prefix + Strings.Editor_FolderPathSeparator + folder.Name;
                options.Add(new FolderOption(folder.Id, label));
                Walk(folder.Id, label);
            }
        }

        Walk(null, string.Empty);
        return options;
    }

    private void Loading(Action action)
    {
        _loading++;
        try
        {
            action();
        }
        finally
        {
            _loading--;
        }

        _touched.Clear();
        _showAllErrors = false;
        IsDirty = false;
        Validate(showAll: false);
    }
}
