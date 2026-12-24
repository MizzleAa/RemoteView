using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Formats;
using RemoteView.Core.Import;

namespace RemoteView.Infrastructure.Import.MremoteNg;

/// <summary>
/// Opens mRemoteNG <c>confCons.xml</c> files (CM-09, docs/plans/M4.md §4.5): reads at most 20 MB without ever writing
/// the file (it may be open in mRemoteNG), reads the header, picks the decryption, and tries the default master password.
/// The log gets counts, the encryption and ConfVersion only (no names, hosts or passwords).
/// </summary>
public sealed class MremoteNgImporter : IMremoteNgImporter
{
    /// <summary>Largest file that is read.</summary>
    public const long MaxFileBytes = 20L * 1024 * 1024;

    private readonly ICredentialProtector _protector;
    private readonly ILogger _logger;

    public MremoteNgImporter(ICredentialProtector protector, ILogger<MremoteNgImporter>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(protector);
        _protector = protector;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
    }

    public IMremoteNgImportSession Open(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ImportException(ImportErrorKind.FileNotFound, "No file name was given.");
        }

        var text = TextFileReader.ReadAllText(filePath, MaxFileBytes);
        var header = MremoteNgXml.ReadHeader(text);
        var session = new MremoteNgImportSession(text, header, _protector, _logger);
        _logger.LogInformation(
            "mRemoteNG file opened: ConfVersion {ConfVersion}, {Encryption}, whole file encrypted {WholeFile}, encrypted body {EncryptedBody}, unlocked {Unlocked}",
            session.Header.ConfVersion,
            session.Encryption,
            header.IsWholeFileEncrypted,
            session.Header.HasEncryptedBody,
            session.IsUnlocked);
        return session;
    }
}
