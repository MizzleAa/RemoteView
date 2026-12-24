using Microsoft.Win32;
using RemoteView.Core.Abstractions;
using RemoteView.Infrastructure.Components;

namespace RemoteView.Infrastructure.Tests;

/// <summary>
/// VP-04 / docs/plans/VPN.md §5.2–5.3: whether this PC can accept Remote Desktop connections, from a fake registry. The
/// real registry is never touched.
/// </summary>
public sealed class RemoteDesktopHostProbeTests
{
    private const string CurrentVersion = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    private const string Policy = @"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services";
    private const string TerminalServer = @"SYSTEM\CurrentControlSet\Control\Terminal Server";
    private const string RdpTcp = @"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp";

    private readonly FakeRegistry _registry = new();
    private readonly RemoteDesktopHostProbe _probe;

    public RemoteDesktopHostProbeTests() => _probe = new RemoteDesktopHostProbe(_registry);

    [Theory]
    [InlineData("Professional", RemoteDesktopHostEdition.Supported)]
    [InlineData("ProfessionalN", RemoteDesktopHostEdition.Supported)]
    [InlineData("ProfessionalWorkstation", RemoteDesktopHostEdition.Supported)]
    [InlineData("ProfessionalEducation", RemoteDesktopHostEdition.Supported)]
    [InlineData("Enterprise", RemoteDesktopHostEdition.Supported)]
    [InlineData("EnterpriseS", RemoteDesktopHostEdition.Supported)]
    [InlineData("EnterpriseN", RemoteDesktopHostEdition.Supported)]
    [InlineData("Education", RemoteDesktopHostEdition.Supported)]
    [InlineData("EducationN", RemoteDesktopHostEdition.Supported)]
    [InlineData("IoTEnterprise", RemoteDesktopHostEdition.Supported)]
    [InlineData("IoTEnterpriseS", RemoteDesktopHostEdition.Supported)]
    [InlineData("ServerStandard", RemoteDesktopHostEdition.Supported)]
    [InlineData("ServerDatacenter", RemoteDesktopHostEdition.Supported)]
    [InlineData("ServerRdsh", RemoteDesktopHostEdition.Supported)]
    [InlineData("professional", RemoteDesktopHostEdition.Supported)]
    [InlineData(" Professional ", RemoteDesktopHostEdition.Supported)]
    [InlineData("Core", RemoteDesktopHostEdition.Home)]
    [InlineData("CoreN", RemoteDesktopHostEdition.Home)]
    [InlineData("CoreSingleLanguage", RemoteDesktopHostEdition.Home)]
    [InlineData("CoreCountrySpecific", RemoteDesktopHostEdition.Home)]
    [InlineData("core", RemoteDesktopHostEdition.Home)]
    [InlineData("Cloud", RemoteDesktopHostEdition.Unknown)]
    [InlineData("Team", RemoteDesktopHostEdition.Unknown)]
    [InlineData("IoTUAP", RemoteDesktopHostEdition.Unknown)]
    [InlineData("Pro", RemoteDesktopHostEdition.Unknown)]
    [InlineData("", RemoteDesktopHostEdition.Unknown)]
    [InlineData("   ", RemoteDesktopHostEdition.Unknown)]
    [InlineData(null, RemoteDesktopHostEdition.Unknown)]
    public void Edition_ProHomeServerUnknown(string? editionId, RemoteDesktopHostEdition expected)
    {
        if (editionId is not null)
        {
            _registry.Set(RegistryHive.LocalMachine, CurrentVersion, "EditionID", editionId);
        }

        Assert.Equal(expected, _probe.Probe().Edition);
    }

    [Fact]
    public void Edition_Unknown_IsTheDefaultValue()
    {
        Assert.Equal(RemoteDesktopHostEdition.Unknown, default(RemoteDesktopHostEdition));
    }

    [Theory]
    [InlineData(null, null, null)]
    [InlineData(null, 0, true)]
    [InlineData(null, 1, false)]
    [InlineData(null, 2, false)]
    [InlineData(1, 0, false)]
    [InlineData(0, 1, true)]
    [InlineData(0, null, true)]
    [InlineData(1, null, false)]
    public void Enabled_PolicyWinsOverTheSetting(int? policy, int? setting, bool? expected)
    {
        if (policy is not null)
        {
            _registry.SetDword(RegistryHive.LocalMachine, Policy, "fDenyTSConnections", policy.Value);
        }

        if (setting is not null)
        {
            _registry.SetDword(RegistryHive.LocalMachine, TerminalServer, "fDenyTSConnections", setting.Value);
        }

        Assert.Equal(expected, _probe.Probe().IsEnabled);
    }

    [Fact]
    public void Enabled_AValueThatIsNotADword_IsMissing()
    {
        _registry.Set(RegistryHive.LocalMachine, Policy, "fDenyTSConnections", "1");
        _registry.SetDword(RegistryHive.LocalMachine, TerminalServer, "fDenyTSConnections", 0);

        Assert.True(_probe.Probe().IsEnabled);
    }

    [Theory]
    [InlineData("Windows 10 Pro", "26300", "Windows 11 Pro")]
    [InlineData("Windows 10 Pro", "22000", "Windows 11 Pro")]
    [InlineData("Windows 10 Pro", " 26100 ", "Windows 11 Pro")]
    [InlineData("Windows 10 Home", "26100", "Windows 11 Home")]
    [InlineData("Windows 10 Enterprise LTSC 2024", "26100", "Windows 11 Enterprise LTSC 2024")]
    [InlineData("Windows 10", "22631", "Windows 11")]
    [InlineData("windows 10 pro", "26300", "Windows 11 pro")]
    [InlineData("Windows 11 Pro", "26300", "Windows 11 Pro")]
    [InlineData("Windows 10 Pro", "21999", "Windows 10 Pro")]
    [InlineData("Windows 10 Pro", "19045", "Windows 10 Pro")]
    [InlineData("Windows 10 Pro", null, "Windows 10 Pro")]
    [InlineData("Windows 10 Pro", "", "Windows 10 Pro")]
    [InlineData("Windows 10 Pro", "26300.1", "Windows 10 Pro")]
    [InlineData("Windows 10 Pro", "-26300", "Windows 10 Pro")]
    [InlineData("Windows 100 Pro", "26300", "Windows 100 Pro")]
    [InlineData("Windows Server 2025 Datacenter", "26100", "Windows Server 2025 Datacenter")]
    [InlineData("  Windows 10 Pro\u0000  ", "26300", "Windows 11 Pro")]
    [InlineData("", "26300", null)]
    [InlineData("   ", "26300", null)]
    [InlineData(null, "26300", null)]
    public void WindowsName_SaysWindows11FromBuild22000(string? productName, string? build, string? expected)
    {
        if (productName is not null)
        {
            _registry.Set(RegistryHive.LocalMachine, CurrentVersion, "ProductName", productName);
        }

        if (build is not null)
        {
            _registry.Set(RegistryHive.LocalMachine, CurrentVersion, "CurrentBuildNumber", build);
        }

        Assert.Equal(expected, _probe.Probe().WindowsName);
    }

    [Fact]
    public void WindowsName_IsCappedForDisplay()
    {
        _registry.Set(RegistryHive.LocalMachine, CurrentVersion, "ProductName", "Windows 10 Pro " + new string('x', 100));

        var name = _probe.Probe().WindowsName;

        Assert.NotNull(name);
        Assert.Equal(RemoteDesktopHostProbe.MaxNameLength, name.Length);
        Assert.StartsWith("Windows 10 Pro x", name, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(3389, 3389)]
    [InlineData(3390, 3390)]
    [InlineData(1, 1)]
    [InlineData(65535, 65535)]
    [InlineData(0, null)]
    [InlineData(65536, null)]
    [InlineData(-1, null)]
    [InlineData(null, null)]
    public void Port_IsReadOrNull(int? value, int? expected)
    {
        if (value is not null)
        {
            _registry.SetDword(RegistryHive.LocalMachine, RdpTcp, "PortNumber", value.Value);
        }

        Assert.Equal(expected, _probe.Probe().Port);
    }

    [Fact]
    public void Port_AsText_IsNull()
    {
        _registry.Set(RegistryHive.LocalMachine, RdpTcp, "PortNumber", "3389");

        Assert.Null(_probe.Probe().Port);
    }

    [Fact]
    public void Unreadable_IsUnknownNotAnException()
    {
        Assert.Equal(new RemoteDesktopHostStatus(null, RemoteDesktopHostEdition.Unknown, null, null), _probe.Probe());

        // Values of the wrong kind count as missing.
        _registry.SetDword(RegistryHive.LocalMachine, CurrentVersion, "EditionID", 48);
        _registry.SetDword(RegistryHive.LocalMachine, CurrentVersion, "ProductName", 10);
        _registry.Set(RegistryHive.LocalMachine, TerminalServer, "fDenyTSConnections", "0");

        Assert.Equal(new RemoteDesktopHostStatus(null, RemoteDesktopHostEdition.Unknown, null, null), _probe.Probe());
    }

    [Fact]
    public void ThisPcOfTheSpike_ProOnPort3389()
    {
        // The values read on 2026-12-21 (docs/plans/VPN.md §2.1): Windows 11 Pro, Remote Desktop on, port 3389.
        _registry.Set(RegistryHive.LocalMachine, CurrentVersion, "EditionID", "Professional");
        _registry.Set(RegistryHive.LocalMachine, CurrentVersion, "ProductName", "Windows 10 Pro");
        _registry.Set(RegistryHive.LocalMachine, CurrentVersion, "CurrentBuildNumber", "26300");
        _registry.SetDword(RegistryHive.LocalMachine, TerminalServer, "fDenyTSConnections", 0);
        _registry.SetDword(RegistryHive.LocalMachine, RdpTcp, "PortNumber", 3389);

        Assert.Equal(new RemoteDesktopHostStatus("Windows 11 Pro", RemoteDesktopHostEdition.Supported, true, 3389), _probe.Probe());
    }

    [Fact]
    public void ReadsOnlyTheDocumentedValues_FromTheMachine()
    {
        _probe.Probe();

        Assert.Equal(
            [
                (RegistryHive.LocalMachine, CurrentVersion, "EditionID"),
                (RegistryHive.LocalMachine, CurrentVersion, "ProductName"),
                (RegistryHive.LocalMachine, CurrentVersion, "CurrentBuildNumber"),
                (RegistryHive.LocalMachine, Policy, "fDenyTSConnections"),
                (RegistryHive.LocalMachine, TerminalServer, "fDenyTSConnections"),
                (RegistryHive.LocalMachine, RdpTcp, "PortNumber"),
            ],
            _registry.Reads);
    }
}
