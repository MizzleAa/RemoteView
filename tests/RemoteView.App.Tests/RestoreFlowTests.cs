using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.ViewModels;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.List;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.App.Tests;

/// <summary>
/// CM-11 restore through the catalog service (D11): waits for a running save, reloads, ends the read-only session, and
/// reports failures without changing anything.
/// </summary>
public sealed class CatalogServiceRestoreTests
{
    private static ConnectionDocument Backup() => new()
    {
        Nodes = [new ConnectionNode { Id = Guid.NewGuid(), Name = "restored", Host = "restored.contoso.test" }],
    };

    [Fact]
    public async Task RestoreBackupAsync_ReloadsAndLeavesReadOnly()
    {
        var app = new TestApp(loadFailure: new DataStoreException(DataStoreErrorKind.InvalidFormat, "broken", @"C:\rv\data\connections.json"));
        var backup = app.Store.AddBackup(Backup(), DateTimeOffset.UtcNow);
        var events = new List<string>();
        app.Catalog.Changed += (_, e) => events.Add($"{e.Kind} (read-only {app.CatalogService.IsReadOnly})");
        app.CatalogService.ReadOnlyChanged += (_, _) => events.Add($"ReadOnlyChanged (read-only {app.CatalogService.IsReadOnly})");

        Assert.True(await app.CatalogService.RestoreBackupAsync(backup));

        Assert.False(app.CatalogService.IsReadOnly);
        Assert.Null(app.CatalogService.LoadFailure);
        Assert.Equal("restored", Assert.Single(app.Catalog.GetChildren(null)).Name);
        Assert.Equal(["Reset (read-only True)", "ReadOnlyChanged (read-only False)"], events);
        Assert.Empty(app.Dialogs.Errors);
        Assert.Contains(app.CatalogLog.Entries, entry => entry.Message.Contains("restored from backup", StringComparison.Ordinal));

        // Saving works again.
        app.Catalog.AddFolder("new", null);
        Assert.True(await app.CatalogService.SaveAsync());
    }

    [Fact]
    public async Task RestoreBackupAsync_WaitsForTheRunningSave()
    {
        var store = new GatedStore();
        var catalog = new ConnectionCatalog(store);
        var service = new CatalogService(catalog, store, new FakeDialogService(), NullLogger<CatalogService>.Instance);
        service.Load();
        catalog.AddFolder("pending", null);
        var save = service.SaveAsync();
        await store.SaveStarted.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        var restore = service.RestoreBackupAsync(new ConnectionBackup(@"C:\rv\data\backups\connections-1.json", DateTimeOffset.UtcNow, 10));
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(0, store.Restores); // Still writing the old content: the restore must not run underneath it.

        store.ReleaseSave.Set();
        Assert.True(await save);
        Assert.True(await restore.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal(["save", "restore"], store.Calls);
    }

    [Theory]
    [InlineData("unreadable")]
    [InlineData("locked")]
    [InlineData("permission")]
    public async Task RestoreBackupAsync_Fails_ExplainsAndKeepsEverything(string failure)
    {
        var app = TestApp.WithSample();
        var backup = app.Store.AddBackup(Backup(), DateTimeOffset.UtcNow);
        app.Store.RestoreFailure = failure switch
        {
            "unreadable" => new DataStoreException(DataStoreErrorKind.InvalidFormat, "broken", backup.FilePath),
            "locked" => new IOException("The process cannot access the file because it is being used by another process."),
            _ => new UnauthorizedAccessException("Access to the path is denied."),
        };
        var resets = 0;
        app.Catalog.Changed += (_, _) => resets++;

        Assert.False(await app.CatalogService.RestoreBackupAsync(backup));

        var error = Assert.Single(app.Dialogs.Errors);
        Assert.Equal(Strings.Error_RestoreTitle, error.Title);
        Assert.Equal(failure == "unreadable" ? Strings.Error_RestoreUnreadable : Strings.Error_RestoreWrite, error.Message);
        Assert.Equal(0, resets);
        Assert.NotNull(app.Catalog.Find(TestApp.Web01));
        Assert.False(app.CatalogService.IsReadOnly);
    }

    /// <summary>A store whose save blocks until released; it records the order of saves and restores.</summary>
    private sealed class GatedStore : IConnectionStore, IConnectionBackupStore
    {
        public TaskCompletionSource SaveStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ManualResetEventSlim ReleaseSave { get; } = new(false);

        public List<string> Calls { get; } = [];

        public int Restores { get; private set; }

        public ConnectionDocument Load() => new();

        public void Save(ConnectionDocument doc)
        {
            SaveStarted.TrySetResult();
            ReleaseSave.Wait(TimeSpan.FromSeconds(10));
            lock (Calls)
            {
                Calls.Add("save");
            }
        }

        public IReadOnlyList<ConnectionBackup> ListBackups() => [];

        public BackupContent? TryInspect(ConnectionBackup backup) => new(2, 0, 0, 0);

        public void Restore(ConnectionBackup backup)
        {
            lock (Calls)
            {
                Restores++;
                Calls.Add("restore");
            }
        }
    }
}

/// <summary>CM-11 startup: an unreadable connection file offers the backups (M4 §4.8 손상 파일 안내).</summary>
public sealed class ShellRestoreOfferTests
{
    private static TestApp Corrupt(DataStoreErrorKind kind = DataStoreErrorKind.InvalidFormat, bool withBackup = true)
    {
        var app = new TestApp(loadFailure: new DataStoreException(kind, "technical", @"C:\rv\data\connections.json"));
        if (withBackup)
        {
            app.Store.AddBackup(new ConnectionDocument(), DateTimeOffset.UtcNow);
        }

        app.UseRealModals();
        return app;
    }

    [Theory]
    [InlineData(DataStoreErrorKind.InvalidFormat, nameof(Strings.Error_CatalogLoadCorrupt))]
    [InlineData(DataStoreErrorKind.UnsupportedSchemaVersion, nameof(Strings.Error_CatalogLoadNewerVersion))]
    public async Task StartupLoadFailure_OffersRestore_AndOpensTheBackups(DataStoreErrorKind kind, string reasonKey)
    {
        var app = Corrupt(kind);
        SettingsViewModel? settings = null;
        SidebarItemKind? activeWhileOpen = null;
        var shell = app.CreateShell();
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            settings = viewModel as SettingsViewModel;
            activeWhileOpen = shell.ActiveItem;
            return false;
        };

        await shell.ReportLoadFailureAsync();

        var (title, message) = Assert.Single(app.Dialogs.Confirms);
        Assert.Equal(Strings.Error_CatalogLoadTitle, title);
        Assert.StartsWith(Strings.ResourceManager.GetString(reasonKey, Strings.Culture)!, message, StringComparison.Ordinal);
        Assert.EndsWith(Strings.Backups_RestoreOffer, message, StringComparison.Ordinal);
        Assert.Empty(app.Dialogs.Errors);
        Assert.NotNull(settings);
        Assert.Equal(SettingsSection.Backups, settings.SelectedSection);
        Assert.Equal(SidebarItemKind.Settings, activeWhileOpen);
        Assert.Null(shell.ActiveItem);
    }

    [Fact]
    public async Task StartupLoadFailure_Declined_OpensNothing()
    {
        var app = Corrupt();
        app.Dialogs.ConfirmResult = false;

        await app.CreateShell().ReportLoadFailureAsync();

        Assert.Single(app.Dialogs.Confirms);
        Assert.Empty(app.Dialogs.Requested);
    }

    [Fact]
    public async Task StartupLoadFailure_NoBackup_ExplainsTheReadOnlySessionOnly()
    {
        var app = Corrupt(withBackup: false);

        await app.CreateShell().ReportLoadFailureAsync();

        var error = Assert.Single(app.Dialogs.Errors);
        Assert.Equal(Strings.Error_CatalogLoadCorrupt, error.Message);
        Assert.Equal(@"C:\rv\data\connections.json", error.Detail);
        Assert.Empty(app.Dialogs.Confirms);
    }

    [Fact]
    public async Task StartupLoadFailure_LockedFile_IsNotOfferedARestore()
    {
        var app = Corrupt(DataStoreErrorKind.Inaccessible);

        await app.CreateShell().ReportLoadFailureAsync();

        Assert.Equal(Strings.Error_CatalogLoadInaccessible, Assert.Single(app.Dialogs.Errors).Message);
        Assert.Empty(app.Dialogs.Confirms);
    }

    [Fact]
    public async Task StartupWithoutFailure_SaysNothing()
    {
        var app = TestApp.WithSample();

        await app.CreateShell().ReportLoadFailureAsync();

        Assert.Empty(app.Dialogs.Errors);
        Assert.Empty(app.Dialogs.Confirms);
    }

    [Fact]
    public async Task RestoredBackup_EnablesNewConnectionsAgain()
    {
        var app = Corrupt();
        var shell = app.CreateShell();
        Assert.False(shell.CanCreateConnections);
        Assert.False(shell.NewConnectionCommand.CanExecute(null));
        var changed = new List<string?>();
        shell.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.True(await app.CatalogService.RestoreBackupAsync(app.Store.ListBackups()[0]));

        Assert.True(shell.CanCreateConnections);
        Assert.True(shell.NewConnectionCommand.CanExecute(null));
        Assert.Contains(nameof(ShellViewModel.CanCreateConnections), changed);
    }
}

/// <summary>The connection list: [편집] on a folder (CM-08) and the read-only notice's way out (CM-11).</summary>
public sealed class ConnectionListFolderAndRestoreTests
{
    private static ConnectionListViewModel List(TestApp app) => app.CreateList();

    [Fact]
    public async Task Edit_Folder_OpensTheFolderEditor()
    {
        var app = TestApp.WithSample();
        app.UseRealModals();
        Guid? edited = null;
        app.Dialogs.OnShow = (viewModel, _) =>
        {
            edited = (viewModel as ViewModels.Modals.Editor.FolderEditorViewModel)?.FolderId;
            return true;
        };
        var list = List(app);
        list.Select(TestApp.Lab);

        await list.EditCommand.ExecuteAsync(null);

        Assert.Equal([typeof(ViewModels.Modals.Editor.FolderEditorViewModel)], app.Dialogs.Requested);
        Assert.Equal(TestApp.Lab, edited);
        Assert.Equal(TestApp.Lab, list.SelectedItem?.Id);
    }

    [Theory]
    [InlineData(DataStoreErrorKind.InvalidFormat, true)]
    [InlineData(DataStoreErrorKind.UnsupportedSchemaVersion, true)]
    [InlineData(DataStoreErrorKind.Inaccessible, false)]
    public void ReadOnlyNotice_OffersTheBackupsUnlessTheFileIsLocked(DataStoreErrorKind kind, bool offered)
    {
        var app = new TestApp(loadFailure: new DataStoreException(kind, "technical", null));

        var list = List(app);

        Assert.True(list.IsReadOnly);
        Assert.Equal(offered, list.CanRestoreFromBackup);
        Assert.Equal(offered, list.OpenBackupsCommand.CanExecute(null));
    }

    [Fact]
    public async Task ReadOnlyNotice_RestoreLink_OpensTheSettingsAtTheBackups()
    {
        var app = new TestApp(loadFailure: new DataStoreException(DataStoreErrorKind.InvalidFormat, "broken", null));
        app.UseRealModals();
        var list = List(app);

        await list.OpenBackupsCommand.ExecuteAsync(null);

        var settings = Assert.IsType<SettingsViewModel>(Assert.Single(app.Dialogs.Shown));
        Assert.Equal(SettingsSection.Backups, settings.SelectedSection);
    }

    [Fact]
    public async Task RestoredBackup_EndsTheReadOnlyList()
    {
        var app = new TestApp(loadFailure: new DataStoreException(DataStoreErrorKind.InvalidFormat, "broken", null));
        var backup = app.Store.AddBackup(TestApp.SampleDocument(new FakeCredentialProtector()), DateTimeOffset.UtcNow);
        var list = List(app);
        Assert.False(list.NewConnectionCommand.CanExecute(null));
        var changed = new List<string?>();
        list.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.True(await app.CatalogService.RestoreBackupAsync(backup));

        Assert.False(list.IsReadOnly);
        Assert.False(list.CanRestoreFromBackup);
        Assert.Contains(nameof(ConnectionListViewModel.IsReadOnly), changed);
        Assert.True(list.NewConnectionCommand.CanExecute(null));
        Assert.True(list.NewFolderCommand.CanExecute(null));
        Assert.NotEmpty(list.Items);
    }
}
