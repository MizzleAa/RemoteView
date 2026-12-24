using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RemoteView.App.Services;
using RemoteView.App.Sessions;
using RemoteView.App.ViewModels;
using RemoteView.App.ViewModels.Modals;
using RemoteView.App.ViewModels.Modals.Editor;
using RemoteView.App.ViewModels.Modals.List;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Formats;
using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Core.Sessions;
using RemoteView.Core.Tailscale;

namespace RemoteView.App.Tests;

/// <summary>Dummy secrets only (never real credentials).</summary>
internal static class DummySecrets
{
    public const string Password = "Dummy-Pa55w0rd!RV";
}

/// <summary>
/// Keeps the document in memory; every save stores a snapshot. Also the backup store (CM-11): backups are documents
/// added by the test (null = damaged or from a newer version); restoring one replaces the document like the JSON store
/// does (the replaced content becomes the newest backup when it was readable) and makes loading succeed again.
/// </summary>
internal sealed class InMemoryConnectionStore(ConnectionDocument? initial = null) : IConnectionStore, IConnectionBackupStore
{
    private readonly Lock _gate = new();
    private readonly List<(ConnectionBackup Backup, ConnectionDocument? Document, int SchemaVersion)> _backups = [];
    private ConnectionDocument _document = initial ?? new ConnectionDocument();

    public int SaveCount { get; private set; }

    public Exception? LoadFailure { get; set; }

    /// <summary>Thrown by <see cref="Restore"/> (nothing changes then).</summary>
    public Exception? RestoreFailure { get; set; }

    /// <summary>Backups restored so far, in order.</summary>
    public List<ConnectionBackup> Restored { get; } = [];

    /// <summary>When the replaced content becomes a backup (the clock of the JSON store's backup names).</summary>
    public DateTimeOffset Now { get; set; } = new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);

    /// <summary>Adds a backup holding <paramref name="document"/> (null: it cannot be read).</summary>
    public ConnectionBackup AddBackup(ConnectionDocument? document, DateTimeOffset savedAt, long sizeBytes = 2048, int schemaVersion = ConnectionDocument.CurrentSchemaVersion)
    {
        lock (_gate)
        {
            var backup = new ConnectionBackup($@"C:\rv\data\backups\connections-{savedAt.UtcTicks}.json", savedAt, sizeBytes);
            _backups.Add((backup, document is null ? null : Copy(document), schemaVersion));
            return backup;
        }
    }

    public IReadOnlyList<ConnectionBackup> ListBackups()
    {
        lock (_gate)
        {
            return [.. _backups.Select(entry => entry.Backup).OrderByDescending(backup => backup.SavedAt)];
        }
    }

    public BackupContent? TryInspect(ConnectionBackup backup)
    {
        lock (_gate)
        {
            var entry = _backups.Find(candidate => candidate.Backup == backup);
            return entry.Document is not { } document
                ? null
                : new BackupContent(
                    entry.SchemaVersion,
                    document.Nodes.Count(node => node is ConnectionNode),
                    document.Nodes.Count(node => node is FolderNode),
                    document.CredentialProfiles.Count);
        }
    }

    public void Restore(ConnectionBackup backup)
    {
        if (RestoreFailure is { } failure)
        {
            throw failure;
        }

        lock (_gate)
        {
            var entry = _backups.Find(candidate => candidate.Backup == backup);
            if (entry.Document is not { } document)
            {
                throw new DataStoreException(DataStoreErrorKind.InvalidFormat, "The backup could not be read.", backup.FilePath);
            }

            if (LoadFailure is null)
            {
                _backups.Add((new ConnectionBackup($@"C:\rv\data\backups\connections-{Now.UtcTicks}.json", Now, 1024), Copy(_document), ConnectionDocument.CurrentSchemaVersion));
            }

            _document = Copy(document);
            LoadFailure = null;
            Restored.Add(backup);
        }
    }

    public ConnectionDocument Saved
    {
        get
        {
            lock (_gate)
            {
                return _document;
            }
        }
    }

    public ConnectionDocument Load() => LoadFailure is { } failure ? throw failure : Copy(_document);

    /// <summary>Thrown by <see cref="Save"/> (a disk or permission error): the stored document stays as it was.</summary>
    public Exception? SaveFailure { get; set; }

    /// <summary>When set, <see cref="Save"/> (a background thread) waits for it, at most ten seconds: a slow disk.</summary>
    public ManualResetEventSlim? SaveGate { get; set; }

    /// <summary>Set when <see cref="Save"/> started.</summary>
    public ManualResetEventSlim SaveStarted { get; } = new();

    public void Save(ConnectionDocument doc)
    {
        SaveStarted.Set();
        SaveGate?.Wait(TimeSpan.FromSeconds(10));
        if (SaveFailure is { } failure)
        {
            throw failure;
        }

        lock (_gate)
        {
            _document = Copy(doc);
            SaveCount++;
        }
    }

    private static ConnectionDocument Copy(ConnectionDocument doc) => new()
    {
        SchemaVersion = doc.SchemaVersion,
        Defaults = doc.Defaults,
        CredentialProfiles = [.. doc.CredentialProfiles],
        Nodes = [.. doc.Nodes],
    };
}

/// <summary>Keeps a copy of every setting (like the JSON store, which writes them all).</summary>
internal sealed class InMemoryAppSettingsStore : IAppSettingsStore
{
    public AppSettings Stored { get; set; } = new();

    public int SaveCount { get; private set; }

    public AppSettings Load() => Stored.Clone();

    public void Save(AppSettings s)
    {
        Stored = s.Clone();
        SaveCount++;
    }
}

/// <summary>Reversible fake of DPAPI that counts calls.</summary>
internal sealed class FakeCredentialProtector : ICredentialProtector
{
    public const string Scheme = "test-v1";

    public int ProtectCalls { get; private set; }

    public int UnprotectCalls { get; private set; }

    public ProtectedSecret Protect(string plain)
    {
        ProtectCalls++;
        return new ProtectedSecret(Scheme, Convert.ToBase64String(Encoding.UTF8.GetBytes(new string([.. plain.Reverse()]))));
    }

    public string Unprotect(ProtectedSecret secret)
    {
        UnprotectCalls++;
        if (secret.Scheme != Scheme)
        {
            throw new CryptographicException("Key not valid for use in specified state.");
        }

        return new string([.. Encoding.UTF8.GetString(Convert.FromBase64String(secret.Data)).Reverse()]);
    }
}

/// <summary>Records modal requests; <see cref="OnShow"/> plays the user (returns the modal's result).</summary>
internal sealed class FakeDialogService : IDialogService
{
    public event EventHandler? ModalsClosed;

    public List<ModalViewModel> Shown { get; } = [];

    public List<Type> Requested { get; } = [];

    public List<(string Title, string Message)> Confirms { get; } = [];

    public List<(string Title, string Message, string? Detail)> Errors { get; } = [];

    public List<(string Title, string Message)> Infos { get; } = [];

    public bool ConfirmResult { get; set; } = true;

    /// <summary>Thrown by <see cref="ShowConfirmAsync"/> (a question that cannot be shown).</summary>
    public Exception? ConfirmFailure { get; set; }

    /// <summary>Called for every shown modal (or requested type without a factory); returns the result.</summary>
    public Func<ModalViewModel?, Type, bool>? OnShow { get; set; }

    /// <summary>
    /// Like <see cref="OnShow"/> but asynchronous (used instead of it when set): the "user" can run the modal's primary
    /// action, which saves in the background, and the modal returns once that finished.
    /// </summary>
    public Func<ModalViewModel?, Type, Task<bool>>? OnShowAsync { get; set; }

    /// <summary>Creates view models for <see cref="ShowModalAsync{TViewModel}"/> (otherwise only the request is recorded).</summary>
    public Func<Type, ModalViewModel?>? Factory { get; set; }

    /// <summary>The owner window of every modal request, in order (LY-07).</summary>
    public List<(Type Modal, DialogOwner Owner)> Owners { get; } = [];

    public bool IsModalOpen { get; set; }

    public Task<bool> ShowModalAsync(ModalViewModel viewModel, DialogOwner owner = default)
    {
        Shown.Add(viewModel);
        Owners.Add((viewModel.GetType(), owner));
        return PlayAsync(viewModel, viewModel.GetType());
    }

    public Task<bool> ShowModalAsync<TViewModel>(Action<TViewModel>? initialize = null, DialogOwner owner = default)
        where TViewModel : ModalViewModel
    {
        Requested.Add(typeof(TViewModel));
        Owners.Add((typeof(TViewModel), owner));
        if (Factory?.Invoke(typeof(TViewModel)) is TViewModel viewModel)
        {
            initialize?.Invoke(viewModel);
            Shown.Add(viewModel);
            return PlayAsync(viewModel, typeof(TViewModel));
        }

        return PlayAsync(null, typeof(TViewModel));
    }

    public Task<bool> ShowConfirmAsync(string title, string message, string confirmText, bool isDanger = false)
    {
        Confirms.Add((title, message));
        return ConfirmFailure is { } failure ? Task.FromException<bool>(failure) : Task.FromResult(ConfirmResult);
    }

    public Task ShowErrorAsync(string title, string message, string? detail = null)
    {
        Errors.Add((title, message, detail));
        return Task.CompletedTask;
    }

    public Task ShowInfoAsync(string title, string message)
    {
        Infos.Add((title, message));
        return Task.CompletedTask;
    }

    public void RaiseModalsClosed() => ModalsClosed?.Invoke(this, EventArgs.Empty);

    private Task<bool> PlayAsync(ModalViewModel? viewModel, Type type) =>
        OnShowAsync is null ? Task.FromResult(Play(viewModel, type)) : PlayWithAsyncUserAsync(viewModel, type);

    private bool Play(ModalViewModel? viewModel, Type type)
    {
        var wasOpen = IsModalOpen;
        IsModalOpen = true;
        try
        {
            return OnShow?.Invoke(viewModel, type) ?? false;
        }
        finally
        {
            IsModalOpen = wasOpen;
        }
    }

    private async Task<bool> PlayWithAsyncUserAsync(ModalViewModel? viewModel, Type type)
    {
        var wasOpen = IsModalOpen;
        IsModalOpen = true;
        try
        {
            return await OnShowAsync!(viewModel, type);
        }
        finally
        {
            IsModalOpen = wasOpen;
        }
    }
}

/// <summary>The in-app sign-in data (GR-07): answers clears with <see cref="Result"/> and counts them.</summary>
internal sealed class FakeInAppSignIn : IInAppSignIn
{
    public InAppSignInClearResult Result { get; set; } = InAppSignInClearResult.Cleared;

    public int Clears { get; private set; }

    public Task<InAppSignInClearResult> ClearAsync()
    {
        Clears++;
        return Task.FromResult(Result);
    }
}

internal sealed class FakeSessionWorkspace : ISessionWorkspace
{
    public event EventHandler? SessionsChanged;

    public event EventHandler? BatchChanged;

    public List<ResolvedConnection> Opened { get; } = [];

    /// <summary>Every batch connect request (the ids in the order they were given).</summary>
    public List<IReadOnlyList<Guid>> Batches { get; } = [];

    /// <summary>How many times the batch was cancelled.</summary>
    public int Cancels { get; private set; }

    public Dictionary<Guid, SessionState> States { get; } = [];

    public bool HasSessions { get; set; }

    /// <summary>An in-app Google Remote session is open (set it, then <see cref="RaiseChanged"/>).</summary>
    public bool HasInAppSessions { get; set; }

    /// <summary>How many handlers follow <see cref="SessionsChanged"/> (a closed modal lets go of the workspace).</summary>
    public int SessionsChangedHandlers => SessionsChanged?.GetInvocationList().Length ?? 0;

    /// <summary>What the batch has not opened yet: a batch request adds to it (the fake opens nothing by itself).</summary>
    public int PendingBatchCount { get; private set; }

    public void Open(ResolvedConnection connection) => Opened.Add(connection);

    public int OpenSequentially(IReadOnlyList<Guid> connectionIds)
    {
        Batches.Add([.. connectionIds]);
        SetPending(PendingBatchCount + connectionIds.Count);
        return connectionIds.Count;
    }

    public int CancelBatch()
    {
        Cancels++;
        var dropped = PendingBatchCount;
        SetPending(0);
        return dropped;
    }

    /// <summary>The batch moved on (a turn ran, or it was cancelled elsewhere): <see cref="BatchChanged"/> follows.</summary>
    public void SetPending(int count)
    {
        PendingBatchCount = count;
        BatchChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool TryActivate(Guid connectionId) => States.ContainsKey(connectionId);

    public SessionState? GetState(Guid connectionId) => States.TryGetValue(connectionId, out var state) ? state : null;

    public void RaiseChanged() => SessionsChanged?.Invoke(this, EventArgs.Empty);
}

internal sealed class FakeThemeService : IThemeService
{
    public event EventHandler? Changed;

    public ThemeMode Mode { get; private set; } = ThemeMode.System;

    public bool IsDark { get; private set; }

    public List<ThemeMode> Applied { get; } = [];

    public void SetMode(ThemeMode mode)
    {
        Mode = mode;
        IsDark = mode == ThemeMode.Dark;
        Applied.Add(mode);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

internal sealed class FakeSystemLauncher : ISystemLauncher
{
    public List<string> Opened { get; } = [];

    /// <summary>The pages asked to open in the default browser (none is ever opened).</summary>
    public List<Uri> OpenedUrls { get; } = [];

    /// <summary>The Windows settings pages asked to open (VP-04; none is ever opened).</summary>
    public List<WindowsSettingsPage> OpenedSettingsPages { get; } = [];

    public bool Succeeds { get; set; } = true;

    public bool OpenFolder(string path)
    {
        Opened.Add(path);
        return Succeeds;
    }

    public bool OpenUrl(Uri url)
    {
        OpenedUrls.Add(url);
        return Succeeds;
    }

    public bool OpenSettingsPage(WindowsSettingsPage page)
    {
        OpenedSettingsPages.Add(page);
        return Succeeds;
    }
}

/// <summary>
/// This PC's Tailscale gateway as the test describes it (VP-01–03): every request is recorded with its maximum age. It
/// answers with <see cref="Snapshot"/> at once, or — while <see cref="HoldChecks"/> — when the test calls
/// <see cref="Complete"/> (a check that takes a while). [Tailscale 열기] answers <see cref="OpenAppResult"/>.
/// </summary>
internal sealed class FakeTailscaleStatus : ITailscaleStatus
{
    private readonly List<TaskCompletionSource<TailscaleSnapshot>> _held = [];

    /// <summary>What a check finds (by default: Tailscale is not installed).</summary>
    public TailscaleSnapshot Snapshot { get; set; } = TailscaleSamples.NotInstalled;

    /// <summary>The maximum age of every request, in order.</summary>
    public List<TimeSpan> Requests { get; } = [];

    /// <summary>Requests wait for <see cref="Complete"/>.</summary>
    public bool HoldChecks { get; set; }

    /// <summary>When set, every request fails with it (a faulted task) — the gateway itself failing (review fix m3).</summary>
    public Exception? Failure { get; set; }

    /// <summary>Requests that wait for <see cref="Complete"/>.</summary>
    public int PendingChecks => _held.Count;

    public bool OpenAppResult { get; set; } = true;

    public int OpenAppCalls { get; private set; }

    public Task<TailscaleSnapshot> GetAsync(TimeSpan maxAge, CancellationToken cancellationToken = default)
    {
        Requests.Add(maxAge);
        if (Failure is { } failure)
        {
            return Task.FromException<TailscaleSnapshot>(failure);
        }

        if (!HoldChecks)
        {
            return Task.FromResult(Snapshot);
        }

        var check = new TaskCompletionSource<TailscaleSnapshot>();
        _held.Add(check);
        return cancellationToken.CanBeCanceled ? check.Task.WaitAsync(cancellationToken) : check.Task;
    }

    /// <summary>The waiting requests get <paramref name="snapshot"/> (or <see cref="Snapshot"/>) now, on the test's thread.</summary>
    public void Complete(TailscaleSnapshot? snapshot = null)
    {
        var held = _held.ToList();
        _held.Clear();
        foreach (var check in held)
        {
            check.SetResult(snapshot ?? Snapshot);
        }
    }

    public bool OpenApp()
    {
        OpenAppCalls++;
        return OpenAppResult;
    }
}

/// <summary>Whether this PC accepts Remote Desktop connections, as the test says (VP-04); counts the probes.</summary>
internal sealed class FakeRemoteDesktopHostProbe : IRemoteDesktopHostProbe
{
    public RemoteDesktopHostStatus Status { get; set; } = new("Windows 11 Pro", RemoteDesktopHostEdition.Supported, true, 3389);

    public int Probes { get; private set; }

    public RemoteDesktopHostStatus Probe()
    {
        Probes++;
        return Status;
    }
}

/// <summary>A scripted RDP session: records the calls; tests drive its state like the ActiveX events would.</summary>
internal sealed class FakeRdpSession(ResolvedConnection connection) : IRdpSession
{
    public event EventHandler? StateChanged;

    public event EventHandler? FocusReleased;

    public event EventHandler? FullScreenChanged;

    public event EventHandler? MinimizeRequested;

    public event EventHandler? RemoteSizeChanged;

    public Guid Id { get; } = Guid.NewGuid();

    public Guid? ConnectionId => connection.ConnectionId;

    public string DisplayName => connection.Name;

    public string Host => connection.Host;

    public ResolvedConnection Connection => connection;

    public SessionState State { get; private set; } = SessionState.Idle;

    public DisconnectInfo? LastDisconnect { get; private set; }

    public DateTimeOffset? ConnectedAt { get; private set; }

    public (int Width, int Height)? RemoteSize { get; private set; }

    public bool IsFullScreen { get; private set; }

    public bool IsDisposed { get; private set; }

    public List<string> Calls { get; } = [];

    public List<SessionDisplay> Displays { get; } = [];

    /// <summary>What CloseAsync returns (completed by default; a pending task models waiting for OnDisconnected).</summary>
    public Task CloseResult { get; set; } = Task.CompletedTask;

    /// <summary>
    /// The real session's order (<c>RdpSession</c>: SetState(Connecting), then the ActiveX Connect()): "Connect" is recorded
    /// only after the state change was raised. By default it is recorded first.
    /// </summary>
    public bool ConnectsAfterTheStateChange { get; set; }

    public void Connect()
    {
        if (ConnectsAfterTheStateChange)
        {
            SetState(SessionState.Connecting);
            Calls.Add(nameof(Connect));
            return;
        }

        Calls.Add(nameof(Connect));
        SetState(SessionState.Connecting);
    }

    public void Disconnect() => Calls.Add(nameof(Disconnect));

    public void Reconnect()
    {
        Calls.Add(nameof(Reconnect));
        SetState(SessionState.Connecting);
    }

    public void SendCtrlAltDel() => Calls.Add(nameof(SendCtrlAltDel));

    public void SetFullScreen(bool fullScreen) => Calls.Add($"{nameof(SetFullScreen)}({fullScreen})");

    public void UpdateDisplay(SessionDisplay display) => Displays.Add(display);

    public void FocusSession() => Calls.Add(nameof(FocusSession));

    public Task CloseAsync(TimeSpan timeout)
    {
        Calls.Add(nameof(CloseAsync));
        return CloseResult;
    }

    public void Dispose()
    {
        Calls.Add(nameof(Dispose));
        IsDisposed = true;
    }

    /// <summary>OnConnected: the transport is up and the remote logon screen shows (nobody logged on yet).</summary>
    public void BeginLoggingOn() => SetState(SessionState.LoggingOn);

    /// <summary>
    /// OnLoginComplete. From Connecting the session first passes LoggingOn (OnConnected), like the real one: two state
    /// changes. From LoggingOn or Reconnecting (OnAutoReconnected) it goes straight to Connected.
    /// </summary>
    public void BecomeConnected(DateTimeOffset at, (int Width, int Height)? size = null)
    {
        if (State == SessionState.Connecting)
        {
            BeginLoggingOn();
        }

        ConnectedAt = at;
        RemoteSize = size;
        SetState(SessionState.Connected);
    }

    public void Fail(int reason, DisconnectKind kind, string description, int extendedReason = 0)
    {
        LastDisconnect = new DisconnectInfo(reason, extendedReason, kind, description);
        ConnectedAt = null;
        RemoteSize = null;
        SetState(SessionState.Error);
    }

    public void End(DisconnectKind kind, string description = "")
    {
        LastDisconnect = new DisconnectInfo(kind == DisconnectKind.LocalUser ? 1 : 2, 0, kind, description);
        ConnectedAt = null;
        SetState(SessionState.Disconnected);
    }

    /// <summary>OnAutoReconnecting: the network dropped, the ActiveX reconnects by itself (SS-05).</summary>
    public void BeginReconnecting() => SetState(SessionState.Reconnecting);

    /// <summary>Disconnect() was called; OnDisconnected has not arrived yet.</summary>
    public void BeginDisconnecting() => SetState(SessionState.Disconnecting);

    /// <summary>Any state, without the details that come with it (tests that walk every <see cref="SessionState"/>).</summary>
    public void Enter(SessionState state) => SetState(state);

    public void EnterFullScreen()
    {
        IsFullScreen = true;
        FullScreenChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ChangeRemoteSize(int width, int height)
    {
        RemoteSize = (width, height);
        RemoteSizeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ReleaseFocus() => FocusReleased?.Invoke(this, EventArgs.Empty);

    public void RequestMinimize() => MinimizeRequested?.Invoke(this, EventArgs.Empty);

    private void SetState(SessionState state)
    {
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}

internal sealed class FakeRdpSessionFactory : IRdpSessionFactory
{
    public List<FakeRdpSession> Created { get; } = [];

    /// <summary>When set, a connection named so cannot be created (the factory throws, like a missing ActiveX class).</summary>
    public string? FailFor { get; set; }

    public IRdpSession Create(ResolvedConnection connection)
    {
        if (connection.Name == FailFor)
        {
            throw new InvalidOperationException("The RDP control could not be created (test).");
        }

        var session = new FakeRdpSession(connection);
        Created.Add(session);
        return session;
    }
}

/// <summary>
/// A scripted Google Remote session (GR, D12) of either way — the browser window details (A, <see cref="IBrowserWindowSession"/>)
/// and the in-app ones (B, <see cref="IInAppSession"/>): records the calls; tests drive its state, problem and browser
/// window like the browser or the WebView2 control would. <paramref name="launch"/> is the way the factory made it (in the
/// app, or the emergency browser window) — never the connection's stored way.
/// </summary>
internal sealed class FakeGoogleRemoteSession(ResolvedConnection connection, GoogleRemoteLaunch launch = GoogleRemoteLaunch.InApp)
    : IBrowserWindowSession, IInAppSession
{
    public event EventHandler? StateChanged;

    public event EventHandler? FocusReleased;

    /// <summary>(B) The page asked for a device in a new window (<see cref="RequestDevice"/>).</summary>
    public event EventHandler<InAppDeviceRequestedEventArgs>? DeviceRequested;

    public Guid Id { get; } = Guid.NewGuid();

    public Guid? ConnectionId => connection.ConnectionId;

    public string DisplayName => connection.Name;

    public ResolvedConnection Connection => connection;

    public SessionState State { get; private set; } = SessionState.Idle;

    public DateTimeOffset? ConnectedAt { get; private set; }

    public GoogleRemoteLaunch Launch { get; } = launch;

    public string? DeviceUrl { get; private set; } = connection.GoogleRemote!.DeviceUrl;

    public GoogleRemoteProblem Problem { get; private set; }

    public bool CanBringToFront { get; private set; }

    public BrowserKind? Browser { get; set; } = BrowserKind.Edge;

    public bool IsFindingWindow { get; private set; }

    public bool IsWindowSearchContested { get; private set; }

    /// <summary>(B) What kept the page from opening.</summary>
    public WebPageFailure? PageFailure { get; private set; }

    /// <summary>(B) The host of the page the session did not open (UnsupportedPage).</summary>
    public string? RefusedHost { get; private set; }

    /// <summary>(B) Its web control cannot be used again.</summary>
    public bool NeedsNewSession { get; set; }

    public bool IsDisposed { get; private set; }

    public List<string> Calls { get; } = [];

    /// <summary>What CloseAsync returns (completed by default; a pending task models waiting for about:blank).</summary>
    public Task CloseResult { get; set; } = Task.CompletedTask;

    public void Connect()
    {
        Calls.Add(nameof(Connect));
        SetState(SessionState.Connecting);
    }

    public void Disconnect() => Calls.Add(nameof(Disconnect));

    public void Reconnect()
    {
        Calls.Add(nameof(Reconnect));
        SetState(SessionState.Connecting);
    }

    public void FocusSession() => Calls.Add(nameof(FocusSession));

    public void UpdateDisplay(SessionDisplay display) => Calls.Add(nameof(UpdateDisplay));

    public bool BringToFront()
    {
        Calls.Add(nameof(BringToFront));
        return CanBringToFront;
    }

    public Task CloseAsync(TimeSpan timeout)
    {
        Calls.Add(nameof(CloseAsync));
        return CloseResult;
    }

    public void Dispose()
    {
        Calls.Add(nameof(Dispose));
        IsDisposed = true;
    }

    /// <summary>(A) The browser started: Connected, still looking for its window.</summary>
    public void Opened(DateTimeOffset at)
    {
        ConnectedAt = at;
        IsFindingWindow = true;
        SetState(SessionState.Connected);
    }

    /// <summary>(A) The new browser window was found: it is tracked.</summary>
    public void WindowFound()
    {
        IsFindingWindow = false;
        CanBringToFront = true;
        Raise();
    }

    /// <summary>(A) No window (or several) within the search: not tracked.</summary>
    public void WindowNotFound()
    {
        IsFindingWindow = false;
        IsWindowSearchContested = false;
        Raise();
    }

    /// <summary>(A) Another search of the same browser overlapped: not tracked, and no reopening until it is over.</summary>
    public void SearchContested()
    {
        IsFindingWindow = false;
        CanBringToFront = false;
        IsWindowSearchContested = true;
        Raise();
    }

    /// <summary>(A) The tracked window was closed.</summary>
    public void WindowClosed()
    {
        IsFindingWindow = false;
        CanBringToFront = false;
        ConnectedAt = null;
        Problem = GoogleRemoteProblem.WindowClosed;
        SetState(SessionState.Disconnected);
    }

    /// <summary>(B) A Google sign-in page (LoggingOn) or a page of the web client (Connected).</summary>
    public void Enter(SessionState state, DateTimeOffset? connectedAt = null)
    {
        ConnectedAt = connectedAt ?? ConnectedAt;
        SetState(state);
    }

    public void Fail(GoogleRemoteProblem problem)
    {
        IsFindingWindow = false;
        CanBringToFront = false;
        ConnectedAt = null;
        Problem = problem;
        PageFailure = null;
        RefusedHost = null;
        SetState(SessionState.Error);
    }

    /// <summary>(B) The page could not be opened, for <paramref name="failure"/>.</summary>
    public void FailPage(WebPageFailure failure)
    {
        ConnectedAt = null;
        Problem = GoogleRemoteProblem.NavigationFailed;
        PageFailure = failure;
        RefusedHost = null;
        SetState(SessionState.Error);
    }

    /// <summary>(B) A page outside the allowed hosts was refused; <paramref name="host"/> is what the real session hands over (or null).</summary>
    public void RefusePage(string? host)
    {
        ConnectedAt = null;
        Problem = GoogleRemoteProblem.UnsupportedPage;
        PageFailure = null;
        RefusedHost = host;
        SetState(SessionState.Error);
    }

    /// <summary>(B) The user picked a device in the device list (or went back to it: null).</summary>
    public void ShowDevice(string? deviceUrl)
    {
        DeviceUrl = deviceUrl;
        Raise();
    }

    public void ReleaseFocus() => FocusReleased?.Invoke(this, EventArgs.Empty);

    /// <summary>(B) The page asked for <paramref name="deviceUrl"/> (a normalized link) in a new window, as the real session hands it over.</summary>
    public void RequestDevice(string deviceUrl) => DeviceRequested?.Invoke(this, new InAppDeviceRequestedEventArgs(deviceUrl));

    /// <summary>Whether the workspace follows <see cref="DeviceRequested"/>.</summary>
    public bool IsDeviceRequestFollowed => DeviceRequested is not null;

    private void SetState(SessionState state)
    {
        State = state;
        Raise();
    }

    private void Raise() => StateChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// The app's Google Remote factory as the workspace sees it (GR.md §9): <see cref="Create"/> is always in the app,
/// <see cref="CreateBrowserWindow"/> the emergency browser window. <see cref="Created"/> lists both, in order.
/// </summary>
internal sealed class FakeGoogleRemoteSessionFactory : IAppGoogleRemoteSessionFactory
{
    public List<FakeGoogleRemoteSession> Created { get; } = [];

    /// <summary>The sessions made by <see cref="CreateBrowserWindow"/>.</summary>
    public IEnumerable<FakeGoogleRemoteSession> BrowserWindows => Created.Where(session => session.Launch == GoogleRemoteLaunch.Browser);

    public IGoogleRemoteSession Create(ResolvedConnection connection) => Add(connection, GoogleRemoteLaunch.InApp);

    public IGoogleRemoteSession CreateBrowserWindow(ResolvedConnection connection) => Add(connection, GoogleRemoteLaunch.Browser);

    private FakeGoogleRemoteSession Add(ResolvedConnection connection, GoogleRemoteLaunch launch)
    {
        ArgumentNullException.ThrowIfNull(connection.GoogleRemote);
        var session = new FakeGoogleRemoteSession(connection, launch);
        Created.Add(session);
        return session;
    }
}

/// <summary>
/// The component check of a PC the test describes (this PC's values of 2026-12-19 by default: Edge and Chrome, the
/// WebView2 runtime; no Chrome Remote Desktop host; the default browser is Chrome). Thread-safe (the components modal
/// checks again in the background).
/// </summary>
internal sealed class FakeComponentProbe : IComponentProbe
{
    public const string EdgePath = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe";
    public const string ChromePath = @"C:\Program Files\Google\Chrome\Application\chrome.exe";

    private readonly Lock _gate = new();
    private readonly Dictionary<RemoteComponent, ComponentStatus> _statuses = new()
    {
        [RemoteComponent.Edge] = new(RemoteComponent.Edge, true, "159.0.4402.55"),
        [RemoteComponent.Chrome] = new(RemoteComponent.Chrome, true, "159.0.8154.108"),
        [RemoteComponent.WebView2Runtime] = new(RemoteComponent.WebView2Runtime, true, "159.0.4402.55"),
        [RemoteComponent.ChromeRemoteDesktopHost] = new(RemoteComponent.ChromeRemoteDesktopHost, false, null),
        [RemoteComponent.Tailscale] = new(RemoteComponent.Tailscale, false, null),
    };

    private readonly List<RemoteComponent> _probed = [];
    private BrowserKind? _default = BrowserKind.Chrome;
    private int _probeCalls;

    /// <summary>How many times a component was probed.</summary>
    public int ProbeCalls => Volatile.Read(ref _probeCalls);

    /// <summary>Every component that was probed, in order.</summary>
    public IReadOnlyList<RemoteComponent> Probed
    {
        get
        {
            lock (_gate)
            {
                return [.. _probed];
            }
        }
    }

    public void Set(RemoteComponent component, bool installed, string? version = null)
    {
        lock (_gate)
        {
            _statuses[component] = new ComponentStatus(component, installed, installed ? version : null);
        }
    }

    public void SetDefault(BrowserKind? browser)
    {
        lock (_gate)
        {
            _default = browser;
        }
    }

    public ComponentStatus Probe(RemoteComponent component)
    {
        Interlocked.Increment(ref _probeCalls);
        lock (_gate)
        {
            _probed.Add(component);
            return _statuses[component];
        }
    }

    public string? FindBrowser(BrowserKind browser)
    {
        lock (_gate)
        {
            return browser switch
            {
                BrowserKind.Edge => _statuses[RemoteComponent.Edge].IsInstalled ? EdgePath : null,
                _ => _statuses[RemoteComponent.Chrome].IsInstalled ? ChromePath : null,
            };
        }
    }

    public BrowserKind? DefaultBrowser()
    {
        lock (_gate)
        {
            return _default;
        }
    }
}

/// <summary>
/// The clipboard the test describes (GR-04): <see cref="Text"/> is what it holds (null: no text), <see cref="Written"/>
/// what the app put on it; <see cref="Reads"/> counts the reads. A read completes at once, unless <see cref="HoldReads"/>:
/// then it waits — like the app's, which reads only after the modal showed — until <see cref="CompleteReads"/>.
/// </summary>
internal sealed class FakeClipboardText : IClipboardText
{
    private readonly List<TaskCompletionSource<string?>> _held = [];

    public string? Text { get; set; }

    public int Reads { get; private set; }

    public List<string> Written { get; } = [];

    /// <summary>Writing fails (another app keeps the clipboard open).</summary>
    public bool WriteFails { get; set; }

    /// <summary>Reads wait for <see cref="CompleteReads"/>.</summary>
    public bool HoldReads { get; set; }

    /// <summary>Reads asked for and not completed yet.</summary>
    public int PendingReads => _held.Count;

    public Task<string?> TryGetTextAsync()
    {
        Reads++;
        if (!HoldReads)
        {
            return Task.FromResult(Text);
        }

        var read = new TaskCompletionSource<string?>();
        _held.Add(read);
        return read.Task;
    }

    /// <summary>The held reads complete now, with what the clipboard holds now (on the test's thread).</summary>
    public void CompleteReads()
    {
        var held = _held.ToList();
        _held.Clear();
        foreach (var read in held)
        {
            read.SetResult(Text);
        }
    }

    public bool TrySetText(string text)
    {
        if (WriteFails)
        {
            return false;
        }

        Written.Add(text);
        Text = text;
        return true;
    }
}

/// <summary>Where the keyboard focus is, set by the test (the app is in front and nothing has the focus by default).</summary>
internal sealed class FakeKeyboardFocusState : IKeyboardFocusState
{
    /// <summary>Every window of the app is the active one (true) or another app is in front (false).</summary>
    public bool IsMainWindowActive { get; set; } = true;

    /// <summary>LY-07: which session's window is active, when the windows differ (overrides <see cref="IsMainWindowActive"/>).</summary>
    public Func<Guid, bool>? WindowActive { get; set; }

    public Guid? FocusedSessionId { get; set; }

    public bool ShellHasFocus { get; set; }

    public bool IsWindowActive(Guid sessionId) => WindowActive?.Invoke(sessionId) ?? IsMainWindowActive;
}

/// <summary>Keeps every log entry (level, formatted message, exception) for assertions.</summary>
internal sealed class TestLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

    public IEnumerable<(LogLevel Level, string Message, Exception? Exception)> At(LogLevel level) =>
        Entries.Where(entry => entry.Level == level);

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Add((logLevel, formatter(state, exception), exception));
}

/// <summary>Records released views; <see cref="OnRelease"/> lets a test check the order against Dispose.</summary>
internal sealed class FakeSessionViewRegistry : ISessionViewRegistry
{
    public List<Guid> Released { get; } = [];

    public Action<Guid>? OnRelease { get; set; }

    /// <summary>What the views suggest for a detached window (LY-07); null = not on screen.</summary>
    public ScreenRect? DetachedBounds { get; set; }

    public List<Guid> BoundsRequested { get; } = [];

    public void Release(Guid sessionId)
    {
        Released.Add(sessionId);
        OnRelease?.Invoke(sessionId);
    }

    public ScreenRect? SuggestDetachedBounds(Guid sessionId)
    {
        BoundsRequested.Add(sessionId);
        return DetachedBounds;
    }
}

/// <summary>A stand-in for the UI thread's context that runs what is posted at once, on the posting thread.</summary>
internal sealed class ImmediateSynchronizationContext : SynchronizationContext
{
    public override void Post(SendOrPostCallback d, object? state) => d(state);
}

/// <summary>
/// A clock the test moves. Timers fire synchronously on the test thread inside <see cref="Advance"/>, each at its due
/// time (<see cref="Now"/> is that time while its callback runs), in due order. The monotonic clock
/// (<see cref="GetTimestamp"/>, in ticks) moves only with <see cref="Advance"/>: setting <see cref="Now"/> is a change of
/// the wall clock, not time passing.
/// </summary>
internal sealed class ManualTimeProvider : TimeProvider
{
    private readonly List<ManualTimer> _timers = [];

    /// <summary>The monotonic clock in ticks (<see cref="TimestampFrequency"/> = ticks per second).</summary>
    private long _timestamp;

    public DateTimeOffset Now { get; set; } = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _timestamp;

    /// <summary>The local time zone the clock reports (UTC unless a test says otherwise), so local times never depend on the PC.</summary>
    public TimeZoneInfo Zone { get; set; } = TimeZoneInfo.Utc;

    public override TimeZoneInfo LocalTimeZone => Zone;

    /// <summary>Timers that are waiting to fire.</summary>
    public int PendingTimers => _timers.Count(timer => timer.Due is not null);

    public override DateTimeOffset GetUtcNow() => Now;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        _timers.Add(timer);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>Moves the clock forward by <paramref name="by"/>, firing every timer that comes due on the way.</summary>
    public void Advance(TimeSpan by)
    {
        var end = Now + by;
        while (_timers.Where(timer => timer.Due is { } due && due <= end).OrderBy(timer => timer.Due).FirstOrDefault() is { } next)
        {
            MoveTo(next.Due!.Value);
            next.Fire();
        }

        MoveTo(end);
    }

    /// <summary>Time passes up to <paramref name="when"/>: the wall clock and (never backwards) the monotonic clock.</summary>
    private void MoveTo(DateTimeOffset when)
    {
        _timestamp += Math.Max(0, (when - Now).Ticks);
        Now = when;
    }

    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private TimeSpan _period = Timeout.InfiniteTimeSpan;

        public DateTimeOffset? Due { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            _period = period;
            Due = dueTime == Timeout.InfiniteTimeSpan ? null : owner.Now + dueTime;
            return true;
        }

        public void Fire()
        {
            Due = _period > TimeSpan.Zero ? owner.Now + _period : null;
            callback(state);
        }

        public void Dispose()
        {
            Due = null;
            owner._timers.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Answers file dialogs from a queue (one answer per dialog; no answer = cancelled) and records the requests.</summary>
internal sealed class FakeFileDialogService : IFileDialogService
{
    private readonly Queue<IReadOnlyList<string>> _answers = new();

    /// <summary>What was asked: the kind ("file", "files", "save", "folder"), the title, and the default name or start folder.</summary>
    public List<(string Kind, string Title, string? Extra)> Requests { get; } = [];

    /// <summary>The next dialog returns <paramref name="paths"/> (none: the user cancels it).</summary>
    public void Answer(params string[] paths) => _answers.Enqueue(paths);

    public string? PickFile(string title, IReadOnlyList<FileFilter> filters, string? initialDirectory = null)
    {
        Requests.Add(("file", title, initialDirectory));
        return Next().FirstOrDefault();
    }

    public IReadOnlyList<string> PickFiles(string title, IReadOnlyList<FileFilter> filters)
    {
        Requests.Add(("files", title, null));
        return Next();
    }

    public string? PickSaveFile(string title, string defaultFileName, IReadOnlyList<FileFilter> filters)
    {
        Requests.Add(("save", title, defaultFileName));
        return Next().FirstOrDefault();
    }

    public string? PickFolder(string title)
    {
        Requests.Add(("folder", title, null));
        return Next().FirstOrDefault();
    }

    private IReadOnlyList<string> Next() => _answers.Count > 0 ? _answers.Dequeue() : [];
}

/// <summary>Opens <see cref="FakeMremoteNgSession"/>s (or fails like the real importer) and records the files.</summary>
internal sealed class FakeMremoteNgImporter : IMremoteNgImporter
{
    private readonly Lock _gate = new();

    public FakeMremoteNgSession Session { get; set; } = new();

    /// <summary>Thrown by <see cref="Open"/> (FileNotFound, UnsupportedEncryption …).</summary>
    public Exception? OpenFailure { get; set; }

    /// <summary>When set, <see cref="Open"/> waits for it (a slow disk).</summary>
    public ManualResetEventSlim? OpenGate { get; set; }

    /// <summary>Set when <see cref="Open"/> started.</summary>
    public ManualResetEventSlim OpenStarted { get; } = new();

    public List<string> Opened { get; } = [];

    public IMremoteNgImportSession Open(string filePath)
    {
        lock (_gate)
        {
            Opened.Add(filePath);
        }

        OpenStarted.Set();
        OpenGate?.Wait(TimeSpan.FromSeconds(10));
        return OpenFailure is { } failure ? throw failure : Session;
    }
}

/// <summary>
/// A scripted mRemoteNG session: unlocked or not, the master password it accepts, the plan it builds, the progress it
/// reports, and optionally a gate <see cref="BuildPlan"/> waits on (until cancelled). Records disposal and late use.
/// </summary>
internal sealed class FakeMremoteNgSession : IMremoteNgImportSession
{
    private int _unlockAttempts;

    public MremoteNgHeader Header { get; set; } = new(2.6m, false, "AES", "GCM", 1000, false, null, "dummy-marker");

    public MremoteNgEncryption Encryption { get; set; } = MremoteNgEncryption.AesGcm;

    public bool IsUnlocked { get; set; } = true;

    /// <summary>The master password <see cref="TryUnlock"/> accepts (a dummy value).</summary>
    public string AcceptedPassword { get; set; } = "Dummy-Master-1";

    public int UnlockAttempts => _unlockAttempts;

    public ImportPlan Plan { get; set; } = new(ImportSource.MremoteNg, [], [], 0);

    public Exception? BuildFailure { get; set; }

    /// <summary>When set, <see cref="BuildPlan"/> waits for it (cancellation ends the wait with OperationCanceledException).</summary>
    public ManualResetEventSlim? BuildGate { get; set; }

    /// <summary>Set when <see cref="BuildPlan"/> started.</summary>
    public ManualResetEventSlim BuildStarted { get; } = new();

    public IReadOnlyList<ImportProgress> Progress { get; set; } = [];

    public InheritedSettings? Inherited { get; private set; }

    public bool IsDisposed { get; private set; }

    /// <summary>A member was called after Dispose (the modal must never do that).</summary>
    public bool UsedAfterDispose { get; private set; }

    public bool TryUnlock(string masterPassword)
    {
        Check();
        Interlocked.Increment(ref _unlockAttempts);
        if (!IsUnlocked && masterPassword.Length > 0 && masterPassword == AcceptedPassword)
        {
            IsUnlocked = true;
        }

        return IsUnlocked;
    }

    public ImportPlan BuildPlan(InheritedSettings inherited, IProgress<ImportProgress>? progress, CancellationToken cancellationToken)
    {
        Check();
        if (!IsUnlocked)
        {
            throw new InvalidOperationException("The session is locked.");
        }

        Inherited = inherited;
        BuildStarted.Set();
        foreach (var step in Progress)
        {
            progress?.Report(step);
        }

        BuildGate?.Wait(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        return BuildFailure is { } failure ? throw failure : Plan;
    }

    public void Dispose() => IsDisposed = true;

    private void Check()
    {
        if (IsDisposed)
        {
            UsedAfterDispose = true;
            throw new ObjectDisposedException(nameof(FakeMremoteNgSession));
        }
    }
}

/// <summary>Returns a set plan for imports and records exports (thread-safe: both run off the UI thread).</summary>
internal sealed class FakeRdpFileService : IRdpFileService
{
    private readonly Lock _gate = new();

    public ImportPlan Plan { get; set; } = new(ImportSource.RdpFile, [], [], 0);

    public List<IReadOnlyList<string>> Imports { get; } = [];

    public List<(ResolvedConnection Connection, string Path)> Exports { get; } = [];

    /// <summary>Thrown by the export after <see cref="FailAfter"/> files were written.</summary>
    public Exception? ExportFailure { get; set; }

    public int FailAfter { get; set; }

    public ImportPlan Import(IReadOnlyList<string> filePaths, InheritedSettings inherited)
    {
        lock (_gate)
        {
            Imports.Add([.. filePaths]);
            return Plan;
        }
    }

    public void Export(ResolvedConnection connection, string filePath)
    {
        lock (_gate)
        {
            if (ExportFailure is { } failure && Exports.Count >= FailAfter)
            {
                throw failure;
            }

            Exports.Add((connection, filePath));
        }
    }
}

/// <summary>A catalog service over an in-memory store, plus the fakes the view models need.</summary>
internal sealed class TestApp
{
    private SessionWorkspace? _sessions;

    public static readonly Guid Operations = new("0f6b1c2a-0000-4000-8000-000000000001");
    public static readonly Guid Development = new("0f6b1c2a-0000-4000-8000-000000000002");
    public static readonly Guid Lab = new("0f6b1c2a-0000-4000-8000-000000000003");
    public static readonly Guid Web01 = new("0f6b1c2a-0000-4000-8000-000000000011");
    public static readonly Guid Db01 = new("0f6b1c2a-0000-4000-8000-000000000012");
    public static readonly Guid Files01 = new("0f6b1c2a-0000-4000-8000-000000000013");
    public static readonly Guid Build01 = new("0f6b1c2a-0000-4000-8000-000000000021");
    public static readonly Guid TestVm = new("0f6b1c2a-0000-4000-8000-000000000031");
    public static readonly Guid JumpHost = new("0f6b1c2a-0000-4000-8000-000000000041");

    public TestApp(ConnectionDocument? document = null, Exception? loadFailure = null)
    {
        Store = new InMemoryConnectionStore(document) { LoadFailure = loadFailure };
        Catalog = new ConnectionCatalog(Store);
        CatalogService = new CatalogService(Catalog, Store, Dialogs, CatalogLog);
        CatalogService.Load();
        Settings = new AppSettingsService(SettingsStore, NullLogger<AppSettingsService>.Instance);
        Settings.Load();
    }

    public InMemoryConnectionStore Store { get; }

    public ConnectionCatalog Catalog { get; }

    public CatalogService CatalogService { get; }

    public InMemoryAppSettingsStore SettingsStore { get; } = new();

    public AppSettingsService Settings { get; }

    public FakeDialogService Dialogs { get; } = new();

    public FakeSessionWorkspace Workspace { get; } = new();

    public FakeCredentialProtector Protector { get; } = new();

    public FakeRdpSessionFactory Factory { get; } = new();

    /// <summary>Creates the Google Remote sessions (GR).</summary>
    public FakeGoogleRemoteSessionFactory GoogleFactory { get; } = new();

    /// <summary>The components and browsers of the PC (GR-06).</summary>
    public FakeComponentProbe Components { get; } = new();

    /// <summary>The clipboard (GR-04): empty unless the test puts text on it.</summary>
    public FakeClipboardText Clipboard { get; } = new();

    /// <summary>The in-app sign-in data of the settings (GR-07).</summary>
    public FakeInAppSignIn SignIn { get; } = new();

    /// <summary>
    /// This PC's Tailscale gateway (M8): not installed unless the test says otherwise — so the workspace's hints never
    /// touch a test that does not ask for them (its hosts are no Tailscale addresses either).
    /// </summary>
    public FakeTailscaleStatus Tailscale { get; } = new();

    /// <summary>Whether this PC accepts Remote Desktop connections (VP-04): Windows 11 Pro, on, port 3389 by default.</summary>
    public FakeRemoteDesktopHostProbe RdpHost { get; } = new();

    public FakeSessionViewRegistry Views { get; } = new();

    public FakeKeyboardFocusState Focus { get; } = new();

    public ManualTimeProvider Time { get; } = new();

    /// <summary>What the session workspace logged.</summary>
    public TestLogger<SessionWorkspace> WorkspaceLog { get; } = new();

    /// <summary>What the catalog service logged (loads, saves, restores).</summary>
    public TestLogger<CatalogService> CatalogLog { get; } = new();

    public FakeThemeService Theme { get; } = new();

    public FakeSystemLauncher Launcher { get; } = new();

    /// <summary>The file dialogs (answers queued by the test).</summary>
    public FakeFileDialogService Files { get; } = new();

    public FakeMremoteNgImporter MremoteNg { get; } = new();

    public FakeRdpFileService RdpFiles { get; } = new();

    /// <summary>What the import modals made by <see cref="CreateImport"/> logged.</summary>
    public TestLogger<ImportViewModel> ImportLog { get; } = new();

    /// <summary>What the shell view models made by <see cref="CreateShell"/> logged.</summary>
    public TestLogger<ShellViewModel> ShellLog { get; } = new();

    /// <summary>
    /// The UI thread's context of <see cref="Sessions"/> (set it before the first use). By default it runs what is posted
    /// at once, on the posting thread: the manual clock fires its timers on the test thread, so batch turns run there.
    /// </summary>
    public SynchronizationContext UiContext { get; set; } = new ImmediateSynchronizationContext();

    /// <summary>The real session workspace over the fakes (created on first use, with <see cref="UiContext"/>).</summary>
    public SessionWorkspace Sessions => _sessions ??= new SessionWorkspace(
        Factory, GoogleFactory, Settings, Dialogs, CatalogService, Views, Focus, Tailscale, Launcher, Clipboard, Time, WorkspaceLog, UiContext);

    /// <summary>
    /// A second session workspace over this app made through the public constructor (as the app's container makes it),
    /// with the app's UI thread context <paramref name="ui"/> (review fix A3: never the creating thread's context).
    /// </summary>
    public SessionWorkspace CreateWorkspace(UiThreadContext ui) =>
        new(Factory, GoogleFactory, Settings, Dialogs, CatalogService, Views, Focus, Tailscale, Launcher, Clipboard, Time, WorkspaceLog, ui);

    /// <summary>Quick connect over this app (the fake workspace records what it opens; it reads <see cref="Clipboard"/>).</summary>
    public QuickConnectViewModel CreateQuickConnect() => new(CatalogService, Workspace, Clipboard, Dialogs);

    /// <summary>What the components modals made by <see cref="CreateComponents"/> logged.</summary>
    public TestLogger<ComponentsViewModel> ComponentsLog { get; } = new();

    /// <summary>The components modal over this app.</summary>
    public ComponentsViewModel CreateComponents() => new(Components, Launcher, Dialogs, Clipboard, ComponentsLog);

    /// <summary>The 'Tailscale 기기' modal over this app (M8, VP-02): it checks <see cref="Tailscale"/> as it opens.</summary>
    public TailscaleDevicesViewModel CreateDevices() => new(Tailscale, Launcher, Dialogs, Clipboard, Time);

    /// <summary>The main window's view model over this app (sidebar, tab shortcuts, exit).</summary>
    public ShellViewModel CreateShell() => new(Dialogs, Sessions, CatalogService, Settings, Store, Files, ShellLog);

    /// <summary>The settings modal over this app (theme, profiles, import/export, backups, Google 원격, 외부 접속).</summary>
    public SettingsViewModel CreateSettings() =>
        new(Theme, Launcher, Dialogs, new AppInfo("0.1.0", @"C:\rv\data", @"C:\rv\data\logs", Infrastructure.AppDataLocation.Default), CatalogService, Store, Files, Workspace, SignIn, Tailscale, Components, RdpHost, Clipboard);

    /// <summary>
    /// The in-app sessions' environment over a folder that is never created (the runtime reported missing): what the app's
    /// factory needs for in-app sessions, without WebView2 (nothing here loads it).
    /// </summary>
    public static GoogleRemote.WebViewEnvironmentProvider WebViews(TimeProvider time) =>
        new(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RemoteView.Tests", "webview-" + Guid.NewGuid().ToString("N")), time, NullLogger.Instance, runtimeHidden: true);

    /// <summary>The connection list over this app (the fake workspace records what it opens).</summary>
    public ConnectionListViewModel CreateList() => new(CatalogService, Workspace, Dialogs, Settings, Files, RdpFiles);

    /// <summary>An import modal over this app (fake importers and file dialogs).</summary>
    public ImportViewModel CreateImport() => new(CatalogService, MremoteNg, RdpFiles, Files, ImportLog);

    /// <summary>A connection editor over this app.</summary>
    public ConnectionEditorViewModel CreateEditor() => new(CatalogService, Protector, Dialogs, Components, Clipboard);

    /// <summary>A folder editor over this app.</summary>
    public FolderEditorViewModel CreateFolderEditor() => new(CatalogService, Protector, Dialogs);

    /// <summary>A credential profile editor over this app.</summary>
    public CredentialProfileEditorViewModel CreateProfileEditor() => new(CatalogService, Protector);

    /// <summary>
    /// Lets the fake dialog service create the modals that open other modals (profile editor from the credentials
    /// section or the settings, folder editor and settings from the connection list).
    /// </summary>
    public void UseRealModals() => Dialogs.Factory = type =>
        type == typeof(CredentialProfileEditorViewModel) ? CreateProfileEditor()
        : type == typeof(FolderEditorViewModel) ? CreateFolderEditor()
        : type == typeof(ConnectionEditorViewModel) ? CreateEditor()
        : type == typeof(SettingsViewModel) ? CreateSettings()
        : type == typeof(ImportViewModel) ? CreateImport()
        : type == typeof(ConnectionListViewModel) ? CreateList()
        : type == typeof(ComponentsViewModel) ? CreateComponents()
        : type == typeof(TailscaleDevicesViewModel) ? CreateDevices()
        : null;

    /// <summary>A quick connection to the smoke-test host (never a real computer).</summary>
    public ResolvedConnection Quick(string host = "rv-smoke.invalid", int port = 3389) =>
        InheritanceResolver.ResolveForQuickConnect(Catalog.Defaults, host, port);

    /// <summary>A made-up Google Remote device link (never opened: the sessions are fakes).</summary>
    public static string DeviceLink(string id = "rv-test-device-0001abcd") => GoogleRemoteLink.AccessUrl + "/session/" + id;

    /// <summary>A Google Remote quick connection (GR-05) to a made-up device (null: the device list), as quick connect makes it.</summary>
    public ResolvedConnection GoogleQuick(string? deviceId = "rv-test-device-0001abcd") =>
        InheritanceResolver.ResolveGoogleRemoteQuickConnect(
            Catalog.Defaults,
            "Google 원격 · " + (deviceId is null ? "목록" : deviceId[^8..]),
            new GoogleRemoteSettings { DeviceUrl = deviceId is null ? null : DeviceLink(deviceId), Launch = GoogleRemoteLaunch.InApp });

    /// <summary>
    /// Saves a Google Remote connection (GR-01) to a made-up device. <paramref name="launch"/> is the way it is stored with —
    /// <see cref="GoogleRemoteLaunch.Browser"/> for one an older build saved as a browser window; the app never reads it.
    /// </summary>
    public ConnectionNode AddGoogle(string name, string? deviceId = "rv-test-device-0002efgh", GoogleRemoteLaunch launch = GoogleRemoteLaunch.InApp, Guid? parentId = null) =>
        Catalog.AddConnection(new ConnectionNode
        {
            Id = Guid.NewGuid(),
            ParentId = parentId,
            Name = name,
            Host = string.Empty,
            Protocol = ConnectionProtocol.GoogleRemote,
            GoogleRemote = new GoogleRemoteSettings { DeviceUrl = deviceId is null ? null : DeviceLink(deviceId), Launch = launch },
        });

    /// <summary>
    /// Opens <paramref name="connection"/> — in the app, like every Google Remote connection — and moves its tab into the
    /// emergency browser window ('브라우저로 열기', the only way to a browser window session since GR.md §9). Returns the
    /// tab's browser window session (the in-app one was closed).
    /// </summary>
    public SessionViewModel OpenBrowserWindow(ResolvedConnection connection)
    {
        Sessions.Open(connection);
        var inApp = Sessions.Sessions[^1];
        Assert.False(inApp.IsExternal);
        Sessions.OpenInBrowser(inApp);
        var browser = Sessions.Sessions[^1];
        Assert.True(browser.IsExternal);
        Assert.DoesNotContain(inApp, Sessions.Sessions);
        return browser;
    }

    /// <summary>The fake behind an open session.</summary>
    public FakeRdpSession Rdp(SessionViewModel session) => Factory.Created.Single(created => created.Id == session.Id);

    /// <summary>The fake behind an open Google Remote session.</summary>
    public FakeGoogleRemoteSession Google(SessionViewModel session) => GoogleFactory.Created.Single(created => created.Id == session.Id);

    /// <summary>
    /// 운영(web-01 [direct, stored password], db-01:3390, file-01) · 개발(display override: fixed 1600×900; build-01,
    /// 실험실(test-vm)) · jump-host.
    /// </summary>
    public static ConnectionDocument SampleDocument(FakeCredentialProtector protector) => new()
    {
        Nodes =
        [
            new FolderNode { Id = Operations, Name = "운영", Order = 0 },
            new ConnectionNode
            {
                Id = Web01,
                ParentId = Operations,
                Name = "web-01",
                Host = "web-01.contoso.test",
                Description = "주 웹 서버",
                Order = 0,
                Settings = new SettingsOverrides
                {
                    Credentials = new CredentialsSettings
                    {
                        Mode = CredentialMode.Direct,
                        UserName = "admin",
                        Domain = "CONTOSO",
                        Password = protector.Protect(DummySecrets.Password),
                    },
                },
            },
            new ConnectionNode { Id = Db01, ParentId = Operations, Name = "db-01", Host = "10.0.0.12", Port = 3390, Order = 1 },
            new ConnectionNode { Id = Files01, ParentId = Operations, Name = "file-01", Host = "files.contoso.test", Order = 2 },
            new FolderNode
            {
                Id = Development,
                Name = "개발",
                Order = 1,
                Settings = new SettingsOverrides
                {
                    Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1600, Height = 900 },
                },
            },
            new ConnectionNode { Id = Build01, ParentId = Development, Name = "build-01", Host = "build-01.contoso.test", Order = 0 },
            new FolderNode { Id = Lab, ParentId = Development, Name = "실험실", Order = 1 },
            new ConnectionNode { Id = TestVm, ParentId = Lab, Name = "test-vm", Host = "rv-smoke.invalid", Order = 0 },
            new ConnectionNode { Id = JumpHost, Name = "jump-host", Host = "jump.contoso.test", Order = 2 },
        ],
    };

    public static TestApp WithSample()
    {
        var protector = new FakeCredentialProtector();
        var app = new TestApp(SampleDocument(protector));
        return app;
    }
}
