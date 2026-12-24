using System.Reflection;
using RemoteView.Core.Services;
using RemoteView.Infrastructure.Import.MremoteNg;

namespace RemoteView.Infrastructure.Tests;

/// <summary>
/// ADR-0004 / M4 §4.5: BouncyCastle is a test-only reference implementation. The app decrypts with its own GcmCipher,
/// so no src assembly or project may reference it.
/// </summary>
public sealed class NoBouncyCastleInSrcAssembliesTests
{
    [Fact]
    public void CoreAndInfrastructureAssemblies_DoNotReferenceBouncyCastle()
    {
        Assembly[] assemblies = [typeof(ConnectionCatalog).Assembly, typeof(MremoteNgImporter).Assembly];

        foreach (var assembly in assemblies)
        {
            Assert.DoesNotContain(
                assembly.GetReferencedAssemblies(),
                name => (name.Name ?? string.Empty).StartsWith("BouncyCastle", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void SrcProjects_DoNotReferenceBouncyCastle()
    {
        var projects = Directory.GetFiles(Path.Combine(FindRepositoryRoot(), "src"), "*.csproj", SearchOption.AllDirectories);

        Assert.NotEmpty(projects);
        foreach (var project in projects)
        {
            Assert.DoesNotContain("BouncyCastle", File.ReadAllText(project), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "RemoteView.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository root (RemoteView.slnx) was not found.");
    }
}
