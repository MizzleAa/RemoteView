namespace RemoteView.Infrastructure.Storage;

/// <summary>Crash-safe file replacement: write <c>&lt;file&gt;.tmp</c>, flush to disk, then <see cref="File.Replace(string, string, string?, bool)"/>.</summary>
internal static class AtomicFile
{
    public const string TempSuffix = ".tmp";

    /// <summary>
    /// Writes <paramref name="content"/> to <paramref name="path"/> atomically. When the file already exists and
    /// <paramref name="backupPath"/> is given, the previous file is moved there as part of the replace.
    /// When the replace fails (for example the target is locked) the exception propagates; the temporary file is removed
    /// (best effort) only while the target still exists, so new content is never lost in a half-finished replace.
    /// </summary>
    public static void Write(string path, ReadOnlySpan<byte> content, string? backupPath = null)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var tempPath = fullPath + TempSuffix;
        using (var stream = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 4096, FileOptions.WriteThrough))
        {
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }

        try
        {
            if (File.Exists(fullPath))
            {
                if (backupPath is not null)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(backupPath))!);
                }

                File.Replace(tempPath, fullPath, backupPath, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, fullPath, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (File.Exists(fullPath))
            {
                TryDelete(tempPath);
            }

            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Best effort: the next write overwrites a stale temporary file.
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above.
        }
    }
}
