namespace RemoteView.Core.Import;

/// <summary>Why a file could not be imported at all.</summary>
public enum ImportErrorKind
{
    FileNotFound,

    /// <summary>The file is larger than the importer's limit.</summary>
    FileTooLarge,

    /// <summary>The file exists but could not be read (locked, no permission, IO error).</summary>
    Unreadable,

    /// <summary>The file is not in the expected format (for example not a mRemoteNG connection file).</summary>
    NotSupportedFormat,

    /// <summary>The format version is not supported.</summary>
    UnsupportedVersion,

    /// <summary>The encryption (engine, mode or key protection) is not supported. Detail = "&lt;engine&gt;/&lt;mode&gt;".</summary>
    UnsupportedEncryption,

    /// <summary>The file is damaged (broken XML, wrong structure).</summary>
    Corrupt,
}

/// <summary>
/// A file could not be imported. The message and <see cref="Detail"/> never contain file content or passwords
/// (an engine name, a version or a line number at most).
/// </summary>
public sealed class ImportException : Exception
{
    public ImportException()
    {
        Kind = ImportErrorKind.Unreadable;
    }

    public ImportException(string message)
        : base(message)
    {
        Kind = ImportErrorKind.Unreadable;
    }

    public ImportException(string message, Exception innerException)
        : base(message, innerException)
    {
        Kind = ImportErrorKind.Unreadable;
    }

    public ImportException(ImportErrorKind kind, string message, string? detail = null, Exception? innerException = null)
        : base(message, innerException)
    {
        Kind = kind;
        Detail = detail;
    }

    public ImportErrorKind Kind { get; }

    /// <summary>A short technical detail (engine, version, line number), or null. Never a secret.</summary>
    public string? Detail { get; }
}
