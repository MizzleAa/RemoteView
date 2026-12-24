using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

/// <summary>
/// The sample catalog with credential profiles (CM-07): the 운영 folder uses "운영 관리자" (admin / CONTOSO / stored
/// password), so web-01 (own direct credentials), db-01 (inherits the folder's profile) and file-01 (uses "개발 계정"
/// directly) cover every way; "orphan" at the top level refers to a profile that no longer exists.
/// </summary>
internal static class ProfileSample
{
    public static readonly Guid Ops = new("0f6b1c2a-0000-4000-8000-0000000000a1");
    public static readonly Guid Dev = new("0f6b1c2a-0000-4000-8000-0000000000a2");
    public static readonly Guid Missing = new("0f6b1c2a-0000-4000-8000-0000000000af");
    public static readonly Guid Orphan = new("0f6b1c2a-0000-4000-8000-000000000051");

    public static ConnectionDocument Document(FakeCredentialProtector protector)
    {
        var document = TestApp.SampleDocument(protector);
        document.CredentialProfiles =
        [
            new CredentialProfile { Id = Ops, Name = "운영 관리자", UserName = "admin", Domain = "CONTOSO", Password = protector.Protect(DummySecrets.Password) },
            new CredentialProfile { Id = Dev, Name = "개발 계정", UserName = "dev" },
        ];
        Replace(document, TestApp.Operations, node => ((FolderNode)node) with
        {
            Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = Ops } },
        });
        Replace(document, TestApp.Files01, node => ((ConnectionNode)node) with
        {
            Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = Dev } },
        });
        document.Nodes.Add(new ConnectionNode
        {
            Id = Orphan,
            Name = "orphan",
            Host = "orphan.contoso.test",
            Order = 3,
            Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = Missing } },
        });
        return document;
    }

    public static TestApp Create() => new(Document(new FakeCredentialProtector()));

    private static void Replace(ConnectionDocument document, Guid id, Func<Node, Node> change)
    {
        var index = document.Nodes.FindIndex(node => node.Id == id);
        document.Nodes[index] = change(document.Nodes[index]);
    }
}
