using System.Globalization;
using System.IO;
using RemoteView.App.Resources;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

/// <summary>Settings → 백업 (CM-11, D11): the list, restore success and failure paths, the read-only session.</summary>
public sealed class BackupListViewModelTests
{
    private static readonly DateTimeOffset Older = new(2026, 12, 18, 23, 30, 5, TimeSpan.Zero);
    private static readonly DateTimeOffset Newer = new(2026, 12, 19, 8, 15, 40, TimeSpan.Zero);

    /// <summary>One folder with two connections and a profile (the "older" content).</summary>
    private static ConnectionDocument OldContent() => new()
    {
        CredentialProfiles = [new CredentialProfile { Id = Guid.NewGuid(), Name = "old" }],
        Nodes =
        [
            new FolderNode { Id = Guid.NewGuid(), Name = "옛 폴더" },
            new ConnectionNode { Id = Guid.NewGuid(), Name = "old-01", Host = "old-01.contoso.test", Order = 0 },
            new ConnectionNode { Id = Guid.NewGuid(), Name = "old-02", Host = "old-02.contoso.test", Order = 1 },
        ],
    };

    private static async Task<BackupListViewModel> LoadedAsync(TestApp app)
    {
        var settings = app.CreateSettings();
        settings.SelectedSection = SettingsSection.Backups;
        await settings.Backups.EnsureLoadedAsync();
        return settings.Backups;
    }

    [Fact]
    public async Task Load_ListsNewestFirstWithContentAndSize_AndSelectsTheNewestRestorable()
    {
        var app = TestApp.WithSample();
        var older = app.Store.AddBackup(OldContent(), Older, sizeBytes: 4300);
        var unreadable = app.Store.AddBackup(document: null, Newer, sizeBytes: 300);

        var backups = await LoadedAsync(app);

        Assert.True(backups.IsLoaded);
        Assert.False(backups.IsEmpty);
        Assert.Equal([unreadable, older], backups.Items.Select(row => row.Backup));
        var row = backups.Items[1];
        Assert.Equal(Older.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), row.Time);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, Strings.Backups_Content, 2, 1, 1), row.Summary);
        Assert.Equal(BackupListViewModel.FormatSize(4300), row.Size);
        Assert.True(row.CanRestore);
        Assert.False(backups.Items[0].CanRestore);
        Assert.Equal(Strings.Backups_Unreadable, backups.Items[0].Summary);
        Assert.Same(row, backups.Selected); // The newest one that can be restored.
        Assert.True(backups.RestoreCommand.CanExecute(null));
    }

    [Fact]
    public async Task UnreadableBackup_Selected_CannotBeRestored()
    {
        var app = TestApp.WithSample();
        app.Store.AddBackup(document: null, Newer);
        var backups = await LoadedAsync(app);

        backups.Selected = backups.Items[0];

        Assert.False(backups.RestoreCommand.CanExecute(null));
    }

    [Fact]
    public async Task NoBackups_ShowsTheEmptyState()
    {
        var backups = await LoadedAsync(TestApp.WithSample());

        Assert.True(backups.IsEmpty);
        Assert.Null(backups.Selected);
        Assert.False(backups.RestoreCommand.CanExecute(null));
    }

    [Fact]
    public void Section_IsReadTheFirstTimeItOpens()
    {
        var app = TestApp.WithSample();
        app.Store.AddBackup(OldContent(), Older);
        var settings = app.CreateSettings();

        Assert.False(settings.Backups.IsLoaded);
        var first = settings.Backups.EnsureLoadedAsync();

        Assert.Same(first, settings.Backups.EnsureLoadedAsync());
    }

    [Fact]
    public async Task Restore_Confirmed_ReplacesTheConnectionsAndReports()
    {
        var app = TestApp.WithSample();
        var older = app.Store.AddBackup(OldContent(), Older);
        var backups = await LoadedAsync(app);
        var time = backups.Items[0].Time;
        var summary = backups.Items[0].Summary;

        await backups.RestoreCommand.ExecuteAsync(null);

        var (title, message) = Assert.Single(app.Dialogs.Confirms);
        Assert.Equal(Strings.Backups_RestoreTitle, title);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, Strings.Backups_RestoreMessage, time, summary), message);
        Assert.Equal([older], app.Store.Restored);
        Assert.Equal(["옛 폴더", "old-01", "old-02"], app.Catalog.GetChildren(null).Select(node => node.Name));
        Assert.Equal("old", Assert.Single(app.Catalog.CredentialProfiles).Name);
        var (infoTitle, infoMessage) = Assert.Single(app.Dialogs.Infos);
        Assert.Equal(Strings.Backups_RestoredTitle, infoTitle);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, Strings.Backups_RestoredMessage, time), infoMessage);
        Assert.Empty(app.Dialogs.Errors);

        // The replaced connections became the newest backup and the list shows it.
        Assert.Equal(2, backups.Items.Count);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, Strings.Backups_Content, 6, 3, 0), backups.Items[0].Summary);
    }

    [Fact]
    public async Task Restore_Cancelled_ChangesNothing()
    {
        var app = TestApp.WithSample();
        app.Store.AddBackup(OldContent(), Older);
        app.Dialogs.ConfirmResult = false;
        var backups = await LoadedAsync(app);

        await backups.RestoreCommand.ExecuteAsync(null);

        Assert.Empty(app.Store.Restored);
        Assert.NotNull(app.Catalog.Find(TestApp.Web01));
        Assert.Empty(app.Dialogs.Infos);
    }

    [Fact]
    public async Task Restore_BackupUnreadable_ExplainsAndChangesNothing()
    {
        var app = TestApp.WithSample();
        app.Store.AddBackup(OldContent(), Older);
        app.Store.RestoreFailure = new DataStoreException(DataStoreErrorKind.UnsupportedSchemaVersion, "newer", @"C:\rv\data\backups\x.json");
        var backups = await LoadedAsync(app);

        await backups.RestoreCommand.ExecuteAsync(null);

        var error = Assert.Single(app.Dialogs.Errors);
        Assert.Equal(Strings.Error_RestoreTitle, error.Title);
        Assert.Equal(Strings.Error_RestoreUnreadable, error.Message);
        Assert.NotNull(app.Catalog.Find(TestApp.Web01));
        Assert.Empty(app.Dialogs.Infos);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Restore_FileCannotBeWritten_ExplainsAndChangesNothing(bool permission)
    {
        var app = TestApp.WithSample();
        app.Store.AddBackup(OldContent(), Older);
        app.Store.RestoreFailure = permission
            ? new UnauthorizedAccessException("Access to the path is denied.")
            : new IOException("The process cannot access the file because it is being used by another process.");
        var backups = await LoadedAsync(app);

        await backups.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(Strings.Error_RestoreWrite, Assert.Single(app.Dialogs.Errors).Message);
        Assert.NotNull(app.Catalog.Find(TestApp.Web01));
        Assert.False(app.CatalogService.IsReadOnly);
    }

    [Fact]
    public async Task ReadOnlySession_ShowsTheNotice_AndARestoreEndsIt()
    {
        var app = new TestApp(loadFailure: new DataStoreException(DataStoreErrorKind.InvalidFormat, "broken", @"C:\rv\data\connections.json"));
        app.Store.AddBackup(OldContent(), Older);
        var readOnlyChanges = 0;
        app.CatalogService.ReadOnlyChanged += (_, _) => readOnlyChanges++;
        var backups = await LoadedAsync(app);
        var changes = new List<string?>();
        backups.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        Assert.True(backups.ShowsReadOnlyNotice);

        await backups.RestoreCommand.ExecuteAsync(null);

        // The current file could not be read: the question says it is kept aside, not made a backup.
        var (_, message) = Assert.Single(app.Dialogs.Confirms);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, Strings.Backups_RestoreMessageUnreadable, backups.Items[0].Time, backups.Items[0].Summary), message);
        Assert.False(app.CatalogService.IsReadOnly);
        Assert.Equal(1, readOnlyChanges);
        Assert.False(backups.ShowsReadOnlyNotice);
        Assert.Contains(nameof(BackupListViewModel.ShowsReadOnlyNotice), changes);
        Assert.Equal(3, app.Catalog.Count);
        Assert.Single(backups.Items); // Nothing readable was replaced, so no new backup.
    }

    [Fact]
    public void LockedFile_ShowsNoRestoreNotice()
    {
        var app = new TestApp(loadFailure: new DataStoreException(DataStoreErrorKind.Inaccessible, "locked", @"C:\rv\data\connections.json"));

        Assert.False(app.CreateSettings().Backups.ShowsReadOnlyNotice);
    }

    [Theory]
    [InlineData(0L, "0 B")]
    [InlineData(1023L, "1023 B")]
    [InlineData(2048L, "2 KB")]
    [InlineData(3L * 1024 * 1024, "3 MB")]
    public void FormatSize_UsesBytesKilobytesOrMegabytes(long bytes, string expected) =>
        Assert.Equal(expected, BackupListViewModel.FormatSize(bytes));
}
