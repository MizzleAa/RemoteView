using System.Text;
using RemoteView.Core.Import;
using RemoteView.Infrastructure.Import;

namespace RemoteView.Infrastructure.Tests;

/// <summary>M4 D10: encoding detection and limits for imported text files.</summary>
public sealed class TextFileReaderTests : IDisposable
{
    private const string Text = "full address:s:web-01\r\nusername:s:관리자 ü\r\n";

    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Theory]
    [InlineData("utf-8-bom")]
    [InlineData("utf-16le-bom")]
    [InlineData("utf-16be-bom")]
    [InlineData("utf-8")]
    [InlineData("utf-16le")]
    [InlineData("utf-16be")]
    public void Decode_UnicodeEncodings(string encoding)
    {
        byte[] bytes = encoding switch
        {
            "utf-8-bom" => [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(Text)],
            "utf-16le-bom" => [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(Text)],
            "utf-16be-bom" => [.. Encoding.BigEndianUnicode.GetPreamble(), .. Encoding.BigEndianUnicode.GetBytes(Text)],
            "utf-8" => Encoding.UTF8.GetBytes(Text),
            "utf-16le" => Encoding.Unicode.GetBytes(Text),
            "utf-16be" => Encoding.BigEndianUnicode.GetBytes(Text),
            _ => throw new ArgumentOutOfRangeException(nameof(encoding)),
        };

        Assert.Equal(Text, TextFileReader.Decode(bytes));
    }

    [Fact]
    public void Decode_InvalidUtf8_FallsBackToTheSystemAnsiCodePage()
    {
        var sample = AnsiSample();
        if (sample is null)
        {
            Assert.Skip($"The system ANSI code page ({TextFileReader.Ansi.CodePage}) has no character that is invalid UTF-8.");
        }

        var bytes = TextFileReader.Ansi.GetBytes("username:s:" + sample);

        Assert.Equal("username:s:" + sample, TextFileReader.Decode(bytes));
    }

    [Fact]
    public void Ansi_IsTheSystemAnsiCodePage()
    {
        // .NET's Encoding.GetEncoding(0) is UTF-8 without the code page provider; the reader must use the Windows ACP
        // ("language for non-Unicode programs"), which Windows keeps in this read-only registry value.
        var acp = Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Nls\CodePage", "ACP", null) as string;

        Assert.NotNull(acp);
        Assert.Equal(int.Parse(acp, System.Globalization.CultureInfo.InvariantCulture), TextFileReader.Ansi.CodePage);
    }

    [Fact]
    public void Decode_Empty_IsEmpty()
    {
        Assert.Equal(string.Empty, TextFileReader.Decode([]));
        Assert.Equal(string.Empty, TextFileReader.Decode(Encoding.Unicode.GetPreamble()));
    }

    [Fact]
    public void ReadAllText_ReadsAFileAnotherProgramKeepsOpen()
    {
        var path = _temp.Combine("open.rdp");
        File.WriteAllText(path, Text, new UnicodeEncoding(bigEndian: false, byteOrderMark: true));

        using var writer = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);

        Assert.Equal(Text, TextFileReader.ReadAllText(path, 1024));
    }

    [Fact]
    public void ReadAllText_LimitIsInclusive()
    {
        var path = _temp.Combine("limit.rdp");
        File.WriteAllBytes(path, Encoding.ASCII.GetBytes(new string('a', 100)));

        Assert.Equal(100, TextFileReader.ReadAllText(path, 100).Length);
        var ex = Assert.Throws<ImportException>(() => TextFileReader.ReadAllText(path, 99));
        Assert.Equal(ImportErrorKind.FileTooLarge, ex.Kind);
    }

    [Fact]
    public void ReadAllText_MissingFileOrFolder_ThrowsFileNotFound()
    {
        Assert.Equal(ImportErrorKind.FileNotFound, Assert.Throws<ImportException>(() => TextFileReader.ReadAllText(_temp.Combine("missing.rdp"), 1024)).Kind);
        Assert.Equal(ImportErrorKind.FileNotFound, Assert.Throws<ImportException>(() => TextFileReader.ReadAllText(_temp.Combine("no-dir", "x.rdp"), 1024)).Kind);
    }

    [Fact]
    public void ReadAllText_FolderOrLockedFile_ThrowsUnreadable()
    {
        Assert.Equal(ImportErrorKind.Unreadable, Assert.Throws<ImportException>(() => TextFileReader.ReadAllText(_temp.Path, 1024)).Kind);

        var path = _temp.Combine("locked.rdp");
        File.WriteAllText(path, Text);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var ex = Assert.Throws<ImportException>(() => TextFileReader.ReadAllText(path, 1024));
            Assert.Equal(ImportErrorKind.Unreadable, ex.Kind);
            Assert.IsAssignableFrom<IOException>(ex.InnerException);
        }
    }

    /// <summary>A character of the system ANSI code page whose bytes are not valid UTF-8 (null when there is none).</summary>
    internal static string? AnsiSample()
    {
        var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        foreach (var candidate in new[] { "관리자", "é", "ü", "ж", "あ", "中", "ğ", "ą" })
        {
            var bytes = TextFileReader.Ansi.GetBytes(candidate);
            if (TextFileReader.Ansi.GetString(bytes) != candidate)
            {
                continue;
            }

            try
            {
                _ = strict.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                return candidate;
            }
        }

        return null;
    }
}
