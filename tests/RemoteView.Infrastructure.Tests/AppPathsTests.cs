namespace RemoteView.Infrastructure.Tests;

/// <summary>Uses injected environment and folders only; the real %APPDATA% / %LOCALAPPDATA% are never read or written.</summary>
public sealed class AppPathsTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly string _exeDir;
    private readonly string _roaming;
    private readonly string _local;

    public AppPathsTests()
    {
        _exeDir = _temp.Combine("app");
        _roaming = _temp.Combine("roaming");
        _local = _temp.Combine("local");
        Directory.CreateDirectory(_exeDir);
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Resolve_NothingSet_UsesAppDataAndLocalAppDataLogs()
    {
        var paths = Resolve(environment: null);

        Assert.Equal(AppDataLocation.Default, paths.Location);
        Assert.Equal(Path.Combine(_roaming, "RemoteView"), paths.DataDirectory);
        Assert.Equal(Path.Combine(_local, "RemoteView", "logs"), paths.LogDirectory);
    }

    [Fact]
    public void Resolve_PortableMarker_UsesDataFolderNextToExecutable()
    {
        File.WriteAllText(Path.Combine(_exeDir, AppPaths.PortableMarkerFileName), string.Empty);

        var paths = Resolve(environment: null);

        Assert.Equal(AppDataLocation.Portable, paths.Location);
        Assert.Equal(Path.Combine(_exeDir, "data"), paths.DataDirectory);
        Assert.Equal(Path.Combine(_exeDir, "data", "logs"), paths.LogDirectory);
    }

    [Fact]
    public void Resolve_EnvironmentVariable_WinsOverPortableMarker()
    {
        File.WriteAllText(Path.Combine(_exeDir, AppPaths.PortableMarkerFileName), string.Empty);
        var custom = _temp.Combine("custom-data");

        var paths = Resolve(environment: custom);

        Assert.Equal(AppDataLocation.EnvironmentOverride, paths.Location);
        Assert.Equal(custom, paths.DataDirectory);
        Assert.Equal(Path.Combine(custom, "logs"), paths.LogDirectory);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Resolve_BlankEnvironmentVariable_IsIgnored(string value)
    {
        Assert.Equal(AppDataLocation.Default, Resolve(environment: value).Location);
    }

    [Fact]
    public void Resolve_RelativeEnvironmentVariable_IsRelativeToExecutableFolder()
    {
        var paths = Resolve(environment: "relative-data");

        Assert.Equal(Path.Combine(_exeDir, "relative-data"), paths.DataDirectory);
    }

    [Fact]
    public void Resolve_MarkerFileWithOtherName_IsIgnored()
    {
        File.WriteAllText(Path.Combine(_exeDir, "portable.txt"), string.Empty);

        Assert.Equal(AppDataLocation.Default, Resolve(environment: null).Location);
    }

    [Fact]
    public void FilePaths_AreInsideDataDirectory()
    {
        var paths = new AppPaths(_temp.Combine("d"), _temp.Combine("l"), AppDataLocation.EnvironmentOverride);

        Assert.Equal(Path.Combine(paths.DataDirectory, "connections.json"), paths.ConnectionsFile);
        Assert.Equal(Path.Combine(paths.DataDirectory, "settings.json"), paths.SettingsFile);
        Assert.Equal(Path.Combine(paths.DataDirectory, "layout.json"), paths.LayoutFile);
        Assert.Equal(Path.Combine(paths.DataDirectory, "backups"), paths.BackupDirectory);
    }

    [Fact]
    public void EnsureDirectories_CreatesDataAndLogFolders()
    {
        var paths = new AppPaths(_temp.Combine("d"), _temp.Combine("l"), AppDataLocation.EnvironmentOverride);

        paths.EnsureDirectories();

        Assert.True(Directory.Exists(paths.DataDirectory));
        Assert.True(Directory.Exists(paths.LogDirectory));
    }

    [Fact]
    public void WebViewDataDirectory_Default_IsInLocalAppData()
    {
        // GR §5.4: machine-local like the logs (sign-in cookies must not roam), never in the roaming data folder.
        var paths = Resolve(environment: null);

        Assert.Equal(Path.Combine(_local, "RemoteView", "WebView2"), paths.WebViewDataDirectory);
        Assert.False(paths.WebViewDataDirectory.StartsWith(_roaming, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void WebViewDataDirectory_Portable_IsInTheDataFolder()
    {
        File.WriteAllText(Path.Combine(_exeDir, AppPaths.PortableMarkerFileName), string.Empty);

        var paths = Resolve(environment: null);

        Assert.Equal(Path.Combine(_exeDir, "data", "WebView2"), paths.WebViewDataDirectory);
    }

    [Fact]
    public void WebViewDataDirectory_EnvironmentOverride_IsInTheDataFolder()
    {
        var custom = _temp.Combine("custom-data");

        var paths = Resolve(environment: custom);

        Assert.Equal(Path.Combine(custom, "WebView2"), paths.WebViewDataDirectory);
    }

    [Fact]
    public void WebViewDataDirectory_Constructor_ExplicitOrNextToTheLogs()
    {
        var explicitPaths = new AppPaths(_temp.Combine("d"), _temp.Combine("d", "logs"), AppDataLocation.EnvironmentOverride, _temp.Combine("w"));
        var derived = new AppPaths(_temp.Combine("d"), _temp.Combine("d", "logs"), AppDataLocation.EnvironmentOverride);

        Assert.Equal(_temp.Combine("w"), explicitPaths.WebViewDataDirectory);
        Assert.Equal(_temp.Combine("d", "WebView2"), derived.WebViewDataDirectory);
        Assert.True(Path.IsPathFullyQualified(derived.WebViewDataDirectory));
    }

    [Fact]
    public void EnsureDirectories_DoesNotCreateTheWebViewFolder()
    {
        // The first in-app session creates it (GR §5.4); RDP-only users never get it.
        var paths = new AppPaths(_temp.Combine("d"), _temp.Combine("d", "logs"), AppDataLocation.EnvironmentOverride);

        paths.EnsureDirectories();

        Assert.False(Directory.Exists(paths.WebViewDataDirectory));
    }

    private AppPaths Resolve(string? environment) =>
        AppPaths.Resolve(
            name => name == AppPaths.DataDirectoryVariable ? environment : null,
            _exeDir,
            folder => folder switch
            {
                Environment.SpecialFolder.ApplicationData => _roaming,
                Environment.SpecialFolder.LocalApplicationData => _local,
                _ => throw new InvalidOperationException($"Unexpected folder {folder}."),
            });
}
