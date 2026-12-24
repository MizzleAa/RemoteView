using Microsoft.Win32;
using RemoteView.Core.Abstractions;
using RemoteView.Infrastructure.Tailscale;

namespace RemoteView.Infrastructure.Components;

/// <summary>
/// Finds Edge, Chrome, the WebView2 runtime, the Chrome Remote Desktop host (GR-06, docs/plans/GR.md §5.4) and Tailscale
/// (VP-01, docs/plans/VPN.md D3 and §5.3). Reads only the registry (64-bit view) and file versions through internal
/// seams; no network, no installer, no process. Thread-safe and never throws for a missing or unreadable key or file
/// (that is "not installed").
/// </summary>
public sealed class ComponentProbe : IComponentProbe
{
    /// <summary>The WebView2 Evergreen runtime's client key (per machine, 64-bit Windows).</summary>
    internal const string WebView2MachineKey = @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";

    /// <summary>The WebView2 runtime's client key when it is installed per user.</summary>
    internal const string WebView2UserKey = @"Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";

    /// <summary>The version value of the WebView2 client keys.</summary>
    internal const string WebView2VersionValue = "pv";

    /// <summary>Registered program paths (HKCU, then HKLM); the key's default value is the executable.</summary>
    internal const string AppPathsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\";

    /// <summary>The Chrome Remote Desktop host service. Its configuration (host.json, account data) is never read.</summary>
    internal const string CrdHostServiceKey = @"SYSTEM\CurrentControlSet\Services\chromoting";

    internal const string ServiceImagePathValue = "ImagePath";

    internal const string EdgeExecutable = "msedge.exe";
    internal const string ChromeExecutable = "chrome.exe";

    private readonly IRegistryReader _registry;
    private readonly IFileProbe _files;
    private readonly IUrlAssociation _association;

    /// <summary>Probes this PC.</summary>
    public ComponentProbe()
        : this(new WindowsRegistryReader(), new WindowsFileProbe(), new ShellUrlAssociation())
    {
    }

    internal ComponentProbe(IRegistryReader registry, IFileProbe files, IUrlAssociation association)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(association);
        _registry = registry;
        _files = files;
        _association = association;
    }

    public ComponentStatus Probe(RemoteComponent component) => component switch
    {
        RemoteComponent.Edge => ProbeBrowser(component, BrowserKind.Edge),
        RemoteComponent.Chrome => ProbeBrowser(component, BrowserKind.Chrome),
        RemoteComponent.WebView2Runtime => ProbeWebView2(),
        RemoteComponent.ChromeRemoteDesktopHost => ProbeCrdHost(),
        RemoteComponent.Tailscale => ProbeTailscale(),
        _ => throw new ArgumentOutOfRangeException(nameof(component), component, "Unknown component."),
    };

    /// <summary>
    /// App Paths of the current user, then of the machine (the default value, quotes removed, used when it is a full path
    /// to the expected executable that exists), then the known install folders.
    /// </summary>
    public string? FindBrowser(BrowserKind browser)
    {
        var executable = ExecutableName(browser);
        foreach (var hive in (ReadOnlySpan<RegistryHive>)[RegistryHive.CurrentUser, RegistryHive.LocalMachine])
        {
            var registered = Unquote(_registry.GetString(hive, AppPathsKey + executable, valueName: null));
            if (registered is not null && IsExecutable(registered, executable))
            {
                return registered;
            }
        }

        foreach (var candidate in KnownLocations(browser))
        {
            if (IsExecutable(candidate, executable))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// The executable that opens https links (AssocQueryString, so the user's choice is honored the way Windows applies
    /// it; the UserChoice registry values are not interpreted here): Edge for msedge.exe, Chrome for chrome.exe.
    /// </summary>
    public BrowserKind? DefaultBrowser()
    {
        var name = Path.GetFileName(Unquote(_association.GetExecutable("https")));
        if (string.Equals(name, EdgeExecutable, StringComparison.OrdinalIgnoreCase))
        {
            return BrowserKind.Edge;
        }

        return string.Equals(name, ChromeExecutable, StringComparison.OrdinalIgnoreCase) ? BrowserKind.Chrome : null;
    }

    /// <summary>
    /// The executable of a service command line (<c>ImagePath</c>): the quoted part, or up to <c>.exe</c>, or up to the
    /// first space. Null when there is none.
    /// </summary>
    internal static string? ExecutableFromCommandLine(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return null;
        }

        var text = commandLine.Trim();
        if (text[0] == '"')
        {
            var close = text.IndexOf('"', 1);
            return close > 1 ? text[1..close].Trim() : null;
        }

        var exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0)
        {
            return text[..(exe + 4)];
        }

        var space = text.IndexOf(' ', StringComparison.Ordinal);
        return space > 0 ? text[..space] : text;
    }

    /// <summary>Microsoft's rule: a missing, empty or all-zero ("0.0.0.0") <c>pv</c> means not installed.</summary>
    internal static bool IsInstalledVersion(string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return false;
        }

        return !Version.TryParse(version.Trim(), out var parsed)
            || parsed.Major != 0 || parsed.Minor != 0 || parsed.Build > 0 || parsed.Revision > 0;
    }

    private static string ExecutableName(BrowserKind browser) => browser switch
    {
        BrowserKind.Edge => EdgeExecutable,
        BrowserKind.Chrome => ChromeExecutable,
        _ => throw new ArgumentOutOfRangeException(nameof(browser), browser, "Unknown browser."),
    };

    /// <summary>Trims and removes one pair of surrounding double quotes. Null when nothing is left.</summary>
    private static string? Unquote(string? value)
    {
        var text = value?.Trim();
        if (text is { Length: >= 2 } && text[0] == '"' && text[^1] == '"')
        {
            text = text[1..^1].Trim();
        }

        return string.IsNullOrEmpty(text) ? null : text;
    }

    private ComponentStatus ProbeBrowser(RemoteComponent component, BrowserKind browser)
    {
        var path = FindBrowser(browser);
        return path is null
            ? new ComponentStatus(component, false, null)
            : new ComponentStatus(component, true, _files.GetFileVersion(path));
    }

    /// <summary>The machine-wide <c>pv</c>, then the per-user one.</summary>
    private ComponentStatus ProbeWebView2()
    {
        foreach (var (hive, key) in (ReadOnlySpan<(RegistryHive, string)>)[(RegistryHive.LocalMachine, WebView2MachineKey), (RegistryHive.CurrentUser, WebView2UserKey)])
        {
            var version = _registry.GetString(hive, key, WebView2VersionValue);
            if (IsInstalledVersion(version))
            {
                return new ComponentStatus(RemoteComponent.WebView2Runtime, true, version!.Trim());
            }
        }

        return new ComponentStatus(RemoteComponent.WebView2Runtime, false, null);
    }

    /// <summary>Installed when the service key exists; the version is the file version of its executable, when readable.</summary>
    private ComponentStatus ProbeCrdHost()
    {
        if (!_registry.KeyExists(RegistryHive.LocalMachine, CrdHostServiceKey))
        {
            return new ComponentStatus(RemoteComponent.ChromeRemoteDesktopHost, false, null);
        }

        var executable = ExecutableFromCommandLine(_registry.GetString(RegistryHive.LocalMachine, CrdHostServiceKey, ServiceImagePathValue));
        var version = executable is not null && Path.IsPathFullyQualified(executable) && _files.FileExists(executable)
            ? _files.GetFileVersion(executable)
            : null;
        return new ComponentStatus(RemoteComponent.ChromeRemoteDesktopHost, true, version);
    }

    /// <summary>Installed when the Tailscale service is registered; the version of its executable (<see cref="TailscaleInstallation"/>).</summary>
    private ComponentStatus ProbeTailscale()
    {
        var installation = TailscaleInstallation.Locate(_registry, _files);
        return installation is null
            ? new ComponentStatus(RemoteComponent.Tailscale, false, null)
            : new ComponentStatus(RemoteComponent.Tailscale, true, installation.Version);
    }

    private IEnumerable<string> KnownLocations(BrowserKind browser)
    {
        var relative = browser == BrowserKind.Edge
            ? Path.Combine("Microsoft", "Edge", "Application", EdgeExecutable)
            : Path.Combine("Google", "Chrome", "Application", ChromeExecutable);
        Environment.SpecialFolder[] folders = browser == BrowserKind.Edge
            ? [Environment.SpecialFolder.ProgramFilesX86]
            : [Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.LocalApplicationData];
        foreach (var folder in folders)
        {
            var root = _files.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(root))
            {
                yield return Path.Combine(root, relative);
            }
        }
    }

    /// <summary>A full path whose file name is <paramref name="executable"/> and that exists.</summary>
    private bool IsExecutable(string path, string executable) =>
        Path.IsPathFullyQualified(path)
        && string.Equals(Path.GetFileName(path), executable, StringComparison.OrdinalIgnoreCase)
        && _files.FileExists(path);
}

/// <summary>Registry reads in the 64-bit view (test seam). Read-only; never throws: unreadable is the same as missing.</summary>
internal interface IRegistryReader
{
    /// <summary>
    /// A string value as stored (<paramref name="valueName"/> null = the key's default value), or null when missing or not
    /// a string. REG_EXPAND_SZ is not expanded (review fix n3): an environment variable in a value is the caller's to
    /// refuse — a path that still holds one is not a full path, and Tailscale's service path is dropped for it.
    /// </summary>
    string? GetString(RegistryHive hive, string subKey, string? valueName);

    /// <summary>A DWORD value, or null when missing or not a DWORD.</summary>
    int? GetInt32(RegistryHive hive, string subKey, string valueName);

    bool KeyExists(RegistryHive hive, string subKey);
}

/// <summary>Files and known folders (test seam). Never throws.</summary>
internal interface IFileProbe
{
    bool FileExists(string path);

    /// <summary>"major.minor.build.private" of the file, or null when it has none or cannot be read.</summary>
    string? GetFileVersion(string path);

    /// <summary>A known folder, or "" when it does not exist on this PC.</summary>
    string GetFolderPath(Environment.SpecialFolder folder);
}

/// <summary>The program registered for a URL scheme (test seam). A missing or unreadable association is null, not an exception.</summary>
internal interface IUrlAssociation
{
    /// <summary>The full path of the executable that opens <paramref name="scheme"/> links, or null.</summary>
    string? GetExecutable(string scheme);
}
