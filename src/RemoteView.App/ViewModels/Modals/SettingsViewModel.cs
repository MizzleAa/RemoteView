using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.Core.Abstractions;
using RemoteView.Infrastructure;
using AppThemeMode = RemoteView.Core.Model.ThemeMode;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>Settings sections in the left navigation (ST-01).</summary>
public enum SettingsSection
{
    General,
    Profiles,

    /// <summary>"가져오기/내보내기" (M4 step 6, CM-09/10).</summary>
    ImportExport,
    Backups,

    /// <summary>"Google 원격" (M7 step 2b, GR-07).</summary>
    GoogleRemote,

    /// <summary>"외부 접속" (M8 step 2a, VP-01, VP-04): between Google 원격 and 단축키 (docs/plans/VPN.md D9).</summary>
    RemoteAccess,
    Shortcuts,
    About,
}

/// <summary>One row of the shortcut list: the action and its keys ("Ctrl", "K").</summary>
public sealed record ShortcutEntry(string Action, IReadOnlyList<string> Keys)
{
    public static ShortcutEntry Of(string action, string gesture) =>
        new(action, gesture.Length == 1 ? [gesture] : gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
}

/// <summary>
/// Settings (ST-01, L): general (theme, applied immediately), credential profiles (CM-07), import/export (CM-09/10),
/// backups (CM-11), Google 원격 (GR-07), 외부 접속 (VP-01, VP-04), shortcuts (static list) and about. The backup list
/// is read — and this PC's Tailscale checked — the first time its section opens (never when the settings open).
/// </summary>
public sealed partial class SettingsViewModel : ModalViewModel
{
    private readonly IThemeService _themeService;
    private readonly ISystemLauncher _launcher;
    private readonly IDialogService _dialogs;
    private AppThemeMode _themeValue;

    [ObservableProperty]
    private SettingsSection _selectedSection = SettingsSection.General;

    public SettingsViewModel(
        IThemeService theme,
        ISystemLauncher launcher,
        IDialogService dialogs,
        AppInfo info,
        ICatalogService catalog,
        IConnectionBackupStore backups,
        IFileDialogService files,
        ISessionWorkspace workspace,
        IInAppSignIn signIn,
        ITailscaleStatus tailscale,
        IComponentProbe probe,
        IRemoteDesktopHostProbe rdpHost,
        IClipboardText clipboard)
        : base("Modal.Settings", ModalSize.Large)
    {
        _themeService = theme;
        _launcher = launcher;
        _dialogs = dialogs;
        Info = info;
        _themeValue = theme.Mode;
        Title = Strings.Settings_Title;
        PrimaryText = null;
        SecondaryText = Strings.Common_Close;
        Sections =
        [
            new(SettingsSection.General, Strings.Settings_Section_General, "Modal.Settings.Section.General"),
            new(SettingsSection.Profiles, Strings.Settings_Section_Profiles, "Modal.Settings.Section.Profiles"),
            new(SettingsSection.ImportExport, Strings.Settings_Section_ImportExport, "Modal.Settings.Section.ImportExport"),
            new(SettingsSection.Backups, Strings.Settings_Section_Backups, "Modal.Settings.Section.Backups"),
            new(SettingsSection.GoogleRemote, Strings.Settings_Section_GoogleRemote, "Modal.Settings.Section.GoogleRemote"),
            new(SettingsSection.RemoteAccess, Strings.Settings_Section_RemoteAccess, "Modal.Settings.Section.RemoteAccess"),
            new(SettingsSection.Shortcuts, Strings.Settings_Section_Shortcuts, "Modal.Settings.Section.Shortcuts"),
            new(SettingsSection.About, Strings.Settings_Section_About, "Modal.Settings.Section.About"),
        ];
        Profiles = new ProfileListViewModel(catalog, dialogs);
        ImportExport = new ImportExportViewModel(catalog, dialogs, files);
        Backups = new BackupListViewModel(catalog, backups, dialogs);
        GoogleRemote = new GoogleRemoteSettingsViewModel(dialogs, workspace, signIn, ReportDone);
        RemoteAccess = new RemoteAccessSettingsViewModel(tailscale, probe, rdpHost, launcher, dialogs, clipboard);
    }

    public IReadOnlyList<SectionItem<SettingsSection>> Sections { get; }

    public AppInfo Info { get; }

    /// <summary>"자격 증명 프로필" section.</summary>
    public ProfileListViewModel Profiles { get; }

    /// <summary>"가져오기/내보내기" section.</summary>
    public ImportExportViewModel ImportExport { get; }

    /// <summary>"백업" section.</summary>
    public BackupListViewModel Backups { get; }

    /// <summary>"Google 원격" section (GR-07).</summary>
    public GoogleRemoteSettingsViewModel GoogleRemote { get; }

    /// <summary>"외부 접속" section (VP-01, VP-04).</summary>
    public RemoteAccessSettingsViewModel RemoteAccess { get; }

    public string DataLocationNote => Info.Location switch
    {
        AppDataLocation.Portable => Strings.Settings_LocationPortable,
        AppDataLocation.EnvironmentOverride => Strings.Settings_LocationOverride,
        _ => string.Empty,
    };

    public IReadOnlyList<ShortcutEntry> Shortcuts { get; } =
    [
        ShortcutEntry.Of(Strings.Sidebar_Connections, Strings.Shortcut_Connections),
        ShortcutEntry.Of(Strings.Sidebar_NewConnection, Strings.Shortcut_NewConnection),
        ShortcutEntry.Of(Strings.Sidebar_QuickConnect, Strings.Shortcut_QuickConnect),
        ShortcutEntry.Of(Strings.Sidebar_Layout, Strings.Shortcut_Layout),
        ShortcutEntry.Of(Strings.Sidebar_SessionActions, Strings.Shortcut_SessionActions),
        ShortcutEntry.Of(Strings.Sidebar_FullScreen, Strings.Shortcut_FullScreen),
        ShortcutEntry.Of(Strings.Shortcuts_FullScreenInSession, Strings.Shortcut_FullScreenInSession),
        ShortcutEntry.Of(Strings.Sidebar_Settings, Strings.Shortcut_Settings),
        ShortcutEntry.Of(Strings.Shortcuts_NextTab, Strings.Shortcut_NextTab),
        ShortcutEntry.Of(Strings.Shortcuts_PreviousTab, Strings.Shortcut_PreviousTab),
        ShortcutEntry.Of(Strings.Shortcuts_CloseTab, Strings.Shortcut_CloseTab),
        ShortcutEntry.Of(Strings.Shortcuts_ReleaseFocus, Strings.Shortcut_ReleaseFocus),
    ];

    /// <summary>Selected theme. Changing it applies and saves immediately (SH-05).</summary>
    public AppThemeMode Theme
    {
        get => _themeValue;
        set
        {
            if (SetProperty(ref _themeValue, value))
            {
                _themeService.SetMode(value);
            }
        }
    }

    public override void OnClosed()
    {
        Profiles.Detach();
        ImportExport.Detach();
        Backups.Detach();
        GoogleRemote.Detach();
        RemoteAccess.Detach();
    }

    /// <summary>
    /// A finished action of a section in the footer (DESIGN-SYSTEM §3.1 '완료 상태': a check icon when it is a success); the
    /// next section switch brings the footer back to nothing.
    /// </summary>
    private void ReportDone(string text, bool success)
    {
        FooterNote = text;
        IsFooterNoteSuccess = success;
    }

    partial void OnSelectedSectionChanged(SettingsSection value)
    {
        FooterNote = null;
        IsFooterNoteSuccess = false;
        if (value == SettingsSection.Backups)
        {
            // Reads in the background; the section shows the rows when they arrive (LoadAsync never throws for IO).
            _ = Backups.EnsureLoadedAsync();
        }
        else if (value == SettingsSection.RemoteAccess)
        {
            // VP-01: this PC's Tailscale is checked when the section opens the first time (never at startup). The check
            // runs off the UI thread; a missing or failing Tailscale — and a failing gateway (review fix m3) — is a row
            // of the section, never an exception here.
            _ = RemoteAccess.EnsureLoadedAsync();
        }
    }

    [RelayCommand]
    private Task OpenDataFolderAsync() => OpenFolderAsync(Info.DataDirectory);

    [RelayCommand]
    private Task OpenLogFolderAsync() => OpenFolderAsync(Info.LogDirectory);

    private async Task OpenFolderAsync(string path)
    {
        if (!_launcher.OpenFolder(path))
        {
            await _dialogs.ShowErrorAsync(Strings.Error_Title, Strings.Error_OpenFolder, path);
        }
    }
}
