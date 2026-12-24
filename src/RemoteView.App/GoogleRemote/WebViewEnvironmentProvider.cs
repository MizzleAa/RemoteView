using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using RemoteView.App.Services;
using RemoteView.Core.Abstractions;
using RemoteView.Infrastructure;

namespace RemoteView.App.GoogleRemote;

/// <summary>
/// The one WebView2 environment of the app (GR.md §5.7): every in-app session shares one user data folder
/// (<see cref="AppPaths.WebViewDataDirectory"/>, so a Google sign-in is shared) and one browser process. The environment is
/// made on first use, on the UI thread, without extra browser arguments. Also owns the window every in-app browser starts
/// in (<see cref="StartWindow"/>, review fix M1·M2) and that folder's deletion ("로그인 정보 지우기", <see cref="IInAppSignIn"/>):
/// only while no in-app session is open, only a folder that carries the app's marker (review fix m5 — the app writes it
/// only into a folder it has just made, or an empty one), and — when the browser still holds the folder — at the next
/// start. A new environment is never made while the folder is being deleted (review fix m4).
/// <para>
/// Light: this class is made at startup (dependency injection) and never loads Microsoft.Web.WebView2.*: every WebView2
/// call is in <see cref="WebViewRuntime"/>, which only in-app sessions reach, and the environment is kept as a plain
/// <see cref="Task{TResult}"/> of object. Singleton; UI thread except the file work it starts itself.
/// </para>
/// </summary>
internal sealed class WebViewEnvironmentProvider : IInAppSignIn
{
    /// <summary>Next to the user data folder ("WebView2.delete-pending"): delete the folder at the next start.</summary>
    public const string PendingDeleteSuffix = ".delete-pending";

    /// <summary>
    /// Inside the user data folder: the app made this folder (review fix m5). Only such a folder is ever deleted. The app
    /// writes it only into a folder it has just made, or an empty one (re-review m5): never into a folder that already
    /// holds something — not even WebView2's own <see cref="BrowserFolderName"/> alone, which is what every WebView2 user
    /// data folder looks like (another app's too, where <c>REMOTEVIEW_DATA_DIR</c> or a portable data folder may point).
    /// </summary>
    public const string OwnerMarkerName = "remoteview.owner";

    /// <summary>The folder WebView2 keeps its browser profile in, inside the user data folder.</summary>
    public const string BrowserFolderName = "EBWebView";

    /// <summary>
    /// How long clearing waits for the browser process to let go of the folder (it exits a moment after the last in-app
    /// page closed).
    /// </summary>
    public static readonly TimeSpan BrowserExitWait = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The environment variables that change where or how WebView2 runs (user data folder, browser arguments, browser
    /// folder, channel, debugging). The app never sets them; when one is set, only its name is logged (review fix m5).
    /// </summary>
    internal static readonly string[] OverrideVariables =
    [
        "WEBVIEW2_USER_DATA_FOLDER", "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS", "WEBVIEW2_BROWSER_EXECUTABLE_FOLDER",
        "WEBVIEW2_RELEASE_CHANNEL_PREFERENCE", "WEBVIEW2_RELEASE_CHANNELS", "WEBVIEW2_CHANNEL_SEARCH_KIND",
        "WEBVIEW2_PIPE_FOR_SCRIPT_DEBUGGER", "WEBVIEW2_WAIT_FOR_SCRIPT_DEBUGGER",
    ];

    private readonly string _dataDirectory;
    private readonly bool _runtimeHidden;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly IReadOnlyCollection<string> _protectedFolders;

    /// <summary>
    /// Tests: makes the environment over a folder and follows its browser process instead of
    /// <see cref="WebViewRuntime.CreateEnvironmentAsync"/> (null in the app: nothing about WebView2 is touched until an
    /// in-app session asks).
    /// </summary>
    private readonly Func<string, Action, Task<object>>? _createEnvironment;

    /// <summary>The environment (a CoreWebView2Environment) once asked for; null again after its browser process exited.</summary>
    private Task<object>? _environment;

    /// <summary>Completes when the browser process of <see cref="_environment"/> exited (null: none runs).</summary>
    private TaskCompletionSource? _browserRunning;

    /// <summary>The deletion left from the last run, started at startup.</summary>
    private Task _pendingClear = Task.CompletedTask;

    /// <summary>The clearing the user asked for, while it runs (a new environment waits for it, review fix m4).</summary>
    private Task<InAppSignInClearResult>? _clearing;

    private WebViewStartWindow? _startWindow;

    /// <summary>In-app web controls that exist now (made and not disposed).</summary>
    private int _controls;

    public WebViewEnvironmentProvider(AppPaths paths, TimeProvider time, ILogger<WebViewEnvironmentProvider> logger)
        : this((paths ?? throw new ArgumentNullException(nameof(paths))).WebViewDataDirectory, time, logger, TestSwitches.MissingComponents?.Contains(RemoteComponent.WebView2Runtime) == true)
    {
    }

    /// <param name="dataDirectory">The user data folder of the in-app sessions.</param>
    /// <param name="time">The clock of the wait for the browser process.</param>
    /// <param name="logger">The log.</param>
    /// <param name="runtimeHidden">
    /// UI tests (Debug, REMOTEVIEW_TEST_COMPONENTS=missing:WebView2Runtime): the runtime is reported missing.
    /// </param>
    /// <param name="protectedFolders">Folders that are never deleted, nor any folder holding one (null: the user's and the system's, <see cref="ProtectedFolders"/>).</param>
    /// <param name="createEnvironment">Tests: stands in for WebView2 when an environment is made (null: the real one).</param>
    internal WebViewEnvironmentProvider(
        string dataDirectory,
        TimeProvider time,
        ILogger logger,
        bool runtimeHidden,
        IReadOnlyCollection<string>? protectedFolders = null,
        Func<string, Action, Task<object>>? createEnvironment = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _dataDirectory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDirectory));
        _time = time;
        _logger = logger;
        _runtimeHidden = runtimeHidden;
        _protectedFolders = protectedFolders ?? ProtectedFolders();
        _createEnvironment = createEnvironment;
    }

    /// <summary>What a deletion of the user data folder may do (<see cref="Inspect"/>).</summary>
    internal enum FolderVerdict
    {
        /// <summary>Not there: nothing to delete.</summary>
        Missing,

        /// <summary>The app's folder (its marker is in it): it may be deleted.</summary>
        Ours,

        /// <summary>An empty folder without the app's marker: deleting it loses nothing, and the app marks it when its browser starts there.</summary>
        Empty,

        /// <summary>A junction or a link (it points somewhere else): never deleted, never marked.</summary>
        Link,

        /// <summary>
        /// Not the app's folder — wrong place or name, a protected folder, or anything in it without the app's marker (also
        /// WebView2's own <see cref="BrowserFolderName"/> alone, re-review m5): never deleted, never marked.
        /// </summary>
        NotOurs,
    }

    /// <summary>The user data folder of the in-app sessions.</summary>
    public string DataDirectory => _dataDirectory;

    /// <summary>The marker that asks for the folder's deletion at the next start.</summary>
    public string PendingDeleteMarker => _dataDirectory + PendingDeleteSuffix;

    /// <summary>The marker inside the folder that says the app made it.</summary>
    public string OwnerMarker => Path.Combine(_dataDirectory, OwnerMarkerName);

    /// <summary>
    /// Chromium's lock file: it exists exactly while a browser process uses the folder (the process holds it open and it is
    /// deleted when that handle closes, also when the process ends abnormally).
    /// </summary>
    public string LockFile => Path.Combine(_dataDirectory, BrowserFolderName, "lockfile");

    /// <summary>In-app web controls that exist now.</summary>
    public int OpenControls => _controls;

    /// <summary>
    /// The installed WebView2 runtime's version (<c>GetAvailableBrowserVersionString</c>), or null when there is none or it
    /// cannot be read. Never throws.
    /// </summary>
    public string? RuntimeVersion()
    {
        if (_runtimeHidden)
        {
            return null;
        }

        try
        {
            return WebViewRuntime.AvailableVersion();
        }
        catch (Exception ex)
        {
            // WebView2RuntimeNotFoundException, or a loader problem: either way the app cannot open pages inside.
            _logger.LogInformation("No usable WebView2 runtime ({Error})", ex.GetType().Name);
            return null;
        }
    }

    /// <summary>The window every in-app browser starts in (made on first use, UI thread).</summary>
    public WebViewStartWindow StartWindow() => _startWindow ??= new WebViewStartWindow(_logger);

    /// <summary>
    /// The shared environment, made on first use (UI thread: it delivers its events there). A deletion left from the last
    /// run, or one the user asked for that still runs, is finished first. A failed creation is not kept: the next in-app
    /// session tries again.
    /// </summary>
    public async Task<CoreWebView2Environment> GetAsync() => (CoreWebView2Environment)await GetEnvironmentAsync();

    /// <summary><see cref="GetAsync"/> without the WebView2 type (tests).</summary>
    internal async Task<object> GetEnvironmentAsync()
    {
        if (_clearing is { IsCompleted: false } clearing)
        {
            // Review fix m4: never an environment over a folder that is being deleted.
            await clearing;
        }

        var environment = _environment ??= CreateAsync();
        try
        {
            return await environment;
        }
        catch
        {
            if (ReferenceEquals(_environment, environment))
            {
                _environment = null;
            }

            throw;
        }
    }

    /// <summary>An in-app web control was made (it holds the user data folder until it is disposed).</summary>
    public void ControlCreated() => _controls++;

    /// <summary>An in-app web control was disposed.</summary>
    public void ControlDisposed() => _controls = Math.Max(0, _controls - 1);

    /// <summary>At startup: a deletion asked for in the last run (the folder was in use then) runs in the background.</summary>
    public void StartPendingClear()
    {
        if (File.Exists(PendingDeleteMarker))
        {
            _pendingClear = Task.Run(() =>
            {
                var result = DeleteFolder();
                _logger.LogInformation("In-app sign-in data left from the last run: {Result}", result);
            });
        }
    }

    /// <inheritdoc />
    public Task<InAppSignInClearResult> ClearAsync()
    {
        if (_controls > 0)
        {
            _logger.LogInformation("In-app sign-in data not cleared: {Count} in-app sessions are open", _controls);
            return Task.FromResult(InAppSignInClearResult.SessionsOpen);
        }

        if (_clearing is { IsCompleted: false } running)
        {
            return running;
        }

        return _clearing = ClearCoreAsync();
    }

    /// <summary>
    /// Deletes the user data folder — only the app's own (<see cref="Inspect"/>, review fix m5) — or, while a browser
    /// process holds it, leaves the marker for the next start. Any thread (files only). Never throws for file errors.
    /// Nothing is deleted while the lock file is there. Everything but the app's marker goes first and the marker last,
    /// with the folder (re-review m5): a deletion that fails on the way (a file another program holds open) deletes what
    /// it can, keeps the marker and leaves the pending mark, so the next start (or the next in-app session) still knows
    /// the folder is the app's and deletes what is left.
    /// </summary>
    internal InAppSignInClearResult DeleteFolder()
    {
        try
        {
            switch (Inspect(_dataDirectory, AppPaths.WebViewFolderName, _protectedFolders))
            {
                case FolderVerdict.Missing:
                    File.Delete(PendingDeleteMarker);
                    return InAppSignInClearResult.Cleared;
                case FolderVerdict.Link:
                    _logger.LogWarning("The in-app browser's data folder is a link or junction; it is not deleted");
                    File.Delete(PendingDeleteMarker);
                    return InAppSignInClearResult.NotDeleted;
                case FolderVerdict.NotOurs:
                    _logger.LogWarning("The in-app browser's data folder was not made by the app (no marker); it is not deleted");
                    File.Delete(PendingDeleteMarker);
                    return InAppSignInClearResult.NotDeleted;
            }

            if (File.Exists(LockFile))
            {
                _logger.LogInformation("The in-app browser still uses its data folder; it is deleted at the next start");
                MarkPending();
                return InAppSignInClearResult.AtNextStart;
            }

            if (DeleteAllButTheMarker() is { } failure)
            {
                return DeleteLater(failure);
            }

            Directory.Delete(_dataDirectory, recursive: true);
            File.Delete(PendingDeleteMarker);
            return InAppSignInClearResult.Cleared;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return DeleteLater(ex);
        }
    }

    /// <summary>
    /// Review fix m5: whether <paramref name="folder"/> may be deleted. Only a folder named <paramref name="expectedName"/>
    /// that is not a drive's root and neither is nor holds a protected folder (the user profile, the system's and the
    /// user's known folders); not a junction or link; and with the app's marker in it. Without the marker only an empty
    /// folder is harmless to delete (re-review m5: no exception for a folder that holds nothing but WebView2's own profile
    /// folder — every WebView2 user data folder looks like that, another app's too). Reads the folder only.
    /// </summary>
    internal static FolderVerdict Inspect(string folder, string expectedName, IReadOnlyCollection<string> protectedFolders)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentNullException.ThrowIfNull(protectedFolders);
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        if (!IsDeletablePlace(full, expectedName, protectedFolders))
        {
            return Directory.Exists(full) || File.Exists(full) ? FolderVerdict.NotOurs : FolderVerdict.Missing;
        }

        var info = new DirectoryInfo(full);
        if (!info.Exists)
        {
            return File.Exists(full) ? FolderVerdict.NotOurs : FolderVerdict.Missing;
        }

        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LinkTarget is not null)
        {
            return FolderVerdict.Link;
        }

        if (File.Exists(Path.Combine(full, OwnerMarkerName)))
        {
            return FolderVerdict.Ours;
        }

        // Re-review m5: without the marker anything in it is someone else's — WebView2's own EBWebView alone too (in-app
        // sessions were never released before the marker: only development builds left such a folder of the app's).
        return info.EnumerateFileSystemInfos().Any() ? FolderVerdict.NotOurs : FolderVerdict.Empty;
    }

    /// <summary>The place and name rule of <see cref="Inspect"/> (no file system access).</summary>
    internal static bool IsDeletablePlace(string fullPath, string expectedName, IReadOnlyCollection<string> protectedFolders)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fullPath);
        ArgumentNullException.ThrowIfNull(protectedFolders);
        if (!Path.IsPathFullyQualified(fullPath))
        {
            return false;
        }

        var path = Path.TrimEndingDirectorySeparator(fullPath);
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root) || string.Equals(Path.TrimEndingDirectorySeparator(root), path, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Path.GetFileName(path), expectedName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var inside = path + Path.DirectorySeparatorChar;
        foreach (var protectedFolder in protectedFolders)
        {
            if (string.IsNullOrWhiteSpace(protectedFolder))
            {
                continue;
            }

            var other = Path.TrimEndingDirectorySeparator(protectedFolder);
            if (string.Equals(other, path, StringComparison.OrdinalIgnoreCase)
                || other.StartsWith(inside, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>The names of the <see cref="OverrideVariables"/> that are set (never their values: they may hold paths or arguments).</summary>
    internal static IReadOnlyList<string> OverriddenVariables(Func<string, string?> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        return [.. OverrideVariables.Where(name => !string.IsNullOrWhiteSpace(read(name)))];
    }

    /// <summary>The user profile and the known folders of the user and the system (a deletion never touches them).</summary>
    private static string[] ProtectedFolders() =>
    [
        .. new[]
        {
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.Desktop, Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.Windows, Environment.SpecialFolder.System, Environment.SpecialFolder.SystemX86,
            Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.Programs, Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.Startup,
            Environment.SpecialFolder.Templates, Environment.SpecialFolder.Fonts, Environment.SpecialFolder.InternetCache,
            Environment.SpecialFolder.Cookies, Environment.SpecialFolder.History, Environment.SpecialFolder.CommonDocuments,
        }
            .Select(Environment.GetFolderPath)
            .Where(path => !string.IsNullOrWhiteSpace(path)),
    ];

    private async Task<InAppSignInClearResult> ClearCoreAsync()
    {
        await _pendingClear;
        if (_browserRunning is { Task.IsCompleted: false } running)
        {
            // The browser process lets go of the folder a moment after its last page closed.
            await Task.WhenAny(running.Task, Task.Delay(BrowserExitWait, _time));
        }

        if (_controls > 0)
        {
            // An in-app session opened meanwhile: it keeps the sign-in.
            return InAppSignInClearResult.SessionsOpen;
        }

        var result = await Task.Run(DeleteFolder);
        if (result == InAppSignInClearResult.Cleared)
        {
            // The next in-app session makes a new environment over a new, empty folder (one that waited for this
            // deletion makes it right after, GetAsync).
            _environment = null;
        }

        if (_controls > 0)
        {
            _logger.LogInformation("An in-app session started while the sign-in data was deleted; it waited for the deletion");
        }

        _logger.LogInformation("In-app sign-in data cleared: {Result}", result);
        return result;
    }

    /// <summary>
    /// Deletes everything in the folder but the app's marker, going on past failures (a file another program holds open):
    /// what can go now goes. Returns the first failure, or null when only the marker is left.
    /// </summary>
    private Exception? DeleteAllButTheMarker()
    {
        Exception? failure = null;
        foreach (var entry in new DirectoryInfo(_dataDirectory).EnumerateFileSystemInfos().ToList())
        {
            if (string.Equals(entry.Name, OwnerMarkerName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                if (entry is DirectoryInfo directory)
                {
                    // A junction or link in here is removed itself, never followed.
                    directory.Delete(recursive: true);
                }
                else
                {
                    entry.Delete();
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failure ??= ex;
            }
        }

        return failure;
    }

    /// <summary>A deletion that could not finish now: the rest goes at the next start (the marker kept the folder the app's).</summary>
    private InAppSignInClearResult DeleteLater(Exception failure)
    {
        _logger.LogWarning("The in-app browser's data folder could not be deleted now ({Error}); the rest is deleted at the next start", failure.GetType().Name);
        MarkPending();
        return InAppSignInClearResult.AtNextStart;
    }

    private void MarkPending()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PendingDeleteMarker)!);
            File.WriteAllBytes(PendingDeleteMarker, []);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("The deletion of the in-app browser's data could not be scheduled ({Error})", ex.GetType().Name);
        }
    }

    /// <summary>
    /// The app's folder from now on (review fix m5): the marker that lets "로그인 정보 지우기" delete it. Only for a folder
    /// the app has just made, or an empty one (re-review m5, <see cref="CreateAsync"/>).
    /// </summary>
    private void MarkOwned()
    {
        try
        {
            if (!File.Exists(OwnerMarker))
            {
                File.WriteAllText(OwnerMarker, "RemoteView in-app browser data (WebView2 user data folder). RemoteView deletes it on request.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("The in-app browser's data folder could not be marked as the app's ({Error})", ex.GetType().Name);
        }
    }

    private async Task<object> CreateAsync()
    {
        await _pendingClear;
        if (_clearing is { IsCompleted: false } clearing)
        {
            await clearing;
        }

        if (File.Exists(PendingDeleteMarker))
        {
            // Asked for earlier and not done yet (the folder was in use): no browser process runs now.
            var result = await Task.Run(DeleteFolder);
            _logger.LogInformation("In-app sign-in data left from before: {Result}", result);
        }

        if (OverriddenVariables(Environment.GetEnvironmentVariable) is { Count: > 0 } overridden)
        {
            // Names only: the values may hold paths or browser arguments.
            _logger.LogWarning("WebView2 is set up by environment variables here (they take precedence over the app): {Variables}", string.Join(", ", overridden));
        }

        // Re-review m5: the app marks only a folder it has just made, or an empty one. A folder that already holds
        // something without the marker (another app's WebView2 profile, where REMOTEVIEW_DATA_DIR or a portable data
        // folder may point; or one a development build made) — or a link — is used as it is: the in-app sessions work,
        // but it never becomes the app's, so clearing the sign-in never deletes it (NotDeleted, the settings say so).
        var verdict = Inspect(_dataDirectory, AppPaths.WebViewFolderName, _protectedFolders);
        if (verdict == FolderVerdict.Missing)
        {
            Directory.CreateDirectory(_dataDirectory);
            verdict = Inspect(_dataDirectory, AppPaths.WebViewFolderName, _protectedFolders);
        }

        if (verdict == FolderVerdict.Empty)
        {
            MarkOwned();
        }
        else if (verdict != FolderVerdict.Ours)
        {
            _logger.LogWarning("The in-app browser's data folder is not the app's own ({Verdict}): the in-app sessions use it as it is, and clearing the sign-in never deletes it", verdict);
        }

        var running = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var create = _createEnvironment ?? WebViewRuntime.CreateEnvironmentAsync;
        var environment = await create(_dataDirectory, () => OnBrowserExited(running));
        _browserRunning = running;
        _logger.LogInformation("WebView2 environment ready (runtime {Version})", WebViewRuntime.BrowserVersion(environment));
        return environment;
    }

    /// <summary>The browser process ended (every page closed, or it failed): the next in-app session makes a new environment.</summary>
    private void OnBrowserExited(TaskCompletionSource running)
    {
        running.TrySetResult();
        if (ReferenceEquals(_browserRunning, running))
        {
            _browserRunning = null;
            _environment = null;
        }

        _logger.LogInformation("The in-app browser process exited");
    }
}

/// <summary>
/// Every WebView2 call of <see cref="WebViewEnvironmentProvider"/>. Kept apart and never inlined, so the provider — made at
/// startup — loads Microsoft.Web.WebView2.* only when an in-app session first asks for the runtime or the environment.
/// </summary>
internal static class WebViewRuntime
{
    /// <summary><c>CoreWebView2Environment.GetAvailableBrowserVersionString()</c> (throws when there is no runtime).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string? AvailableVersion() => CoreWebView2Environment.GetAvailableBrowserVersionString();

    /// <summary>The environment over <paramref name="userDataFolder"/>, no extra browser arguments; <paramref name="browserExited"/> follows its browser process.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task<object> CreateEnvironmentAsync(string userDataFolder, Action browserExited)
    {
        var environment = await CoreWebView2Environment.CreateAsync(browserExecutableFolder: null, userDataFolder: userDataFolder, options: null);
        environment.BrowserProcessExited += (_, _) => browserExited();
        return environment;
    }

    /// <summary>The runtime version of an environment made by <see cref="CreateEnvironmentAsync"/> ("(unknown)" for anything else).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string BrowserVersion(object environment) =>
        environment is CoreWebView2Environment webView2 ? webView2.BrowserVersionString : "(unknown)";
}
