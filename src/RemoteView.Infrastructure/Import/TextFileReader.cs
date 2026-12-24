using System.Text;
using RemoteView.Core.Import;

namespace RemoteView.Infrastructure.Import;

/// <summary>
/// Reads a small text file whose encoding is not declared (M4 D10): a BOM decides (UTF-8, UTF-16 LE/BE); without one,
/// NUL bytes mean UTF-16 (strict UTF-8 would accept them and produce garbage), otherwise strict UTF-8 and, when that
/// fails, the system ANSI code page. The file is opened read-only and shared, so another program may keep it open.
/// </summary>
internal static class TextFileReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The system ANSI code page (for example 949 or 1252), from the shared framework's code page provider.</summary>
    internal static Encoding Ansi { get; } = CodePagesEncodingProvider.Instance.GetEncoding(0) ?? Encoding.Latin1;

    /// <summary>Reads and decodes <paramref name="path"/>.</summary>
    /// <exception cref="ImportException">FileNotFound, FileTooLarge (more than <paramref name="maxBytes"/>) or Unreadable.</exception>
    public static string ReadAllText(string path, long maxBytes)
    {
        byte[] bytes;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > maxBytes)
            {
                throw new ImportException(ImportErrorKind.FileTooLarge, "The file is larger than the import limit.");
            }

            bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new ImportException(ImportErrorKind.FileNotFound, "The file was not found.", innerException: ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new ImportException(ImportErrorKind.Unreadable, "The file could not be read.", innerException: ex);
        }

        return Decode(bytes);
    }

    /// <summary>Decodes bytes by the rules above.</summary>
    internal static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
        {
            return Encoding.UTF8.GetString(bytes[3..]);
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]))
        {
            return Encoding.Unicode.GetString(bytes[2..]);
        }

        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]))
        {
            return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        }

        if (bytes.Contains((byte)0))
        {
            return ZerosAtOddPositions(bytes) ? Encoding.Unicode.GetString(bytes) : Encoding.BigEndianUnicode.GetString(bytes);
        }

        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Ansi.GetString(bytes);
        }
    }

    /// <summary>UTF-16 LE puts the zero high byte of ASCII characters at odd positions, big-endian at even ones.</summary>
    private static bool ZerosAtOddPositions(ReadOnlySpan<byte> bytes)
    {
        var odd = 0;
        var even = 0;
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == 0)
            {
                if (i % 2 == 1)
                {
                    odd++;
                }
                else
                {
                    even++;
                }
            }
        }

        return odd >= even;
    }
}
