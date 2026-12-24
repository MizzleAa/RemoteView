using System.Globalization;
using Microsoft.Win32;
using RemoteView.Core.Abstractions;

namespace RemoteView.Infrastructure.Components;

/// <summary>
/// Whether this PC can accept Remote Desktop connections (VP-04, docs/plans/VPN.md §5.2–5.3): the Windows edition and name,
/// whether Remote Desktop is on (a policy value wins over the setting) and the RDP-Tcp port. Reads the registry only
/// (64-bit view); never changes anything and never throws (unreadable is unknown).
/// </summary>
public sealed class RemoteDesktopHostProbe : IRemoteDesktopHostProbe
{
    internal const string CurrentVersionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    internal const string PolicyKey = @"SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services";
    internal const string TerminalServerKey = @"SYSTEM\CurrentControlSet\Control\Terminal Server";
    internal const string RdpTcpKey = @"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp";
    internal const string EditionIdValue = "EditionID";
    internal const string ProductNameValue = "ProductName";
    internal const string BuildValue = "CurrentBuildNumber";
    internal const string DenyConnectionsValue = "fDenyTSConnections";
    internal const string PortValue = "PortNumber";

    /// <summary>The first build of Windows 11; its registry still says "Windows 10" in <c>ProductName</c>.</summary>
    internal const int Windows11Build = 22000;

    /// <summary>Longest product name shown (characters).</summary>
    internal const int MaxNameLength = 64;

    private const string Windows10 = "Windows 10";
    private const string Windows11 = "Windows 11";

    /// <summary><c>EditionID</c> prefixes of editions that can accept Remote Desktop connections.</summary>
    private static readonly string[] SupportedEditionPrefixes = ["Professional", "Enterprise", "Education", "IoTEnterprise", "Server"];

    /// <summary>The <c>EditionID</c> prefix of Home editions (Core, CoreN, CoreSingleLanguage, CoreCountrySpecific).</summary>
    private const string HomeEditionPrefix = "Core";

    private readonly IRegistryReader _registry;

    /// <summary>Probes this PC.</summary>
    public RemoteDesktopHostProbe()
        : this(new WindowsRegistryReader())
    {
    }

    internal RemoteDesktopHostProbe(IRegistryReader registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        _registry = registry;
    }

    public RemoteDesktopHostStatus Probe()
    {
        var edition = Edition(_registry.GetString(RegistryHive.LocalMachine, CurrentVersionKey, EditionIdValue));
        var name = WindowsName(
            _registry.GetString(RegistryHive.LocalMachine, CurrentVersionKey, ProductNameValue),
            _registry.GetString(RegistryHive.LocalMachine, CurrentVersionKey, BuildValue));
        var deny = _registry.GetInt32(RegistryHive.LocalMachine, PolicyKey, DenyConnectionsValue)
            ?? _registry.GetInt32(RegistryHive.LocalMachine, TerminalServerKey, DenyConnectionsValue);
        var port = _registry.GetInt32(RegistryHive.LocalMachine, RdpTcpKey, PortValue);
        return new RemoteDesktopHostStatus(
            name,
            edition,
            deny is null ? null : deny == 0,
            port is >= 1 and <= 65535 ? port : null);
    }

    /// <summary>
    /// <c>EditionID</c> (case ignored, trimmed): <c>Core…</c> is Home; <c>Professional…</c>, <c>Enterprise…</c>,
    /// <c>Education…</c>, <c>IoTEnterprise…</c> and <c>Server…</c> are supported; anything else is unknown.
    /// </summary>
    internal static RemoteDesktopHostEdition Edition(string? editionId)
    {
        var id = editionId?.Trim();
        if (string.IsNullOrEmpty(id))
        {
            return RemoteDesktopHostEdition.Unknown;
        }

        if (id.StartsWith(HomeEditionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return RemoteDesktopHostEdition.Home;
        }

        return SupportedEditionPrefixes.Any(prefix => id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            ? RemoteDesktopHostEdition.Supported
            : RemoteDesktopHostEdition.Unknown;
    }

    /// <summary>
    /// <c>ProductName</c> for display (trimmed, control characters removed, at most <see cref="MaxNameLength"/>
    /// characters); from build 22000 a leading "Windows 10" becomes "Windows 11". Null when there is no name.
    /// </summary>
    internal static string? WindowsName(string? productName, string? currentBuildNumber)
    {
        var name = new string((productName ?? string.Empty).Where(static c => !char.IsControl(c)).ToArray()).Trim();
        if (name.Length == 0)
        {
            return null;
        }

        if (name.Length > MaxNameLength)
        {
            // Never half of a surrogate pair.
            var cut = char.IsHighSurrogate(name[MaxNameLength - 1]) ? MaxNameLength - 1 : MaxNameLength;
            name = name[..cut].TrimEnd();
        }

        var isWindows11 = int.TryParse(currentBuildNumber?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var build)
            && build >= Windows11Build;
        var startsWithWindows10 = name.StartsWith(Windows10, StringComparison.OrdinalIgnoreCase)
            && (name.Length == Windows10.Length || name[Windows10.Length] == ' ');
        return isWindows11 && startsWithWindows10 ? Windows11 + name[Windows10.Length..] : name;
    }
}
