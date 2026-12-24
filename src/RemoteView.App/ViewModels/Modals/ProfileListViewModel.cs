using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>A row of the profile list: name, account ("CONTOSO\admin", never the password) and how many nodes use it.</summary>
public sealed record ProfileRow(Guid Id, string Name, string Account, string Usage, int Connections, int Folders);

/// <summary>
/// Settings → "자격 증명 프로필" (CM-07): the credential profiles with their account and usage; new, edit (the profile
/// editor) and delete. Deleting shows how many connections and folders switch to "연결 시 묻기" (D2) and asks first.
/// Follows catalog changes while the settings modal is open.
/// </summary>
public sealed partial class ProfileListViewModel : ObservableObject
{
    private readonly ICatalogService _catalog;
    private readonly IDialogService _dialogs;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private IReadOnlyList<ProfileRow> _items = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(DeleteCommand))]
    private ProfileRow? _selected;

    public ProfileListViewModel(ICatalogService catalog, IDialogService dialogs)
    {
        _catalog = catalog;
        _dialogs = dialogs;
        _catalog.Catalog.Changed += OnCatalogChanged;
        _catalog.ReadOnlyChanged += OnReadOnlyChanged;
        Refresh();
    }

    public bool IsEmpty => Items.Count == 0;

    public bool IsReadOnly => _catalog.IsReadOnly;

    /// <summary>Stops following the catalog (the settings modal closed).</summary>
    public void Detach()
    {
        _catalog.Catalog.Changed -= OnCatalogChanged;
        _catalog.ReadOnlyChanged -= OnReadOnlyChanged;
    }

    /// <summary>The delete confirmation text: the question and how many connections and folders switch to "연결 시 묻기".</summary>
    internal static string DeleteMessage(ProfileRow row)
    {
        var question = string.Format(CultureInfo.CurrentCulture, Strings.Profiles_DeleteMessage, row.Name);
        var effect = (row.Connections, row.Folders) switch
        {
            (0, 0) => null,
            (_, 0) => string.Format(CultureInfo.CurrentCulture, Strings.Profiles_DeleteConnections, row.Connections),
            (0, _) => string.Format(CultureInfo.CurrentCulture, Strings.Profiles_DeleteFolders, row.Folders),
            _ => string.Format(CultureInfo.CurrentCulture, Strings.Profiles_DeleteBoth, row.Connections, row.Folders),
        };
        return effect is null ? question : question + Environment.NewLine + effect;
    }

    private bool CanAdd() => !_catalog.IsReadOnly;

    private bool CanChange() => !_catalog.IsReadOnly && Selected is not null;

    [RelayCommand(CanExecute = nameof(CanAdd))]
    private async Task NewAsync()
    {
        CredentialProfileEditorViewModel? editor = null;
        var saved = await _dialogs.ShowModalAsync<CredentialProfileEditorViewModel>(vm =>
        {
            editor = vm;
            vm.InitializeNew();
        });
        if (saved && editor?.SavedProfileId is Guid id)
        {
            Refresh();
            Selected = Items.FirstOrDefault(row => row.Id == id);
        }
    }

    /// <summary>Edits <paramref name="row"/> (double-click) or the selected profile.</summary>
    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task EditAsync(ProfileRow? row)
    {
        var target = row ?? Selected;
        if (target is null || _catalog.IsReadOnly || _catalog.Catalog.FindProfile(target.Id) is null)
        {
            return;
        }

        Selected = Items.FirstOrDefault(item => item.Id == target.Id);
        await _dialogs.ShowModalAsync<CredentialProfileEditorViewModel>(vm => vm.InitializeEdit(target.Id));
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task DeleteAsync()
    {
        if (Selected is not { } row || _catalog.Catalog.FindProfile(row.Id) is null)
        {
            return;
        }

        if (!await _dialogs.ShowConfirmAsync(Strings.Profiles_DeleteTitle, DeleteMessage(row), Strings.Common_Delete, isDanger: true))
        {
            return;
        }

        // The catalog's ProfilesChanged rebuilds the rows; then the neighbor takes the selection.
        var index = Items.ToList().FindIndex(item => item.Id == row.Id);
        _catalog.Catalog.DeleteProfile(row.Id);
        Selected = Items.Count == 0 ? null : Items[Math.Clamp(index, 0, Items.Count - 1)];
        await _catalog.SaveAsync();
    }

    private void OnCatalogChanged(object? sender, CatalogChangedEventArgs e) => Refresh();

    private void OnReadOnlyChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(IsReadOnly));
        NewCommand.NotifyCanExecuteChanged();
        EditCommand.NotifyCanExecuteChanged();
        DeleteCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Rebuilds the rows (usage counted in one walk over the tree) and keeps the selection.</summary>
    private void Refresh()
    {
        var usage = new Dictionary<Guid, (int Connections, int Folders)>();
        var catalog = _catalog.Catalog;
        var pending = new Stack<Guid?>();
        pending.Push(null);
        while (pending.Count > 0)
        {
            foreach (var node in catalog.GetChildren(pending.Pop()))
            {
                var settings = node switch
                {
                    FolderNode folder => folder.Settings,
                    ConnectionNode connection => connection.Settings,
                    _ => null,
                };
                if (settings?.Credentials is { Mode: CredentialMode.Profile, ProfileId: Guid profileId })
                {
                    var (connections, folders) = usage.GetValueOrDefault(profileId);
                    usage[profileId] = node is FolderNode ? (connections, folders + 1) : (connections + 1, folders);
                }

                if (node is FolderNode)
                {
                    pending.Push(node.Id);
                }
            }
        }

        var selectedId = Selected?.Id;
        Items = [.. catalog.CredentialProfiles.Select(profile =>
        {
            var (connections, folders) = usage.GetValueOrDefault(profile.Id);
            return new ProfileRow(
                profile.Id,
                profile.Name,
                EditorText.Account(profile.UserName, profile.Domain) ?? Strings.SessionInfo_NoValue,
                UsageText(connections, folders),
                connections,
                folders);
        })];
        Selected = selectedId is Guid id ? Items.FirstOrDefault(row => row.Id == id) : null;
    }

    private static string UsageText(int connections, int folders) => (connections, folders) switch
    {
        (0, 0) => Strings.Profiles_UsageNone,
        (_, 0) => string.Format(CultureInfo.CurrentCulture, Strings.Profiles_UsageConnections, connections),
        (0, _) => string.Format(CultureInfo.CurrentCulture, Strings.Profiles_UsageFolders, folders),
        _ => string.Format(CultureInfo.CurrentCulture, Strings.Profiles_UsageBoth, connections, folders),
    };
}
