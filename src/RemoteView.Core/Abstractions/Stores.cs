using RemoteView.Core.Model;

namespace RemoteView.Core.Abstractions;

/// <summary>Persists the connection document (implemented by Infrastructure's JsonConnectionStore).</summary>
public interface IConnectionStore
{
    /// <summary>
    /// Loads the document. Returns an empty document when nothing has been saved yet.
    /// Throws <see cref="DataStoreException"/> when the stored data is invalid or from a newer schema, or when the file
    /// cannot be opened (<see cref="DataStoreErrorKind.Inaccessible"/>); the stored file is left untouched in that case.
    /// </summary>
    ConnectionDocument Load();

    /// <summary>
    /// Saves the document atomically (and keeps backups). Throws only when the new content could not be put in place;
    /// once it is, cleanup (pruning old backups) is best effort and never turns the save into a failure, so a caller that
    /// undoes its change on an exception never undoes a change the file already has.
    /// </summary>
    void Save(ConnectionDocument doc);
}

/// <summary>Persists app settings (implemented by Infrastructure's JsonAppSettingsStore).</summary>
public interface IAppSettingsStore
{
    /// <summary>
    /// Loads the settings. Returns defaults when nothing has been saved yet.
    /// Throws <see cref="DataStoreException"/> when the stored data is invalid or from a newer schema.
    /// </summary>
    AppSettings Load();

    /// <summary>Saves the settings atomically.</summary>
    void Save(AppSettings s);
}

/// <summary>Encrypts and decrypts secrets (passwords). Implemented with DPAPI (CurrentUser) in Infrastructure.</summary>
public interface ICredentialProtector
{
    /// <summary>Encrypts <paramref name="plain"/>. The result contains no plaintext.</summary>
    ProtectedSecret Protect(string plain);

    /// <summary>
    /// Decrypts <paramref name="secret"/>. Call only right before connecting and drop the result after use.
    /// Throws <see cref="System.Security.Cryptography.CryptographicException"/> when the secret cannot be decrypted
    /// (unknown scheme, corrupt data, other Windows user or PC).
    /// </summary>
    string Unprotect(ProtectedSecret secret);
}

/// <summary>Why a store could not load its data.</summary>
public enum DataStoreErrorKind
{
    /// <summary>The file is not valid JSON or does not match the schema.</summary>
    InvalidFormat,

    /// <summary>The file was written by a newer RemoteView (schemaVersion is higher than supported).</summary>
    UnsupportedSchemaVersion,

    /// <summary>
    /// The file exists but could not be opened: another program holds it open without sharing, or the user has no
    /// permission (IOException / UnauthorizedAccessException in <see cref="Exception.InnerException"/>). Its content may
    /// be fine.
    /// </summary>
    Inaccessible,
}

/// <summary>
/// Stored data could not be read. The message never contains file content or secrets.
/// </summary>
public sealed class DataStoreException : Exception
{
    public DataStoreException()
    {
    }

    public DataStoreException(string message)
        : base(message)
    {
    }

    public DataStoreException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public DataStoreException(DataStoreErrorKind kind, string message, string? filePath, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
        FilePath = filePath;
    }

    public DataStoreErrorKind Kind { get; }

    /// <summary>The file that failed to load, when known.</summary>
    public string? FilePath { get; }
}
