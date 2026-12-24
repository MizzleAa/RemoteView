using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>
/// New/edit credential profile (CM-07, S): name (required, unique ignoring case), user name, domain and password. A typed
/// password is protected with <see cref="ICredentialProtector"/> on save; a stored one is never decrypted — it is kept,
/// replaced or removed. Saving writes the catalog at once (every connection using the profile follows).
/// </summary>
public sealed partial class CredentialProfileEditorViewModel : ModalViewModel
{
    private static readonly HashSet<string> TrackedProperties =
        [nameof(Name), nameof(UserName), nameof(Domain), nameof(Password), nameof(HasStoredPassword)];

    private readonly ICatalogService _catalogService;
    private readonly ICredentialProtector _protector;
    private CredentialProfile? _original;
    private Guid _id = Guid.NewGuid();
    private bool _showAllErrors;
    private bool _nameTouched;
    private int _loading;

    [ObservableProperty]
    private string _name = string.Empty;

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

    public CredentialProfileEditorViewModel(ICatalogService catalogService, ICredentialProtector protector)
        : base("Modal.ProfileEditor", ModalSize.Small)
    {
        _catalogService = catalogService;
        _protector = protector;
        Title = Strings.ProfileEditor_NewTitle;
        PrimaryText = Strings.Common_Save;
        SecondaryText = Strings.Common_Cancel;
    }

    public string PasswordPlaceholder => HasStoredPassword ? Strings.Editor_PasswordStored : string.Empty;

    public bool IsNew => _original is null;

    /// <summary>The saved profile's id after a positive result.</summary>
    public Guid? SavedProfileId { get; private set; }

    public void InitializeNew() => Loading(() =>
    {
        _original = null;
        _id = Guid.NewGuid();
        Title = Strings.ProfileEditor_NewTitle;
        Name = string.Empty;
        UserName = string.Empty;
        Domain = string.Empty;
        Password = string.Empty;
        HasStoredPassword = false;
    });

    /// <exception cref="ArgumentException">The profile does not exist.</exception>
    public void InitializeEdit(Guid profileId)
    {
        var profile = _catalogService.Catalog.FindProfile(profileId)
            ?? throw new ArgumentException($"Profile {profileId} was not found.", nameof(profileId));
        Loading(() =>
        {
            _original = profile;
            _id = profile.Id;
            Title = Strings.ProfileEditor_EditTitle;
            Name = profile.Name;
            UserName = profile.UserName ?? string.Empty;
            Domain = profile.Domain ?? string.Empty;
            Password = string.Empty;
            HasStoredPassword = profile.Password is not null;
        });
    }

    /// <summary>Checks the name: required and not used by another profile (ignoring case and surrounding spaces).</summary>
    public bool Validate(bool showAll)
    {
        _showAllErrors |= showAll;
        var name = Name.Trim();
        string? error = null;
        if (name.Length == 0)
        {
            error = Strings.Validation_NameRequired;
        }
        else if (_catalogService.Catalog.CredentialProfiles.Any(other =>
                     other.Id != _id && string.Equals(other.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            error = Strings.Validation_ProfileNameDuplicate;
        }

        SetError(nameof(Name), _showAllErrors || _nameTouched ? error : null);
        return error is null;
    }

    public override void OnClosed()
    {
        // Drop the typed plaintext as soon as the modal is gone.
        Password = string.Empty;
    }

    protected override bool CanRunPrimary() => !_catalogService.IsReadOnly;

    protected override async Task OnPrimaryAsync()
    {
        if (!Validate(showAll: true))
        {
            return;
        }

        ProtectedSecret? password = null;
        if (!string.IsNullOrEmpty(Password))
        {
            password = _protector.Protect(Password);
        }
        else if (HasStoredPassword)
        {
            password = _original?.Password;
        }

        Password = string.Empty;
        var profile = new CredentialProfile
        {
            Id = _id,
            Name = Name.Trim(),
            UserName = UserName,
            Domain = Domain,
            Password = password,
        };
        var catalog = _catalogService.Catalog;
        var stored = _original is null ? catalog.AddProfile(profile) : catalog.UpdateProfile(profile);
        SavedProfileId = stored.Id;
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
        if (name == nameof(Name))
        {
            _nameTouched = true;
            Validate(showAll: false);
        }
    }

    [RelayCommand]
    private void RemoveStoredPassword()
    {
        HasStoredPassword = false;
        Password = string.Empty;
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

        _showAllErrors = false;
        _nameTouched = false;
        IsDirty = false;
        SetError(nameof(Name), null);
    }
}
