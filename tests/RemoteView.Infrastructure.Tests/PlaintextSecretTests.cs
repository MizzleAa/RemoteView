using Microsoft.Extensions.Logging;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Infrastructure.Import.MremoteNg;
using RemoteView.Infrastructure.Security;
using RemoteView.Infrastructure.Storage;

namespace RemoteView.Infrastructure.Tests;

/// <summary>CM-01 / NFR-04: passwords never reach the disk in plaintext (current file and backups).</summary>
public sealed class PlaintextSecretTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly DpapiCredentialProtector _protector = new();
    private readonly ManualTimeProvider _clock = new(new DateTimeOffset(2026, 12, 18, 0, 0, 0, TimeSpan.Zero));

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task SavedFilesAndBackups_ContainNoPlaintextPasswords_AndPasswordsSurviveReload()
    {
        var paths = new AppPaths(_temp.Combine("data"), _temp.Combine("data", "logs"), AppDataLocation.EnvironmentOverride);
        var profile = new CredentialProfile
        {
            Id = Guid.NewGuid(),
            Name = "admin",
            UserName = "dummy-admin",
            Password = _protector.Protect(DummySecrets.ProfilePassword),
        };
        var store = new JsonConnectionStore(paths.ConnectionsFile, _clock);
        store.Save(new ConnectionDocument { CredentialProfiles = [profile] });

        var catalog = new ConnectionCatalog(store);
        catalog.Load();
        var folder = catalog.AddFolder("ops", null);
        catalog.Update(folder with
        {
            Settings = new SettingsOverrides
            {
                Gateway = new GatewaySettings
                {
                    Usage = GatewayUsage.Always,
                    Host = "gw.example.test",
                    Credentials = GatewayCredentials.Separate,
                    UserName = "dummy-gw",
                    Password = _protector.Protect(DummySecrets.GatewayPassword),
                },
            },
        });
        var connection = catalog.AddConnection(new ConnectionNode
        {
            Id = Guid.NewGuid(),
            ParentId = folder.Id,
            Name = "web-01",
            Host = "192.0.2.1",
            Settings = new SettingsOverrides
            {
                Credentials = new CredentialsSettings
                {
                    Mode = CredentialMode.Direct,
                    UserName = "dummy-user",
                    Password = _protector.Protect(DummySecrets.Password),
                },
            },
        });
        await catalog.SaveAsync(TestContext.Current.CancellationToken);
        _clock.Advance(TimeSpan.FromSeconds(1));
        await catalog.SaveAsync(TestContext.Current.CancellationToken);

        var files = Directory.GetFiles(paths.DataDirectory, "*", SearchOption.AllDirectories);
        Assert.Contains(paths.ConnectionsFile, files);
        Assert.NotEmpty(Directory.GetFiles(paths.BackupDirectory));
        foreach (var file in files)
        {
            DummySecrets.AssertFileHasNoPlaintext(file, DummySecrets.Password, DummySecrets.GatewayPassword, DummySecrets.ProfilePassword);
        }

        var reloaded = new ConnectionCatalog(new JsonConnectionStore(paths.ConnectionsFile, _clock));
        reloaded.Load();
        var resolved = reloaded.Resolve(connection.Id);
        Assert.Equal(DummySecrets.Password, _protector.Unprotect(resolved.Credentials.Password!));
        Assert.Equal(DummySecrets.GatewayPassword, _protector.Unprotect(resolved.Gateway.Password!));
        Assert.Equal(DummySecrets.ProfilePassword, _protector.Unprotect(reloaded.CredentialProfiles.Single().Password!));
    }

    /// <summary>CM-09 (M4 §2): an mRemoteNG import leaves no plaintext password in the saved files, backups or the log.</summary>
    [Fact]
    public async Task Import_SavedFileAndLog_ContainNoPlaintextPassword()
    {
        const string MasterPassword = "Dummy-Master!RV";
        var paths = new AppPaths(_temp.Combine("data"), _temp.Combine("data", "logs"), AppDataLocation.EnvironmentOverride);
        var scheme = MremoteNgScheme.Gcm(MasterPassword);
        var body = MremoteNgXmlFixture.Container(
            "ops",
            MremoteNgXmlFixture.Connection(
                "web-01",
                ("Hostname", "192.0.2.1"),
                ("Username", "dummy-user"),
                ("Password", scheme.Encrypt(DummySecrets.Password)),
                ("RDGatewayUsageMethod", "Always"),
                ("RDGatewayHostname", "gw.example.test"),
                ("RDGatewayUseConnectionCredentials", "No"),
                ("RDGatewayUsername", "dummy-gw"),
                ("RDGatewayPassword", scheme.Encrypt(DummySecrets.GatewayPassword))));
        var source = _temp.Combine("confCons.xml");
        File.WriteAllText(source, MremoteNgXmlFixture.Document(scheme, body, fullFileEncryption: true));
        var catalog = new ConnectionCatalog(new JsonConnectionStore(paths.ConnectionsFile, _clock));
        catalog.Load();

        Core.Import.ImportPlan plan;
        using (var loggerFactory = Logging.Create(paths))
        {
            using var session = new MremoteNgImporter(_protector, loggerFactory.CreateLogger<MremoteNgImporter>()).Open(source);
            Assert.False(session.TryUnlock("Wrong-Dummy"));
            Assert.True(session.TryUnlock(MasterPassword));
            plan = session.BuildPlan(InheritanceResolver.ResolveInherited(null, SettingsSet.Default, _ => null), null, TestContext.Current.CancellationToken);
            catalog.AddImported(plan, null);
            await catalog.SaveAsync(TestContext.Current.CancellationToken);
            _clock.Advance(TimeSpan.FromSeconds(1));
            await catalog.SaveAsync(TestContext.Current.CancellationToken);
        }

        Assert.Equal(2, plan.SecretsImported);
        Assert.NotEmpty(Directory.GetFiles(paths.LogDirectory));
        foreach (var file in Directory.GetFiles(paths.DataDirectory, "*", SearchOption.AllDirectories))
        {
            DummySecrets.AssertFileHasNoPlaintext(file, DummySecrets.Password, DummySecrets.GatewayPassword, MasterPassword, "Wrong-Dummy");
        }

        var connection = catalog.CreateSnapshot().Nodes.OfType<ConnectionNode>().Single();
        var resolved = catalog.Resolve(connection.Id);
        Assert.Equal(DummySecrets.Password, _protector.Unprotect(resolved.Credentials.Password!));
        Assert.Equal(DummySecrets.GatewayPassword, _protector.Unprotect(resolved.Gateway.Password!));
    }

    [Fact]
    public async Task SavedProfiles_ContainNoPlaintext_ThroughEditsBackupsAndRestore()
    {
        var paths = new AppPaths(_temp.Combine("data"), _temp.Combine("data", "logs"), AppDataLocation.EnvironmentOverride);
        var store = new JsonConnectionStore(paths.ConnectionsFile, _clock);
        var catalog = new ConnectionCatalog(store);
        catalog.Load();
        var profile = catalog.AddProfile(new CredentialProfile
        {
            Id = Guid.NewGuid(),
            Name = "운영 관리자",
            UserName = "dummy-admin",
            Password = _protector.Protect(DummySecrets.ProfilePassword),
        });
        var folder = catalog.AddFolder("ops", null);
        catalog.Update(folder with
        {
            Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = profile.Id } },
        });
        var connection = catalog.AddConnection(new ConnectionNode { Id = Guid.NewGuid(), ParentId = folder.Id, Name = "web-01", Host = "192.0.2.1" });
        await catalog.SaveAsync(TestContext.Current.CancellationToken);
        _clock.Advance(TimeSpan.FromSeconds(1));

        // Change the password, save again, then restore the first version from the backup.
        catalog.UpdateProfile(profile with { Password = _protector.Protect(DummySecrets.Password) });
        await catalog.SaveAsync(TestContext.Current.CancellationToken);
        _clock.Advance(TimeSpan.FromSeconds(1));
        store.Restore(store.ListBackups()[0]);

        foreach (var file in Directory.GetFiles(paths.DataDirectory, "*", SearchOption.AllDirectories))
        {
            DummySecrets.AssertFileHasNoPlaintext(file, DummySecrets.Password, DummySecrets.ProfilePassword);
        }

        var reloaded = new ConnectionCatalog(store);
        reloaded.Load();
        var resolved = reloaded.Resolve(connection.Id);
        Assert.Equal(CredentialMode.Direct, resolved.Credentials.Mode);
        Assert.Equal(profile.Id, resolved.CredentialProfileId);
        Assert.Equal(DummySecrets.ProfilePassword, _protector.Unprotect(resolved.Credentials.Password!));
    }
}
