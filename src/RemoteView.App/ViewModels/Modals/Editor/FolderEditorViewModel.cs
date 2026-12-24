using System.ComponentModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.App.ViewModels.Modals.Editor;

public enum FolderEditorSection
{
    Basic,
    Credentials,
    Display,
    Resources,
    Security,
}

/// <summary>
/// Folder editor (CM-08, M): the name and the folder's defaults per section — credentials, display, local resources,
/// security — each with "상위 설정 사용" and where the inherited value comes from. What a folder sets is inherited by the
/// connections and folders below it whose section inherits. Experience and gateway groups (M5) are kept as they are.
/// Opened from the connection list ([편집] on a folder).
/// </summary>
public sealed partial class FolderEditorViewModel : ModalViewModel
{
    private readonly ICatalogService _catalogService;
    private FolderNode? _original;
    private bool _showAllErrors;
    private bool _nameTouched;
    private int _loading;

    [ObservableProperty]
    private FolderEditorSection _selectedSection = FolderEditorSection.Basic;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string _location = string.Empty;

    [ObservableProperty]
    private string _contents = string.Empty;

    public FolderEditorViewModel(ICatalogService catalogService, ICredentialProtector protector, IDialogService dialogs)
        : base("Modal.FolderEditor", ModalSize.Medium)
    {
        _catalogService = catalogService;
        Title = Strings.FolderEditor_Title;
        PrimaryText = Strings.Common_Save;
        SecondaryText = Strings.Common_Cancel;
        Sections =
        [
            new(FolderEditorSection.Basic, Strings.Editor_Section_Basic, "Modal.FolderEditor.Section.Basic"),
            new(FolderEditorSection.Credentials, Strings.Editor_Credentials, "Modal.FolderEditor.Section.Credentials"),
            new(FolderEditorSection.Display, Strings.Editor_Section_Display, "Modal.FolderEditor.Section.Display"),
            new(FolderEditorSection.Resources, Strings.Editor_Section_Resources, "Modal.FolderEditor.Section.Resources"),
            new(FolderEditorSection.Security, Strings.Editor_Section_Security, "Modal.FolderEditor.Section.Security"),
        ];
        Credentials = new CredentialsSectionViewModel(catalogService, protector, dialogs, AutomationId);
        Display = new DisplaySectionViewModel { AutomationPrefix = AutomationId + ".Display" };
        Resources = new ResourcesSectionViewModel { AutomationPrefix = AutomationId + ".Resources" };
        Security = new SecuritySectionViewModel { AutomationPrefix = AutomationId + ".Security" };
        Credentials.Edited += OnSectionEdited;
        Display.Edited += OnSectionEdited;
        Resources.Edited += OnSectionEdited;
        Security.Edited += OnSectionEdited;
    }

    public IReadOnlyList<SectionItem<FolderEditorSection>> Sections { get; }

    public CredentialsSectionViewModel Credentials { get; }

    public DisplaySectionViewModel Display { get; }

    public ResourcesSectionViewModel Resources { get; }

    public SecuritySectionViewModel Security { get; }

    /// <summary>The edited folder's id.</summary>
    public Guid? FolderId => _original?.Id;

    /// <summary>Loads a folder: its own groups and what its parent passes down.</summary>
    /// <exception cref="ArgumentException">The id is not a folder of the catalog.</exception>
    public void InitializeEdit(Guid folderId)
    {
        var catalog = _catalogService.Catalog;
        if (catalog.Find(folderId) is not FolderNode folder)
        {
            throw new ArgumentException($"Folder {folderId} was not found.", nameof(folderId));
        }

        _loading++;
        try
        {
            _original = folder;
            Name = folder.Name;
            Location = LocationOf(folder);
            Contents = ContentsOf(folder.Id);
            var own = folder.Settings ?? SettingsOverrides.Empty;
            var inherited = catalog.ResolveInherited(folder.ParentId);
            var values = inherited.Values;
            Credentials.Load(own.Credentials, values.Credentials, inherited.Origins[SettingsGroup.Credentials]);
            Display.Load(own.Display, values.Display, inherited.Origins[SettingsGroup.Display]);
            Resources.Load(own.Resources, values.Resources, inherited.Origins[SettingsGroup.Resources]);
            Security.Load(own.Security, values.Security, inherited.Origins[SettingsGroup.Security]);
        }
        finally
        {
            _loading--;
        }

        _showAllErrors = false;
        _nameTouched = false;
        IsDirty = false;
        Validate(showAll: false);
    }

    /// <summary>The folder with the edited name and groups (experience and gateway kept). Passwords as in the connection editor.</summary>
    public FolderNode BuildFolder(bool protectPassword = true)
    {
        var original = _original ?? throw new InvalidOperationException("No folder is loaded.");
        var baseSettings = original.Settings ?? SettingsOverrides.Empty;
        return original with
        {
            Name = Name.Trim(),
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
        if (_original is null)
        {
            return false;
        }

        _showAllErrors |= showAll;
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Display.IsEditable && Display.IsFixed)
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

        foreach (var error in ConnectionValidator.Validate(BuildFolder(protectPassword: false)))
        {
            errors.TryAdd(error.Field, ValidationMessages.For(error));
        }

        SetError(nameof(Name), _showAllErrors || _nameTouched ? errors.GetValueOrDefault(ValidationFields.Name) : null);
        Credentials.ReportError(_showAllErrors ? errors.GetValueOrDefault(ValidationFields.CredentialsProfile) : null);
        Display.ReportError(nameof(DisplaySectionViewModel.WidthText), errors.GetValueOrDefault(ValidationFields.DisplayWidth));
        Display.ReportError(nameof(DisplaySectionViewModel.HeightText), errors.GetValueOrDefault(ValidationFields.DisplayHeight));
        return errors.Count == 0;
    }

    public override void OnClosed() => Credentials.ClearTypedPassword();

    /// <summary>Saving is impossible while the connection file is read-only.</summary>
    protected override bool CanRunPrimary() => !_catalogService.IsReadOnly;

    protected override async Task OnPrimaryAsync()
    {
        if (!Validate(showAll: true))
        {
            SelectedSection = HasErrors ? FolderEditorSection.Basic
                : Credentials.HasErrors ? FolderEditorSection.Credentials
                : FolderEditorSection.Display;
            return;
        }

        var folder = BuildFolder(protectPassword: true);
        Credentials.ClearTypedPassword();
        _catalogService.Catalog.Update(folder);
        IsDirty = false;
        await _catalogService.SaveAsync();
        Close(true);
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (_loading > 0 || e.PropertyName != nameof(Name))
        {
            return;
        }

        IsDirty = true;
        _nameTouched = true;
        Validate(showAll: false);
    }

    private void OnSectionEdited(object? sender, EventArgs e)
    {
        if (_loading > 0)
        {
            return;
        }

        IsDirty = true;
        Validate(showAll: false);
    }

    /// <summary>"최상위" or the parent folders: "운영 / 실험실".</summary>
    private string LocationOf(FolderNode folder)
    {
        var ancestors = _catalogService.Catalog.GetAncestors(folder.Id);
        return ancestors.Count == 0
            ? Strings.Editor_RootFolder
            : string.Join(Strings.Editor_FolderPathSeparator, ancestors.Select(ancestor => ancestor.Name));
    }

    /// <summary>"연결 n개 · 폴더 m개" below the folder (all levels).</summary>
    private string ContentsOf(Guid folderId)
    {
        var connections = 0;
        var folders = 0;
        var pending = new Stack<Guid>();
        pending.Push(folderId);
        while (pending.Count > 0)
        {
            foreach (var child in _catalogService.Catalog.GetChildren(pending.Pop()))
            {
                if (child is FolderNode)
                {
                    folders++;
                    pending.Push(child.Id);
                }
                else
                {
                    connections++;
                }
            }
        }

        return string.Format(CultureInfo.CurrentCulture, Strings.FolderEditor_ContentsFormat, connections, folders);
    }
}
