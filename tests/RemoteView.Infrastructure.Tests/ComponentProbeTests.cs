using Microsoft.Win32;
using RemoteView.Core.Abstractions;
using RemoteView.Infrastructure.Components;

namespace RemoteView.Infrastructure.Tests;

/// <summary>
/// GR-06 / docs/plans/GR.md §5.4 and VP-01 / docs/plans/VPN.md §5.3: component detection rules with a fake registry,
/// fake files and a fake https association. The real registry, file system and shell are never touched here.
/// </summary>
public sealed class ComponentProbeTests
{
    private const string ProgramFiles = FakeFiles.ProgramFiles;
    private const string ProgramFilesX86 = FakeFiles.ProgramFilesX86;
    private const string LocalAppData = FakeFiles.LocalAppData;
    private const string EdgePath = ProgramFilesX86 + @"\Microsoft\Edge\Application\msedge.exe";
    private const string ChromePath = ProgramFiles + @"\Google\Chrome\Application\chrome.exe";
    private const string CrdHostPath = ProgramFilesX86 + @"\Google\Chrome Remote Desktop\CurrentVersion\remoting_host.exe";

    private readonly FakeRegistry _registry = new();
    private readonly FakeFiles _files = new();
    private readonly FakeAssociation _association = new();
    private readonly ComponentProbe _probe;

    public ComponentProbeTests() => _probe = new ComponentProbe(_registry, _files, _association);

    // ---- WebView2 runtime -------------------------------------------------------------------------------------------

    [Fact]
    public void WebView2_ReadsPvFromMachineThenUser()
    {
        _registry.Set(RegistryHive.LocalMachine, ComponentProbe.WebView2MachineKey, "pv", "159.0.4402.55");
        _registry.Set(RegistryHive.CurrentUser, ComponentProbe.WebView2UserKey, "pv", "158.0.1.1");

        Assert.Equal(new ComponentStatus(RemoteComponent.WebView2Runtime, true, "159.0.4402.55"), _probe.Probe(RemoteComponent.WebView2Runtime));

        _registry.Remove(RegistryHive.LocalMachine, ComponentProbe.WebView2MachineKey, "pv");

        Assert.Equal(new ComponentStatus(RemoteComponent.WebView2Runtime, true, "158.0.1.1"), _probe.Probe(RemoteComponent.WebView2Runtime));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0.0.0.0")]
    [InlineData(" 0.0.0.0 ")]
    [InlineData("0.0")]
    public void WebView2_EmptyOrZeroVersion_IsMissing(string? version)
    {
        if (version is not null)
        {
            _registry.Set(RegistryHive.LocalMachine, ComponentProbe.WebView2MachineKey, "pv", version);
            _registry.Set(RegistryHive.CurrentUser, ComponentProbe.WebView2UserKey, "pv", version);
        }

        Assert.Equal(new ComponentStatus(RemoteComponent.WebView2Runtime, false, null), _probe.Probe(RemoteComponent.WebView2Runtime));
    }

    [Fact]
    public void WebView2_ZeroMachineVersion_FallsBackToTheUserInstall()
    {
        _registry.Set(RegistryHive.LocalMachine, ComponentProbe.WebView2MachineKey, "pv", "0.0.0.0");
        _registry.Set(RegistryHive.CurrentUser, ComponentProbe.WebView2UserKey, "pv", " 159.0.4402.55 ");

        Assert.Equal(new ComponentStatus(RemoteComponent.WebView2Runtime, true, "159.0.4402.55"), _probe.Probe(RemoteComponent.WebView2Runtime));
    }

    [Fact]
    public void WebView2_ReadsTheDocumentedKeys()
    {
        _probe.Probe(RemoteComponent.WebView2Runtime);

        Assert.Equal(
            [
                (RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}", "pv"),
                (RegistryHive.CurrentUser, @"Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}", "pv"),
            ],
            _registry.Reads);
    }

    // ---- Browsers ---------------------------------------------------------------------------------------------------

    [Fact]
    public void Browser_AppPathsThenKnownFolders()
    {
        var userChrome = LocalAppData + @"\Google\Chrome\Application\chrome.exe";
        var machineChrome = @"D:\Apps\Chrome\chrome.exe";
        _files.Add(userChrome, "159.0.8154.108");
        _files.Add(machineChrome, "158.0.1.2");
        _files.Add(ChromePath, "157.0.0.1");

        // 1) HKCU App Paths wins.
        _registry.Set(RegistryHive.CurrentUser, ComponentProbe.AppPathsKey + "chrome.exe", null, userChrome);
        _registry.Set(RegistryHive.LocalMachine, ComponentProbe.AppPathsKey + "chrome.exe", null, machineChrome);
        Assert.Equal(userChrome, _probe.FindBrowser(BrowserKind.Chrome));
        Assert.Equal(new ComponentStatus(RemoteComponent.Chrome, true, "159.0.8154.108"), _probe.Probe(RemoteComponent.Chrome));

        // 2) Then HKLM App Paths (quotes removed).
        _registry.Set(RegistryHive.CurrentUser, ComponentProbe.AppPathsKey + "chrome.exe", null, "\"" + @"C:\Missing\chrome.exe" + "\"");
        _registry.Set(RegistryHive.LocalMachine, ComponentProbe.AppPathsKey + "chrome.exe", null, " \"" + machineChrome + "\" ");
        Assert.Equal(machineChrome, _probe.FindBrowser(BrowserKind.Chrome));

        // 3) Then the known folders, in order.
        _registry.Remove(RegistryHive.LocalMachine, ComponentProbe.AppPathsKey + "chrome.exe", null);
        Assert.Equal(ChromePath, _probe.FindBrowser(BrowserKind.Chrome));
        _files.Remove(ChromePath);
        Assert.Equal(userChrome, _probe.FindBrowser(BrowserKind.Chrome));
    }

    [Theory]
    [InlineData(@"C:\Tools\notchrome.exe")]
    [InlineData(@"chrome.exe")]
    [InlineData(@"..\chrome.exe")]
    [InlineData(@"C:\Tools\chrome.exe --flag")]
    [InlineData("")]
    public void Browser_AppPathThatIsNoFullPathToTheBrowser_IsIgnored(string registered)
    {
        _files.Add(registered, "1.0.0.0");
        _registry.Set(RegistryHive.CurrentUser, ComponentProbe.AppPathsKey + "chrome.exe", null, registered);

        Assert.Null(_probe.FindBrowser(BrowserKind.Chrome));
        Assert.Equal(new ComponentStatus(RemoteComponent.Chrome, false, null), _probe.Probe(RemoteComponent.Chrome));
    }

    [Fact]
    public void Browser_EdgeKnownFolder_IsProgramFilesX86()
    {
        _files.Add(EdgePath, "159.0.4402.55");
        _files.Add(ProgramFiles + @"\Microsoft\Edge\Application\msedge.exe", "1.0.0.0");

        Assert.Equal(EdgePath, _probe.FindBrowser(BrowserKind.Edge));
        Assert.Equal(new ComponentStatus(RemoteComponent.Edge, true, "159.0.4402.55"), _probe.Probe(RemoteComponent.Edge));
        Assert.Null(_probe.FindBrowser(BrowserKind.Chrome));
    }

    [Fact]
    public void Browser_ChromeKnownFolders_InOrder()
    {
        var x86 = ProgramFilesX86 + @"\Google\Chrome\Application\chrome.exe";
        var local = LocalAppData + @"\Google\Chrome\Application\chrome.exe";
        _files.Add(local, "3.0.0.0");
        Assert.Equal(local, _probe.FindBrowser(BrowserKind.Chrome));

        _files.Add(x86, "2.0.0.0");
        Assert.Equal(x86, _probe.FindBrowser(BrowserKind.Chrome));

        _files.Add(ChromePath, "1.0.0.0");
        Assert.Equal(ChromePath, _probe.FindBrowser(BrowserKind.Chrome));
    }

    [Fact]
    public void Browser_UnknownFolder_IsSkipped()
    {
        _files.Folders[Environment.SpecialFolder.ProgramFilesX86] = string.Empty;
        _files.Add(@"Microsoft\Edge\Application\msedge.exe", "1.0.0.0");

        Assert.Null(_probe.FindBrowser(BrowserKind.Edge));
    }

    [Fact]
    public void Browser_WithoutAFileVersion_IsInstalledWithoutVersion()
    {
        _files.Add(EdgePath, version: null);

        Assert.Equal(new ComponentStatus(RemoteComponent.Edge, true, null), _probe.Probe(RemoteComponent.Edge));
    }

    [Fact]
    public void Browser_NothingInstalled_IsNull()
    {
        Assert.Null(_probe.FindBrowser(BrowserKind.Edge));
        Assert.Null(_probe.FindBrowser(BrowserKind.Chrome));
        Assert.Equal(new ComponentStatus(RemoteComponent.Edge, false, null), _probe.Probe(RemoteComponent.Edge));
        Assert.Equal(new ComponentStatus(RemoteComponent.Chrome, false, null), _probe.Probe(RemoteComponent.Chrome));
    }

    // ---- Chrome Remote Desktop host ---------------------------------------------------------------------------------

    [Fact]
    public void CrdHost_ServiceKey()
    {
        Assert.Equal(new ComponentStatus(RemoteComponent.ChromeRemoteDesktopHost, false, null), _probe.Probe(RemoteComponent.ChromeRemoteDesktopHost));

        _registry.AddKey(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\chromoting");
        Assert.Equal(new ComponentStatus(RemoteComponent.ChromeRemoteDesktopHost, true, null), _probe.Probe(RemoteComponent.ChromeRemoteDesktopHost));

        _registry.Set(RegistryHive.LocalMachine, ComponentProbe.CrdHostServiceKey, "ImagePath", "\"" + CrdHostPath + "\" --type=daemon");
        _files.Add(CrdHostPath, "131.0.6778.13");
        Assert.Equal(new ComponentStatus(RemoteComponent.ChromeRemoteDesktopHost, true, "131.0.6778.13"), _probe.Probe(RemoteComponent.ChromeRemoteDesktopHost));

        // The host configuration (host.json, account data) is never read: only the service key and its executable.
        Assert.All(_registry.Reads, read => Assert.DoesNotContain("host.json", read.SubKey, StringComparison.OrdinalIgnoreCase));
        Assert.Equal([CrdHostPath], _files.VersionReads);
    }

    [Fact]
    public void CrdHost_ExecutableMissing_IsInstalledWithoutVersion()
    {
        _registry.Set(RegistryHive.LocalMachine, ComponentProbe.CrdHostServiceKey, "ImagePath", "\"" + CrdHostPath + "\" --type=daemon");

        Assert.Equal(new ComponentStatus(RemoteComponent.ChromeRemoteDesktopHost, true, null), _probe.Probe(RemoteComponent.ChromeRemoteDesktopHost));
        Assert.Empty(_files.VersionReads);
    }

    [Theory]
    [InlineData("\"C:\\Program Files (x86)\\Google\\Chrome Remote Desktop\\1.0\\remoting_host.exe\" --type=daemon", @"C:\Program Files (x86)\Google\Chrome Remote Desktop\1.0\remoting_host.exe")]
    [InlineData(@"C:\Program Files (x86)\Google\Chrome Remote Desktop\1.0\remoting_host.exe --type=daemon", @"C:\Program Files (x86)\Google\Chrome Remote Desktop\1.0\remoting_host.exe")]
    [InlineData(@"C:\Tools\host.EXE", @"C:\Tools\host.EXE")]
    [InlineData(@"C:\Tools\host --x", @"C:\Tools\host")]
    [InlineData(@"  C:\Tools\host  ", @"C:\Tools\host")]
    [InlineData("\"\"", null)]
    [InlineData("\"C:\\unterminated", null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void ExecutableFromCommandLine_QuotedOrUpToExe(string? commandLine, string? expected)
    {
        Assert.Equal(expected, ComponentProbe.ExecutableFromCommandLine(commandLine));
    }

    // ---- Default browser --------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(EdgePath, BrowserKind.Edge)]
    [InlineData(@"C:\PROGRAM FILES\GOOGLE\CHROME\APPLICATION\CHROME.EXE", BrowserKind.Chrome)]
    [InlineData("\"" + ChromePath + "\"", BrowserKind.Chrome)]
    [InlineData(@"C:\Program Files\Mozilla Firefox\firefox.exe", null)]
    [InlineData(@"C:\Windows\System32\OpenWith.exe", null)]
    [InlineData(@"C:\Tools\msedge.exe.bak", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void DefaultBrowser_FromTheHttpsAssociation(string? executable, BrowserKind? expected)
    {
        _association.Executable = executable;

        Assert.Equal(expected, _probe.DefaultBrowser());
        Assert.Equal(["https"], _association.Schemes);
    }

    // ---- Arguments --------------------------------------------------------------------------------------------------

    [Fact]
    public void UndefinedValues_Throw()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _probe.Probe((RemoteComponent)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => _probe.FindBrowser((BrowserKind)99));
    }

    [Fact]
    public void Probe_EveryComponent_ReturnsItsOwnStatus()
    {
        Assert.All(Enum.GetValues<RemoteComponent>(), component => Assert.Equal(component, _probe.Probe(component).Component));
    }

    // ---- The real file seam (temporary files only) --------------------------------------------------------------------

    [Fact]
    public void WindowsFileProbe_MissingOrVersionlessFile_HasNoVersion()
    {
        using var temp = new TempDirectory();
        var text = temp.Combine("plain.txt");
        File.WriteAllText(text, "not an executable");
        var files = new WindowsFileProbe();

        Assert.False(files.FileExists(temp.Combine("missing.exe")));
        Assert.Null(files.GetFileVersion(temp.Combine("missing.exe")));
        Assert.True(files.FileExists(text));
        Assert.Null(files.GetFileVersion(text));
    }

    // ---- The real registry seam (read only) -----------------------------------------------------------------------------

    /// <summary>
    /// Review fix n3: a REG_EXPAND_SZ value comes back as stored — never expanded with this process's environment, which
    /// its user controls. Read only: RPC's service command line, "%SystemRoot%\system32\svchost.exe -k rpcss -p" on every
    /// Windows 10 and 11 (the same service <see cref="WindowsServiceStatusTests"/> asks the service manager about).
    /// </summary>
    [Fact]
    public void WindowsRegistryReader_LeavesEnvironmentVariablesUnexpanded()
    {
        var imagePath = new WindowsRegistryReader().GetString(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\RpcSs", "ImagePath");

        Assert.NotNull(imagePath);
        Assert.StartsWith("%SystemRoot%", imagePath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WindowsFileProbe_ReadsTheFileVersionOfABinary()
    {
        // This test assembly's own file version (a build output, not a system file).
        var path = typeof(ComponentProbeTests).Assembly.Location;

        var version = new WindowsFileProbe().GetFileVersion(path);

        Assert.NotNull(version);
        Assert.Matches(@"^\d+\.\d+\.\d+\.\d+$", version);
    }

    // ---- Tailscale (VP-01, docs/plans/VPN.md D3) ---------------------------------------------------------------------

    [Fact]
    public void Tailscale_InstalledFromItsService_VersionOfItsExecutable()
    {
        const string folder = @"D:\Apps\Tailscale";
        _registry.Set(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tailscale", "ImagePath", "\"" + folder + "\\tailscaled.exe\"");
        _files.Add(folder + @"\tailscaled.exe", "1.90.4.0");
        _files.Add(folder + @"\tailscale.exe", "1.90.3.0");

        Assert.Equal(new ComponentStatus(RemoteComponent.Tailscale, true, "1.90.4.0"), _probe.Probe(RemoteComponent.Tailscale));

        // Without the service executable, the command-line program's version.
        _files.Remove(folder + @"\tailscaled.exe");
        Assert.Equal(new ComponentStatus(RemoteComponent.Tailscale, true, "1.90.3.0"), _probe.Probe(RemoteComponent.Tailscale));

        // Registry and files only: the service manager and processes are not part of the component check.
        Assert.All(_files.ExistsChecks, path => Assert.StartsWith(folder + @"\", path, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Tailscale_ServiceKeyWithoutFiles_IsInstalledWithoutVersion()
    {
        _registry.AddKey(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Services\Tailscale");

        Assert.Equal(new ComponentStatus(RemoteComponent.Tailscale, true, null), _probe.Probe(RemoteComponent.Tailscale));
    }

    [Fact]
    public void Tailscale_NoService_IsNotInstalled()
    {
        // Files alone (a leftover folder) are not an installation.
        _files.Add(ProgramFiles + @"\Tailscale\tailscaled.exe", "1.90.4.0");
        _files.Add(ProgramFiles + @"\Tailscale\tailscale.exe", "1.90.4.0");

        Assert.Equal(new ComponentStatus(RemoteComponent.Tailscale, false, null), _probe.Probe(RemoteComponent.Tailscale));
        Assert.Empty(_files.VersionReads);
    }

    private sealed class FakeAssociation : IUrlAssociation
    {
        public string? Executable { get; set; }

        public List<string> Schemes { get; } = [];

        public string? GetExecutable(string scheme)
        {
            Schemes.Add(scheme);
            return Executable;
        }
    }
}
