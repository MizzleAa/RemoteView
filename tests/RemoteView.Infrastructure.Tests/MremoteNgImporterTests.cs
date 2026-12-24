using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Infrastructure.Import.MremoteNg;
using RemoteView.Infrastructure.Security;
using RemoteView.Infrastructure.Storage;
using static RemoteView.Infrastructure.Tests.MremoteNgXmlFixture;

namespace RemoteView.Infrastructure.Tests;

/// <summary>
/// CM-09 end to end on synthetic confCons.xml files in a temporary folder (docs/plans/M4.md §2, §4.5). Fixtures are
/// encrypted with BouncyCastle/DPAPI by the test; every password is a dummy.
/// </summary>
public sealed class MremoteNgImporterTests : IDisposable
{
    private const string MasterPassword = "Dummy-Master!RV";
    private const string SshPassword = "Dummy-Ssh-Pa55!RV";

    private static readonly InheritedSettings Defaults = InheritanceResolver.ResolveInherited(null, SettingsSet.Default, _ => null);

    private readonly TempDirectory _temp = new();
    private readonly RecordingProtector _protector = new();

    public void Dispose() => _temp.Dispose();

    // ---- Encryption variants (plan §2: BuildPlan_*) --------------------------------------------------------------

    [Fact]
    public void BuildPlan_DefaultPassword()
    {
        var scheme = MremoteNgScheme.Gcm();
        using var session = Open(Document(scheme, Tree(scheme)));

        Assert.True(session.IsUnlocked);
        Assert.Equal(MremoteNgEncryption.AesGcm, session.Encryption);
        Assert.Equal(2.6m, session.Header.ConfVersion);
        AssertTree(session.BuildPlan(Defaults, null, Ct));
    }

    [Fact]
    public void BuildPlan_UserMasterPassword()
    {
        var scheme = MremoteNgScheme.Gcm(MasterPassword);
        using var session = Open(Document(scheme, Tree(scheme)));

        Assert.False(session.IsUnlocked);
        Assert.Throws<InvalidOperationException>(() => session.BuildPlan(Defaults, null, Ct));
        Assert.False(session.TryUnlock("Wrong-Dummy"));
        Assert.False(session.TryUnlock(string.Empty));
        Assert.False(session.IsUnlocked);
        Assert.True(session.TryUnlock(MasterPassword));
        Assert.True(session.IsUnlocked);
        Assert.True(session.TryUnlock("anything once unlocked"));
        AssertTree(session.BuildPlan(Defaults, null, Ct));
    }

    [Theory]
    [InlineData(MremoteNgTestCrypto.DefaultPassword)]
    [InlineData(MasterPassword)]
    public void BuildPlan_FullFileEncryption(string password)
    {
        var scheme = MremoteNgScheme.Gcm(password);
        using var session = Open(Document(scheme, Tree(scheme), fullFileEncryption: true));

        Assert.True(session.Header.FullFileEncryption);
        Assert.Equal(password == MremoteNgTestCrypto.DefaultPassword, session.IsUnlocked);
        Assert.True(session.TryUnlock(password));
        AssertTree(session.BuildPlan(Defaults, null, Ct));
    }

    [Theory]
    [InlineData(MremoteNgTestCrypto.DefaultPassword)]
    [InlineData(MasterPassword)]
    public void BuildPlan_LegacyCbc(string password)
    {
        var scheme = MremoteNgScheme.Cbc(password);
        using var session = Open(Document(scheme, Tree(scheme), confVersion: "2.5", withNamespace: false));

        Assert.Equal(MremoteNgEncryption.LegacyAesCbc, session.Encryption);
        Assert.Equal(password == MremoteNgTestCrypto.DefaultPassword, session.IsUnlocked);
        Assert.True(session.TryUnlock(password));
        AssertTree(session.BuildPlan(Defaults, null, Ct));
    }

    [Fact]
    public void BuildPlan_LegacyWholeFileEncryption()
    {
        var scheme = MremoteNgScheme.Cbc();
        var inner = Document(scheme, Tree(scheme), confVersion: "2.5", withNamespace: false);
        using var session = Open(MremoteNgTestCrypto.EncryptCbc(inner, MremoteNgTestCrypto.DefaultPassword));

        Assert.True(session.IsUnlocked);
        Assert.False(session.Header.IsWholeFileEncrypted);
        Assert.Equal(2.5m, session.Header.ConfVersion);
        Assert.Equal(MremoteNgEncryption.LegacyAesCbc, session.Encryption);
        AssertTree(session.BuildPlan(Defaults, null, Ct));
    }

    [Fact]
    public void BuildPlan_LegacyWholeFileEncryption_WithMasterPassword()
    {
        var scheme = MremoteNgScheme.Cbc(MasterPassword);
        var inner = Document(scheme, Tree(scheme), confVersion: "2.5", withNamespace: false);
        using var session = Open(MremoteNgTestCrypto.EncryptCbc(inner, MasterPassword));

        Assert.False(session.IsUnlocked);
        Assert.True(session.Header.IsWholeFileEncrypted);
        Assert.Equal(MremoteNgEncryption.LegacyAesCbc, session.Encryption);
        Assert.False(session.TryUnlock("Wrong-Dummy"));
        Assert.True(session.Header.IsWholeFileEncrypted);
        Assert.True(session.TryUnlock(MasterPassword));
        Assert.Equal(2.5m, session.Header.ConfVersion);
        AssertTree(session.BuildPlan(Defaults, null, Ct));
    }

    [Fact]
    public void BuildPlan_KdfIterations5000()
    {
        var scheme = MremoteNgScheme.Gcm(iterations: 5000);
        using var session = Open(Document(scheme, Tree(scheme)));

        Assert.Equal(5000, session.Header.KdfIterations);
        Assert.True(session.IsUnlocked);
        AssertTree(session.BuildPlan(Defaults, null, Ct));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BuildPlan_Dpapi(bool fullFileEncryption)
    {
        var scheme = MremoteNgScheme.Dpapi;
        using var session = Open(Document(scheme, Tree(scheme), confVersion: "2.9", fullFileEncryption: fullFileEncryption));

        Assert.Equal(MremoteNgEncryption.Dpapi, session.Encryption);
        Assert.True(session.IsUnlocked);
        AssertTree(session.BuildPlan(Defaults, null, Ct));
    }

    [Fact]
    public void Open_DpapiOfAnotherAccount_ThrowsUnsupportedEncryption()
    {
        var scheme = MremoteNgScheme.Dpapi;
        var other = MremoteNgTestCrypto.EncryptDpapi("ThisIsNotProtected", entropy: [9, 9, 9]);

        var ex = Assert.Throws<ImportException>(() => Open(Document(scheme, Tree(scheme), confVersion: "2.9", protectedValue: other)));

        Assert.Equal(ImportErrorKind.UnsupportedEncryption, ex.Kind);
        Assert.Equal("Dpapi", ex.Detail);
    }

    // ---- Failures leave nothing behind ---------------------------------------------------------------------------

    [Theory]
    [InlineData("truncated")]
    [InlineData("mismatched")]
    public void Open_BrokenXml_ThrowsCorrupt(string damage)
    {
        var scheme = MremoteNgScheme.Gcm();
        var text = Document(scheme, Tree(scheme));
        text = damage == "truncated" ? text[..(text.Length - 40)] : text.Replace("</Node>", "</Nod>", StringComparison.Ordinal);

        var ex = Assert.Throws<ImportException>(() => Open(text));

        Assert.Equal(ImportErrorKind.Corrupt, ex.Kind);
    }

    [Fact]
    public void Open_Dtd_IsRejected()
    {
        const string Text = "<?xml version=\"1.0\"?><!DOCTYPE Connections [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;\">]>" +
            "<Connections ConfVersion=\"2.6\" Protected=\"\"><Node Name=\"&b;\" Hostname=\"h.example.test\" /></Connections>";

        var ex = Assert.Throws<ImportException>(() => Open(Text));

        Assert.Equal(ImportErrorKind.Corrupt, ex.Kind);
    }

    [Fact]
    public void Open_FileTooLarge_Throws()
    {
        var path = _temp.Combine("large.xml");
        using (var stream = File.Create(path))
        {
            stream.SetLength(MremoteNgImporter.MaxFileBytes + 1);
        }

        var ex = Assert.Throws<ImportException>(() => Importer().Open(path));

        Assert.Equal(ImportErrorKind.FileTooLarge, ex.Kind);
    }

    [Theory]
    [InlineData("")]
    [InlineData("missing.xml")]
    public void Open_MissingFile_ThrowsFileNotFound(string name)
    {
        var path = name.Length == 0 ? " " : _temp.Combine(name);

        var ex = Assert.Throws<ImportException>(() => Importer().Open(path));

        Assert.Equal(ImportErrorKind.FileNotFound, ex.Kind);
    }

    [Fact]
    public void Open_SerpentFile_ThrowsUnsupportedEncryption()
    {
        var scheme = MremoteNgScheme.Gcm();

        var ex = Assert.Throws<ImportException>(() => Open(Document(scheme, Tree(scheme), engine: "Serpent")));

        Assert.Equal(ImportErrorKind.UnsupportedEncryption, ex.Kind);
        Assert.Equal("Serpent/GCM", ex.Detail);
    }

    [Theory]
    [InlineData("full address:s:web-01.example.test", ImportErrorKind.NotSupportedFormat)]
    [InlineData("<Settings><Item /></Settings>", ImportErrorKind.NotSupportedFormat)]
    [InlineData("<Connections ConfVersion=\"1.9\" />", ImportErrorKind.UnsupportedVersion)]
    [InlineData("<Connections />", ImportErrorKind.UnsupportedVersion)]
    public void Open_NotSupportedFile_ThrowsByKind(string text, ImportErrorKind kind)
    {
        var ex = Assert.Throws<ImportException>(() => Open(text));

        Assert.Equal(kind, ex.Kind);
    }

    [Fact]
    public void Import_SourceFile_IsNotModified()
    {
        var scheme = MremoteNgScheme.Gcm(MasterPassword);
        var path = Write(Document(scheme, Tree(scheme), fullFileEncryption: true));
        var hash = SHA256.HashData(File.ReadAllBytes(path));
        var written = File.GetLastWriteTimeUtc(path);

        // mRemoteNG keeps its file open while it runs.
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            using var session = Importer().Open(path);
            Assert.True(session.TryUnlock(MasterPassword));
            session.BuildPlan(Defaults, null, Ct);
        }

        Assert.Equal(hash, SHA256.HashData(File.ReadAllBytes(path)));
        Assert.Equal(written, File.GetLastWriteTimeUtc(path));
        Assert.Single(Directory.GetFiles(_temp.Path));
    }

    // ---- Background work: progress, cancellation, size ----------------------------------------------------------

    [Fact]
    public void BuildPlan_ReportsProgressUpToTheTotal()
    {
        using var session = Open(Document(MremoteNgScheme.Gcm(), Many(120)));
        var progress = new CollectingProgress();

        session.BuildPlan(Defaults, progress, Ct);

        var reports = progress.Reports;
        Assert.Equal(new ImportProgress(0, 120), reports[0]);
        Assert.Equal(new ImportProgress(120, 120), reports[^1]);
        Assert.All(reports, report => Assert.Equal(120, report.Total));
        Assert.Equal(reports.Select(r => r.Done).Order(), reports.Select(r => r.Done));
    }

    [Fact]
    public void BuildPlan_NoPasswords_ReportsZeroOfZero()
    {
        using var session = Open(Document(MremoteNgScheme.Gcm(), Connection("a", ("Hostname", "a.example.test"))));
        var progress = new CollectingProgress();

        session.BuildPlan(Defaults, progress, Ct);

        Assert.Equal([new ImportProgress(0, 0)], progress.Reports);
    }

    [Fact]
    public void BuildPlan_CancelledBeforeStart_Throws()
    {
        var scheme = MremoteNgScheme.Gcm();
        using var session = Open(Document(scheme, Tree(scheme)));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => session.BuildPlan(Defaults, null, cancellation.Token));
    }

    [Fact]
    public void BuildPlan_CancelledWhileDecrypting_Throws()
    {
        using var session = Open(Document(MremoteNgScheme.Gcm(), Many(200)));
        using var cancellation = new CancellationTokenSource();
        var progress = new CollectingProgress(report =>
        {
            if (report.Done > 0)
            {
                cancellation.Cancel();
            }
        });

        Assert.ThrowsAny<OperationCanceledException>(() => session.BuildPlan(Defaults, progress, cancellation.Token));
        Assert.True(progress.Reports[^1].Done < 200);
    }

    [Fact]
    public void BuildPlan_2000Connections_FinishesWithinLooseLimit()
    {
        using var session = Open(Document(MremoteNgScheme.Gcm(), Many(2000)));
        var stopwatch = Stopwatch.StartNew();

        var plan = session.BuildPlan(Defaults, null, Ct);

        stopwatch.Stop();
        Assert.Equal(2000, plan.Connections);
        Assert.Equal(2000, plan.SecretsImported);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(60), $"BuildPlan took {stopwatch.Elapsed}.");
    }

    // ---- Content ---------------------------------------------------------------------------------------------------

    [Fact]
    public void BuildPlan_UndecryptablePassword_WarnsAndContinues()
    {
        var scheme = MremoteNgScheme.Gcm();
        var broken = Convert.FromBase64String(scheme.Encrypt(DummySecrets.Password));
        broken[^1] ^= 0x01;
        var body = Connection("a", ("Hostname", "a.example.test"), ("Username", "dummy-a"), ("Password", Convert.ToBase64String(broken))) +
            Connection("b", ("Hostname", "b.example.test"), ("Username", "dummy-b"), ("Password", scheme.Encrypt(DummySecrets.Password)));
        using var session = Open(Document(scheme, body));

        var plan = session.BuildPlan(Defaults, null, Ct);

        var a = Assert.IsType<ConnectionNode>(plan.Nodes[0]);
        var b = Assert.IsType<ConnectionNode>(plan.Nodes[1]);
        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = "dummy-a" }, a.Settings.Credentials);
        Assert.Equal(DummySecrets.Password, _protector.Unprotect(b.Settings.Credentials!.Password!));
        Assert.Contains(new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.PasswordNotImported, "a", "Password"), plan.Issues);
        Assert.Equal(1, plan.SecretsImported);
    }

    [Fact]
    public void BuildPlan_NewerConfVersion_WarnsAndImports()
    {
        using var session = Open(Document(MremoteNgScheme.Gcm(), Connection("a", ("Hostname", "a.example.test")), confVersion: "3.0"));

        var plan = session.BuildPlan(Defaults, null, Ct);

        Assert.Equal(new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.NewerFormat, string.Empty), plan.Issues[0]);
        Assert.Equal(1, plan.Connections);
    }

    [Fact]
    public void BuildPlan_PlanCommitsToTheCatalog()
    {
        var scheme = MremoteNgScheme.Gcm();
        using var session = Open(Document(scheme, Tree(scheme)));
        var plan = session.BuildPlan(Defaults, null, Ct).WithRootFolder("mRemoteNG 가져오기");
        var catalog = new ConnectionCatalog(new JsonConnectionStore(_temp.Combine("data", "connections.json")));
        catalog.Load();

        var commit = catalog.AddImported(plan, null);

        Assert.Equal(3, commit.Connections);
        Assert.Equal(2, commit.Folders);
        var connections = catalog.CreateSnapshot().Nodes.OfType<ConnectionNode>().ToArray();
        var db = connections.Single(node => node.Name == "db-01");
        var resolved = catalog.Resolve(db.Id);
        Assert.Equal("dummy-db", resolved.Credentials.UserName);
        Assert.Equal(DummySecrets.Password, _protector.Unprotect(resolved.Credentials.Password!));
        var web = connections.Single(node => node.Name == "web-01");
        Assert.Equal(DummySecrets.ProfilePassword, _protector.Unprotect(catalog.Resolve(web.Id).Credentials.Password!));
    }

    [Fact]
    public void BuildPlan_SkippedConnectionPasswords_AreNeverDecrypted()
    {
        var scheme = MremoteNgScheme.Gcm();
        using var session = Open(Document(scheme, Tree(scheme)));

        session.BuildPlan(Defaults, null, Ct);

        Assert.Contains(DummySecrets.Password, _protector.Seen);
        Assert.DoesNotContain(SshPassword, _protector.Seen);
    }

    [Fact]
    public void Session_LogsNoSecretsOrHosts()
    {
        var logger = new ListLogger<MremoteNgImporter>();
        var scheme = MremoteNgScheme.Gcm(MasterPassword);
        using (var session = Importer(logger).Open(Write(Document(scheme, Tree(scheme)))))
        {
            Assert.False(session.TryUnlock("Wrong-Dummy"));
            Assert.True(session.TryUnlock(MasterPassword));
            session.BuildPlan(Defaults, null, Ct);
        }

        var log = string.Join('\n', logger.Messages);
        Assert.Contains("mRemoteNG import plan built", log, StringComparison.Ordinal);
        foreach (var secret in new[] { MasterPassword, "Wrong-Dummy", DummySecrets.Password, DummySecrets.ProfilePassword, SshPassword, "example.test", "dummy-" })
        {
            Assert.DoesNotContain(secret, log, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Dispose_ClearsTheSessionAndBlocksUse()
    {
        var scheme = MremoteNgScheme.Gcm();
        var session = Open(Document(scheme, Tree(scheme)));

        session.Dispose();

        Assert.False(session.IsUnlocked);
        Assert.Throws<ObjectDisposedException>(() => session.TryUnlock(MasterPassword));
        Assert.Throws<ObjectDisposedException>(() => session.BuildPlan(Defaults, null, Ct));
    }

    // ---- Helpers ---------------------------------------------------------------------------------------------------

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// 운영 (user, domain, password) → web-01 (inherits user, domain, password), db-01 (own, port 3390), ssh-01 (SSH2,
    /// skipped); top-level jump (no credentials).
    /// </summary>
    private static string Tree(MremoteNgScheme scheme) =>
        Container(
            "운영",
            Connection("web-01", ("Hostname", "web-01.example.test"), ("Protocol", "RDP"), ("InheritUsername", "true"), ("InheritDomain", "true"), ("InheritPassword", "true")) +
            Connection("db-01", ("Hostname", "192.0.2.10"), ("Port", "3390"), ("Protocol", "RDP"), ("Username", "dummy-db"), ("Password", scheme.Encrypt(DummySecrets.Password))) +
            Connection("ssh-01", ("Hostname", "ssh.example.test"), ("Protocol", "SSH2"), ("Password", scheme.Encrypt(SshPassword))),
            ("Username", "dummy-admin"),
            ("Domain", "EXAMPLE"),
            ("Password", scheme.Encrypt(DummySecrets.ProfilePassword))) +
        Connection("jump", ("Hostname", "jump.example.test"), ("Protocol", "RDP"));

    /// <summary><paramref name="count"/> top-level connections with distinct GCM passwords (one key, many nonces: fast to write).</summary>
    private static string Many(int count)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var key = MremoteNgTestCrypto.DeriveGcmKey(MremoteNgTestCrypto.DefaultPassword, salt, 1000);
        return string.Concat(Enumerable.Range(0, count).Select(i => Connection(
            $"srv-{i}",
            ("Hostname", $"srv-{i}.example.test"),
            ("Password", MremoteNgTestCrypto.EncryptGcmWithKey($"Dummy-{i}-Pa55", key, salt)))));
    }

    private void AssertTree(ImportPlan plan)
    {
        Assert.Equal(ImportSource.MremoteNg, plan.Source);
        Assert.Equal(["운영", "web-01", "db-01", "jump"], plan.Nodes.Select(node => node.Name));
        var folder = Assert.IsType<FolderNode>(plan.Nodes[0]);
        var web = Assert.IsType<ConnectionNode>(plan.Nodes[1]);
        var db = Assert.IsType<ConnectionNode>(plan.Nodes[2]);
        var jump = Assert.IsType<ConnectionNode>(plan.Nodes[3]);
        Assert.Equal(new Guid?[] { null, folder.Id, folder.Id, null }, plan.Nodes.Select(node => node.ParentId));
        Assert.Equal([0, 0, 1, 1], plan.Nodes.Select(node => node.Order));

        var folderCredentials = folder.Settings.Credentials!;
        Assert.Equal((CredentialMode.Direct, "dummy-admin", "EXAMPLE"), (folderCredentials.Mode, folderCredentials.UserName, folderCredentials.Domain));
        Assert.Equal(DummySecrets.ProfilePassword, _protector.Unprotect(folderCredentials.Password!));
        Assert.Null(web.Settings.Credentials);
        Assert.Equal(("web-01.example.test", 3389), (web.Host, web.Port));
        var dbCredentials = db.Settings.Credentials!;
        Assert.Equal((CredentialMode.Direct, "dummy-db", (string?)null), (dbCredentials.Mode, dbCredentials.UserName, dbCredentials.Domain));
        Assert.Equal(DummySecrets.Password, _protector.Unprotect(dbCredentials.Password!));
        Assert.Equal(("192.0.2.10", 3390), (db.Host, db.Port));
        Assert.Null(jump.Settings.Credentials);

        Assert.Equal([new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.NotRdp, "운영 / ssh-01", "SSH2")], plan.Issues);
        Assert.Equal(2, plan.SecretsImported);
    }

    private MremoteNgImporter Importer(ILogger<MremoteNgImporter>? logger = null) => new(_protector, logger);

    private IMremoteNgImportSession Open(string text) => Importer().Open(Write(text));

    private string Write(string text)
    {
        var path = _temp.Combine("confCons.xml");
        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return path;
    }

    /// <summary>DPAPI protector that records what it protected (test memory only, dummy values).</summary>
    private sealed class RecordingProtector : ICredentialProtector
    {
        private readonly DpapiCredentialProtector _inner = new();
        private readonly ConcurrentBag<string> _seen = [];

        public IReadOnlyCollection<string> Seen => _seen;

        public ProtectedSecret Protect(string plain)
        {
            _seen.Add(plain);
            return _inner.Protect(plain);
        }

        public string Unprotect(ProtectedSecret secret) => _inner.Unprotect(secret);
    }

    /// <summary>Synchronous progress (Progress&lt;T&gt; would post to a context).</summary>
    private sealed class CollectingProgress(Action<ImportProgress>? onReport = null) : IProgress<ImportProgress>
    {
        private readonly Lock _gate = new();
        private readonly List<ImportProgress> _reports = [];

        public IReadOnlyList<ImportProgress> Reports
        {
            get
            {
                lock (_gate)
                {
                    return [.. _reports];
                }
            }
        }

        public void Report(ImportProgress value)
        {
            lock (_gate)
            {
                _reports.Add(value);
            }

            onReport?.Invoke(value);
        }
    }
}
