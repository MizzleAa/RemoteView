using RemoteView.Core.Model;
using RemoteView.Infrastructure.Security;
using RemoteView.Infrastructure.Storage;

namespace RemoteView.UiTests;

/// <summary>Dummy values only. Hosts use the reserved .test / .invalid names and are never contacted.</summary>
internal static class TestData
{
    public const string DummyPassword = "Dummy-Pa55w0rd!RV";

    public static readonly Guid Operations = new("0f6b1c2a-0000-4000-8000-000000000001");
    public static readonly Guid Development = new("0f6b1c2a-0000-4000-8000-000000000002");
    public static readonly Guid Lab = new("0f6b1c2a-0000-4000-8000-000000000003");
    public static readonly Guid Web01 = new("0f6b1c2a-0000-4000-8000-000000000011");
    public static readonly Guid Db01 = new("0f6b1c2a-0000-4000-8000-000000000012");
    public static readonly Guid Files01 = new("0f6b1c2a-0000-4000-8000-000000000013");
    public static readonly Guid Build01 = new("0f6b1c2a-0000-4000-8000-000000000021");
    public static readonly Guid TestVm = new("0f6b1c2a-0000-4000-8000-000000000031");
    public static readonly Guid JumpHost = new("0f6b1c2a-0000-4000-8000-000000000041");
    public static readonly Guid ProfileOps = new("0f6b1c2a-0000-4000-8000-0000000000a1");
    public static readonly Guid ProfileDev = new("0f6b1c2a-0000-4000-8000-0000000000a2");

    /// <summary>When the two earlier versions of the seeded catalog were saved (they become the backups, CM-11).</summary>
    public static readonly DateTime FirstSave = new(2026, 12, 17, 8, 12, 45, DateTimeKind.Utc);

    public static readonly DateTime SecondSave = new(2026, 12, 18, 9, 30, 12, DateTimeKind.Utc);

    /// <summary>
    /// Writes a small realistic catalog (folders, nested folder, stored password, credential profiles: the 운영 folder
    /// uses "운영 관리자", file-01 uses "개발 계정") and recent connections. Two earlier saves leave two backups: the first
    /// without jump-host and without profiles, the second without profiles.
    /// </summary>
    public static void Seed(string dataDirectory, ThemeMode theme)
    {
        var protector = new DpapiCredentialProtector();
        var store = new JsonConnectionStore(Path.Combine(dataDirectory, "connections.json"));
        var full = Catalog(protector);

        store.Save(new ConnectionDocument { Nodes = [.. full.Nodes.Where(node => node.Id != JumpHost).Select(WithoutProfile)] });
        File.SetLastWriteTimeUtc(store.FilePath, FirstSave);
        store.Save(new ConnectionDocument { Nodes = [.. full.Nodes.Select(WithoutProfile)] });
        File.SetLastWriteTimeUtc(store.FilePath, SecondSave);
        store.Save(full);

        new JsonAppSettingsStore(Path.Combine(dataDirectory, "settings.json")).Save(new AppSettings
        {
            Theme = theme,
            RecentConnectionIds = [Web01, Db01, Build01, JumpHost],
        });
    }

    public static void SeedSettings(string dataDirectory, ThemeMode theme) =>
        new JsonAppSettingsStore(Path.Combine(dataDirectory, "settings.json")).Save(new AppSettings { Theme = theme });

    private static ConnectionDocument Catalog(DpapiCredentialProtector protector) => new()
    {
        CredentialProfiles =
        [
            new CredentialProfile { Id = ProfileOps, Name = "운영 관리자", UserName = "admin", Domain = "CONTOSO", Password = protector.Protect(DummyPassword) },
            new CredentialProfile { Id = ProfileDev, Name = "개발 계정", UserName = "dev" },
        ],
        Nodes =
        [
            new FolderNode
            {
                Id = Operations,
                Name = "운영",
                Order = 0,
                Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = ProfileOps } },
            },
            new ConnectionNode
            {
                Id = Web01,
                ParentId = Operations,
                Name = "web-01",
                Host = "web-01.contoso.test",
                Description = "주 웹 서버",
                Order = 0,
                Settings = new SettingsOverrides
                {
                    Credentials = new CredentialsSettings
                    {
                        Mode = CredentialMode.Direct,
                        UserName = "admin",
                        Domain = "CONTOSO",
                        Password = protector.Protect(DummyPassword),
                    },
                },
            },
            new ConnectionNode { Id = Db01, ParentId = Operations, Name = "db-01", Host = "10.0.0.12", Port = 3390, Order = 1 },
            new ConnectionNode
            {
                Id = Files01,
                ParentId = Operations,
                Name = "file-01",
                Host = "files.contoso.test",
                Order = 2,
                Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = ProfileDev } },
            },
            new FolderNode
            {
                Id = Development,
                Name = "개발",
                Order = 1,
                Settings = new SettingsOverrides
                {
                    Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1600, Height = 900 },
                },
            },
            new ConnectionNode { Id = Build01, ParentId = Development, Name = "build-01", Host = "build-01.contoso.test", Order = 0 },
            new FolderNode { Id = Lab, ParentId = Development, Name = "실험실", Order = 1 },
            new ConnectionNode { Id = TestVm, ParentId = Lab, Name = "test-vm", Host = "rv-smoke.invalid", Order = 0 },
            new ConnectionNode { Id = JumpHost, Name = "jump-host", Host = "jump.contoso.test", Order = 2 },
        ],
    };

    /// <summary>The node as it was before profiles existed (its credentials inherit).</summary>
    private static Node WithoutProfile(Node node) => node switch
    {
        FolderNode { Settings.Credentials.Mode: CredentialMode.Profile } folder => folder with { Settings = folder.Settings with { Credentials = null } },
        ConnectionNode { Settings.Credentials.Mode: CredentialMode.Profile } connection => connection with { Settings = connection.Settings with { Credentials = null } },
        _ => node,
    };
}
