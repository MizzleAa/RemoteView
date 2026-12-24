using System.Text;
using RemoteView.Core.Formats;
using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Core.Services;
using RemoteView.Infrastructure.Import;
using RemoteView.Infrastructure.Security;

namespace RemoteView.Infrastructure.Tests;

/// <summary>CM-10: reading and writing .rdp files (M4 D10). Files live in a temporary folder only.</summary>
public sealed class RdpFileServiceTests : IDisposable
{
    private static readonly InheritedSettings Defaults = InheritanceResolver.ResolveInherited(null, SettingsSet.Default, _ => null);

    private readonly TempDirectory _temp = new();
    private readonly RdpFileService _service = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("utf-16le-bom")]
    [InlineData("utf-16be-bom")]
    [InlineData("utf-8-bom")]
    [InlineData("utf-8")]
    [InlineData("utf-16le")]
    public void Import_ReadsUtf16Utf8AndAnsi_UnicodeCases(string encoding)
    {
        const string Text = "full address:s:web-01.example.test:3390\r\nusername:s:관리자\r\nprompt for credentials:i:1\r\n";
        var path = _temp.Combine("서버 01.rdp");
        File.WriteAllBytes(path, encoding switch
        {
            "utf-16le-bom" => [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(Text)],
            "utf-16be-bom" => [.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes(Text)],
            "utf-8-bom" => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(Text)],
            "utf-8" => Encoding.UTF8.GetBytes(Text),
            "utf-16le" => Encoding.Unicode.GetBytes(Text),
            _ => throw new ArgumentOutOfRangeException(nameof(encoding)),
        });

        var plan = _service.Import([path], Defaults);

        var connection = Assert.IsType<ConnectionNode>(Assert.Single(plan.Nodes));
        Assert.Equal("서버 01", connection.Name);
        Assert.Equal("web-01.example.test", connection.Host);
        Assert.Equal(3390, connection.Port);
        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = "관리자" }, connection.Settings.Credentials);
        Assert.Empty(plan.Issues);
    }

    [Fact]
    public void Import_ReadsUtf16Utf8AndAnsi_AnsiCase()
    {
        var sample = TextFileReaderTests.AnsiSample();
        if (sample is null)
        {
            Assert.Skip("The system ANSI code page has no character that is invalid UTF-8.");
        }

        var path = _temp.Combine("ansi.rdp");
        File.WriteAllBytes(path, TextFileReader.Ansi.GetBytes($"full address:s:web-01.example.test\r\nusername:s:{sample}\r\n"));

        var connection = Assert.IsType<ConnectionNode>(Assert.Single(_service.Import([path], Defaults).Nodes));

        Assert.Equal(sample, connection.Settings.Credentials!.UserName);
    }

    [Fact]
    public void Import_SeveralFiles_KeepsFileOrderNamesAndPaths()
    {
        var b = Write("b-server.rdp", "full address:s:b.example.test\r\nscreen mode id:i:2");
        var a = Write("a-server.rdp", "full address:s:a.example.test");

        var plan = _service.Import([b, a], Defaults);

        Assert.Equal(ImportSource.RdpFile, plan.Source);
        Assert.Equal(["b-server", "a-server"], plan.Nodes.Select(n => n.Name));
        Assert.Equal([0, 1], plan.Nodes.Select(n => n.Order));
        Assert.All(plan.Nodes, node => Assert.Null(node.ParentId));
        Assert.Equal([new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.FullScreenStartIgnored, "b-server.rdp")], plan.Issues);
        Assert.Equal(0, plan.SecretsImported);
        Assert.Equal(2, plan.Connections);
    }

    [Fact]
    public void Import_MissingFullAddress_IsSkipped()
    {
        var empty = Write("empty.rdp", "screen mode id:i:1\r\nusername:s:dummy-user");
        var ok = Write("ok.rdp", "full address:s:ok.example.test");

        var plan = _service.Import([empty, ok], Defaults);

        Assert.Equal(["ok"], plan.Nodes.Select(n => n.Name));
        Assert.Equal([new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.MissingHost, "empty.rdp")], plan.Issues);
        Assert.Equal(1, plan.Skipped);
    }

    [Fact]
    public void Import_UnreadableFiles_AreSkippedAndTheRestContinue()
    {
        var tooLarge = _temp.Combine("large.rdp");
        File.WriteAllBytes(tooLarge, Encoding.ASCII.GetBytes("full address:s:x.example.test\r\n" + new string('#', (int)RdpFileService.MaxFileBytes)));
        var atLimit = _temp.Combine("limit.rdp");
        var line = "full address:s:limit.example.test\r\n";
        File.WriteAllBytes(atLimit, Encoding.ASCII.GetBytes(line + new string('#', (int)RdpFileService.MaxFileBytes - line.Length)));
        var folder = _temp.Combine("folder.rdp");
        Directory.CreateDirectory(folder);
        var ok = Write("ok.rdp", "full address:s:ok.example.test");

        var plan = _service.Import([_temp.Combine("missing.rdp"), tooLarge, atLimit, folder, "  ", ok], Defaults);

        Assert.Equal(["limit", "ok"], plan.Nodes.Select(n => n.Name));
        Assert.Equal(
            [
                new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.UnreadableFile, "missing.rdp", "FileNotFound"),
                new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.UnreadableFile, "large.rdp", "FileTooLarge"),
                new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.UnreadableFile, "folder.rdp", "Unreadable"),
                new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.UnreadableFile, string.Empty, "FileNotFound"),
            ],
            plan.Issues);
    }

    [Fact]
    public void Import_PasswordKey_IsNotImportedAndWarns()
    {
        var path = Write("saved.rdp", "full address:s:web-01.example.test\r\nusername:s:dummy-user\r\npassword 51:b:01000000D08C9DDF0115D1118C7A00C04FC297EB");

        var plan = _service.Import([path], Defaults);

        var connection = Assert.IsType<ConnectionNode>(Assert.Single(plan.Nodes));
        Assert.Null(connection.Settings.Credentials!.Password);
        Assert.Equal(0, plan.SecretsImported);
        Assert.Equal([new ImportIssue(ImportIssueSeverity.Warning, ImportIssueKind.PasswordNotImported, "saved.rdp")], plan.Issues);
    }

    [Fact]
    public void Import_SourceFile_IsNotModified()
    {
        var path = Write("keep.rdp", "full address:s:web-01.example.test\r\nscreen mode id:i:2");
        var before = File.ReadAllBytes(path);
        var writeTime = File.GetLastWriteTimeUtc(path);

        _service.Import([path], Defaults);

        Assert.Equal(before, File.ReadAllBytes(path));
        Assert.Equal(writeTime, File.GetLastWriteTimeUtc(path));
        Assert.Equal(["keep.rdp"], Directory.GetFiles(_temp.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void Export_WritesUtf16LeBomCrlf()
    {
        var path = _temp.Combine("web-01.rdp");

        _service.Export(Resolved(Connection()), path);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal(new byte[] { 0xFF, 0xFE }, bytes[..2]);
        var text = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        Assert.EndsWith("\r\n", text, StringComparison.Ordinal);
        Assert.Equal(text.Split('\n').Length - 1, text.Split("\r\n").Length - 1);
        Assert.DoesNotContain("\r\r", text, StringComparison.Ordinal);
        Assert.StartsWith("full address:s:web-01.example.test:3390\r\n", text, StringComparison.Ordinal);
        Assert.Contains("\r\nscreen mode id:i:1\r\n", text, StringComparison.Ordinal);
        Assert.Contains("\r\nauthentication level:i:2\r\n", text, StringComparison.Ordinal);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Fact]
    public void Export_StoredPassword_FileHasNoPassword()
    {
        var protector = new DpapiCredentialProtector();
        var secret = protector.Protect(DummySecrets.Password);
        var connection = Connection() with
        {
            Settings = new SettingsOverrides
            {
                Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user", Password = secret },
                Gateway = new GatewaySettings
                {
                    Usage = GatewayUsage.Always,
                    Host = "gw.example.test",
                    Credentials = GatewayCredentials.Separate,
                    UserName = "dummy-gw",
                    Password = protector.Protect(DummySecrets.GatewayPassword),
                },
            },
        };
        var path = _temp.Combine("with-password.rdp");

        _service.Export(Resolved(connection), path);

        DummySecrets.AssertFileHasNoPlaintext(path, DummySecrets.Password, DummySecrets.GatewayPassword);
        var text = Encoding.Unicode.GetString(File.ReadAllBytes(path));
        Assert.DoesNotContain("password", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(secret.Data, text, StringComparison.Ordinal);
        Assert.Contains("username:s:dummy-user", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Export_ThenImport_RoundTrips()
    {
        var connection = Connection() with
        {
            Settings = new SettingsOverrides
            {
                Credentials = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-user", Domain = "EXAMPLE" },
                Display = new DisplaySettings { SizeMode = DisplaySizeMode.Fixed, Width = 1600, Height = 900, ColorDepth = ColorDepth.Bpp24, ResizeMode = ResizeMode.SmartSizing },
                Resources = ResourceSettings.Default with { Drives = DriveRedirection.All, Audio = AudioPlayback.Remote },
                Security = SecuritySettings.Default with { AdminSession = true },
            },
        };
        var path = _temp.Combine("운영 web-01.rdp");

        _service.Export(Resolved(connection), path);
        var imported = Assert.IsType<ConnectionNode>(Assert.Single(_service.Import([path], Defaults).Nodes));

        Assert.Equal("운영 web-01", imported.Name);
        Assert.Equal(connection.Host, imported.Host);
        Assert.Equal(connection.Port, imported.Port);
        Assert.Equal(connection.Settings, imported.Settings);
    }

    [Fact]
    public void Export_ExistingFile_IsReplacedWithoutLeftovers()
    {
        var path = _temp.Combine("existing.rdp");
        File.WriteAllText(path, "old content");

        _service.Export(Resolved(Connection()), path);

        Assert.StartsWith("full address:s:", Encoding.Unicode.GetString(File.ReadAllBytes(path)[2..]), StringComparison.Ordinal);
        Assert.Equal(["existing.rdp"], Directory.GetFiles(_temp.Path).Select(Path.GetFileName));
    }

    [Fact]
    public void Export_InvalidArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => _service.Export(null!, _temp.Combine("x.rdp")));
        Assert.Throws<ArgumentException>(() => _service.Export(Resolved(Connection()), " "));
        Assert.Throws<ArgumentNullException>(() => _service.Import(null!, Defaults));
        Assert.Throws<ArgumentNullException>(() => _service.Import([], null!));
    }

    [Theory]
    [InlineData("web-01", "web-01.rdp")]
    [InlineData("운영 서버 (복사본)", "운영 서버 (복사본).rdp")]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j", "a_b_c_d_e_f_g_h_i_j.rdp")]
    [InlineData("tab\tname", "tab_name.rdp")]
    [InlineData("  padded  ", "padded.rdp")]
    [InlineData("dots...", "dots.rdp")]
    [InlineData("", "connection.rdp")]
    [InlineData("   ", "connection.rdp")]
    [InlineData("...", "connection.rdp")]
    [InlineData("CON", "CON_.rdp")]
    [InlineData("com1", "com1_.rdp")]
    [InlineData("nul.server", "nul_.server.rdp")]
    [InlineData("console", "console.rdp")]
    public void GetDefaultFileName_MakesAUsableFileName(string connectionName, string expected)
    {
        Assert.Equal(expected, RdpFileService.GetDefaultFileName(connectionName));
    }

    [Fact]
    public void GetDefaultFileName_LongName_IsShortened()
    {
        var name = RdpFileService.GetDefaultFileName(new string('x', 300));

        Assert.True(name.Length <= 255);
        Assert.EndsWith(".rdp", name, StringComparison.Ordinal);
        var path = _temp.Combine(name);
        File.WriteAllText(path, "ok");
        Assert.True(File.Exists(path));
    }

    private static ConnectionNode Connection() =>
        new() { Id = Guid.NewGuid(), Name = "web-01", Host = "web-01.example.test", Port = 3390 };

    private static ResolvedConnection Resolved(ConnectionNode connection) => InheritanceResolver.Resolve(connection, SettingsSet.Default, _ => null);

    private string Write(string fileName, string text)
    {
        var path = _temp.Combine(fileName);
        File.WriteAllText(path, text, new UnicodeEncoding(bigEndian: false, byteOrderMark: true));
        return path;
    }
}
