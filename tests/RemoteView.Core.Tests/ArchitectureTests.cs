using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

/// <summary>Core must stay pure: no UI, COM/WinForms, DPAPI, processes, logging or storage dependencies.</summary>
public sealed class ArchitectureTests
{
    private static readonly string[] ForbiddenAssemblyPrefixes =
    [
        "PresentationCore",
        "PresentationFramework",
        "WindowsBase",
        "System.Windows.Forms",
        "System.Drawing",
        "System.Security.Cryptography.ProtectedData",

        // Running programs belongs to Infrastructure (the Tailscale CLI, docs/plans/VPN.md D12).
        "System.Diagnostics.Process",
        "Microsoft.Win32",
        "Serilog",
        "Microsoft.Extensions",
        "MSTSCLib",
        "RemoteView.Infrastructure",
        "RemoteView.Rdp",
        "RemoteView.App",
    ];

    [Fact]
    public void CoreAssembly_ReferencesNoUiPlatformOrUpperLayerAssemblies()
    {
        var references = typeof(ConnectionCatalog).Assembly.GetReferencedAssemblies().Select(name => name.Name ?? string.Empty);

        var forbidden = references
            .Where(name => ForbiddenAssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        Assert.Empty(forbidden);
    }
}
