using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;

namespace RemoteView.App.ViewModels.Modals.Editor;

/// <summary>The four choices of the credentials combo (CM-07, DESIGN-SYSTEM §3.3 "자격 증명 선택").</summary>
public enum CredentialChoice
{
    /// <summary>"상위 설정 사용": no own group; the folder chain or the defaults decide.</summary>
    Inherit,

    /// <summary>"연결 시 묻기": Windows asks; user name and domain are prefilled.</summary>
    Prompt,

    /// <summary>"직접 입력": user name, domain and a protected password on this node.</summary>
    Direct,

    /// <summary>"프로필": a shared credential profile.</summary>
    Profile,
}

/// <summary>An entry of the credentials combo.</summary>
public sealed record CredentialChoiceOption(CredentialChoice Value, string Label, string AutomationId);

/// <summary>
/// An entry of the profile combo. <see cref="Account"/> previews the profile's account ("CONTOSO\admin", never the
/// password). <see cref="IsMissing"/>: the node refers to a profile that no longer exists (deleted, damaged file).
/// </summary>
public sealed record ProfileOption(Guid Id, string Label, string? Account, bool IsMissing);

/// <summary>Texts shared by the editor sections.</summary>
internal static class EditorText
{
    /// <summary>"← 운영" for a folder, "← 기본값" for the defaults.</summary>
    public static string Origin(SettingOrigin origin) => origin switch
    {
        SettingOrigin.FolderOrigin folder => string.Format(CultureInfo.CurrentCulture, Strings.Editor_OriginFolder, folder.Name),
        _ => Strings.Editor_OriginDefaults,
    };

    /// <summary>"CONTOSO\admin", "admin", or null without a user name.</summary>
    public static string? Account(string? userName, string? domain)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(domain) ? userName.Trim() : domain.Trim() + "\\" + userName.Trim();
    }
}

/// <summary>
/// The credentials of a connection or a folder (CM-07, shared by both editors): inherit, ask when connecting, direct
/// (user name, domain, password) or a credential profile. While inheriting it summarizes what is inherited and from
/// where; with a profile it previews the profile's account. A stored password is never decrypted: it is kept, replaced
/// by a newly typed one (protected on save) or removed. Inherited and profile passwords are never copied.
/// </summary>
public sealed partial class CredentialsSectionViewModel : ValidatableViewModel
{
    private static readonly HashSet<string> EditProperties =
    [
        nameof(Choice), nameof(UserName), nameof(Domain), nameof(Password), nameof(HasStoredPassword), nameof(SelectedProfile),
    ];

    private readonly ICatalogService _catalog;
    private readonly ICredentialProtector _protector;
    private readonly IDialogService _dialogs;
    private CredentialsSettings _inherited = CredentialsSettings.Default;
    private SettingOrigin _origin = SettingOrigin.Defaults;
    private ProtectedSecret? _storedPassword;
    private int _loading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInherit), nameof(IsPrompt), nameof(IsDirect), nameof(IsProfile), nameof(HasAccountFields))]
    private CredentialChoice _choice = CredentialChoice.Inherit;

    [ObservableProperty]
    private string _userName = string.Empty;

    [ObservableProperty]
    private string _domain = string.Empty;

    /// <summary>A newly typed password (plaintext only while the modal is open). Empty keeps the stored one.</summary>
    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PasswordPlaceholder))]
    private bool _hasStoredPassword;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProfileAccount))]
    private ProfileOption? _selectedProfile;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoProfiles), nameof(ProfileAccount))]
    private IReadOnlyList<ProfileOption> _profiles = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InheritedText))]
    private string _inheritedSummary = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InheritedText))]
    private string _inheritedOrigin = string.Empty;

    /// <param name="automationPrefix">The modal's automation id (<c>Modal.ConnectionEditor</c>, <c>Modal.FolderEditor</c>).</param>
    public CredentialsSectionViewModel(ICatalogService catalog, ICredentialProtector protector, IDialogService dialogs, string automationPrefix)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(automationPrefix);
        _catalog = catalog;
        _protector = protector;
        _dialogs = dialogs;
        AutomationPrefix = automationPrefix;
        Choices =
        [
            Option(CredentialChoice.Inherit, Strings.Editor_UseParent),
            Option(CredentialChoice.Prompt, Strings.Editor_CredentialPrompt),
            Option(CredentialChoice.Direct, Strings.Editor_CredentialDirect),
            Option(CredentialChoice.Profile, Strings.Editor_CredentialProfile),
        ];
        RefreshProfiles(null);
        RefreshInheritedText();
    }

    /// <summary>Raised when the user changes anything (not when values are loaded).</summary>
    public event EventHandler? Edited;

    /// <summary>The modal's automation id; the section's controls append their names (<c>.Credentials.Mode</c>, <c>.UserName</c>).</summary>
    public string AutomationPrefix { get; }

    public IReadOnlyList<CredentialChoiceOption> Choices { get; }

    public bool IsInherit => Choice == CredentialChoice.Inherit;

    public bool IsPrompt => Choice == CredentialChoice.Prompt;

    public bool IsDirect => Choice == CredentialChoice.Direct;

    public bool IsProfile => Choice == CredentialChoice.Profile;

    /// <summary>User name and domain are edited here (direct and ask when connecting).</summary>
    public bool HasAccountFields => Choice is CredentialChoice.Direct or CredentialChoice.Prompt;

    public string PasswordPlaceholder => HasStoredPassword ? Strings.Editor_PasswordStored : string.Empty;

    public bool HasNoProfiles => Profiles.Count == 0;

    /// <summary>The inherited summary with its origin, for the tooltip of the (trimmed) one-line summary.</summary>
    public string InheritedText => InheritedSummary + " " + InheritedOrigin;

    /// <summary>Under the profile combo: the account of the selected profile, or why there is none.</summary>
    public string ProfileAccount => SelectedProfile switch
    {
        null => HasNoProfiles ? Strings.Editor_NoProfiles : string.Empty,
        { IsMissing: true } => Strings.Editor_ProfileMissingHint,
        { Account: { } account } => account,
        _ => Strings.Editor_ProfileNoAccount,
    };

    /// <summary>New profiles cannot be saved while the connection file is read-only.</summary>
    public bool CanCreateProfile => !_catalog.IsReadOnly;

    /// <summary>
    /// Shows the node's own group (null = "상위 설정 사용") and what it would inherit. <paramref name="inherited"/> is the
    /// unexpanded group (a profile stays a profile: the catalog's <c>ResolveInherited</c>).
    /// </summary>
    public void Load(CredentialsSettings? own, CredentialsSettings inherited, SettingOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(inherited);
        ArgumentNullException.ThrowIfNull(origin);
        _loading++;
        try
        {
            _inherited = inherited;
            _origin = origin;
            var ownProfile = own is { Mode: CredentialMode.Profile } ? own.ProfileId : null;
            RefreshProfiles(ownProfile);
            _storedPassword = own is { Mode: CredentialMode.Direct } ? own.Password : null;
            HasStoredPassword = _storedPassword is not null;
            Password = string.Empty;
            var account = own is { Mode: CredentialMode.Direct or CredentialMode.Prompt };
            UserName = account ? own!.UserName ?? string.Empty : string.Empty;
            Domain = account ? own!.Domain ?? string.Empty : string.Empty;
            SelectedProfile = ownProfile is Guid id ? Profiles.FirstOrDefault(profile => profile.Id == id) : null;
            Choice = own?.Mode switch
            {
                null => CredentialChoice.Inherit,
                CredentialMode.Direct => CredentialChoice.Direct,
                CredentialMode.Profile => CredentialChoice.Profile,
                _ => CredentialChoice.Prompt,
            };
            ReportError(null);
            RefreshInheritedText();
        }
        finally
        {
            _loading--;
        }
    }

    /// <summary>Updates what is inherited (the connection moved to another folder in the editor).</summary>
    public void SetInherited(CredentialsSettings inherited, SettingOrigin origin)
    {
        ArgumentNullException.ThrowIfNull(inherited);
        ArgumentNullException.ThrowIfNull(origin);
        _inherited = inherited;
        _origin = origin;
        RefreshInheritedText();
    }

    /// <summary>
    /// The node's own group: null while inheriting. Direct uses the newly typed password — protected with
    /// <see cref="ICredentialProtector"/> when <paramref name="protectPassword"/> (validation builds without encrypting) —
    /// otherwise the stored one unless it was removed. A profile group carries only the profile id.
    /// </summary>
    public CredentialsSettings? Build(bool protectPassword) => Choice switch
    {
        CredentialChoice.Inherit => null,
        CredentialChoice.Direct => new CredentialsSettings
        {
            Mode = CredentialMode.Direct,
            UserName = TrimToNull(UserName),
            Domain = TrimToNull(Domain),
            Password = DirectPassword(protectPassword),
        },
        CredentialChoice.Profile => new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = SelectedProfile?.Id },
        _ => new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = TrimToNull(UserName), Domain = TrimToNull(Domain) },
    };

    /// <summary>Drops the typed plaintext (the modal closed or saved).</summary>
    public void ClearTypedPassword()
    {
        _loading++;
        try
        {
            Password = string.Empty;
        }
        finally
        {
            _loading--;
        }
    }

    /// <summary>Shows (or clears) the "프로필을 고르세요." error under the profile combo.</summary>
    internal void ReportError(string? message) => SetError(nameof(SelectedProfile), message);

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading == 0 && e.PropertyName is { } name && EditProperties.Contains(name))
        {
            Edited?.Invoke(this, EventArgs.Empty);
        }
    }

    [RelayCommand]
    private void RemoveStoredPassword()
    {
        HasStoredPassword = false;
        Password = string.Empty;
    }

    /// <summary>"새 프로필": the profile editor over this modal; a saved profile is selected right away.</summary>
    [RelayCommand(CanExecute = nameof(CanCreateProfile))]
    private async Task NewProfileAsync()
    {
        CredentialProfileEditorViewModel? editor = null;
        var saved = await _dialogs.ShowModalAsync<CredentialProfileEditorViewModel>(vm =>
        {
            editor = vm;
            vm.InitializeNew();
        });
        if (!saved || editor?.SavedProfileId is not Guid id)
        {
            return;
        }

        RefreshProfiles(SelectedProfile is { IsMissing: true } missing ? missing.Id : null);
        Choice = CredentialChoice.Profile;
        SelectedProfile = Profiles.FirstOrDefault(profile => profile.Id == id);
    }

    partial void OnChoiceChanged(CredentialChoice oldValue, CredentialChoice newValue)
    {
        if (_loading > 0)
        {
            return;
        }

        // Start editing from the account that was on screen (never its password): only into empty fields.
        if (newValue is CredentialChoice.Direct or CredentialChoice.Prompt
            && oldValue is CredentialChoice.Inherit or CredentialChoice.Profile
            && string.IsNullOrWhiteSpace(UserName)
            && string.IsNullOrWhiteSpace(Domain))
        {
            var (userName, domain) = oldValue == CredentialChoice.Inherit ? AccountOf(_inherited) : AccountOf(SelectedProfile);
            UserName = userName ?? string.Empty;
            Domain = domain ?? string.Empty;
        }

        if (newValue == CredentialChoice.Profile && SelectedProfile is null)
        {
            SelectedProfile = Profiles.FirstOrDefault(profile => !profile.IsMissing);
        }
    }

    partial void OnSelectedProfileChanged(ProfileOption? value)
    {
        if (value is not null)
        {
            ReportError(null);
        }
    }

    private static string? TrimToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string WithAccount(string mode, string? account) =>
        account is null ? mode : string.Format(CultureInfo.CurrentCulture, Strings.Editor_SummaryWithAccount, mode, account);

    private CredentialChoiceOption Option(CredentialChoice value, string label) =>
        new(value, label, $"{AutomationPrefix}.Credentials.Mode.{value}");

    private ProtectedSecret? DirectPassword(bool protectPassword)
    {
        if (!string.IsNullOrEmpty(Password))
        {
            // Validation builds the group too; it must not encrypt (or keep) the typed text.
            return protectPassword ? _protector.Protect(Password) : _storedPassword;
        }

        return HasStoredPassword ? _storedPassword : null;
    }

    private (string? UserName, string? Domain) AccountOf(CredentialsSettings group)
    {
        if (group.Mode != CredentialMode.Profile)
        {
            return (group.UserName, group.Domain);
        }

        var profile = group.ProfileId is Guid id ? _catalog.Catalog.FindProfile(id) : null;
        return (profile?.UserName, profile?.Domain);
    }

    private (string? UserName, string? Domain) AccountOf(ProfileOption? option)
    {
        var profile = option is { IsMissing: false } ? _catalog.Catalog.FindProfile(option.Id) : null;
        return (profile?.UserName, profile?.Domain);
    }

    /// <summary>The catalog's profiles; a missing profile the node refers to stays selectable at the end.</summary>
    private void RefreshProfiles(Guid? missingId)
    {
        var selectedId = SelectedProfile?.Id;
        var options = _catalog.Catalog.CredentialProfiles
            .Select(profile => new ProfileOption(profile.Id, profile.Name, EditorText.Account(profile.UserName, profile.Domain), IsMissing: false))
            .ToList();
        if (missingId is Guid id && options.TrueForAll(option => option.Id != id))
        {
            options.Add(new ProfileOption(id, Strings.Editor_ProfileMissing, Account: null, IsMissing: true));
        }

        Profiles = options;
        if (selectedId is Guid keep)
        {
            SelectedProfile = options.Find(option => option.Id == keep);
        }
    }

    /// <summary>"직접 입력 · CONTOSO\admin" / "연결 시 묻기" / "프로필 '운영 관리자'" and "← 운영".</summary>
    private void RefreshInheritedText()
    {
        InheritedSummary = _inherited.Mode switch
        {
            CredentialMode.Profile => _inherited.ProfileId is Guid id && _catalog.Catalog.FindProfile(id) is { } profile
                ? string.Format(CultureInfo.CurrentCulture, Strings.Editor_SummaryProfile, profile.Name)
                : Strings.Editor_ProfileMissing,
            CredentialMode.Direct => WithAccount(Strings.Editor_CredentialDirect, EditorText.Account(_inherited.UserName, _inherited.Domain)),
            _ => WithAccount(Strings.Editor_CredentialPrompt, EditorText.Account(_inherited.UserName, _inherited.Domain)),
        };
        InheritedOrigin = EditorText.Origin(_origin);
    }
}
