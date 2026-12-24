using RemoteView.Core.Formats;
using RemoteView.Core.Import;
using RemoteView.Core.Model;

namespace RemoteView.Core.Abstractions;

/// <summary>
/// Opens mRemoteNG <c>confCons.xml</c> files (CM-09). Implemented by Infrastructure's MremoteNgImporter.
/// </summary>
public interface IMremoteNgImporter
{
    /// <summary>
    /// Reads <paramref name="filePath"/> (never writes it; it may be open in mRemoteNG) and tries the default master
    /// password ("mR3m", or DPAPI). Call it off the UI thread: reading and the default key derivation take time.
    /// </summary>
    /// <exception cref="ImportException">
    /// FileNotFound, FileTooLarge (20 MB, 100,000 nodes), Unreadable, NotSupportedFormat, UnsupportedVersion (below 2.0),
    /// UnsupportedEncryption (Detail "&lt;engine&gt;/&lt;mode&gt;", "KdfIterations=n", or "Dpapi" for a file protected by
    /// another Windows account or PC) or Corrupt.
    /// </exception>
    IMremoteNgImportSession Open(string filePath);
}

/// <summary>How the passwords of an mRemoteNG file are encrypted.</summary>
public enum MremoteNgEncryption
{
    /// <summary>AES-256-GCM with a PBKDF2 key from the master password (ConfVersion 2.6 and later).</summary>
    AesGcm,

    /// <summary>AES-128-CBC with an MD5 key from the master password (before 2.6, and files encrypted as a whole).</summary>
    LegacyAesCbc,

    /// <summary>Windows DPAPI of the account that saved the file (<c>KeyProtection="Dpapi"</c>, mRemoteNG 1.78.2). No master password.</summary>
    Dpapi,
}

/// <summary>
/// One opened mRemoteNG file: unlock it if needed, then build the import plan. Use it from one thread at a time
/// (a background task), and dispose it when the import modal closes: that clears the master password key material.
/// </summary>
public interface IMremoteNgImportSession : IDisposable
{
    /// <summary>
    /// The root attributes. For a file encrypted as a whole this is <see cref="MremoteNgHeader.WholeFileEncrypted"/>
    /// until it is unlocked, then the decrypted file's header.
    /// </summary>
    MremoteNgHeader Header { get; }

    MremoteNgEncryption Encryption { get; }

    /// <summary>True when the default master password "mR3m" (or DPAPI) opened the file, or <see cref="TryUnlock"/> succeeded.</summary>
    bool IsUnlocked { get; }

    /// <summary>
    /// Checks <paramref name="masterPassword"/> against the file's <c>Protected</c> value and keeps the key material in
    /// memory for <see cref="BuildPlan"/> on success. The password is never stored or logged. Returns true when already
    /// unlocked, false for a wrong or empty password. GCM passwords can only contain characters up to U+00FF (mRemoteNG
    /// cannot save others), so other passwords return false. Takes time with high KdfIterations: call it off the UI thread.
    /// </summary>
    /// <exception cref="ImportException">
    /// Only for a file encrypted as a whole whose decrypted content turns out unsupported or damaged.
    /// </exception>
    bool TryUnlock(string masterPassword);

    /// <summary>
    /// Decrypts the passwords the plan needs (in parallel, reporting <paramref name="progress"/>; each is protected with
    /// <c>ICredentialProtector</c> right away) and maps the file (docs/plans/M4.md §4.6). <paramref name="inherited"/> is
    /// what the plan's top-level nodes inherit where they will be added. Nothing is changed: commit the plan with
    /// <c>ConnectionCatalog.AddImported</c>. Call it off the UI thread.
    /// </summary>
    /// <exception cref="InvalidOperationException">The session is not unlocked.</exception>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    /// <exception cref="ImportException">Corrupt (an encrypted body that cannot be read) or FileTooLarge.</exception>
    ImportPlan BuildPlan(InheritedSettings inherited, IProgress<ImportProgress>? progress, CancellationToken cancellationToken);
}

/// <summary>Decryption progress of <see cref="IMremoteNgImportSession.BuildPlan"/>: passwords done out of the total.</summary>
public readonly record struct ImportProgress(int Done, int Total);

/// <summary>Reads and writes mstsc .rdp files (CM-10). Implemented by Infrastructure's RdpFileService.</summary>
public interface IRdpFileService
{
    /// <summary>
    /// Reads every file into one plan of top-level connections (file order; name = file name without extension).
    /// A file that cannot be read becomes <see cref="ImportIssueKind.UnreadableFile"/> (Skipped) and the rest continue.
    /// <paramref name="inherited"/> is what the connections will inherit where they are added (groups equal to it are
    /// not stored). Passwords are never imported. Call it off the UI thread.
    /// </summary>
    ImportPlan Import(IReadOnlyList<string> filePaths, InheritedSettings inherited);

    /// <summary>
    /// Writes <paramref name="connection"/> to <paramref name="filePath"/> like mstsc saves (UTF-16 LE with BOM, CRLF),
    /// atomically, without any password key. IO errors propagate.
    /// </summary>
    void Export(ResolvedConnection connection, string filePath);
}
