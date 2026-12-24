using System.Globalization;
using System.Text;
using System.Xml;
using RemoteView.Core.Import;

namespace RemoteView.Core.Formats;

/// <summary>
/// Reads mRemoteNG <c>confCons.xml</c> text (CM-09, docs/plans/M4.md §4.3 and appendix A.1). Pure: no IO and no
/// decryption (the caller decrypts an encrypted body). The reader is safe for untrusted files: DTDs are prohibited, no
/// external resources are resolved, and the size, node count and nesting depth are limited.
/// </summary>
public static class MremoteNgXml
{
    /// <summary>The root element's local name (<c>mrng:Connections</c> from 1.77, <c>Connections</c> before).</summary>
    public const string RootElement = "Connections";

    /// <summary>The element name of folders and connections.</summary>
    public const string NodeElement = "Node";

    /// <summary>The namespace mRemoteNG 1.77+ declares for the root (<c>xmlns:mrng</c>).</summary>
    public const string Namespace = "http://mremoteng.org";

    /// <summary>Largest document (or decrypted body) that is read, in characters (the importer reads at most 20 MB).</summary>
    public const int MaxDocumentCharacters = 20 * 1024 * 1024;

    /// <summary>Most <c>Node</c> elements in one file.</summary>
    public const int MaxNodes = 100_000;

    /// <summary>Deepest folder nesting (a top-level node has depth 1).</summary>
    public const int MaxDepth = 100;

    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";

    /// <summary>
    /// Reads the root attributes. Text that is not XML but base64 is a file encrypted as a whole
    /// (<see cref="MremoteNgHeader.WholeFileEncrypted"/>).
    /// </summary>
    /// <exception cref="ImportException">
    /// <see cref="ImportErrorKind.NotSupportedFormat"/> (empty, not XML, wrong root),
    /// <see cref="ImportErrorKind.UnsupportedVersion"/> (ConfVersion missing or below 2.0; Detail = the version),
    /// <see cref="ImportErrorKind.Corrupt"/> (broken XML or a DTD; Detail = "line n"),
    /// <see cref="ImportErrorKind.FileTooLarge"/> (more than <see cref="MaxDocumentCharacters"/>).
    /// </exception>
    public static MremoteNgHeader ReadHeader(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        CheckSize(text.Length, "document");
        var content = TrimStart(text);
        if (content.Length == 0)
        {
            throw new ImportException(ImportErrorKind.NotSupportedFormat, "The file is empty.");
        }

        if (content[0] != '<')
        {
            return LooksLikeEncryptedFile(content)
                ? MremoteNgHeader.WholeFileEncrypted
                : throw new ImportException(ImportErrorKind.NotSupportedFormat, "The file is not a mRemoteNG connection file.");
        }

        try
        {
            using var reader = CreateReader(content, ConformanceLevel.Document);
            MoveToRoot(reader);
            var attributes = ReadRootAttributes(reader);
            var version = ParseVersion(attributes.GetValueOrDefault("ConfVersion"));
            return new MremoteNgHeader(
                version,
                IsWholeFileEncrypted: false,
                EncryptionEngine: attributes.GetValueOrDefault("EncryptionEngine"),
                BlockCipherMode: attributes.GetValueOrDefault("BlockCipherMode"),
                KdfIterations: ParseIterations(attributes.GetValueOrDefault("KdfIterations")),
                FullFileEncryption: ParseBool(attributes.GetValueOrDefault("FullFileEncryption")),
                KeyProtection: attributes.GetValueOrDefault("KeyProtection"),
                Protected: attributes.GetValueOrDefault("Protected"));
        }
        catch (XmlException ex)
        {
            throw Corrupt(ex);
        }
    }

    /// <summary>
    /// Reads the folder and connection tree. When the root says <c>FullFileEncryption</c> (ConfVersion 2.6+), its text is
    /// passed to <paramref name="decryptBody"/>, which returns the decrypted inner XML (or throws
    /// <see cref="ImportException"/>). Only <c>Node</c> elements become nodes; other elements (<c>PluginData</c>) and the
    /// children of a connection are skipped, as in mRemoteNG.
    /// </summary>
    /// <exception cref="ImportException">
    /// <see cref="ImportErrorKind.NotSupportedFormat"/> (wrong root), <see cref="ImportErrorKind.Corrupt"/> (broken XML),
    /// <see cref="ImportErrorKind.FileTooLarge"/> (Detail = "document", "nodes" or "depth"), or what
    /// <paramref name="decryptBody"/> throws.
    /// </exception>
    public static IReadOnlyList<MremoteNgNode> ReadNodes(string xml, Func<string, string> decryptBody)
    {
        ArgumentNullException.ThrowIfNull(xml);
        ArgumentNullException.ThrowIfNull(decryptBody);
        CheckSize(xml.Length, "document");
        var content = TrimStart(xml);
        var counter = new NodeCounter();
        try
        {
            using var reader = CreateReader(content, ConformanceLevel.Document);
            MoveToRoot(reader);
            var attributes = ReadRootAttributes(reader);
            var version = TryParseVersion(attributes.GetValueOrDefault("ConfVersion")) ?? 0m;
            var encryptedBody = ParseBool(attributes.GetValueOrDefault("FullFileEncryption")) && version >= MremoteNgHeader.FirstAeadVersion;
            if (!encryptedBody)
            {
                return ReadChildren(reader, depth: 1, counter);
            }

            var body = ReadText(reader).Trim();
            if (body.Length == 0)
            {
                return [];
            }

            var decrypted = decryptBody(body) ?? string.Empty;
            CheckSize(decrypted.Length, "document");
            using var bodyReader = CreateReader(TrimStart(decrypted), ConformanceLevel.Fragment);
            return ReadElements(bodyReader, stopDepth: -1, depth: 1, counter);
        }
        catch (XmlException ex)
        {
            throw Corrupt(ex);
        }
    }

    private static XmlReader CreateReader(string content, ConformanceLevel level)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxDocumentCharacters,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            IgnoreWhitespace = true,
            ConformanceLevel = level,
            CloseInput = true,
        };

        // An encrypted body is the inner XML of the root, so the root's mrng prefix is in scope there.
        var nameTable = new NameTable();
        var namespaces = new XmlNamespaceManager(nameTable);
        namespaces.AddNamespace("mrng", Namespace);
        var context = new XmlParserContext(nameTable, namespaces, xmlLang: null, XmlSpace.None);
        return XmlReader.Create(new System.IO.StringReader(content), settings, context);
    }

    private static void MoveToRoot(XmlReader reader)
    {
        if (reader.MoveToContent() != XmlNodeType.Element ||
            !string.Equals(reader.LocalName, RootElement, StringComparison.OrdinalIgnoreCase))
        {
            throw new ImportException(ImportErrorKind.NotSupportedFormat, "The file is not a mRemoteNG connection file.");
        }
    }

    private static Dictionary<string, string> ReadRootAttributes(XmlReader reader)
    {
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (reader.MoveToNextAttribute())
        {
            if (reader.NamespaceURI != XmlnsNamespace)
            {
                attributes.TryAdd(reader.LocalName, reader.Value);
            }
        }

        reader.MoveToElement();
        return attributes;
    }

    /// <summary>Reads the children of the element the reader is on, then moves past its end tag.</summary>
    private static List<MremoteNgNode> ReadChildren(XmlReader reader, int depth, NodeCounter counter)
    {
        if (reader.IsEmptyElement)
        {
            reader.Read();
            return [];
        }

        var parentDepth = reader.Depth;
        reader.Read();
        var nodes = ReadElements(reader, parentDepth, depth, counter);
        if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == parentDepth)
        {
            reader.Read();
        }

        return nodes;
    }

    /// <summary>Reads sibling elements until the end tag at <paramref name="stopDepth"/> (or the end of a fragment).</summary>
    private static List<MremoteNgNode> ReadElements(XmlReader reader, int stopDepth, int depth, NodeCounter counter)
    {
        var nodes = new List<MremoteNgNode>();
        while (!reader.EOF && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == stopDepth))
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                reader.Read();
            }
            else if (string.Equals(reader.LocalName, NodeElement, StringComparison.OrdinalIgnoreCase))
            {
                nodes.Add(ReadNode(reader, depth, counter));
            }
            else
            {
                reader.Skip();
            }
        }

        return nodes;
    }

    private static MremoteNgNode ReadNode(XmlReader reader, int depth, NodeCounter counter)
    {
        if (depth > MaxDepth)
        {
            throw new ImportException(ImportErrorKind.FileTooLarge, "The folders are nested too deeply.", "depth");
        }

        counter.Add();
        string? name = null;
        string? type = null;
        var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        while (reader.MoveToNextAttribute())
        {
            if (reader.NamespaceURI == XmlnsNamespace)
            {
                continue;
            }

            var local = reader.LocalName;
            if (string.Equals(local, MremoteNgAttributes.Name, StringComparison.OrdinalIgnoreCase))
            {
                name = Prefer(name, local, MremoteNgAttributes.Name, reader.Value);
            }
            else if (string.Equals(local, MremoteNgAttributes.Type, StringComparison.OrdinalIgnoreCase))
            {
                type = Prefer(type, local, MremoteNgAttributes.Type, reader.Value);
            }
            else if (MremoteNgAttributes.Whitelist.TryGetValue(local, out var canonical) &&
                (!attributes.ContainsKey(canonical) || string.Equals(local, canonical, StringComparison.Ordinal)))
            {
                // The exact spelling wins over another case of the same name.
                attributes[canonical] = reader.Value;
            }
        }

        reader.MoveToElement();
        var isContainer = string.Equals(type?.Trim(), MremoteNgAttributes.Container, StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<MremoteNgNode> children = [];
        if (isContainer)
        {
            children = ReadChildren(reader, depth + 1, counter);
        }
        else
        {
            // mRemoteNG does not read below a connection (PluginData, stray nodes).
            reader.Skip();
        }

        return new MremoteNgNode
        {
            Name = name ?? string.Empty,
            IsContainer = isContainer,
            Attributes = attributes.AsReadOnly(),
            Children = children,
        };
    }

    private static string Prefer(string? current, string local, string canonical, string value) =>
        current is null || string.Equals(local, canonical, StringComparison.Ordinal) ? value : current;

    /// <summary>The text directly inside the element the reader is on (child elements are skipped).</summary>
    private static string ReadText(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            return string.Empty;
        }

        var depth = reader.Depth;
        var text = new StringBuilder();
        reader.Read();
        while (!reader.EOF && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth))
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace:
                    text.Append(reader.Value);
                    reader.Read();
                    break;
                case XmlNodeType.Element:
                    reader.Skip();
                    break;
                default:
                    reader.Read();
                    break;
            }
        }

        return text.ToString();
    }

    private static decimal ParseVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ImportException(ImportErrorKind.UnsupportedVersion, "The file has no format version (mRemoteNG older than 1.7x).");
        }

        var version = TryParseVersion(value)
            ?? throw new ImportException(ImportErrorKind.Corrupt, "The format version is not a number.", "ConfVersion");
        if (version < MremoteNgHeader.OldestSupportedVersion)
        {
            throw new ImportException(
                ImportErrorKind.UnsupportedVersion,
                "The file format version is older than 2.0.",
                version.ToString(CultureInfo.InvariantCulture));
        }

        return version;
    }

    /// <summary>"2.6" or "2,6" (mRemoteNG accepts both).</summary>
    private static decimal? TryParseVersion(string? value) =>
        value is not null && decimal.TryParse(
            value.Trim().Replace(',', '.'),
            NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture,
            out var version)
            ? version
            : null;

    private static int ParseIterations(string? value)
    {
        if (value is null || !long.TryParse(value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var iterations))
        {
            return 0;
        }

        return (int)Math.Clamp(iterations, 0, int.MaxValue);
    }

    /// <summary>"true" in any case (mRemoteNG writes "True" before 2.8 and "true" after); anything else is false.</summary>
    internal static bool ParseBool(string? value) => bool.TryParse(value?.Trim(), out var result) && result;

    private static string TrimStart(string text) => text.TrimStart(' ', '\t', '\r', '\n', '﻿');

    private static void CheckSize(int length, string detail)
    {
        if (length > MaxDocumentCharacters)
        {
            throw new ImportException(ImportErrorKind.FileTooLarge, "The file is larger than the import limit.", detail);
        }
    }

    /// <summary>
    /// Base64 (white space allowed) of a legacy AES-CBC payload: a 16-byte IV and at least one whole 16-byte block.
    /// </summary>
    private static bool LooksLikeEncryptedFile(string text)
    {
        var count = 0;
        var padding = 0;
        foreach (var ch in text)
        {
            if (char.IsWhiteSpace(ch))
            {
                continue;
            }

            if (ch == '=')
            {
                padding++;
            }
            else if (padding > 0 || !(char.IsAsciiLetterOrDigit(ch) || ch is '+' or '/'))
            {
                return false;
            }

            count++;
        }

        if (count == 0 || count % 4 != 0 || padding > 2)
        {
            return false;
        }

        var bytes = (long)count / 4 * 3 - padding;
        return bytes >= 32 && bytes % 16 == 0;
    }

    /// <summary>
    /// Only the line number is kept: XmlException messages can quote tokens of the file, so the exception is not attached.
    /// </summary>
    private static ImportException Corrupt(XmlException ex) => new(
        ImportErrorKind.Corrupt,
        "The file is not valid XML.",
        ex.LineNumber > 0 ? string.Create(CultureInfo.InvariantCulture, $"line {ex.LineNumber}") : null);

    private sealed class NodeCounter
    {
        private int _count;

        public void Add()
        {
            if (++_count > MaxNodes)
            {
                throw new ImportException(ImportErrorKind.FileTooLarge, "The file has too many folders and connections.", "nodes");
            }
        }
    }
}
