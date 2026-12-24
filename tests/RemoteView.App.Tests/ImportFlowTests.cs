using System.IO;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.List;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.App.Tests;

/// <summary>
/// <see cref="ICatalogService.ImportAsync"/> (CM-09, CM-10): the commit on the UI thread is all or nothing, a failed save
/// takes the imported nodes out again, a read-only session imports nothing.
/// </summary>
public sealed class CatalogServiceImportTests
{
    [Fact]
    public async Task ImportAsync_NewFolder_WrapsThePlanAndSaves()
    {
        var app = TestApp.WithSample();
        var changes = new List<CatalogChangeKind>();
        app.Catalog.Changed += (_, e) => changes.Add(e.Kind);

        var commit = await app.CatalogService.ImportAsync(ImportSamples.MremoteNgPlan(), new ImportDestination.NewFolder("가져옴"));

        Assert.NotNull(commit);
        var folder = Assert.IsType<FolderNode>(app.Catalog.Find(Assert.Single(commit.RootIds)));
        Assert.Equal("가져옴", folder.Name);
        Assert.Null(folder.ParentId);
        Assert.Equal(3, commit.Connections);
        Assert.Equal([CatalogChangeKind.Added], changes);
        Assert.Contains(app.Store.Saved.Nodes, node => node.Name == "qa-web");
        Assert.Contains(app.CatalogLog.Entries, entry => entry.Message.StartsWith("Import of MremoteNg saved: 3 connections", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ImportAsync_SaveFails_RemovesImportedNodes()
    {
        var app = TestApp.WithSample();
        var before = app.Catalog.CreateSnapshot().Nodes.Select(node => node.Id).ToList();
        app.Store.SaveFailure = new UnauthorizedAccessException("Access to the path is denied.");

        var commit = await app.CatalogService.ImportAsync(ImportSamples.MremoteNgPlan(), new ImportDestination.TopLevel());

        Assert.Null(commit);
        Assert.Equal(before, app.Catalog.CreateSnapshot().Nodes.Select(node => node.Id));
        Assert.DoesNotContain(app.Catalog.Search(string.Empty), connection => connection.Name.StartsWith("qa-", StringComparison.Ordinal));
        var (title, message, detail) = Assert.Single(app.Dialogs.Errors);
        Assert.Equal(Strings.Error_ImportTitle, title);
        Assert.Equal(Strings.Error_ImportSave, message);
        Assert.Equal("Access to the path is denied.", detail);
    }

    /// <summary>
    /// Review fix m7: whatever the save throws — not only file errors — the imported nodes go out again (the file has the
    /// old content), and the message does not blame the disk for a fault.
    /// </summary>
    [Fact]
    public async Task ImportAsync_SaveThrowsSomethingUnexpected_RemovesImportedNodes_AndSaysSo()
    {
        var app = TestApp.WithSample();
        var before = app.Catalog.CreateSnapshot().Nodes.Select(node => node.Id).ToList();
        app.Store.SaveFailure = new InvalidOperationException("serializer fault");

        var commit = await app.CatalogService.ImportAsync(ImportSamples.MremoteNgPlan(), new ImportDestination.NewFolder("가져옴"));

        Assert.Null(commit);
        Assert.Equal(before, app.Catalog.CreateSnapshot().Nodes.Select(node => node.Id));
        var (title, message, detail) = Assert.Single(app.Dialogs.Errors);
        Assert.Equal((Strings.Error_ImportTitle, Strings.Error_ImportUnexpected, "serializer fault"), (title, message, detail));
        Assert.IsType<InvalidOperationException>(Assert.Single(app.CatalogLog.At(Microsoft.Extensions.Logging.LogLevel.Error)).Exception);
    }

    /// <summary>
    /// Review fix m7: a Changed handler that throws once the nodes are in (any exception type, an ArgumentException too)
    /// does not leave them in the list unsaved, and is not reported as an invalid plan.
    /// </summary>
    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(ArgumentException))]
    public async Task ImportAsync_AChangedHandlerThrows_TakesTheNodesOutAgain_AndSaysSo(Type faultType)
    {
        var app = TestApp.WithSample();
        var before = app.Catalog.CreateSnapshot().Nodes.Select(node => node.Id).ToList();
        var thrown = false;
        app.Catalog.Changed += (_, e) =>
        {
            if (e.Kind == CatalogChangeKind.Added && !thrown)
            {
                thrown = true;
                throw (Exception)Activator.CreateInstance(faultType, "handler fault")!;
            }
        };

        var commit = await app.CatalogService.ImportAsync(ImportSamples.MremoteNgPlan(), new ImportDestination.NewFolder("가져옴"));

        Assert.True(thrown);
        Assert.Null(commit);
        Assert.Equal(before, app.Catalog.CreateSnapshot().Nodes.Select(node => node.Id));
        Assert.Equal(0, app.Store.SaveCount);
        var (_, message, detail) = Assert.Single(app.Dialogs.Errors);
        Assert.Equal((Strings.Error_ImportUnexpected, "handler fault"), (message, detail));
        Assert.Contains(app.CatalogLog.Entries, entry => entry.Message.Contains("failed while its nodes were added; they were removed again", StringComparison.Ordinal));
    }

    /// <summary>A handler that also throws while the nodes are taken out again does not stop the rest of the rollback.</summary>
    [Fact]
    public async Task ImportAsync_AHandlerThatAlwaysThrows_StillLeavesTheListAsItWas()
    {
        var app = TestApp.WithSample();
        var before = app.Catalog.CreateSnapshot().Nodes.Select(node => node.Id).ToList();
        app.Catalog.Changed += (_, _) => throw new InvalidOperationException("handler fault");

        var commit = await app.CatalogService.ImportAsync(ImportSamples.MremoteNgPlan(), new ImportDestination.TopLevel()); // Two top-level nodes.

        Assert.Null(commit);
        Assert.Equal(before, app.Catalog.CreateSnapshot().Nodes.Select(node => node.Id));
        Assert.Equal(2, app.CatalogLog.Entries.Count(entry => entry.Message.StartsWith("A Changed handler failed while imported node", StringComparison.Ordinal)));
        Assert.Equal(Strings.Error_ImportUnexpected, Assert.Single(app.Dialogs.Errors).Message);
    }

    [Fact]
    public async Task ImportAsync_InvalidPlan_ChangesNothing()
    {
        var app = TestApp.WithSample();
        var plan = new ImportPlan(
            ImportSource.RdpFile,
            [
                new ConnectionNode { Id = Guid.NewGuid(), Name = "good", Host = "good.contoso.test", Order = 0 },
                new ConnectionNode { Id = Guid.NewGuid(), Name = "bad", Host = " ", Order = 1 },
            ],
            [],
            0);
        var count = app.Catalog.Count;

        Assert.Null(await app.CatalogService.ImportAsync(plan, new ImportDestination.NewFolder("가져온 .rdp")));

        Assert.Equal(count, app.Catalog.Count);
        Assert.Equal(0, app.Store.SaveCount);
        Assert.Equal(Strings.Error_ImportInvalid, Assert.Single(app.Dialogs.Errors).Message);
    }

    [Fact]
    public async Task ImportAsync_ReadOnly_ImportsNothing()
    {
        var app = new TestApp(loadFailure: new DataStoreException("broken"));

        Assert.Null(await app.CatalogService.ImportAsync(ImportSamples.RdpPlan(), new ImportDestination.TopLevel()));

        Assert.Equal(0, app.Catalog.Count);
        Assert.Equal(Strings.Error_CatalogReadOnly, Assert.Single(app.Dialogs.Errors).Message);
    }

    [Fact]
    public async Task ImportAsync_EmptyPlan_ChangesNothing()
    {
        var app = TestApp.WithSample();

        var commit = await app.CatalogService.ImportAsync(new ImportPlan(ImportSource.MremoteNg, [], [], 0), new ImportDestination.NewFolder("x"));

        Assert.Empty(commit!.RootIds);
        Assert.Equal(0, app.Store.SaveCount);
    }
}

/// <summary>Settings → 가져오기/내보내기 (M4 step 6): the file first, then the import modal; the export is in the list.</summary>
public sealed class ImportExportViewModelTests
{
    [Fact]
    public void Settings_ListTheSectionBetweenProfilesAndBackups()
    {
        var settings = TestApp.WithSample().CreateSettings();

        // DESIGN-SYSTEM §3.2: … 백업 · Google 원격 (M7 step 2b) · 외부 접속 (M8 step 2a) · 단축키 · 정보.
        Assert.Equal(
            [SettingsSection.General, SettingsSection.Profiles, SettingsSection.ImportExport, SettingsSection.Backups, SettingsSection.GoogleRemote, SettingsSection.RemoteAccess, SettingsSection.Shortcuts, SettingsSection.About],
            settings.Sections.Select(section => section.Key));
        Assert.Equal("Modal.Settings.Section.ImportExport", settings.Sections[2].AutomationId);
        Assert.Equal(Strings.Settings_Section_ImportExport, settings.Sections[2].Label);
    }

    [Theory]
    [InlineData(ImportSource.MremoteNg)]
    [InlineData(ImportSource.RdpFile)]
    public async Task Import_PicksTheFilesFirst_ThenOpensTheModalOverTheSettings(ImportSource source)
    {
        var app = TestApp.WithSample();
        app.UseRealModals();
        app.RdpFiles.Plan = ImportSamples.RdpPlan();
        ImportViewModel? import = null;
        app.Dialogs.OnShowAsync = async (modal, _) =>
        {
            import = (ImportViewModel)modal!;
            await import.Pending;
            return false;
        };
        var section = app.CreateSettings().ImportExport;
        var command = source == ImportSource.MremoteNg ? section.ImportMremoteNgCommand : section.ImportRdpCommand;

        await command.ExecuteAsync(null); // Cancelled: nothing opens.
        Assert.Null(import);

        app.Files.Answer(source == ImportSource.MremoteNg ? ImportSamples.ConfCons : @"C:\rv-test\a.rdp");
        await command.ExecuteAsync(null);

        Assert.Equal(source, import?.Source);
        Assert.Equal(ImportStep.Preview, import?.Step);
        Assert.Equal(source == ImportSource.MremoteNg ? "file" : "files", app.Files.Requests[^1].Kind);
    }

    [Fact]
    public void ReadOnly_TurnsTheImportsOff_AndARestoreTurnsThemOn()
    {
        var app = new TestApp(loadFailure: new DataStoreException("broken"));
        var section = app.CreateSettings().ImportExport;

        Assert.True(section.IsReadOnly);
        Assert.False(section.ImportMremoteNgCommand.CanExecute(null));
        Assert.False(section.ImportRdpCommand.CanExecute(null));
        Assert.True(section.OpenConnectionListCommand.CanExecute(null));

        app.Store.LoadFailure = null;
        app.CatalogService.Load();

        Assert.False(section.IsReadOnly);
        Assert.True(section.ImportMremoteNgCommand.CanExecute(null));
    }

    [Fact]
    public async Task OpenConnectionList_ShowsTheListOverTheSettings()
    {
        var app = TestApp.WithSample();
        var section = app.CreateSettings().ImportExport;

        await section.OpenConnectionListCommand.ExecuteAsync(null);

        Assert.Equal(typeof(ConnectionListViewModel), Assert.Single(app.Dialogs.Requested));
    }
}

/// <summary>The first-run empty state's "mRemoteNG에서 가져오기" (CM-09).</summary>
public sealed class ShellImportTests
{
    [Fact]
    public async Task EmptyState_ImportFromMremoteNg_PicksTheFileThenOpensTheModal()
    {
        var app = new TestApp();
        app.UseRealModals();
        var shell = app.CreateShell();
        ImportViewModel? import = null;
        app.Dialogs.OnShowAsync = async (modal, _) =>
        {
            import = (ImportViewModel)modal!;
            await import.Pending;
            return false;
        };

        await shell.ImportFromMremoteNgCommand.ExecuteAsync(null);
        Assert.Null(import);

        app.Files.Answer(ImportSamples.ConfCons);
        await shell.ImportFromMremoteNgCommand.ExecuteAsync(null);

        Assert.Equal([ImportSamples.ConfCons], app.MremoteNg.Opened);
        Assert.Equal(ImportStep.Preview, import?.Step);
        Assert.EndsWith(@"\mRemoteNG", app.Files.Requests[^1].Extra, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EmptyState_ImportFromMremoteNg_IsOffWhenReadOnlyOrClosing()
    {
        var readOnly = new TestApp(loadFailure: new DataStoreException("broken")).CreateShell();
        Assert.False(readOnly.ImportFromMremoteNgCommand.CanExecute(null));

        var app = new TestApp();
        var shell = app.CreateShell();
        Assert.True(shell.ImportFromMremoteNgCommand.CanExecute(null));
        await app.Sessions.CloseAllAsync();
        Assert.False(shell.ImportFromMremoteNgCommand.CanExecute(null));
    }
}

#if DEBUG
/// <summary>
/// The UI test switch REMOTEVIEW_TEST_IMPORT_HOLD (Debug builds): the mRemoteNG import waits after its first progress
/// report until the release file exists or the import is cancelled; everything else is passed through. The holding
/// importer exists in Debug builds only, so these tests do too (review fix m5: a Release build of the tests compiles).
/// </summary>
public sealed class HeldMremoteNgImporterTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rv-hold-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task BuildPlan_HoldsAtTheFirstReport_UntilCancelled()
    {
        var (held, inner) = Create(new ImportProgress(0, 2), new ImportProgress(1, 2), new ImportProgress(2, 2));
        var reports = new List<ImportProgress>();
        using var first = new ManualResetEventSlim();
        using var cancellation = new CancellationTokenSource();
        var progress = new CallbackProgress(value =>
        {
            lock (reports)
            {
                reports.Add(value);
            }

            first.Set();
        });

        var build = Task.Run(() => held.BuildPlan(Inherited(), progress, cancellation.Token), TestContext.Current.CancellationToken);
        Assert.True(first.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        await Task.WhenAny(build, Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken));
        Assert.False(build.IsCompleted); // Held (two minutes at most).
        lock (reports)
        {
            Assert.Equal([new ImportProgress(0, 2)], reports);
        }

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => build);
        Assert.False(inner.IsDisposed);
    }

    [Fact]
    public async Task BuildPlan_ReleaseFile_LetsTheImportGoOn()
    {
        var (held, inner) = Create(new ImportProgress(0, 2), new ImportProgress(2, 2));
        var reports = new List<ImportProgress>();
        await File.WriteAllTextAsync(Path.Combine(_folder, "release"), string.Empty, TestContext.Current.CancellationToken);

        var plan = held.BuildPlan(Inherited(), new CallbackProgress(reports.Add), CancellationToken.None);

        Assert.Same(inner.Plan, plan);
        Assert.Equal([new ImportProgress(0, 2), new ImportProgress(2, 2)], reports);
    }

    [Fact]
    public void BuildPlan_NoPasswords_DoesNotHold()
    {
        var (held, inner) = Create(new ImportProgress(0, 0));

        Assert.Same(inner.Plan, held.BuildPlan(Inherited(), null, CancellationToken.None));
    }

    [Fact]
    public void Session_PassesTheRestThrough()
    {
        var (held, inner) = Create();
        inner.IsUnlocked = false;

        Assert.Same(inner.Header, held.Header);
        Assert.Equal(inner.Encryption, held.Encryption);
        Assert.False(held.TryUnlock("Dummy-Wrong-1"));
        Assert.True(held.TryUnlock(inner.AcceptedPassword));
        Assert.True(held.IsUnlocked);
        held.Dispose();
        Assert.True(inner.IsDisposed);
    }

    private static InheritedSettings Inherited() => InheritanceResolver.ResolveInherited(null, SettingsSet.Default, _ => null);

    private (IMremoteNgImportSession Held, FakeMremoteNgSession Inner) Create(params ImportProgress[] progress)
    {
        var importer = new FakeMremoteNgImporter();
        importer.Session.Progress = progress;
        importer.Session.Plan = ImportSamples.MremoteNgPlan();
        var held = new HeldMremoteNgImporter(importer, Path.Combine(_folder, "release"), new TestLogger<HeldMremoteNgImporter>());
        return (held.Open(ImportSamples.ConfCons), importer.Session);
    }

    /// <summary>Reports on the calling thread (unlike <see cref="Progress{T}"/>, which posts).</summary>
    private sealed class CallbackProgress(Action<ImportProgress> report) : IProgress<ImportProgress>
    {
        public void Report(ImportProgress value) => report(value);
    }
}
#endif

/// <summary>The real file dialog service builds the Win32 filter text from the filters.</summary>
public sealed class FileDialogServiceTests
{
    [Fact]
    public void FilterText_JoinsDescriptionsAndPatterns()
    {
        var text = Views.FileDialogService.FilterText([FileFilter.Rdp, FileFilter.All]);

        Assert.Equal(Strings.FileFilter_Rdp + "|*.rdp|" + Strings.FileFilter_All + "|*.*", text);
    }
}
