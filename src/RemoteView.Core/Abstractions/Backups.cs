namespace RemoteView.Core.Abstractions;

/// <summary>A backup of the connection file (CM-11).</summary>
/// <param name="FilePath">Full path of the backup file.</param>
/// <param name="SavedAt">When this content was saved (the file's last write time, UTC).</param>
/// <param name="SizeBytes">File size.</param>
public sealed record ConnectionBackup(string FilePath, DateTimeOffset SavedAt, long SizeBytes);

/// <summary>What a readable backup contains.</summary>
/// <param name="SchemaVersion">The schema version stored in the file (before migration).</param>
/// <param name="Connections">Connections.</param>
/// <param name="Folders">Folders.</param>
/// <param name="Profiles">Credential profiles.</param>
public sealed record BackupContent(int SchemaVersion, int Connections, int Folders, int Profiles);

/// <summary>Lists, inspects and restores backups of the connection file (implemented by Infrastructure's JsonConnectionStore).</summary>
public interface IConnectionBackupStore
{
    /// <summary>Backups (<c>backups\connections-*.json</c> only), newest first. Empty when there are none.</summary>
    IReadOnlyList<ConnectionBackup> ListBackups();

    /// <summary>Reads and validates a backup (including migration). Null when it is damaged, from a newer schema, or unreadable.</summary>
    BackupContent? TryInspect(ConnectionBackup backup);

    /// <summary>
    /// Replaces the connection file with <paramref name="backup"/> (migrated to the current schema). The backup is read
    /// and validated first. The current file is kept: as a normal backup when it is readable, otherwise as
    /// <c>connections.unreadable-&lt;UTC&gt;.json</c> in the data folder (never deleted automatically). Once the file is
    /// replaced it does not throw: pruning old backups is best effort (like <see cref="IConnectionStore.Save"/>).
    /// </summary>
    /// <exception cref="DataStoreException">The backup cannot be read, is damaged, or comes from a newer schema; nothing was changed.</exception>
    /// <exception cref="System.IO.IOException">Writing failed (for example the current file is locked); nothing was changed.</exception>
    /// <exception cref="UnauthorizedAccessException">No permission to write the data folder; nothing was changed.</exception>
    void Restore(ConnectionBackup backup);
}
