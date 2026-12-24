using Microsoft.Win32;
using RemoteView.Infrastructure.Components;

namespace RemoteView.Infrastructure.Tailscale;

/// <summary>
/// Where Tailscale is installed on this PC (docs/plans/VPN.md §5.3, D2). Only full paths in places that only an
/// administrator can write are used: the folder of the service's registered executable, or <c>%ProgramFiles%\Tailscale</c>.
/// <c>PATH</c> is never searched. Immutable.
/// </summary>
/// <param name="Folder">The installation folder, or null when neither place is known.</param>
/// <param name="Version">The file version of the service executable (otherwise of the command-line program), or null.</param>
/// <param name="CliPath">The full path of <c>tailscale.exe</c> when it exists there, otherwise null.</param>
/// <param name="AppPath">The full path of <c>tailscale-ipn.exe</c> (the app) when it exists there, otherwise null.</param>
internal sealed record TailscaleInstallation(string? Folder, string? Version, string? CliPath, string? AppPath)
{
    /// <summary>The service key; when it exists, Tailscale is installed (64-bit view).</summary>
    internal const string ServiceKey = @"SYSTEM\CurrentControlSet\Services\" + LocalTailscale.ServiceName;

    /// <summary>The folder name under <c>%ProgramFiles%</c> when the service does not say where it is.</summary>
    internal const string ProgramFilesFolderName = "Tailscale";

    /// <summary>The Tailscale app can be started ([Tailscale 열기]).</summary>
    public bool HasApp => AppPath is not null;

    /// <summary>
    /// Null when the service key does not exist (not installed). Otherwise the folder is the one of the service's
    /// <c>ImagePath</c> when that is a full local path (<c>X:\…</c>) to <c>tailscaled.exe</c> without an environment
    /// variable (review fix n3), else <c>%ProgramFiles%\Tailscale</c>; the files in it are used only when they exist.
    /// <paramref name="readVersion"/> false (review fix n4 — [Tailscale 열기]) finds the paths only: no file version is
    /// read and <see cref="Version"/> is null. Never throws.
    /// </summary>
    public static TailscaleInstallation? Locate(IRegistryReader registry, IFileProbe files, bool readVersion = true)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(files);
        if (!registry.KeyExists(RegistryHive.LocalMachine, ServiceKey))
        {
            return null;
        }

        var folder = FolderOfService(registry.GetString(RegistryHive.LocalMachine, ServiceKey, ComponentProbe.ServiceImagePathValue))
            ?? ProgramFilesFolder(files);
        if (folder is null)
        {
            return new TailscaleInstallation(null, null, null, null);
        }

        var cli = Existing(files, folder, LocalTailscale.CliExecutable);
        var app = Existing(files, folder, LocalTailscale.AppExecutable);
        return new TailscaleInstallation(folder, readVersion ? VersionIn(files, folder, cli) : null, cli, app);
    }

    /// <summary>The file version of the service executable, else of the command-line program (when it exists), else null.</summary>
    private static string? VersionIn(IFileProbe files, string folder, string? cli)
    {
        var daemon = Existing(files, folder, LocalTailscale.DaemonExecutable);
        return (daemon is null ? null : files.GetFileVersion(daemon)) ?? (cli is null ? null : files.GetFileVersion(cli));
    }

    /// <summary>
    /// The folder of a service command line whose executable is a full local path to <c>tailscaled.exe</c>. The command
    /// line is read as stored (never expanded with this process's environment, which the user controls): one with an
    /// environment variable (<c>%</c>) is not believed, and <c>%ProgramFiles%\Tailscale</c> is used instead (review fix n3).
    /// </summary>
    private static string? FolderOfService(string? imagePath)
    {
        if (imagePath is null || imagePath.Contains('%', StringComparison.Ordinal))
        {
            return null;
        }

        var executable = ComponentProbe.ExecutableFromCommandLine(imagePath);
        if (executable is null
            || !IsLocalFullPath(executable)
            || !string.Equals(Path.GetFileName(executable), LocalTailscale.DaemonExecutable, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return Path.GetDirectoryName(executable);
    }

    private static string? ProgramFilesFolder(IFileProbe files)
    {
        var root = files.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        return IsLocalFullPath(root) ? Path.Combine(root, ProgramFilesFolderName) : null;
    }

    /// <summary>A drive path such as <c>C:\…</c>: not relative, not a share (<c>\\server\…</c>), not a device path (<c>\\?\…</c>).</summary>
    private static bool IsLocalFullPath(string? path) =>
        path is { Length: >= 3 }
        && char.IsAsciiLetter(path[0])
        && path[1] == ':'
        && path[2] == '\\'
        && Path.IsPathFullyQualified(path);

    private static string? Existing(IFileProbe files, string folder, string fileName)
    {
        var path = Path.Combine(folder, fileName);
        return files.FileExists(path) ? path : null;
    }
}
