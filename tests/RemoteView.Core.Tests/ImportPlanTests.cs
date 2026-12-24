using RemoteView.Core.Import;
using RemoteView.Core.Model;

namespace RemoteView.Core.Tests;

/// <summary>CM-09/CM-10 summary counts and the D4 "new folder" destination.</summary>
public sealed class ImportPlanTests
{
    [Fact]
    public void Counts_FollowNodesAndIssues()
    {
        var folder = new FolderNode { Id = Guid.NewGuid(), Name = "f" };
        var plan = new ImportPlan(
            ImportSource.MremoteNg,
            [folder, Connection("a", folder.Id), Connection("b", null)],
            [
                new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.NotRdp, "f / ssh", "SSH2"),
                new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.MissingHost, "f / empty"),
                new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.ColorDepthAdjusted, "f / a"),
            ],
            SecretsImported: 1);

        Assert.Equal(2, plan.Connections);
        Assert.Equal(1, plan.Folders);
        Assert.Equal(2, plan.Skipped);
        Assert.Equal(1, plan.Warnings);
        Assert.Equal(1, plan.SecretsImported);
    }

    [Fact]
    public void Counts_AreRecomputedAfterWith()
    {
        var plan = new ImportPlan(ImportSource.RdpFile, [Connection("a", null)], [], 0);

        var changed = plan with { Nodes = [Connection("a", null), Connection("b", null)] };

        Assert.Equal(1, plan.Connections);
        Assert.Equal(2, changed.Connections);
    }

    [Fact]
    public void WithRootFolder_WrapsTopLevelNodesInOneNewFolder()
    {
        var folder = new FolderNode { Id = Guid.NewGuid(), Name = "ops", Order = 0 };
        var inside = Connection("inside", folder.Id) with { Order = 0 };
        var loose = Connection("loose", null) with { Order = 1 };
        var plan = new ImportPlan(ImportSource.MremoteNg, [folder, inside, loose], [new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.PortReset, "loose")], 2);

        var wrapped = plan.WithRootFolder("  mRemoteNG 가져오기  ");

        var root = Assert.IsType<FolderNode>(wrapped.Nodes[0]);
        Assert.Equal("mRemoteNG 가져오기", root.Name);
        Assert.Null(root.ParentId);
        Assert.Equal(0, root.Order);
        Assert.NotEqual(Guid.Empty, root.Id);
        Assert.Equal(SettingsOverrides.Empty, root.Settings);
        Assert.Equal([root.Id, folder.Id, inside.Id, loose.Id], wrapped.Nodes.Select(n => n.Id));
        Assert.Equal(root.Id, wrapped.Nodes[1].ParentId);
        Assert.Equal(folder.Id, wrapped.Nodes[2].ParentId);
        Assert.Equal(root.Id, wrapped.Nodes[3].ParentId);
        Assert.Equal([0, 0, 1], wrapped.Nodes.Skip(1).Select(n => n.Order));
        Assert.Equal(2, wrapped.Folders);
        Assert.Equal(2, wrapped.Connections);
        Assert.Same(plan.Issues, wrapped.Issues);
        Assert.Equal(2, wrapped.SecretsImported);

        // The original plan is not changed.
        Assert.Equal(3, plan.Nodes.Count);
        Assert.Null(plan.Nodes[0].ParentId);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void WithRootFolder_BlankName_Throws(string name)
    {
        var plan = new ImportPlan(ImportSource.RdpFile, [Connection("a", null)], [], 0);

        Assert.Throws<ArgumentException>(() => plan.WithRootFolder(name));
    }

    [Fact]
    public void WithRootFolder_EmptyPlan_IsReturnedUnchanged()
    {
        var plan = new ImportPlan(ImportSource.RdpFile, [], [new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.UnreadableFile, "a.rdp", "FileTooLarge")], 0);

        Assert.Same(plan, plan.WithRootFolder("가져온 .rdp"));
    }

    [Fact]
    public void ImportException_CarriesKindAndDetail()
    {
        var inner = new InvalidOperationException("inner");

        var ex = new ImportException(ImportErrorKind.UnsupportedEncryption, "The encryption is not supported.", "Serpent/GCM", inner);

        Assert.Equal(ImportErrorKind.UnsupportedEncryption, ex.Kind);
        Assert.Equal("Serpent/GCM", ex.Detail);
        Assert.Same(inner, ex.InnerException);
        Assert.Equal(ImportErrorKind.Unreadable, new ImportException("x").Kind);
        Assert.Null(new ImportException().Detail);
    }

    private static ConnectionNode Connection(string name, Guid? parentId) =>
        new() { Id = Guid.NewGuid(), ParentId = parentId, Name = name, Host = name + ".example.test" };
}
