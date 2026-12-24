using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.Core.Abstractions;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>
/// A backup in the list: when it was saved (local time, seconds), what it holds (null: damaged or from a newer version —
/// it cannot be restored) and its size.
/// </summary>
public sealed record BackupRow(ConnectionBackup Backup, BackupContent? Content, string Time, string Summary, string Size)
{
    public bool CanRestore => Content is not null;

    /// <summary>What a screen reader says for the row.</summary>
    public string AutomationName => Time + " · " + Summary;
}

/// <summary>
/// Settings → "백업" (CM-11): the backups of the connection file, newest first, with what each holds
/// (<see cref="IConnectionBackupStore.TryInspect"/>) and its size; restore asks first, then reports the result
/// (<see cref="ICatalogService.RestoreBackupAsync"/>). The files are read in the background the first time the section
/// opens. A session that could not read the connection file shows a notice on top.
/// </summary>
public sealed partial class BackupListViewModel : ObservableObject
{
    private readonly ICatalogService _catalog;
    private readonly IConnectionBackupStore _store;
    private readonly IDialogService _dialogs;
    private Task? _firstLoad;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private IReadOnlyList<BackupRow> _items = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    private BackupRow? _selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _isLoaded;

    public BackupListViewModel(ICatalogService catalog, IConnectionBackupStore store, IDialogService dialogs)
    {
        _catalog = catalog;
        _store = store;
        _dialogs = dialogs;
        _catalog.ReadOnlyChanged += OnReadOnlyChanged;
    }

    /// <summary>Loaded, and there is no backup yet.</summary>
    public bool IsEmpty => IsLoaded && Items.Count == 0;

    /// <summary>The connection file could not be read (damaged or newer): pick a backup to restore. A locked file is not offered this.</summary>
    public bool ShowsReadOnlyNotice => _catalog.LoadFailure is { Kind: not DataStoreErrorKind.Inaccessible };

    /// <summary>Loads the list once (the section was opened); later calls return the same task.</summary>
    public Task EnsureLoadedAsync() => _firstLoad ??= LoadAsync();

    /// <summary>Reads the backups (and what each holds) in the background, then shows them. Keeps the selection.</summary>
    public async Task LoadAsync()
    {
        var entries = await Task.Run(ReadBackups);
        var selectedPath = Selected?.Backup.FilePath;
        Items = [.. entries.Select(entry => Row(entry.Backup, entry.Content))];
        Selected = Items.FirstOrDefault(row => row.Backup.FilePath == selectedPath && row.CanRestore)
            ?? Items.FirstOrDefault(row => row.CanRestore);
        IsLoaded = true;
    }

    /// <summary>Stops following the catalog (the settings modal closed).</summary>
    public void Detach() => _catalog.ReadOnlyChanged -= OnReadOnlyChanged;

    internal static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => string.Format(CultureInfo.CurrentCulture, Strings.Backups_SizeBytes, bytes),
        < 1024 * 1024 => string.Format(CultureInfo.CurrentCulture, Strings.Backups_SizeKilobytes, bytes / 1024d),
        _ => string.Format(CultureInfo.CurrentCulture, Strings.Backups_SizeMegabytes, bytes / (1024d * 1024d)),
    };

    internal static string FormatTime(DateTimeOffset savedAt) =>
        savedAt.ToLocalTime().ToString(Strings.Backups_TimeFormat, CultureInfo.InvariantCulture);

    private static BackupRow Row(ConnectionBackup backup, BackupContent? content) => new(
        backup,
        content,
        FormatTime(backup.SavedAt),
        content is null
            ? Strings.Backups_Unreadable
            : string.Format(CultureInfo.CurrentCulture, Strings.Backups_Content, content.Connections, content.Folders, content.Profiles),
        FormatSize(backup.SizeBytes));

    private bool CanRestore() => Selected is { CanRestore: true };

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreAsync()
    {
        if (Selected is not { CanRestore: true } row)
        {
            return;
        }

        // A damaged or newer current file is kept aside (D11); a readable one becomes the newest backup.
        var template = ShowsReadOnlyNotice ? Strings.Backups_RestoreMessageUnreadable : Strings.Backups_RestoreMessage;
        var message = string.Format(CultureInfo.CurrentCulture, template, row.Time, row.Summary);
        if (!await _dialogs.ShowConfirmAsync(Strings.Backups_RestoreTitle, message, Strings.Backups_Restore))
        {
            return;
        }

        var restored = await _catalog.RestoreBackupAsync(row.Backup);
        await LoadAsync();
        if (restored)
        {
            await _dialogs.ShowInfoAsync(
                Strings.Backups_RestoredTitle,
                string.Format(CultureInfo.CurrentCulture, Strings.Backups_RestoredMessage, row.Time));
        }
    }

    private List<(ConnectionBackup Backup, BackupContent? Content)> ReadBackups()
    {
        try
        {
            return [.. _store.ListBackups().Select(backup => (backup, _store.TryInspect(backup)))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The backup folder went away or is not accessible: nothing to offer.
            return [];
        }
    }

    private void OnReadOnlyChanged(object? sender, EventArgs e) => OnPropertyChanged(nameof(ShowsReadOnlyNotice));
}
