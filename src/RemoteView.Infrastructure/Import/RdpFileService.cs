using System.Text;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Formats;
using RemoteView.Core.Import;
using RemoteView.Core.Model;
using RemoteView.Infrastructure.Storage;

namespace RemoteView.Infrastructure.Import;

/// <summary>
/// .rdp files (CM-10): reads several files into one <see cref="ImportPlan"/> (1 MB per file, M4 D10 encodings) and
/// writes one connection like mstsc saves it (UTF-16 LE with BOM, CRLF), atomically and without any password key.
/// Stateless and thread-safe.
/// </summary>
public sealed class RdpFileService : IRdpFileService
{
    /// <summary>Largest .rdp file that is read (mstsc files are a few KB).</summary>
    public const long MaxFileBytes = 1024 * 1024;

    public const string FileExtension = ".rdp";

    /// <summary>Longest default file name stem (Windows allows 255 characters per name).</summary>
    private const int MaxStemLength = 200;

    private const string FallbackStem = "connection";

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public ImportPlan Import(IReadOnlyList<string> filePaths, InheritedSettings inherited)
    {
        ArgumentNullException.ThrowIfNull(filePaths);
        ArgumentNullException.ThrowIfNull(inherited);

        var nodes = new List<Node>();
        var issues = new List<ImportIssue>();
        foreach (var filePath in filePaths)
        {
            var fileName = string.IsNullOrWhiteSpace(filePath) ? string.Empty : Path.GetFileName(filePath);
            string text;
            try
            {
                if (fileName.Length == 0)
                {
                    throw new ImportException(ImportErrorKind.FileNotFound, "No file name was given.");
                }

                text = TextFileReader.ReadAllText(filePath, MaxFileBytes);
            }
            catch (ImportException ex)
            {
                issues.Add(new ImportIssue(ImportIssueSeverity.Skipped, ImportIssueKind.UnreadableFile, fileName, ex.Kind.ToString()));
                continue;
            }

            var result = RdpFileMapper.FromRdp(RdpFile.Parse(text), Path.GetFileNameWithoutExtension(fileName), inherited);
            foreach (var issue in result.Issues)
            {
                issues.Add(issue with { Path = fileName });
            }

            if (result.Connection is { } connection)
            {
                nodes.Add(connection with { Order = nodes.Count });
            }
        }

        return new ImportPlan(ImportSource.RdpFile, nodes, issues, SecretsImported: 0);
    }

    public void Export(ResolvedConnection connection, string filePath)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var text = RdpFileMapper.ToRdp(connection).ToText();
        var preamble = Encoding.Unicode.GetPreamble();
        var content = new byte[preamble.Length + Encoding.Unicode.GetByteCount(text)];
        preamble.CopyTo(content, 0);
        Encoding.Unicode.GetBytes(text, 0, text.Length, content, preamble.Length);
        AtomicFile.Write(filePath, content);
    }

    /// <summary>
    /// A file name for exporting <paramref name="connectionName"/>: characters Windows does not allow (and control
    /// characters) become '_', trailing dots and spaces are removed, a reserved device name (CON, COM1 …) gets '_' after
    /// it, a blank name becomes "connection", and ".rdp" is appended.
    /// </summary>
    public static string GetDefaultFileName(string connectionName)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder();
        foreach (var ch in connectionName ?? string.Empty)
        {
            builder.Append(char.IsControl(ch) || Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        }

        var stem = builder.ToString().Trim();
        if (stem.Length > MaxStemLength)
        {
            stem = stem[..MaxStemLength];
        }

        stem = stem.TrimEnd('.', ' ');
        if (stem.Length == 0)
        {
            stem = FallbackStem;
        }

        // Windows treats "CON" and "CON.anything" as the device: mark the part before the first dot.
        var firstDot = stem.IndexOf('.', StringComparison.Ordinal);
        var device = (firstDot < 0 ? stem : stem[..firstDot]).TrimEnd();
        if (ReservedNames.Contains(device))
        {
            stem = device + "_" + stem[device.Length..];
        }

        return stem + FileExtension;
    }
}
