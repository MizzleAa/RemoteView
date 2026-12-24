using System.Text;
using RemoteView.Core.Formats;
using RemoteView.Core.Import;

namespace RemoteView.Core.Tests;

/// <summary>CM-09: reading confCons.xml text (docs/plans/M4.md §4.3, appendix A.1, R4, R5). Synthetic text only.</summary>
public sealed class MremoteNgXmlTests
{
    private const string Declaration = "<?xml version=\"1.0\" encoding=\"utf-8\"?>";

    // ---- ReadHeader ----------------------------------------------------------------------------------------------

    [Fact]
    public void ReadHeader_V26WithNamespace_ReadsRootAttributes()
    {
        const string Text = Declaration + "<mrng:Connections xmlns:mrng=\"http://mremoteng.org\" Name=\"Connections\" Export=\"false\" " +
            "EncryptionEngine=\"AES\" BlockCipherMode=\"GCM\" KdfIterations=\"5000\" FullFileEncryption=\"true\" Protected=\"QUJD\" ConfVersion=\"2.9\" />";

        var header = MremoteNgXml.ReadHeader(Text);

        Assert.Equal(new MremoteNgHeader(2.9m, false, "AES", "GCM", 5000, true, null, "QUJD"), header);
        Assert.True(header.HasEncryptedBody);
    }

    [Fact]
    public void ReadHeader_WithoutNamespace_ReadsAttributes()
    {
        const string Text = Declaration + "<Connections Name=\"Connections\" Export=\"False\" Protected=\"QUJD\" ConfVersion=\"2.5\"><Node Name=\"a\" /></Connections>";

        var header = MremoteNgXml.ReadHeader(Text);

        Assert.Equal(new MremoteNgHeader(2.5m, false, null, null, 0, false, null, "QUJD"), header);
        Assert.False(header.HasEncryptedBody);
    }

    [Theory]
    [InlineData("2.6", "2.6")]
    [InlineData("2,6", "2.6")]
    [InlineData(" 2.8 ", "2.8")]
    [InlineData("2", "2")]
    [InlineData("3.0", "3.0")]
    public void ReadHeader_ConfVersion_AcceptsPointOrComma(string value, string expected)
    {
        var header = MremoteNgXml.ReadHeader(Root($"ConfVersion=\"{value}\""));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), header.ConfVersion);
    }

    [Theory]
    [InlineData("FullFileEncryption=\"True\"", true)]
    [InlineData("FullFileEncryption=\"true\"", true)]
    [InlineData("FullFileEncryption=\" TRUE \"", true)]
    [InlineData("FullFileEncryption=\"False\"", false)]
    [InlineData("FullFileEncryption=\"yes\"", false)]
    [InlineData("", false)]
    public void ReadHeader_FullFileEncryption_ReadsBoolInAnyCase(string attribute, bool expected)
    {
        Assert.Equal(expected, MremoteNgXml.ReadHeader(Root("ConfVersion=\"2.6\" " + attribute)).FullFileEncryption);
    }

    [Theory]
    [InlineData("KdfIterations=\"5000\"", 5000)]
    [InlineData("KdfIterations=\" 1000 \"", 1000)]
    [InlineData("", 0)]
    [InlineData("KdfIterations=\"abc\"", 0)]
    [InlineData("KdfIterations=\"-5\"", 0)]
    [InlineData("KdfIterations=\"99999999999\"", int.MaxValue)]
    public void ReadHeader_KdfIterations_ParsesOrDefaults(string attribute, int expected)
    {
        Assert.Equal(expected, MremoteNgXml.ReadHeader(Root("ConfVersion=\"2.6\" " + attribute)).KdfIterations);
    }

    [Fact]
    public void ReadHeader_DpapiKeyProtection_IsRead()
    {
        Assert.Equal("Dpapi", MremoteNgXml.ReadHeader(Root("ConfVersion=\"2.9\" KeyProtection=\"Dpapi\"")).KeyProtection);
    }

    [Theory]
    [InlineData("qqv8WEdruAEzSfdnPZMQ8w5cLhsl55V/Vu6h81Ucv7s=")]
    [InlineData("  qqv8WEdruAEzSfdnPZMQ8w5c\r\nLhsl55V/Vu6h81Ucv7s=\r\n")]
    [InlineData("qqv8WEdruAEzSfdnPZMQ8w5cLhsl55V/Vu6h81Ucv7sAAAAAAAAAAAAAAAAAAAAA")]
    public void ReadHeader_WholeFileEncrypted_ReturnsMarkerHeader(string text)
    {
        var header = MremoteNgXml.ReadHeader(text);

        Assert.Same(MremoteNgHeader.WholeFileEncrypted, header);
        Assert.True(header.IsWholeFileEncrypted);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \r\n")]
    [InlineData("\uFEFF")]
    [InlineData("full address:s:web-01.example.test")]
    [InlineData("abc")]
    [InlineData("QUJDREVG")]
    [InlineData("qqv8WEdruAEzSfdnPZMQ8w5cLhsl55V/Vu6h81Ucv7s")]
    [InlineData("qqv8WEdruAEzSfdnPZMQ8w5cLhsl55V/Vu6h81Ucv7s=AAA")]
    [InlineData("qqv8WEdruAEzSfdnPZMQ8w5cLhsl55V/Vu6h81Ucv7sAAAA")]
    [InlineData("<Settings Version=\"1\" />")]
    [InlineData("<?xml version=\"1.0\"?><rdp />")]
    public void ReadHeader_NotAConnectionFile_ThrowsNotSupportedFormat(string text)
    {
        var ex = Assert.Throws<ImportException>(() => MremoteNgXml.ReadHeader(text));

        Assert.Equal(ImportErrorKind.NotSupportedFormat, ex.Kind);
    }

    [Theory]
    [InlineData("ConfVersion=\"1.9\"", "1.9")]
    [InlineData("ConfVersion=\"0.5\"", "0.5")]
    [InlineData("", null)]
    public void ReadHeader_VersionBelow2_ThrowsUnsupportedVersion(string attribute, string? detail)
    {
        var ex = Assert.Throws<ImportException>(() => MremoteNgXml.ReadHeader(Root(attribute)));

        Assert.Equal(ImportErrorKind.UnsupportedVersion, ex.Kind);
        Assert.Equal(detail, ex.Detail);
    }

    [Fact]
    public void ReadHeader_VersionNotANumber_ThrowsCorrupt()
    {
        var ex = Assert.Throws<ImportException>(() => MremoteNgXml.ReadHeader(Root("ConfVersion=\"two\"")));

        Assert.Equal(ImportErrorKind.Corrupt, ex.Kind);
    }

    [Theory]
    [InlineData("<!DOCTYPE Connections [<!ENTITY x \"x\">]><Connections ConfVersion=\"2.6\">&x;</Connections>")]
    [InlineData("<!DOCTYPE Connections SYSTEM \"file:///c:/windows/win.ini\"><Connections ConfVersion=\"2.6\" />")]
    [InlineData("<!DOCTYPE lolz [<!ENTITY a \"aaaaaaaaaa\"><!ENTITY b \"&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;\"><!ENTITY c \"&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;\">]><Connections ConfVersion=\"2.6\" Name=\"&c;\" />")]
    public void ReadHeader_Dtd_IsRejected(string body)
    {
        var ex = Assert.Throws<ImportException>(() => MremoteNgXml.ReadHeader(Declaration + body));

        Assert.Equal(ImportErrorKind.Corrupt, ex.Kind);
    }

    [Fact]
    public void ReadHeader_BrokenRoot_ThrowsCorruptWithLineNumber()
    {
        var ex = Assert.Throws<ImportException>(() => MremoteNgXml.ReadHeader(Declaration + "\r\n<Connections ConfVersion=\"2.6\" Protected=\"x></Connections>"));

        Assert.Equal(ImportErrorKind.Corrupt, ex.Kind);
        Assert.StartsWith("line ", ex.Detail, StringComparison.Ordinal);
        Assert.Null(ex.InnerException);
    }

    [Fact]
    public void ReadHeader_ByteOrderMarkAndLeadingSpace_AreIgnored()
    {
        Assert.Equal(2.6m, MremoteNgXml.ReadHeader("\uFEFF \r\n" + Root("ConfVersion=\"2.6\"")).ConfVersion);
    }

    [Fact]
    public void ReadHeader_TooLarge_ThrowsFileTooLarge()
    {
        var text = Root("ConfVersion=\"2.6\"") + new string(' ', MremoteNgXml.MaxDocumentCharacters);

        var ex = Assert.Throws<ImportException>(() => MremoteNgXml.ReadHeader(text));

        Assert.Equal(ImportErrorKind.FileTooLarge, ex.Kind);
    }

    [Fact]
    public void Header_ToString_MasksProtected()
    {
        var header = new MremoteNgHeader(2.6m, false, "AES", "GCM", 1000, false, null, "8LmIO3+MWBY0zTmfjfOEdCGx");

        var text = header.ToString();

        Assert.DoesNotContain("8LmIO3", text, StringComparison.Ordinal);
        Assert.Contains("Protected = ********", text, StringComparison.Ordinal);
        Assert.Contains("ConfVersion = 2.6", text, StringComparison.Ordinal);
    }

    // ---- ReadNodes -----------------------------------------------------------------------------------------------

    [Fact]
    public void ReadNodes_ContainersAndConnections_KeepTreeOrderAndTypes()
    {
        var nodes = Read(
            "<Node Name=\"A\" Type=\"Container\"><Node Name=\"a1\" Type=\"Connection\" /><Node Name=\"B\" Type=\"container\"><Node Name=\"b1\" /></Node>" +
            "<Node Name=\"a2\" Type=\"Unknown\" /></Node><Node Name=\"top\" Type=\"Connection\" />");

        Assert.Equal(["A", "top"], nodes.Select(n => n.Name));
        Assert.True(nodes[0].IsContainer);
        Assert.False(nodes[1].IsContainer);
        Assert.Equal(["a1", "B", "a2"], nodes[0].Children.Select(n => n.Name));
        Assert.Equal([false, true, false], nodes[0].Children.Select(n => n.IsContainer));
        Assert.Equal("b1", Assert.Single(nodes[0].Children[1].Children).Name);
    }

    [Fact]
    public void ReadNodes_NodesBelowAConnection_AreIgnored()
    {
        var nodes = Read("<Node Name=\"c\" Type=\"Connection\"><Node Name=\"stray\" Type=\"Connection\" /><PluginData>x</PluginData></Node><Node Name=\"d\" />");

        Assert.Equal(["c", "d"], nodes.Select(n => n.Name));
        Assert.Empty(nodes[0].Children);
    }

    [Fact]
    public void ReadNodes_OtherElements_AreSkipped()
    {
        var nodes = Read("<Extra><Node Name=\"hidden\" /></Extra><!-- comment --><Node Name=\"A\" Type=\"Container\"><Other /><Node Name=\"a\" /></Node>");

        var folder = Assert.Single(nodes);
        Assert.Equal("a", Assert.Single(folder.Children).Name);
    }

    [Fact]
    public void ReadNodes_Attributes_KeepWhitelistOnly()
    {
        var node = Assert.Single(Read(
            "<Node Name=\"a\" Type=\"Connection\" Hostname=\"h.example.test\" Password=\"QUJD\" ConnectToConsole=\"true\" InheritUseConsoleSession=\"true\" " +
            "Icon=\"mRemoteNG\" VNCProxyPassword=\"QUJD\" InheritIcon=\"true\" Descr=\"d\" InheritDescription=\"true\" StartProgram=\"x\" />"));

        Assert.Equal(
            ["ConnectToConsole", "Descr", "Hostname", "InheritDescription", "InheritUseConsoleSession", "Password", "StartProgram"],
            node.Attributes.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("h.example.test", node.Get("Hostname"));
        Assert.Null(node.Get("Icon"));
    }

    [Fact]
    public void ReadNodes_AttributeNames_IgnoreCaseAndPreferExactSpelling()
    {
        var node = Assert.Single(Read("<Node name=\"lower\" type=\"container\" hostname=\"lower.example.test\" HOSTNAME=\"upper.example.test\" Port=\"3390\" />"));

        Assert.Equal("lower", node.Name);
        Assert.True(node.IsContainer);
        Assert.Equal("3390", node.Get("port"));
        Assert.Contains(node.Get("Hostname"), new[] { "lower.example.test", "upper.example.test" });

        var exact = Assert.Single(Read("<Node hostname=\"lower.example.test\" Hostname=\"exact.example.test\" HOSTNAME=\"upper.example.test\" />"));
        Assert.Equal("exact.example.test", exact.Get("Hostname"));
    }

    [Fact]
    public void ReadNodes_MissingName_IsEmpty()
    {
        Assert.Equal(string.Empty, Assert.Single(Read("<Node Hostname=\"h.example.test\" />")).Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<Node Name=\"x\" />")]
    public void ReadNodes_EmptyOrSelfClosingRoot(string body)
    {
        var self = MremoteNgXml.ReadNodes(Declaration + "<Connections ConfVersion=\"2.6\" />", NoBody);
        var nodes = Read(body);

        Assert.Empty(self);
        Assert.Equal(body.Length == 0 ? 0 : 1, nodes.Count);
    }

    [Fact]
    public void ReadNodes_FullFileEncryption_DecryptsBodyWithCallback()
    {
        string? received = null;
        var xml = Declaration + "<mrng:Connections xmlns:mrng=\"http://mremoteng.org\" FullFileEncryption=\"True\" ConfVersion=\"2.6\">  ZW5jcnlwdGVk  </mrng:Connections>";

        var nodes = MremoteNgXml.ReadNodes(xml, body =>
        {
            received = body;
            return "<Node Name=\"A\" Type=\"Container\"><Node Name=\"a\" /></Node><Node Name=\"b\" />";
        });

        Assert.Equal("ZW5jcnlwdGVk", received);
        Assert.Equal(["A", "b"], nodes.Select(n => n.Name));
        Assert.Equal("a", Assert.Single(nodes[0].Children).Name);
    }

    [Fact]
    public void ReadNodes_FullFileEncryptionBefore26_ReadsChildrenAndIgnoresText()
    {
        var called = false;
        var xml = Declaration + "<Connections FullFileEncryption=\"true\" ConfVersion=\"2.5\">text<Node Name=\"a\" /></Connections>";

        var nodes = MremoteNgXml.ReadNodes(xml, body =>
        {
            called = true;
            return body;
        });

        Assert.False(called);
        Assert.Equal("a", Assert.Single(nodes).Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void ReadNodes_FullFileEncryptionEmptyBody_ReturnsNoNodesWithoutCallback(string body)
    {
        var xml = Declaration + $"<Connections FullFileEncryption=\"true\" ConfVersion=\"2.6\">{body}</Connections>";

        var nodes = MremoteNgXml.ReadNodes(xml, NoBody);

        Assert.Empty(nodes);
    }

    [Fact]
    public void ReadNodes_BodyCallbackFails_PropagatesItsImportException()
    {
        var xml = Declaration + "<Connections FullFileEncryption=\"true\" ConfVersion=\"2.6\">QUJD</Connections>";
        var expected = new ImportException(ImportErrorKind.Corrupt, "body", "FullFileEncryption");

        var ex = Assert.Throws<ImportException>(() => MremoteNgXml.ReadNodes(xml, _ => throw expected));

        Assert.Same(expected, ex);
    }

    [Fact]
    public void ReadNodes_BrokenDecryptedBody_ThrowsCorrupt()
    {
        var xml = Declaration + "<Connections FullFileEncryption=\"true\" ConfVersion=\"2.6\">QUJD</Connections>";

        var ex = Assert.Throws<ImportException>(() => MremoteNgXml.ReadNodes(xml, _ => "<Node Name=\"a\"><Node></Node"));

        Assert.Equal(ImportErrorKind.Corrupt, ex.Kind);
    }

    [Theory]
    [InlineData("<Node Name=\"a\" Type=\"Container\"><Node Name=\"b\" />")]
    [InlineData("<Node Name=\"a\" Hostname=\"h />")]
    [InlineData("<Node Name=\"a\" Name=\"b\" />")]
    public void ReadNodes_BrokenXml_ThrowsCorrupt(string body)
    {
        var ex = Assert.Throws<ImportException>(() => Read(body));

        Assert.Equal(ImportErrorKind.Corrupt, ex.Kind);
    }

    [Fact]
    public void ReadNodes_Dtd_IsRejected()
    {
        var xml = Declaration + "<!DOCTYPE Connections [<!ENTITY h \"evil.example.test\">]><Connections ConfVersion=\"2.6\"><Node Hostname=\"&h;\" /></Connections>";

        var ex = Assert.Throws<ImportException>(() => MremoteNgXml.ReadNodes(xml, NoBody));

        Assert.Equal(ImportErrorKind.Corrupt, ex.Kind);
    }

    [Fact]
    public void ReadNodes_WrongRoot_ThrowsNotSupportedFormat()
    {
        var ex = Assert.Throws<ImportException>(() => MremoteNgXml.ReadNodes(Declaration + "<Other><Node /></Other>", NoBody));

        Assert.Equal(ImportErrorKind.NotSupportedFormat, ex.Kind);
    }

    [Fact]
    public void ReadNodes_AtNodeLimit_Reads()
    {
        var nodes = Read(Repeat("<Node />", MremoteNgXml.MaxNodes));

        Assert.Equal(MremoteNgXml.MaxNodes, nodes.Count);
    }

    [Fact]
    public void ReadNodes_TooManyNodes_ThrowsFileTooLarge()
    {
        var ex = Assert.Throws<ImportException>(() => Read(Repeat("<Node />", MremoteNgXml.MaxNodes + 1)));

        Assert.Equal(ImportErrorKind.FileTooLarge, ex.Kind);
        Assert.Equal("nodes", ex.Detail);
    }

    [Fact]
    public void ReadNodes_AtDepthLimit_Reads()
    {
        var depth = MremoteNgXml.MaxDepth;
        var nodes = Read(Repeat("<Node Type=\"Container\">", depth - 1) + "<Node />" + Repeat("</Node>", depth - 1));

        var node = Assert.Single(nodes);
        for (var level = 1; level < depth; level++)
        {
            node = Assert.Single(node.Children);
        }

        Assert.False(node.IsContainer);
    }

    [Fact]
    public void ReadNodes_TooDeep_ThrowsFileTooLarge()
    {
        var depth = MremoteNgXml.MaxDepth + 1;

        var ex = Assert.Throws<ImportException>(() => Read(Repeat("<Node Type=\"Container\">", depth) + Repeat("</Node>", depth)));

        Assert.Equal(ImportErrorKind.FileTooLarge, ex.Kind);
        Assert.Equal("depth", ex.Detail);
    }

    [Fact]
    public void ReadNodes_DecryptedBodyTooLarge_ThrowsFileTooLarge()
    {
        var xml = Declaration + "<Connections FullFileEncryption=\"true\" ConfVersion=\"2.6\">QUJD</Connections>";

        var ex = Assert.Throws<ImportException>(() => MremoteNgXml.ReadNodes(xml, _ => new string(' ', MremoteNgXml.MaxDocumentCharacters + 1)));

        Assert.Equal(ImportErrorKind.FileTooLarge, ex.Kind);
    }

    private static IReadOnlyList<MremoteNgNode> Read(string body) =>
        MremoteNgXml.ReadNodes(Declaration + $"<mrng:Connections xmlns:mrng=\"http://mremoteng.org\" ConfVersion=\"2.6\">{body}</mrng:Connections>", NoBody);

    private static string NoBody(string body) => throw new InvalidOperationException("No encrypted body expected.");

    private static string Root(string attributes) => Declaration + $"<Connections Name=\"Connections\" {attributes} />";

    private static string Repeat(string text, int count) => new StringBuilder(text.Length * count).Insert(0, text, count).ToString();
}
