using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using RemoteView.App.Resources;
using RemoteView.App.Services;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Formats;
using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Infrastructure.Import;
using RemoteView.Infrastructure.Import.MremoteNg;

namespace RemoteView.App.ViewModels.Modals;

/// <summary>Where the import modal is (docs/plans/M4.md §4.8).</summary>
public enum ImportStep
{
    /// <summary>Choose mRemoteNG or .rdp files (the modal was opened without a file).</summary>
    Source,

    /// <summary>The file is read (mRemoteNG: opened and the default master password tried).</summary>
    Reading,

    /// <summary>The mRemoteNG file needs its master password.</summary>
    Password,

    /// <summary>The typed master password is checked.</summary>
    Unlocking,

    /// <summary>The passwords are decrypted (progress) and the plan is built; [취소] stops it.</summary>
    Decrypting,

    /// <summary>What would be imported, where to, and what is skipped or changed.</summary>
    Preview,

    /// <summary>The plan is added and saved.</summary>
    Importing,

    /// <summary>Imported.</summary>
    Done,

    /// <summary>The file cannot be imported (the reason, and [다른 파일 선택]).</summary>
    Failed,
}

/// <summary>One skipped item or warning of the preview: where it is and what happened, in Korean.</summary>
public sealed record ImportIssueRow(ImportIssueSeverity Severity, string Path, string Reason)
{
    public bool IsSkipped => Severity == ImportIssueSeverity.Skipped;

    /// <summary>What a screen reader says for the row.</summary>
    public string AutomationName => Path + " · " + Reason;
}

/// <summary>
/// Import (CM-09 mRemoteNG, CM-10 .rdp files; M): source → (master password) → progress with [취소] → preview (counts,
/// where to, skipped items and warnings) → import → result. Reading, unlocking and building the plan run off the UI thread
/// (<see cref="Task.Run(Action)"/>); the commit and the save run on the UI thread through
/// <see cref="ICatalogService.ImportAsync"/> (all or nothing). Closing the modal cancels the work, drops the typed master
/// password and disposes the mRemoteNG session (its key material), once the running step returned. The session is
/// disposed as soon as the plan is built (the preview does not need it), and the modal cannot be closed while the import
/// is saved (<see cref="CanClose"/>).
/// </summary>
public sealed partial class ImportViewModel : ModalViewModel
{
    private const string PasswordAttribute = "Password";
    private const string GatewayPasswordAttribute = "RDGatewayPassword";
    private const string ExternalCredentialsAttribute = "ExternalCredentialProvider";
    private const string KdfIterationsPrefix = "KdfIterations=";
    private const string LinePrefix = "line ";
    private const int DefaultKdfIterations = 1000;

    // .rdp keys whose value was changed rather than left out (OptionNotSupported, M4 §4.7).
    private const string KeyboardHookKey = "keyboardhook";
    private const string GatewayUsageMethodKey = "gatewayusagemethod";

    private readonly ICatalogService _catalog;
    private readonly IMremoteNgImporter _mremoteNg;
    private readonly IRdpFileService _rdpFiles;
    private readonly IFileDialogService _files;
    private readonly ILogger<ImportViewModel> _logger;
    private readonly CancellationTokenSource _cancellation = new();

    /// <summary>The token of <see cref="_cancellation"/>, taken once: it stays usable after the source is disposed.</summary>
    private readonly CancellationToken _cancellationToken;

    private readonly Lock _gate = new();
    private IMremoteNgImportSession? _session;
    private bool _busy;
    private bool _closed;

    /// <summary>The token source was disposed (closed and no step running any more).</summary>
    private bool _cancellationDisposed;

    private Task _work = Task.CompletedTask;

    [ObservableProperty]
    private ImportStep _step = ImportStep.Source;

    [ObservableProperty]
    private ImportSource? _source;

    /// <summary>"confCons.xml", or "a.rdp 외 2개".</summary>
    [ObservableProperty]
    private string _fileLabel = string.Empty;

    /// <summary>mRemoteNG: "ConfVersion 2.6 · AES-GCM (1,000회)". Null for .rdp files.</summary>
    [ObservableProperty]
    private string? _fileDetail;

    /// <summary>The typed master password (plaintext only while it is typed; cleared on every attempt and on close).</summary>
    [ObservableProperty]
    private string _masterPassword = string.Empty;

    [ObservableProperty]
    private string? _passwordError;

    [ObservableProperty]
    private int _progressDone;

    [ObservableProperty]
    private int _progressTotal;

    [ObservableProperty]
    private ImportPlan? _plan;

    /// <summary>Into a new folder ("mRemoteNG 가져오기" / "가져온 .rdp") or the top level (D4).</summary>
    [ObservableProperty]
    private bool _toNewFolder;

    [ObservableProperty]
    private IReadOnlyList<ImportIssueRow> _issues = [];

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private string? _resultMessage;

    [ObservableProperty]
    private string? _resultDetail;

    /// <summary>The new folder of D4, numbered when the top level already has that name ("mRemoteNG 가져오기 (2)").</summary>
    private string? _newFolderName;

    public ImportViewModel(
        ICatalogService catalog,
        IMremoteNgImporter mremoteNg,
        IRdpFileService rdpFiles,
        IFileDialogService files,
        ILogger<ImportViewModel> logger)
        : base("Modal.Import", ModalSize.Medium)
    {
        _catalog = catalog;
        _mremoteNg = mremoteNg;
        _rdpFiles = rdpFiles;
        _files = files;
        _logger = logger;
        _cancellationToken = _cancellation.Token;
        Title = Strings.Import_Title;
        OnStepChanged(Step);
    }

    /// <summary>What the import added (after <see cref="ImportStep.Done"/>), for the caller to select it.</summary>
    public ImportCommit? Committed { get; private set; }

    /// <summary>The background step that runs now (tests wait for it).</summary>
    internal Task Pending => _work;

    public bool IsBusy => Step is ImportStep.Reading or ImportStep.Decrypting or ImportStep.Importing;

    /// <summary>
    /// Not while the import is saved (review fix M1): the nodes are added already and the save cannot be stopped, so a
    /// close (Esc, ✕, Alt+F4) that looked like a cancel would leave the import saved anyway. The step ends by itself.
    /// </summary>
    public override bool CanClose => Step != ImportStep.Importing;

    public bool ShowsPasswordForm => Step is ImportStep.Password or ImportStep.Unlocking;

    public bool CanEditPassword => Step == ImportStep.Password;

    public bool IsProgressDeterminate => Step == ImportStep.Decrypting && ProgressTotal > 0;

    public string BusyTitle => Step switch
    {
        ImportStep.Reading => Strings.Import_Reading,
        ImportStep.Decrypting when ProgressTotal > 0 => Strings.Import_Decrypting,
        ImportStep.Decrypting => Strings.Import_Mapping,
        ImportStep.Importing => Strings.Import_Importing,
        _ => string.Empty,
    };

    public string BusyDetail => IsProgressDeterminate
        ? string.Format(CultureInfo.CurrentCulture, Strings.Import_DecryptingCount, ProgressDone, ProgressTotal)
        : FileLabel;

    /// <summary>
    /// The folder D4 puts an import into when the list is not empty: "mRemoteNG 가져오기" / "가져온 .rdp", numbered when a
    /// top-level item already has that name (decided when the preview opens).
    /// </summary>
    public string NewFolderName => _newFolderName ?? BaseFolderName(Source);

    public string NewFolderLabel => string.Format(CultureInfo.CurrentCulture, Strings.Import_DestinationNewFolder, NewFolderName);

    public bool ToTopLevel
    {
        get => !ToNewFolder;
        set => ToNewFolder = !value;
    }

    /// <summary>mRemoteNG's visual effect options are not imported (M4 §4.6): the preview says so once.</summary>
    public bool ShowsVisualEffectsNote => Source == ImportSource.MremoteNg;

    public bool HasIssues => Issues.Count > 0;

    public bool HasNothingToImport => Plan is { Nodes.Count: 0 };

    public string SummaryConnections => Count(Plan?.Connections);

    public string SummaryFolders => string.Format(CultureInfo.CurrentCulture, Strings.Import_SummaryFolders, Plan?.Folders ?? 0);

    public string SummarySecrets => Count(Plan?.SecretsImported);

    public string SummarySkipped => Count(Plan?.Skipped);

    public string SummaryWarnings => Count(Plan?.Warnings);

    public string IssuesCount => string.Format(CultureInfo.CurrentCulture, Strings.Import_IssuesCount, Issues.Count);

    /// <summary>
    /// The system file dialog for <paramref name="source"/>: one confCons.xml (starting in %APPDATA%\mRemoteNG when it
    /// exists — only listed, never read here) or several .rdp files. Empty when cancelled.
    /// </summary>
    public static IReadOnlyList<string> PickSources(IFileDialogService files, ImportSource source)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (source == ImportSource.RdpFile)
        {
            return files.PickFiles(Strings.Import_PickRdpTitle, [FileFilter.Rdp, FileFilter.All]);
        }

        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "mRemoteNG");
        return files.PickFile(Strings.Import_PickMremoteNgTitle, [FileFilter.MremoteNg, FileFilter.All], folder) is { } path ? [path] : [];
    }

    /// <summary>Why a file cannot be imported, by <see cref="ImportException.Kind"/> and its detail (never file content).</summary>
    public static string DescribeError(ImportException exception, ImportSource source)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var detail = exception.Detail;
        return exception.Kind switch
        {
            ImportErrorKind.FileNotFound => Strings.Import_Error_FileNotFound,
            ImportErrorKind.FileTooLarge => detail switch
            {
                "nodes" => Strings.Import_Error_TooManyNodes,
                "depth" => Strings.Import_Error_TooDeep,
                "document" => Strings.Import_Error_DocumentTooLarge,
                _ => string.Format(
                    CultureInfo.CurrentCulture,
                    Strings.Import_Error_FileTooLarge,
                    (source == ImportSource.RdpFile ? RdpFileService.MaxFileBytes : MremoteNgImporter.MaxFileBytes) / (1024 * 1024)),
            },
            ImportErrorKind.Unreadable => Strings.Import_Error_Unreadable,
            ImportErrorKind.NotSupportedFormat => Strings.Import_Error_NotSupportedFormat,
            ImportErrorKind.UnsupportedVersion => detail is null
                ? Strings.Import_Error_UnsupportedVersionUnknown
                : string.Format(CultureInfo.CurrentCulture, Strings.Import_Error_UnsupportedVersion, detail),
            ImportErrorKind.UnsupportedEncryption => detail switch
            {
                "Dpapi" => Strings.Import_Error_Dpapi,
                not null when detail.StartsWith(KdfIterationsPrefix, StringComparison.Ordinal) => string.Format(
                    CultureInfo.CurrentCulture,
                    Strings.Import_Error_KdfIterations,
                    long.TryParse(detail[KdfIterationsPrefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var iterations)
                        ? iterations.ToString("N0", CultureInfo.CurrentCulture)
                        : detail[KdfIterationsPrefix.Length..]),
                _ => string.Format(CultureInfo.CurrentCulture, Strings.Import_Error_Engine, detail ?? "?"),
            },
            ImportErrorKind.Corrupt => detail switch
            {
                "Protected" => Strings.Import_Error_CorruptProtected,
                "ConfVersion" => Strings.Import_Error_CorruptVersion,
                "FullFileEncryption" => Strings.Import_Error_CorruptBody,
                not null when detail.StartsWith(LinePrefix, StringComparison.Ordinal) =>
                    string.Format(CultureInfo.CurrentCulture, Strings.Import_Error_CorruptLine, detail[LinePrefix.Length..]),
                _ => Strings.Import_Error_Corrupt,
            },
            _ => Strings.Import_Error_Unexpected,
        };
    }

    /// <summary>What happened to one item, by <see cref="ImportIssue.Kind"/> and its detail (a protocol or option name).</summary>
    public static string DescribeIssue(ImportIssue issue, ImportSource source)
    {
        ArgumentNullException.ThrowIfNull(issue);
        var detail = issue.Detail ?? "?";
        return issue.Kind switch
        {
            ImportIssueKind.NotRdp => string.Format(CultureInfo.CurrentCulture, Strings.Import_Issue_NotRdp, detail),
            ImportIssueKind.MissingHost => Strings.Import_Issue_MissingHost,
            ImportIssueKind.InvalidHost => Strings.Import_Issue_InvalidHost,
            ImportIssueKind.EmptyFolderOmitted => Strings.Import_Issue_EmptyFolderOmitted,
            ImportIssueKind.UnreadableFile => issue.Detail switch
            {
                nameof(ImportErrorKind.FileNotFound) => Strings.Import_Issue_UnreadableNotFound,
                nameof(ImportErrorKind.FileTooLarge) => string.Format(
                    CultureInfo.CurrentCulture, Strings.Import_Issue_UnreadableTooLarge, RdpFileService.MaxFileBytes / (1024 * 1024)),
                _ => Strings.Import_Issue_Unreadable,
            },
            ImportIssueKind.PasswordNotImported => issue.Detail switch
            {
                GatewayPasswordAttribute => Strings.Import_Issue_GatewayPasswordUndecryptable,
                ExternalCredentialsAttribute => Strings.Import_Issue_ExternalCredentials,
                PasswordAttribute => Strings.Import_Issue_PasswordUndecryptable,
                _ => source == ImportSource.RdpFile ? Strings.Import_Issue_RdpPassword : Strings.Import_Issue_PasswordUndecryptable,
            },
            ImportIssueKind.PartialInheritancePinned =>
                string.Format(CultureInfo.CurrentCulture, Strings.Import_Issue_PartialInheritance, GroupName(issue.Detail)),
            ImportIssueKind.FullScreenStartIgnored => Strings.Import_Issue_FullScreenStartIgnored,
            ImportIssueKind.ColorDepthAdjusted => Strings.Import_Issue_ColorDepthAdjusted,
            ImportIssueKind.DriveSelectionNotSupported => Strings.Import_Issue_DriveSelection,
            ImportIssueKind.GatewayCredentialsAdjusted => Strings.Import_Issue_GatewayCredentials,
            ImportIssueKind.OptionNotSupported => issue.Detail switch
            {
                KeyboardHookKey => Strings.Import_Issue_KeyboardHookRemoteApp,
                GatewayUsageMethodKey => Strings.Import_Issue_GatewayDefaultSettings,
                _ => string.Format(CultureInfo.CurrentCulture, Strings.Import_Issue_OptionNotSupported, OptionName(detail)),
            },
            ImportIssueKind.PortReset => Strings.Import_Issue_PortReset,
            ImportIssueKind.SizeAdjusted => Strings.Import_Issue_SizeAdjusted,
            ImportIssueKind.NewerFormat => Strings.Import_Issue_NewerFormat,
            _ => issue.Kind.ToString(),
        };
    }

    /// <summary>
    /// <paramref name="name"/>, or "name (2)", "name (3)" … when a top-level item already has it (ignoring case and the
    /// spaces around), so a second import does not make a second folder of the same name (D4).
    /// </summary>
    public static string FreeFolderName(string name, IEnumerable<string> topLevelNames)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(topLevelNames);
        var used = topLevelNames.Select(existing => existing.Trim()).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var candidate = name;
        for (var number = 2; used.Contains(candidate); number++)
        {
            candidate = string.Format(CultureInfo.CurrentCulture, Strings.Import_FolderNumbered, name, number);
        }

        return candidate;
    }

    /// <summary>
    /// Starts reading <paramref name="paths"/> (the files the user picked) in the background: the modal shows the
    /// progress and then the master password or the preview. Call it before the modal is shown or from its source step.
    /// </summary>
    public void Start(ImportSource source, IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (paths.Count == 0 || IsClosed() || IsBusyInBackground())
        {
            return;
        }

        ReleaseSession();
        _newFolderName = null;
        Source = source;
        FileLabel = paths.Count == 1
            ? Path.GetFileName(paths[0])
            : string.Format(CultureInfo.CurrentCulture, Strings.Import_FileCount, Path.GetFileName(paths[0]), paths.Count - 1);
        FileDetail = null;
        MasterPassword = string.Empty;
        PasswordError = null;
        Plan = null;
        Issues = [];
        ErrorMessage = null;
        _work = source == ImportSource.MremoteNg ? OpenMremoteNgAsync(paths[0]) : ReadRdpFilesAsync(paths);
    }

    /// <summary>
    /// Closing (any way): stop the background work, drop the typed password, dispose the session and the token source
    /// once no step runs any more.
    /// </summary>
    public override void OnClosed()
    {
        bool first;
        lock (_gate)
        {
            first = !_closed;
            _closed = true;
        }

        if (first)
        {
            _cancellation.Cancel();
        }

        MasterPassword = string.Empty;
        ReleaseSessionIfClosed();
    }

    /// <summary>Decryption progress (passwords done out of the total).</summary>
    internal void ReportProgress(ImportProgress progress)
    {
        ProgressTotal = progress.Total;
        ProgressDone = Math.Min(progress.Done, progress.Total);
    }

    protected override bool CanRunPrimary() => Step switch
    {
        ImportStep.Password => MasterPassword.Length > 0,
        ImportStep.Preview => Plan is { Nodes.Count: > 0 } && !_catalog.IsReadOnly,
        ImportStep.Done or ImportStep.Failed => true,
        _ => false,
    };

    protected override Task OnPrimaryAsync() => Step switch
    {
        ImportStep.Password => UnlockAsync(),
        ImportStep.Preview => ImportPlanAsync(),
        ImportStep.Done => CloseDoneAsync(),
        ImportStep.Failed => PickAgainAsync(),
        _ => Task.CompletedTask,
    };

    private static string Count(int? value) => (value ?? 0).ToString("N0", CultureInfo.CurrentCulture);

    private static string BaseFolderName(ImportSource? source) =>
        source == ImportSource.RdpFile ? Strings.Import_FolderRdp : Strings.Import_FolderMremoteNg;

    /// <summary>
    /// The option an <see cref="ImportIssueKind.OptionNotSupported"/> left out, in the words of the editor and the feature
    /// matrix: mRemoteNG attribute names (M4 §4.6 "경고만") and .rdp keys (§4.7). Anything else is shown as it is.
    /// </summary>
    private static string OptionName(string option) => option switch
    {
        "StartProgram" or "alternate shell" => Strings.Import_Option_StartProgram,
        "StartProgramWorkDir" or "shell working directory" => Strings.Import_Option_StartProgramWorkDir,
        "LoadBalanceInfo" or "loadbalanceinfo" => Strings.Import_Option_LoadBalanceInfo,
        "UseRestrictedAdmin" => Strings.Import_Option_RestrictedAdmin,
        "UseRCG" => Strings.Import_Option_RemoteCredentialGuard,
        "PreExtApp" => Strings.Import_Option_PreExtApp,
        "PostExtApp" => Strings.Import_Option_PostExtApp,
        "SoundQuality" => Strings.Import_Option_SoundQuality,
        "RDPMinutesToIdleTimeout" => Strings.Import_Option_IdleTimeout,
        _ => option,
    };

    private static string GroupName(string? group) => group switch
    {
        nameof(SettingsGroup.Credentials) => Strings.Editor_Credentials,
        nameof(SettingsGroup.Display) => Strings.Editor_Section_Display,
        nameof(SettingsGroup.Resources) => Strings.Editor_Section_Resources,
        nameof(SettingsGroup.Experience) => Strings.Import_Group_Experience,
        nameof(SettingsGroup.Security) => Strings.Editor_Section_Security,
        nameof(SettingsGroup.Gateway) => Strings.Import_Group_Gateway,
        _ => group ?? "?",
    };

    private static string DescribeFile(MremoteNgHeader header, MremoteNgEncryption encryption)
    {
        var method = encryption switch
        {
            MremoteNgEncryption.AesGcm => string.Format(
                CultureInfo.CurrentCulture,
                Strings.Import_EncryptionAesGcm,
                Math.Max(header.KdfIterations, DefaultKdfIterations)),
            MremoteNgEncryption.LegacyAesCbc => Strings.Import_EncryptionCbc,
            _ => Strings.Import_EncryptionDpapi,
        };
        if (header.HasEncryptedBody || header.IsWholeFileEncrypted)
        {
            method += Strings.Import_FullFileEncryption;
        }

        return header.IsWholeFileEncrypted
            ? method
            : string.Format(CultureInfo.CurrentCulture, Strings.Import_FileInfo, header.ConfVersion.ToString(CultureInfo.InvariantCulture), method);
    }

    [RelayCommand]
    private Task ChooseMremoteNgAsync() => ChooseAsync(ImportSource.MremoteNg);

    [RelayCommand]
    private Task ChooseRdpFilesAsync() => ChooseAsync(ImportSource.RdpFile);

    private Task ChooseAsync(ImportSource source)
    {
        var paths = PickSources(_files, source);
        if (paths.Count == 0)
        {
            return Task.CompletedTask;
        }

        Start(source, paths);
        return _work;
    }

    /// <summary>[다른 파일 선택] after a failure: the dialog of the same source again (cancel → the source step).</summary>
    private Task PickAgainAsync()
    {
        var source = Source ?? ImportSource.MremoteNg;
        var paths = PickSources(_files, source);
        if (paths.Count == 0)
        {
            Source = null;
            Step = ImportStep.Source;
            return Task.CompletedTask;
        }

        Start(source, paths);
        return _work;
    }

    private Task CloseDoneAsync()
    {
        Close(true);
        return Task.CompletedTask;
    }

    private async Task OpenMremoteNgAsync(string path)
    {
        Step = ImportStep.Reading;
        IMremoteNgImportSession session;
        try
        {
            session = await RunAsync(() => _mremoteNg.Open(path));
        }
        catch (ImportException ex)
        {
            Fail(ex);
            return;
        }
        catch (Exception ex)
        {
            FailUnexpected(ex);
            return;
        }

        lock (_gate)
        {
            if (!_closed)
            {
                _session = session;
            }
        }

        if (IsClosed())
        {
            session.Dispose();
            return;
        }

        FileDetail = DescribeFile(session.Header, session.Encryption);
        if (!session.IsUnlocked)
        {
            Step = ImportStep.Password;
            return;
        }

        await BuildPlanAsync(session);
    }

    private async Task UnlockAsync()
    {
        if (_session is not { } session || MasterPassword.Length == 0)
        {
            return;
        }

        // The box empties at once: the typed text lives only in this call (and the session's key material, if right).
        var password = MasterPassword;
        MasterPassword = string.Empty;
        PasswordError = null;
        Step = ImportStep.Unlocking;
        bool unlocked;
        try
        {
            unlocked = await RunAsync(() => session.TryUnlock(password));
        }
        catch (ImportException ex)
        {
            Fail(ex);
            return;
        }
        catch (ObjectDisposedException) when (IsClosed())
        {
            return; // The modal closed meanwhile.
        }
        catch (Exception ex)
        {
            // Also a disposed session while the modal is open: a fault, not a cancel (the modal must not hang here).
            FailUnexpected(ex);
            return;
        }

        if (IsClosed())
        {
            return;
        }

        if (!unlocked)
        {
            PasswordError = Strings.Import_PasswordWrong;
            Step = ImportStep.Password;
            return;
        }

        FileDetail = DescribeFile(session.Header, session.Encryption);
        await BuildPlanAsync(session);
    }

    private async Task BuildPlanAsync(IMremoteNgImportSession session)
    {
        ProgressDone = 0;
        ProgressTotal = 0;
        Step = ImportStep.Decrypting;
        var inherited = _catalog.Catalog.ResolveInherited(null);
        var token = _cancellationToken;
        var progress = new Progress<ImportProgress>(ReportProgress);
        ImportPlan plan;
        try
        {
            plan = await RunAsync(() => session.BuildPlan(inherited, progress, token));
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException && IsClosed())
        {
            // Only the close cancels (or disposes the session under) a running build.
            _logger.LogInformation("mRemoteNG import cancelled; nothing changed");
            return;
        }
        catch (ImportException ex)
        {
            Fail(ex);
            return;
        }
        catch (Exception ex)
        {
            // Also a cancel or a disposed session while the modal is open: a fault, not a cancel (it must not hang here).
            FailUnexpected(ex);
            return;
        }

        if (!IsClosed())
        {
            // The plan holds everything the preview and the import need: the file's key material (the master password's
            // bytes, the decrypted body) goes now instead of staying in memory while the preview is open (D4: a change of
            // the destination does not build the plan again).
            ReleaseSession();
            ShowPreview(plan);
        }
    }

    private async Task ReadRdpFilesAsync(IReadOnlyList<string> paths)
    {
        Step = ImportStep.Reading;
        var inherited = _catalog.Catalog.ResolveInherited(null);
        ImportPlan plan;
        try
        {
            plan = await RunAsync(() => _rdpFiles.Import(paths, inherited));
        }
        catch (Exception ex)
        {
            FailUnexpected(ex);
            return;
        }

        if (!IsClosed())
        {
            ShowPreview(plan);
        }
    }

    private void ShowPreview(ImportPlan plan)
    {
        var source = plan.Source;
        Plan = plan;

        // What concerns the whole file first (a newer format), then the skipped items (they were not imported), then
        // the warnings; each in file order.
        Issues =
        [
            .. plan.Issues
                .OrderBy(issue => issue.Path.Length == 0 ? 0 : issue.Severity == ImportIssueSeverity.Skipped ? 1 : 2)
                .Select(issue => new ImportIssueRow(
                    issue.Severity,
                    issue.Path.Length == 0 ? Strings.Import_FileWhole : issue.Path,
                    DescribeIssue(issue, source))),
        ];

        // D4: an empty list takes the import at the top level, otherwise a new folder keeps it together (numbered when
        // an earlier import left a folder of that name).
        var catalog = _catalog.Catalog;
        _newFolderName = FreeFolderName(BaseFolderName(source), catalog.GetChildren(null).Select(node => node.Name));
        OnPropertyChanged(nameof(NewFolderName));
        OnPropertyChanged(nameof(NewFolderLabel));
        ToNewFolder = catalog.Count > 0;
        Step = ImportStep.Preview;
    }

    private async Task ImportPlanAsync()
    {
        if (Plan is not { Nodes.Count: > 0 } plan)
        {
            return;
        }

        var toNewFolder = ToNewFolder;
        ImportDestination destination = toNewFolder ? new ImportDestination.NewFolder(NewFolderName) : new ImportDestination.TopLevel();
        Step = ImportStep.Importing;
        ImportCommit? commit;
        try
        {
            commit = await _catalog.ImportAsync(plan, destination);
        }
        catch (Exception ex)
        {
            // The service reports and undoes the failures it knows (null below). Anything else is a fault: the modal must
            // not stay in this step, which cannot be closed, and the same plan is not offered again (the list may differ
            // from what the preview showed) — the failure step, which can be closed.
            FailUnexpected(ex);
            return;
        }

        if (commit is null)
        {
            // The service said why; nothing changed. The preview stays so the user can try again or cancel.
            if (!IsClosed())
            {
                Step = ImportStep.Preview;
            }

            return;
        }

        Committed = commit; // The session went when the preview opened.
        ResultMessage = (toNewFolder, plan.Folders > 0) switch
        {
            (true, true) => string.Format(CultureInfo.CurrentCulture, Strings.Import_DoneNewFolder, plan.Connections, plan.Folders, NewFolderName),
            (true, false) => string.Format(CultureInfo.CurrentCulture, Strings.Import_DoneNewFolderConnections, plan.Connections, NewFolderName),
            (false, true) => string.Format(CultureInfo.CurrentCulture, Strings.Import_DoneTopLevel, plan.Connections, plan.Folders),
            (false, false) => string.Format(CultureInfo.CurrentCulture, Strings.Import_DoneTopLevelConnections, plan.Connections),
        };
        ResultDetail = plan.SecretsImported > 0
            ? string.Format(CultureInfo.CurrentCulture, Strings.Import_DoneSecrets, plan.SecretsImported)
            : null;
        Step = ImportStep.Done;
    }

    private void Fail(ImportException exception)
    {
        // Kind and detail only: the file name or content never goes to the log.
        _logger.LogWarning("Import of {Source} failed: {Kind} ({Detail})", Source, exception.Kind, exception.Detail);
        ShowFailure(DescribeError(exception, Source ?? ImportSource.MremoteNg));
    }

    private void FailUnexpected(Exception exception)
    {
        _logger.LogError(exception, "Import of {Source} failed unexpectedly", Source);
        ShowFailure(Strings.Import_Error_Unexpected);
    }

    private void ShowFailure(string message)
    {
        ReleaseSession();
        if (IsClosed())
        {
            return;
        }

        ErrorMessage = message;
        Step = ImportStep.Failed;
    }

    /// <summary>Runs one step off the UI thread; the session is disposed afterwards when the modal closed meanwhile.</summary>
    private async Task<T> RunAsync<T>(Func<T> work)
    {
        lock (_gate)
        {
            _busy = true;
        }

        try
        {
            return await Task.Run(work);
        }
        finally
        {
            lock (_gate)
            {
                _busy = false;
            }

            ReleaseSessionIfClosed();
        }
    }

    private bool IsClosed()
    {
        lock (_gate)
        {
            return _closed;
        }
    }

    private bool IsBusyInBackground()
    {
        lock (_gate)
        {
            return _busy;
        }
    }

    /// <summary>Disposes the session now (a new file, a failure, done). Never while a step uses it.</summary>
    private void ReleaseSession()
    {
        IMremoteNgImportSession? session;
        lock (_gate)
        {
            if (_busy)
            {
                return;
            }

            session = _session;
            _session = null;
        }

        session?.Dispose();
    }

    /// <summary>
    /// After the modal closed: disposes the session and the token source once no step uses them any more (the running
    /// step was cancelled by the close and returns first).
    /// </summary>
    private void ReleaseSessionIfClosed()
    {
        IMremoteNgImportSession? session = null;
        var disposeCancellation = false;
        lock (_gate)
        {
            if (_closed && !_busy)
            {
                session = _session;
                _session = null;
                disposeCancellation = !_cancellationDisposed;
                _cancellationDisposed = true;
            }
        }

        session?.Dispose();
        if (disposeCancellation)
        {
            _cancellation.Dispose();
        }
    }

    partial void OnStepChanged(ImportStep value)
    {
        // Footer buttons by step: busy steps only offer [취소] (it closes the modal and cancels the work).
        switch (value)
        {
            case ImportStep.Source:
                PrimaryText = null;
                SecondaryText = Strings.Common_Close;
                break;
            case ImportStep.Reading or ImportStep.Decrypting:
                PrimaryText = null;
                SecondaryText = Strings.Common_Cancel;
                break;
            case ImportStep.Password or ImportStep.Unlocking:
                PrimaryText = Strings.Common_OK;
                SecondaryText = Strings.Common_Cancel;
                break;
            case ImportStep.Preview:
                PrimaryText = Strings.Import_Confirm;
                SecondaryText = Strings.Common_Cancel;
                break;
            case ImportStep.Importing:
                // The nodes are added already and saving cannot be undone from here: no [취소] that would not cancel.
                PrimaryText = Strings.Import_Confirm;
                SecondaryText = null;
                break;
            case ImportStep.Done:
                PrimaryText = Strings.Common_OK;
                SecondaryText = null;
                break;
            default:
                PrimaryText = Strings.Import_PickAnother;
                SecondaryText = Strings.Common_Close;
                break;
        }

        FooterNote = value is ImportStep.Source or ImportStep.Done
            ? null
            : FileDetail is null ? FileLabel : FileLabel + " · " + FileDetail;
        OnPropertyChanged(nameof(CanClose));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(ShowsPasswordForm));
        OnPropertyChanged(nameof(CanEditPassword));
        OnPropertyChanged(nameof(IsProgressDeterminate));
        OnPropertyChanged(nameof(BusyTitle));
        OnPropertyChanged(nameof(BusyDetail));
        PrimaryCommand.NotifyCanExecuteChanged();
    }

    partial void OnSourceChanged(ImportSource? value)
    {
        Title = value switch
        {
            ImportSource.MremoteNg => Strings.Import_TitleMremoteNg,
            ImportSource.RdpFile => Strings.Import_TitleRdp,
            _ => Strings.Import_Title,
        };
        OnPropertyChanged(nameof(NewFolderName));
        OnPropertyChanged(nameof(NewFolderLabel));
        OnPropertyChanged(nameof(ShowsVisualEffectsNote));
    }

    partial void OnFileDetailChanged(string? value) =>
        FooterNote = Step is ImportStep.Source or ImportStep.Done ? null : value is null ? FileLabel : FileLabel + " · " + value;

    partial void OnMasterPasswordChanged(string value)
    {
        if (value.Length > 0)
        {
            PasswordError = null;
        }

        PrimaryCommand.NotifyCanExecuteChanged();
    }

    partial void OnProgressDoneChanged(int value)
    {
        OnPropertyChanged(nameof(BusyDetail));
    }

    partial void OnProgressTotalChanged(int value)
    {
        OnPropertyChanged(nameof(IsProgressDeterminate));
        OnPropertyChanged(nameof(BusyTitle));
        OnPropertyChanged(nameof(BusyDetail));
    }

    partial void OnPlanChanged(ImportPlan? value)
    {
        OnPropertyChanged(nameof(HasNothingToImport));
        OnPropertyChanged(nameof(SummaryConnections));
        OnPropertyChanged(nameof(SummaryFolders));
        OnPropertyChanged(nameof(SummarySecrets));
        OnPropertyChanged(nameof(SummarySkipped));
        OnPropertyChanged(nameof(SummaryWarnings));
        PrimaryCommand.NotifyCanExecuteChanged();
    }

    partial void OnIssuesChanged(IReadOnlyList<ImportIssueRow> value)
    {
        OnPropertyChanged(nameof(HasIssues));
        OnPropertyChanged(nameof(IssuesCount));
    }

    partial void OnToNewFolderChanged(bool value) => OnPropertyChanged(nameof(ToTopLevel));
}
