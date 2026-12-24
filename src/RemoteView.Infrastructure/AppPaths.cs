namespace RemoteView.Infrastructure;

/// <summary>Where the data folder came from.</summary>
public enum AppDataLocation
{
    /// <summary><c>%APPDATA%\RemoteView</c>, logs in <c>%LOCALAPPDATA%\RemoteView\logs</c>.</summary>
    Default,

    /// <summary>A <c>portable</c> file next to the executable: <c>&lt;exe&gt;\data</c>.</summary>
    Portable,

    /// <summary>The <c>REMOTEVIEW_DATA_DIR</c> environment variable (tests and app verification use this).</summary>
    EnvironmentOverride,
}

/// <summary>
/// Data and log locations. Data folder priority: <c>REMOTEVIEW_DATA_DIR</c> → portable (<c>&lt;exe&gt;\data</c>)
/// → <c>%APPDATA%\RemoteView</c>. Logs go to <c>%LOCALAPPDATA%\RemoteView\logs</c>, or <c>&lt;data&gt;\logs</c>
/// when the data folder was overridden (environment variable or portable). The WebView2 user data folder follows the
/// same rule (<c>%LOCALAPPDATA%\RemoteView\WebView2</c> or <c>&lt;data&gt;\WebView2</c>).
/// </summary>
public sealed class AppPaths
{
    public const string DataDirectoryVariable = "REMOTEVIEW_DATA_DIR";
    public const string PortableMarkerFileName = "portable";
    public const string AppFolderName = "RemoteView";
    public const string WebViewFolderName = "WebView2";

    /// <param name="dataDirectory">Settings and connections.</param>
    /// <param name="logDirectory">Log files.</param>
    /// <param name="location">Where the data folder came from.</param>
    /// <param name="webViewDataDirectory">
    /// The WebView2 user data folder; by default <see cref="WebViewFolderName"/> next to the log folder (that is where
    /// <see cref="Resolve"/> puts it in every location).
    /// </param>
    public AppPaths(string dataDirectory, string logDirectory, AppDataLocation location, string? webViewDataDirectory = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(logDirectory);
        DataDirectory = Path.GetFullPath(dataDirectory);
        LogDirectory = Path.GetFullPath(logDirectory);
        Location = location;
        WebViewDataDirectory = string.IsNullOrWhiteSpace(webViewDataDirectory)
            ? Path.Combine(Path.GetDirectoryName(LogDirectory) ?? DataDirectory, WebViewFolderName)
            : Path.GetFullPath(webViewDataDirectory);
    }

    public AppDataLocation Location { get; }

    public string DataDirectory { get; }

    public string LogDirectory { get; }

    /// <summary>
    /// The WebView2 user data folder of in-app Google Remote sessions (GR-03, docs/plans/GR.md §5.4): Google sign-in
    /// cookies and the like, protected by Chromium with DPAPI and never read by the app. Default
    /// <c>%LOCALAPPDATA%\RemoteView\WebView2</c> (machine-local, not roaming), <c>&lt;data&gt;\WebView2</c> when the data
    /// folder was overridden or portable. Not created by <see cref="EnsureDirectories"/>: the first in-app session creates it.
    /// </summary>
    public string WebViewDataDirectory { get; }

    public string ConnectionsFile => Path.Combine(DataDirectory, "connections.json");

    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    public string LayoutFile => Path.Combine(DataDirectory, "layout.json");

    /// <summary>Backups of <see cref="ConnectionsFile"/> (written by JsonConnectionStore).</summary>
    public string BackupDirectory => Path.Combine(DataDirectory, "backups");

    /// <summary>Resolves the paths of the running app (environment variable, executable folder, special folders).</summary>
    public static AppPaths FromEnvironment() =>
        Resolve(Environment.GetEnvironmentVariable, AppContext.BaseDirectory, Environment.GetFolderPath);

    /// <summary>
    /// Resolves the paths from injected sources (testable). A relative <c>REMOTEVIEW_DATA_DIR</c> is resolved against
    /// <paramref name="executableDirectory"/>; environment variables inside it (<c>%TEMP%</c>) are expanded.
    /// </summary>
    public static AppPaths Resolve(
        Func<string, string?> getEnvironmentVariable,
        string executableDirectory,
        Func<Environment.SpecialFolder, string> getFolderPath)
    {
        ArgumentNullException.ThrowIfNull(getEnvironmentVariable);
        ArgumentException.ThrowIfNullOrWhiteSpace(executableDirectory);
        ArgumentNullException.ThrowIfNull(getFolderPath);

        var overridden = getEnvironmentVariable(DataDirectoryVariable);
        if (!string.IsNullOrWhiteSpace(overridden))
        {
            var data = Path.GetFullPath(Environment.ExpandEnvironmentVariables(overridden.Trim()), Path.GetFullPath(executableDirectory));
            return new AppPaths(data, Path.Combine(data, "logs"), AppDataLocation.EnvironmentOverride, Path.Combine(data, WebViewFolderName));
        }

        if (File.Exists(Path.Combine(executableDirectory, PortableMarkerFileName)))
        {
            var data = Path.Combine(executableDirectory, "data");
            return new AppPaths(data, Path.Combine(data, "logs"), AppDataLocation.Portable, Path.Combine(data, WebViewFolderName));
        }

        var roaming = getFolderPath(Environment.SpecialFolder.ApplicationData);
        var local = getFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new AppPaths(
            Path.Combine(roaming, AppFolderName),
            Path.Combine(local, AppFolderName, "logs"),
            AppDataLocation.Default,
            Path.Combine(local, AppFolderName, WebViewFolderName));
    }

    /// <summary>Creates the data and log folders if they do not exist (not <see cref="WebViewDataDirectory"/>).</summary>
    public void EnsureDirectories()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogDirectory);
    }
}
