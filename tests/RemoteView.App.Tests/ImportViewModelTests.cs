using System.IO;
using Microsoft.Extensions.Logging;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.App.ViewModels.Modals;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Formats;
using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.App.Tests;

/// <summary>Import plans for the tests: dummy hosts (.test / .invalid), no secrets.</summary>
internal static class ImportSamples
{
    public const string ConfCons = @"C:\rv-test\confCons.xml";

    /// <summary>QA 서버 (qa-web, qa-db) and qa-jump; one skipped SSH connection, one color depth warning, one password.</summary>
    public static ImportPlan MremoteNgPlan()
    {
        var folder = new FolderNode { Id = Guid.NewGuid(), Name = "QA 서버", Order = 0 };
        return new ImportPlan(
            ImportSource.MremoteNg,
            [
                folder,
                new ConnectionNode { Id = Guid.NewGuid(), ParentId = folder.Id, Name = "qa-web", Host = "qa-web.contoso.test", Order = 0 },
                new ConnectionNode { Id = Guid.NewGuid(), ParentId = folder.Id, Name = "qa-db", Host = "qa-db.contoso.test", Port = 3390, Order = 1 },
                new ConnectionNode { Id = Guid.NewGuid(), Name = "qa-jump", Host = "rv-smoke.invalid", Order = 1 },
            ],
            [
                new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.ColorDepthAdjusted, "QA 서버 / qa-db"),
                new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.NotRdp, "QA 서버 / qa-ssh", "SSH2"),
            ],
            SecretsImported: 1);
    }

    /// <summary>Two .rdp files read, one that could not be read.</summary>
    public static ImportPlan RdpPlan() => new(
        ImportSource.RdpFile,
        [
            new ConnectionNode { Id = Guid.NewGuid(), Name = "lab-a", Host = "lab-a.contoso.test", Order = 0 },
            new ConnectionNode { Id = Guid.NewGuid(), Name = "lab-b", Host = "lab-b.contoso.test", Order = 1 },
        ],
        [new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.UnreadableFile, "broken.rdp", nameof(ImportErrorKind.FileTooLarge))],
        SecretsImported: 0);
}

/// <summary>
/// The import modal (CM-09, CM-10): steps and buttons, the master password retry, cancel, the preview (counts, D4
/// destination, issue texts), the commit (all or nothing) and the result, the texts per error kind, and the clean-up
/// when the modal closes (token cancelled, typed password dropped, the session disposed once idle).
/// </summary>
public sealed class ImportViewModelTests
{
    private const string WrongPassword = "Dummy-Wrong-1";

    private static (TestApp App, ImportViewModel Import) Create(TestApp? app = null)
    {
        app ??= TestApp.WithSample();
        app.MremoteNg.Session.Plan = ImportSamples.MremoteNgPlan();
        return (app, app.CreateImport());
    }

    [Fact]
    public void New_StartsAtTheSourceStep()
    {
        var (_, import) = Create();

        Assert.Equal(ImportStep.Source, import.Step);
        Assert.Equal(Strings.Import_Title, import.Title);
        Assert.Null(import.PrimaryText);
        Assert.Equal(Strings.Common_Close, import.SecondaryText);
        Assert.Equal("Modal.Import", import.AutomationId);
        Assert.Equal(ModalSize.Medium, import.Size);
    }

    [Fact]
    public async Task Start_UnlockedFile_ShowsThePreviewWithCounts_AndANewFolderForANonEmptyList()
    {
        var (app, import) = Create();

        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        Assert.Equal(ImportStep.Reading, import.Step);
        await import.Pending;

        Assert.Equal(ImportStep.Preview, import.Step);
        Assert.Equal(Strings.Import_TitleMremoteNg, import.Title);
        Assert.Equal([ImportSamples.ConfCons], app.MremoteNg.Opened);
        Assert.Equal("3", import.SummaryConnections);
        Assert.Equal(string.Format(Strings.Import_SummaryFolders, 1), import.SummaryFolders);
        Assert.Equal("1", import.SummarySecrets);
        Assert.Equal("1", import.SummarySkipped);
        Assert.Equal("1", import.SummaryWarnings);
        Assert.True(import.ToNewFolder);
        Assert.False(import.ToTopLevel);
        Assert.Equal(string.Format(Strings.Import_DestinationNewFolder, Strings.Import_FolderMremoteNg), import.NewFolderLabel);
        Assert.Equal(Strings.Import_Confirm, import.PrimaryText);
        Assert.True(import.PrimaryCommand.CanExecute(null));
        Assert.Equal("confCons.xml · " + string.Format(Strings.Import_FileInfo, "2.6", string.Format(Strings.Import_EncryptionAesGcm, 1000)), import.FooterNote);
        Assert.True(import.ShowsVisualEffectsNote);

        // Skipped items first, then the warnings; each in Korean.
        Assert.Equal(
            [
                new ImportIssueRow(ImportIssueSeverity.Skipped, "QA 서버 / qa-ssh", string.Format(Strings.Import_Issue_NotRdp, "SSH2")),
                new ImportIssueRow(ImportIssueSeverity.Warning, "QA 서버 / qa-db", Strings.Import_Issue_ColorDepthAdjusted),
            ],
            import.Issues);

        // The plan was built against what the top level inherits (the global defaults).
        Assert.Equal(app.Catalog.ResolveInherited(null).Values, app.MremoteNg.Session.Inherited?.Values);

        // Review fix m3: the preview holds no key material — the session is disposed once the plan is built.
        Assert.True(app.MremoteNg.Session.IsDisposed);
    }

    [Fact]
    public async Task Start_EmptyList_ImportsAtTheTopLevel()
    {
        var (_, import) = Create(new TestApp());

        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;

        Assert.True(import.ToTopLevel);
    }

    [Fact]
    public async Task Start_LockedFile_AsksForTheMasterPassword_AndRetriesAWrongOne()
    {
        var (app, import) = Create();
        app.MremoteNg.Session.IsUnlocked = false;

        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;
        Assert.Equal(ImportStep.Password, import.Step);
        Assert.Equal(Strings.Common_OK, import.PrimaryText);
        Assert.False(import.PrimaryCommand.CanExecute(null)); // Nothing typed yet.

        import.MasterPassword = WrongPassword;
        Assert.True(import.PrimaryCommand.CanExecute(null));
        await import.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(ImportStep.Password, import.Step);
        Assert.Equal(Strings.Import_PasswordWrong, import.PasswordError);
        Assert.Equal(string.Empty, import.MasterPassword); // The box empties on every attempt.
        Assert.Equal(1, app.MremoteNg.Session.UnlockAttempts);

        import.MasterPassword = app.MremoteNg.Session.AcceptedPassword;
        Assert.Null(import.PasswordError); // Typing again clears the message.
        await import.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(ImportStep.Preview, import.Step);
        Assert.Equal(string.Empty, import.MasterPassword);
        Assert.Equal(2, app.MremoteNg.Session.UnlockAttempts);
    }

    [Fact]
    public async Task Import_NewFolder_AddsEverythingUnderItAndReportsTheResult()
    {
        var (app, import) = Create();
        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;

        await import.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(ImportStep.Done, import.Step);
        var folder = Assert.IsType<FolderNode>(app.Catalog.GetChildren(null).Last());
        Assert.Equal(Strings.Import_FolderMremoteNg, folder.Name);
        Assert.Equal(["QA 서버", "qa-jump"], app.Catalog.GetChildren(folder.Id).Select(node => node.Name));
        Assert.Equal([folder.Id], import.Committed?.RootIds);
        Assert.Equal(string.Format(Strings.Import_DoneNewFolder, 3, 1, Strings.Import_FolderMremoteNg), import.ResultMessage);
        Assert.Equal(string.Format(Strings.Import_DoneSecrets, 1), import.ResultDetail);
        Assert.Equal(1, app.Store.SaveCount);
        Assert.True(app.MremoteNg.Session.IsDisposed); // Done: the key material is gone.
        Assert.Equal(Strings.Common_OK, import.PrimaryText);
        Assert.Null(import.SecondaryText);

        await import.PrimaryCommand.ExecuteAsync(null);
        Assert.True(import.Result);
    }

    [Fact]
    public async Task Import_TopLevel_AddsTheNodesAtTheEnd()
    {
        var (app, import) = Create();
        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;

        import.ToTopLevel = true;
        await import.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(["운영", "개발", "jump-host", "QA 서버", "qa-jump"], app.Catalog.GetChildren(null).Select(node => node.Name));
        Assert.Equal(string.Format(Strings.Import_DoneTopLevel, 3, 1), import.ResultMessage);
    }

    [Fact]
    public async Task Import_SaveFails_StaysOnThePreviewAndChangesNothing()
    {
        var (app, import) = Create();
        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;
        var before = app.Catalog.Count;
        app.Store.SaveFailure = new IOException("disk full");

        await import.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(ImportStep.Preview, import.Step);
        Assert.Equal(before, app.Catalog.Count);
        Assert.Null(import.Committed);
        Assert.Equal(Strings.Error_ImportSave, Assert.Single(app.Dialogs.Errors).Message);
    }

    [Fact]
    public async Task Import_Cancelled_ChangesNothing()
    {
        var (app, import) = Create();
        using var gate = new ManualResetEventSlim();
        var session = app.MremoteNg.Session;
        session.BuildGate = gate;
        session.Progress = [new ImportProgress(0, 40), new ImportProgress(20, 40)];
        var before = app.Catalog.Count;

        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        Assert.True(session.BuildStarted.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal(ImportStep.Decrypting, import.Step);
        Assert.Null(import.PrimaryText);
        Assert.Equal(Strings.Common_Cancel, import.SecondaryText);

        import.OnClosed(); // [취소] closes the modal.
        await import.Pending;

        Assert.Equal(ImportStep.Decrypting, import.Step); // Nothing after the close.
        Assert.Equal(before, app.Catalog.Count);
        Assert.Equal(0, app.Store.SaveCount);
        Assert.True(session.IsDisposed);
        Assert.False(session.UsedAfterDispose);
        Assert.Contains(app.ImportLog.Entries, entry => entry.Message == "mRemoteNG import cancelled; nothing changed");
    }

    [Fact]
    public async Task ImportViewModel_OnClosed_ClearsMasterPassword()
    {
        var (app, import) = Create();
        app.MremoteNg.Session.IsUnlocked = false;
        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;
        import.MasterPassword = WrongPassword;

        import.OnClosed();

        Assert.Equal(string.Empty, import.MasterPassword);
        Assert.True(app.MremoteNg.Session.IsDisposed);
    }

    [Fact]
    public async Task OnClosed_WhileTheFileOpens_DisposesTheSessionWhenOpenReturns()
    {
        var (app, import) = Create();
        using var gate = new ManualResetEventSlim();
        app.MremoteNg.OpenGate = gate;

        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        Assert.True(app.MremoteNg.OpenStarted.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        import.OnClosed();
        Assert.False(app.MremoteNg.Session.IsDisposed);
        gate.Set();
        await import.Pending;

        Assert.True(app.MremoteNg.Session.IsDisposed);
        Assert.Equal(ImportStep.Reading, import.Step);
        Assert.False(app.MremoteNg.Session.BuildStarted.IsSet);
    }

    [Theory]
    [InlineData(ImportErrorKind.FileNotFound, null, nameof(Strings.Import_Error_FileNotFound))]
    [InlineData(ImportErrorKind.Unreadable, null, nameof(Strings.Import_Error_Unreadable))]
    [InlineData(ImportErrorKind.NotSupportedFormat, null, nameof(Strings.Import_Error_NotSupportedFormat))]
    [InlineData(ImportErrorKind.FileTooLarge, "nodes", nameof(Strings.Import_Error_TooManyNodes))]
    [InlineData(ImportErrorKind.FileTooLarge, "depth", nameof(Strings.Import_Error_TooDeep))]
    [InlineData(ImportErrorKind.FileTooLarge, "document", nameof(Strings.Import_Error_DocumentTooLarge))]
    [InlineData(ImportErrorKind.UnsupportedVersion, null, nameof(Strings.Import_Error_UnsupportedVersionUnknown))]
    [InlineData(ImportErrorKind.UnsupportedEncryption, "Dpapi", nameof(Strings.Import_Error_Dpapi))]
    [InlineData(ImportErrorKind.Corrupt, "Protected", nameof(Strings.Import_Error_CorruptProtected))]
    [InlineData(ImportErrorKind.Corrupt, "ConfVersion", nameof(Strings.Import_Error_CorruptVersion))]
    [InlineData(ImportErrorKind.Corrupt, "FullFileEncryption", nameof(Strings.Import_Error_CorruptBody))]
    [InlineData(ImportErrorKind.Corrupt, null, nameof(Strings.Import_Error_Corrupt))]
    public void DescribeError_PlainKinds(ImportErrorKind kind, string? detail, string key) =>
        Assert.Equal(
            Strings.ResourceManager.GetString(key, Strings.Culture),
            ImportViewModel.DescribeError(new ImportException(kind, "technical", detail), ImportSource.MremoteNg));

    [Fact]
    public void DescribeError_KindsWithValues()
    {
        static string Describe(ImportErrorKind kind, string? detail, ImportSource source = ImportSource.MremoteNg) =>
            ImportViewModel.DescribeError(new ImportException(kind, "technical", detail), source);

        Assert.Equal(string.Format(Strings.Import_Error_FileTooLarge, 20), Describe(ImportErrorKind.FileTooLarge, null));
        Assert.Equal(string.Format(Strings.Import_Error_FileTooLarge, 1), Describe(ImportErrorKind.FileTooLarge, null, ImportSource.RdpFile));
        Assert.Equal(string.Format(Strings.Import_Error_UnsupportedVersion, "1.5"), Describe(ImportErrorKind.UnsupportedVersion, "1.5"));
        Assert.Equal(string.Format(Strings.Import_Error_Engine, "Serpent/GCM"), Describe(ImportErrorKind.UnsupportedEncryption, "Serpent/GCM"));
        Assert.Equal(string.Format(Strings.Import_Error_Engine, "AES/EAX"), Describe(ImportErrorKind.UnsupportedEncryption, "AES/EAX"));
        Assert.Equal(
            string.Format(Strings.Import_Error_KdfIterations, 2_000_000.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)),
            Describe(ImportErrorKind.UnsupportedEncryption, "KdfIterations=2000000"));
        Assert.Equal(string.Format(Strings.Import_Error_CorruptLine, "12"), Describe(ImportErrorKind.Corrupt, "line 12"));
    }

    [Theory]
    [InlineData(ImportIssueKind.MissingHost, null, nameof(Strings.Import_Issue_MissingHost))]
    [InlineData(ImportIssueKind.InvalidHost, null, nameof(Strings.Import_Issue_InvalidHost))]
    [InlineData(ImportIssueKind.EmptyFolderOmitted, null, nameof(Strings.Import_Issue_EmptyFolderOmitted))]
    [InlineData(ImportIssueKind.UnreadableFile, nameof(ImportErrorKind.FileNotFound), nameof(Strings.Import_Issue_UnreadableNotFound))]
    [InlineData(ImportIssueKind.UnreadableFile, nameof(ImportErrorKind.Unreadable), nameof(Strings.Import_Issue_Unreadable))]
    [InlineData(ImportIssueKind.PasswordNotImported, "Password", nameof(Strings.Import_Issue_PasswordUndecryptable))]
    [InlineData(ImportIssueKind.PasswordNotImported, "RDGatewayPassword", nameof(Strings.Import_Issue_GatewayPasswordUndecryptable))]
    [InlineData(ImportIssueKind.PasswordNotImported, "ExternalCredentialProvider", nameof(Strings.Import_Issue_ExternalCredentials))]
    [InlineData(ImportIssueKind.FullScreenStartIgnored, null, nameof(Strings.Import_Issue_FullScreenStartIgnored))]
    [InlineData(ImportIssueKind.ColorDepthAdjusted, null, nameof(Strings.Import_Issue_ColorDepthAdjusted))]
    [InlineData(ImportIssueKind.DriveSelectionNotSupported, null, nameof(Strings.Import_Issue_DriveSelection))]
    [InlineData(ImportIssueKind.GatewayCredentialsAdjusted, null, nameof(Strings.Import_Issue_GatewayCredentials))]
    [InlineData(ImportIssueKind.PortReset, null, nameof(Strings.Import_Issue_PortReset))]
    [InlineData(ImportIssueKind.SizeAdjusted, null, nameof(Strings.Import_Issue_SizeAdjusted))]
    [InlineData(ImportIssueKind.NewerFormat, null, nameof(Strings.Import_Issue_NewerFormat))]
    public void DescribeIssue_PlainKinds(ImportIssueKind kind, string? detail, string key) =>
        Assert.Equal(
            Strings.ResourceManager.GetString(key, Strings.Culture),
            ImportViewModel.DescribeIssue(new ImportIssue(ImportIssueSeverity.Warning, kind, "x", detail), ImportSource.MremoteNg));

    [Fact]
    public void DescribeIssue_EveryKindHasAText_AndValuesAreShown()
    {
        foreach (var kind in Enum.GetValues<ImportIssueKind>())
        {
            var text = ImportViewModel.DescribeIssue(new ImportIssue(ImportIssueSeverity.Warning, kind, "x", "Detail"), ImportSource.MremoteNg);
            Assert.NotEqual(kind.ToString(), text);
        }

        static string Describe(ImportIssueKind kind, string? detail, ImportSource source = ImportSource.MremoteNg) =>
            ImportViewModel.DescribeIssue(new ImportIssue(ImportIssueSeverity.Warning, kind, "x", detail), source);

        Assert.Equal(string.Format(Strings.Import_Issue_NotRdp, "SSH2"), Describe(ImportIssueKind.NotRdp, "SSH2"));
        Assert.Equal(string.Format(Strings.Import_Issue_OptionNotSupported, Strings.Import_Option_StartProgram), Describe(ImportIssueKind.OptionNotSupported, "StartProgram"));
        Assert.Equal(string.Format(Strings.Import_Issue_PartialInheritance, Strings.Editor_Section_Display), Describe(ImportIssueKind.PartialInheritancePinned, nameof(SettingsGroup.Display)));
        Assert.Equal(string.Format(Strings.Import_Issue_PartialInheritance, Strings.Import_Group_Gateway), Describe(ImportIssueKind.PartialInheritancePinned, nameof(SettingsGroup.Gateway)));
        Assert.Equal(string.Format(Strings.Import_Issue_UnreadableTooLarge, 1), Describe(ImportIssueKind.UnreadableFile, nameof(ImportErrorKind.FileTooLarge), ImportSource.RdpFile));
        Assert.Equal(Strings.Import_Issue_RdpPassword, Describe(ImportIssueKind.PasswordNotImported, null, ImportSource.RdpFile));
    }

    [Fact]
    public async Task OpenFails_ShowsTheReason_AndAnotherFileCanBeChosen()
    {
        var (app, import) = Create();
        app.MremoteNg.OpenFailure = new ImportException(ImportErrorKind.UnsupportedEncryption, "technical", "Serpent/GCM");

        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;

        Assert.Equal(ImportStep.Failed, import.Step);
        Assert.Equal(string.Format(Strings.Import_Error_Engine, "Serpent/GCM"), import.ErrorMessage);
        Assert.Equal(Strings.Import_PickAnother, import.PrimaryText);
        Assert.Equal(Strings.Common_Close, import.SecondaryText);
        var log = Assert.Single(app.ImportLog.At(LogLevel.Warning));
        Assert.DoesNotContain("confCons", log.Message, StringComparison.OrdinalIgnoreCase); // No file names in the log.

        // [다른 파일 선택]: the dialog of the same source; this file opens.
        app.MremoteNg.OpenFailure = null;
        app.Files.Answer(@"C:\rv-test\other.xml");
        await import.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(ImportStep.Preview, import.Step);
        Assert.Equal("other.xml", import.FileLabel);
        Assert.Equal(("file", Strings.Import_PickMremoteNgTitle), (app.Files.Requests[^1].Kind, app.Files.Requests[^1].Title));
    }

    [Fact]
    public async Task Failed_PickAnotherCancelled_GoesBackToTheSourceStep()
    {
        var (app, import) = Create();
        app.MremoteNg.OpenFailure = new ImportException(ImportErrorKind.FileNotFound, "technical");
        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;

        await import.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(ImportStep.Source, import.Step);
        Assert.Equal(Strings.Import_Title, import.Title);
    }

    [Fact]
    public async Task BuildFails_ShowsTheReason_AndDisposesTheSession()
    {
        var (app, import) = Create();
        app.MremoteNg.Session.BuildFailure = new ImportException(ImportErrorKind.Corrupt, "technical", "FullFileEncryption");

        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;

        Assert.Equal(ImportStep.Failed, import.Step);
        Assert.Equal(Strings.Import_Error_CorruptBody, import.ErrorMessage);
        Assert.True(app.MremoteNg.Session.IsDisposed);
    }

    [Fact]
    public async Task UnexpectedFailure_ShowsTheGeneralText_AndLogsTheException()
    {
        var (app, import) = Create();
        app.MremoteNg.Session.BuildFailure = new System.Security.Cryptography.CryptographicException("boom");

        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;

        Assert.Equal(ImportStep.Failed, import.Step);
        Assert.Equal(Strings.Import_Error_Unexpected, import.ErrorMessage);
        Assert.IsType<System.Security.Cryptography.CryptographicException>(Assert.Single(app.ImportLog.At(LogLevel.Error)).Exception);
    }

    [Fact]
    public async Task RdpFiles_AreReadInTheBackground_IntoAPreviewWithTheirOwnFolder()
    {
        var (app, import) = Create();
        app.RdpFiles.Plan = ImportSamples.RdpPlan();
        string[] files = [@"C:\rv-test\lab-a.rdp", @"C:\rv-test\lab-b.rdp", @"C:\rv-test\broken.rdp"];

        import.Start(ImportSource.RdpFile, files);
        await import.Pending;

        Assert.Equal(ImportStep.Preview, import.Step);
        Assert.Equal(files, Assert.Single(app.RdpFiles.Imports));
        Assert.Equal(Strings.Import_TitleRdp, import.Title);
        Assert.Equal(string.Format(Strings.Import_FileCount, "lab-a.rdp", 2), import.FileLabel);
        Assert.Equal(string.Format(Strings.Import_DestinationNewFolder, Strings.Import_FolderRdp), import.NewFolderLabel);
        Assert.False(import.ShowsVisualEffectsNote);
        Assert.Equal(string.Format(Strings.Import_Issue_UnreadableTooLarge, 1), Assert.Single(import.Issues).Reason);

        await import.PrimaryCommand.ExecuteAsync(null);

        var folder = Assert.IsType<FolderNode>(app.Catalog.GetChildren(null).Last());
        Assert.Equal(Strings.Import_FolderRdp, folder.Name);
        Assert.Equal(string.Format(Strings.Import_DoneNewFolderConnections, 2, Strings.Import_FolderRdp), import.ResultMessage);
        Assert.Null(import.ResultDetail);
    }

    [Fact]
    public async Task EmptyPlan_CannotBeImported()
    {
        var (app, import) = Create();
        app.MremoteNg.Session.Plan = new ImportPlan(
            ImportSource.MremoteNg,
            [],
            [new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.NotRdp, "ssh-only", "SSH2")],
            0);

        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;

        Assert.True(import.HasNothingToImport);
        Assert.False(import.PrimaryCommand.CanExecute(null));
    }

    [Fact]
    public async Task SourceStep_ChooseRdp_PicksSeveralFilesAndStarts()
    {
        var (app, import) = Create();
        app.RdpFiles.Plan = ImportSamples.RdpPlan();

        await import.ChooseRdpFilesCommand.ExecuteAsync(null); // Cancelled.
        Assert.Equal(ImportStep.Source, import.Step);

        app.Files.Answer(@"C:\rv-test\lab-a.rdp", @"C:\rv-test\lab-b.rdp");
        await import.ChooseRdpFilesCommand.ExecuteAsync(null);

        Assert.Equal(ImportStep.Preview, import.Step);
        Assert.Equal(["files", "files"], app.Files.Requests.Select(request => request.Kind));
    }

    [Fact]
    public void PickSources_MremoteNg_StartsInItsAppDataFolder()
    {
        var files = new FakeFileDialogService();
        files.Answer(ImportSamples.ConfCons);

        var paths = ImportViewModel.PickSources(files, ImportSource.MremoteNg);

        Assert.Equal([ImportSamples.ConfCons], paths);
        var (kind, title, folder) = Assert.Single(files.Requests);
        Assert.Equal(("file", Strings.Import_PickMremoteNgTitle), (kind, title));
        Assert.EndsWith(@"\mRemoteNG", folder, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Progress_ShowsDoneOfTotal()
    {
        var (_, import) = Create();
        import.Step = ImportStep.Decrypting;
        Assert.False(import.IsProgressDeterminate);
        Assert.Equal(Strings.Import_Mapping, import.BusyTitle);

        import.ReportProgress(new ImportProgress(120, 400));

        Assert.True(import.IsProgressDeterminate);
        Assert.Equal(Strings.Import_Decrypting, import.BusyTitle);
        Assert.Equal(string.Format(Strings.Import_DecryptingCount, 120, 400), import.BusyDetail);
    }

    [Theory]
    [InlineData("StartProgram", nameof(Strings.Import_Option_StartProgram))]
    [InlineData("alternate shell", nameof(Strings.Import_Option_StartProgram))]
    [InlineData("StartProgramWorkDir", nameof(Strings.Import_Option_StartProgramWorkDir))]
    [InlineData("shell working directory", nameof(Strings.Import_Option_StartProgramWorkDir))]
    [InlineData("LoadBalanceInfo", nameof(Strings.Import_Option_LoadBalanceInfo))]
    [InlineData("loadbalanceinfo", nameof(Strings.Import_Option_LoadBalanceInfo))]
    [InlineData("UseRestrictedAdmin", nameof(Strings.Import_Option_RestrictedAdmin))]
    [InlineData("UseRCG", nameof(Strings.Import_Option_RemoteCredentialGuard))]
    [InlineData("PreExtApp", nameof(Strings.Import_Option_PreExtApp))]
    [InlineData("PostExtApp", nameof(Strings.Import_Option_PostExtApp))]
    [InlineData("SoundQuality", nameof(Strings.Import_Option_SoundQuality))]
    [InlineData("RDPMinutesToIdleTimeout", nameof(Strings.Import_Option_IdleTimeout))]
    public void DescribeIssue_OptionNotSupported_NamesTheOptionInKorean(string option, string nameKey) =>
        Assert.Equal(
            string.Format(Strings.Import_Issue_OptionNotSupported, Strings.ResourceManager.GetString(nameKey, Strings.Culture)),
            ImportViewModel.DescribeIssue(new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.OptionNotSupported, "x", option), ImportSource.MremoteNg));

    [Fact]
    public void DescribeIssue_RdpValuesThatWereChanged_SayWhatTheyBecame()
    {
        static string Describe(string key) =>
            ImportViewModel.DescribeIssue(new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.OptionNotSupported, "a.rdp", key), ImportSource.RdpFile);

        Assert.Equal(Strings.Import_Issue_KeyboardHookRemoteApp, Describe("keyboardhook"));
        Assert.Equal(Strings.Import_Issue_GatewayDefaultSettings, Describe("gatewayusagemethod"));
        Assert.Equal(string.Format(Strings.Import_Issue_OptionNotSupported, "something new"), Describe("something new")); // Unknown: as it is.
    }

    [Fact]
    public async Task Preview_ListsWholeFileIssuesFirst_ThenSkippedItems_ThenWarnings()
    {
        var (app, import) = Create();
        app.MremoteNg.Session.Plan = ImportSamples.MremoteNgPlan() with
        {
            Issues =
            [
                new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.ColorDepthAdjusted, "QA 서버 / qa-db"),
                new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.NotRdp, "QA 서버 / qa-ssh", "SSH2"),
                new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.OptionNotSupported, "qa-jump", "StartProgram"),
                new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.MissingHost, "QA 서버 / no-host"),
                new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.NewerFormat, string.Empty),
            ],
        };

        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;

        Assert.Equal(
            [Strings.Import_FileWhole, "QA 서버 / qa-ssh", "QA 서버 / no-host", "QA 서버 / qa-db", "qa-jump"],
            import.Issues.Select(row => row.Path));
        Assert.Equal(Strings.Import_Issue_NewerFormat, import.Issues[0].Reason);
        Assert.Equal(string.Format(Strings.Import_IssuesCount, 5), import.IssuesCount);
    }

    [Fact]
    public void FreeFolderName_NumbersANameTheTopLevelHasAlready()
    {
        Assert.Equal("mRemoteNG 가져오기", ImportViewModel.FreeFolderName("mRemoteNG 가져오기", ["운영", "개발"]));
        Assert.Equal(
            string.Format(Strings.Import_FolderNumbered, "mRemoteNG 가져오기", 2),
            ImportViewModel.FreeFolderName("mRemoteNG 가져오기", ["운영", " MREMOTENG 가져오기 "]));
        Assert.Equal(
            string.Format(Strings.Import_FolderNumbered, "가져온 .rdp", 3),
            ImportViewModel.FreeFolderName("가져온 .rdp", ["가져온 .rdp", string.Format(Strings.Import_FolderNumbered, "가져온 .rdp", 2)]));
    }

    [Fact]
    public async Task ImportAgain_IntoANewFolder_TakesTheNextFreeName()
    {
        var (app, import) = Create();
        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;
        await import.PrimaryCommand.ExecuteAsync(null);
        Assert.Equal(Strings.Import_FolderMremoteNg, app.Catalog.GetChildren(null).Last().Name);

        app.MremoteNg.Session = new FakeMremoteNgSession { Plan = ImportSamples.MremoteNgPlan() };
        var again = app.CreateImport();
        again.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await again.Pending;

        var second = string.Format(Strings.Import_FolderNumbered, Strings.Import_FolderMremoteNg, 2);
        Assert.Equal(second, again.NewFolderName);
        Assert.Equal(string.Format(Strings.Import_DestinationNewFolder, second), again.NewFolderLabel);
        await again.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(second, app.Catalog.GetChildren(null).Last().Name);
        Assert.Equal(string.Format(Strings.Import_DoneNewFolder, 3, 1, second), again.ResultMessage);
    }

    [Fact]
    public async Task Importing_WhileTheFileIsSaved_OffersNoCancel()
    {
        var (app, import) = Create();
        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;
        using var gate = new ManualResetEventSlim();
        app.Store.SaveGate = gate;

        var importing = import.PrimaryCommand.ExecuteAsync(null);
        Assert.True(app.Store.SaveStarted.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));

        Assert.Equal(ImportStep.Importing, import.Step);
        Assert.True(import.IsBusy);
        Assert.Equal(Strings.Import_Importing, import.BusyTitle);
        Assert.Null(import.SecondaryText); // Saving cannot be undone from the modal.
        Assert.False(import.PrimaryCommand.CanExecute(null));

        gate.Set();
        await importing;
        Assert.Equal(ImportStep.Done, import.Step);
    }

    /// <summary>
    /// Review fix M1: the modal cannot be closed (Esc, ✕, Alt+F4) while the import is saved — the nodes are added and the
    /// save cannot be stopped, so a close would look like a cancel that did not happen. Every other step can be closed.
    /// </summary>
    [Fact]
    public async Task CanClose_IsOffOnlyWhileTheImportIsSaved()
    {
        var (app, import) = Create();
        var notified = new List<bool>();
        import.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ImportViewModel.CanClose))
            {
                notified.Add(import.CanClose);
            }
        };
        Assert.True(import.CanClose); // The source step.

        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        Assert.True(import.CanClose); // Reading: closing cancels it.
        await import.Pending;
        Assert.Equal(ImportStep.Preview, import.Step);
        Assert.True(import.CanClose);

        using var gate = new ManualResetEventSlim();
        app.Store.SaveGate = gate;
        var importing = import.PrimaryCommand.ExecuteAsync(null);
        Assert.True(app.Store.SaveStarted.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken));
        Assert.Equal(ImportStep.Importing, import.Step);
        Assert.False(import.CanClose);

        gate.Set();
        await importing;

        Assert.Equal(ImportStep.Done, import.Step);
        Assert.True(import.CanClose);
        Assert.Equal([false, true], notified.SkipWhile(value => value)); // Off for the save, on again after it.
    }

    [Fact]
    public async Task CanClose_SaveFails_BackAtThePreviewItCanBeClosedAgain()
    {
        var (app, import) = Create();
        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;
        app.Store.SaveFailure = new IOException("disk full");

        await import.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(ImportStep.Preview, import.Step);
        Assert.True(import.CanClose);
    }

    /// <summary>
    /// Review fix m3: once the plan is built the mRemoteNG session is disposed — its key material (the master password's
    /// bytes, the decrypted body) does not stay in memory while the preview is open — and the import does not need it.
    /// </summary>
    [Fact]
    public async Task Preview_TheSessionIsDisposedAlready_AndTheImportDoesNotNeedIt()
    {
        var (app, import) = Create();
        var session = app.MremoteNg.Session;
        session.IsUnlocked = false;
        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;
        Assert.False(session.IsDisposed); // The password step still needs it.

        import.MasterPassword = session.AcceptedPassword;
        await import.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(ImportStep.Preview, import.Step);
        Assert.True(session.IsDisposed);

        import.ToTopLevel = true; // Another destination does not build the plan again (D4).
        await import.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(ImportStep.Done, import.Step);
        Assert.False(session.UsedAfterDispose);
    }

    /// <summary>
    /// Review fix m6: only the close cancels a running build. A cancel or a disposed session while the modal is open is a
    /// fault — the failure step and an error in the log — not a silent stop that left the modal hanging at the progress
    /// step and logged a cancel that never happened.
    /// </summary>
    [Theory]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(ObjectDisposedException))]
    public async Task Build_CancelOrDisposeWhileTheModalIsOpen_IsAFault_NotACancel(Type faultType)
    {
        var (app, import) = Create();
        app.MremoteNg.Session.BuildFailure = faultType == typeof(ObjectDisposedException)
            ? new ObjectDisposedException("session")
            : new OperationCanceledException();

        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;

        Assert.Equal(ImportStep.Failed, import.Step);
        Assert.Equal(Strings.Import_Error_Unexpected, import.ErrorMessage);
        Assert.IsType(faultType, Assert.Single(app.ImportLog.At(LogLevel.Error)).Exception);
        Assert.DoesNotContain(app.ImportLog.Entries, entry => entry.Message.Contains("cancelled", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Unlock_SessionDisposedWhileTheModalIsOpen_IsAFault_NotAHang()
    {
        var (app, import) = Create();
        var session = app.MremoteNg.Session;
        session.IsUnlocked = false;
        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;
        session.Dispose(); // Something disposed it under the open modal.

        import.MasterPassword = session.AcceptedPassword;
        await import.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(ImportStep.Failed, import.Step);
        Assert.Equal(Strings.Import_Error_Unexpected, import.ErrorMessage);
        Assert.IsType<ObjectDisposedException>(Assert.Single(app.ImportLog.At(LogLevel.Error)).Exception);
    }

    /// <summary>
    /// Review fix m7: an import that throws (a fault the catalog service did not expect) does not leave the modal in the
    /// saving step, which cannot be closed: the failure step says so and can be closed.
    /// </summary>
    [Fact]
    public async Task Import_TheServiceThrows_EndsInTheFailureStep_WhichCanBeClosed()
    {
        var app = TestApp.WithSample();
        app.MremoteNg.Session.Plan = ImportSamples.MremoteNgPlan();
        var catalog = new FaultyImportCatalogService(app.CatalogService, new InvalidOperationException("fault"));
        var import = new ImportViewModel(catalog, app.MremoteNg, app.RdpFiles, app.Files, app.ImportLog);
        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;

        await import.PrimaryCommand.ExecuteAsync(null);

        Assert.Equal(ImportStep.Failed, import.Step);
        Assert.True(import.CanClose);
        Assert.Equal(Strings.Import_Error_Unexpected, import.ErrorMessage);
        Assert.Null(import.Committed);
        Assert.IsType<InvalidOperationException>(Assert.Single(app.ImportLog.At(LogLevel.Error)).Exception);
    }

    [Fact]
    public async Task WholeFileEncryptedHeader_IsDescribedWithoutAVersion()
    {
        var (app, import) = Create();
        app.MremoteNg.Session.Header = MremoteNgHeader.WholeFileEncrypted;
        app.MremoteNg.Session.Encryption = MremoteNgEncryption.LegacyAesCbc;
        app.MremoteNg.Session.IsUnlocked = false;

        import.Start(ImportSource.MremoteNg, [ImportSamples.ConfCons]);
        await import.Pending;

        Assert.Equal("confCons.xml · " + Strings.Import_EncryptionCbc + Strings.Import_FullFileEncryption, import.FooterNote);
    }

    /// <summary>The real catalog service, except that its import throws a fault it did not expect.</summary>
    private sealed class FaultyImportCatalogService(ICatalogService inner, Exception fault) : ICatalogService
    {
        public event EventHandler? ReadOnlyChanged
        {
            add => inner.ReadOnlyChanged += value;
            remove => inner.ReadOnlyChanged -= value;
        }

        public ConnectionCatalog Catalog => inner.Catalog;

        public bool IsReadOnly => inner.IsReadOnly;

        public CatalogLoadFailure? LoadFailure => inner.LoadFailure;

        public void Load() => inner.Load();

        public Task<bool> SaveAsync() => inner.SaveAsync();

        public Task FlushAsync(TimeSpan timeout) => inner.FlushAsync(timeout);

        public Task<bool> RestoreBackupAsync(ConnectionBackup backup) => inner.RestoreBackupAsync(backup);

        public Task<ImportCommit?> ImportAsync(ImportPlan plan, ImportDestination destination) => Task.FromException<ImportCommit?>(fault);
    }
}
