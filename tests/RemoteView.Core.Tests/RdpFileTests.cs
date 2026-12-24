using RemoteView.Core.Formats;

namespace RemoteView.Core.Tests;

/// <summary>CM-10: the .rdp text format (key:type:value lines).</summary>
public sealed class RdpFileTests
{
    [Fact]
    public void Parse_SplitsAtTheFirstTwoColonsOnly()
    {
        var file = RdpFile.Parse("full address:s:[2001:db8::1]:3390\r\nalternate shell:s:C:\\Windows\\notepad.exe\r\nloadbalanceinfo:s:tsv://MS Terminal Services Plugin.1.Pool");

        Assert.Equal("[2001:db8::1]:3390", file.GetString("full address"));
        Assert.Equal("C:\\Windows\\notepad.exe", file.GetString("alternate shell"));
        Assert.Equal("tsv://MS Terminal Services Plugin.1.Pool", file.GetString("loadbalanceinfo"));
        Assert.Equal(0, file.IgnoredLines);
    }

    [Fact]
    public void Parse_KeysIgnoreCase()
    {
        var file = RdpFile.Parse("Full Address:s:web-01\r\nSESSION BPP:i:16");

        Assert.Equal("web-01", file.GetString("full address"));
        Assert.Equal("web-01", file.GetString("FULL ADDRESS"));
        Assert.Equal(16, file.GetInt("session bpp"));
    }

    [Fact]
    public void Parse_DuplicateKey_LastValueWinsAtTheFirstPosition()
    {
        var file = RdpFile.Parse("a:i:1\r\nb:i:2\r\nA:i:3\r\na:s:text");

        Assert.Equal(["a", "b"], file.Entries.Select(e => e.Key));
        Assert.Equal(new RdpFileEntry("a", 's', "text"), file.Entries[0]);
        Assert.Equal("text", file.GetString("a"));
        Assert.Null(file.GetInt("a"));
    }

    [Fact]
    public void Parse_InvalidLines_AreIgnoredAndCounted()
    {
        var file = RdpFile.Parse(string.Join("\r\n",
            "no colon at all",
            "only:one colon",
            ":s:empty key",
            "   :i:1",
            "key:x:unknown type",
            "key:ii:two-letter type",
            "key::empty type",
            "",
            "   ",
            "\t",
            "valid:i:7"));

        Assert.Equal(7, file.IgnoredLines);
        Assert.Equal([new RdpFileEntry("valid", 'i', "7")], file.Entries);
    }

    [Fact]
    public void Parse_TrimsKeyAndType_KeepsTheValueAsWritten()
    {
        var file = RdpFile.Parse("  session bpp : I : 16 \r\nusername:s: dummy-user ");

        Assert.Equal(new RdpFileEntry("session bpp", 'i', " 16 "), file.Entries[0]);
        Assert.Equal(16, file.GetInt("session bpp"));
        Assert.Equal(" dummy-user ", file.GetString("username"));
    }

    [Fact]
    public void Parse_LeadingBomAndMixedLineEndings()
    {
        var file = RdpFile.Parse("\uFEFFa:i:1\r\nb:i:2\nc:i:3\rd:i:4\r\n");

        Assert.Equal(["a", "b", "c", "d"], file.Entries.Select(e => e.Key));
        Assert.Equal(0, file.IgnoredLines);
    }

    [Fact]
    public void Parse_EmptyText_HasNoEntries()
    {
        var file = RdpFile.Parse(string.Empty);

        Assert.Empty(file.Entries);
        Assert.Equal(0, file.IgnoredLines);
        Assert.Equal(string.Empty, file.ToText());
    }

    [Fact]
    public void Parse_BinaryEntries_AreKeptButNotReadAsStrings()
    {
        var file = RdpFile.Parse("password 51:b:01000000D08C9DDF0115D111\r\nusername:s:x");

        Assert.Equal('b', file.Entries[0].Type);
        Assert.Null(file.GetString("password 51"));
        Assert.Null(file.GetInt("password 51"));
    }

    [Theory]
    [InlineData("a:i:-5", -5)]
    [InlineData("a:i:0", 0)]
    [InlineData("a:i: 42 ", 42)]
    [InlineData("a:i:2147483647", int.MaxValue)]
    public void GetInt_Numbers(string line, int expected)
    {
        Assert.Equal(expected, RdpFile.Parse(line).GetInt("a"));
    }

    [Theory]
    [InlineData("a:i:abc")]
    [InlineData("a:i:")]
    [InlineData("a:i:2147483648")]
    [InlineData("a:i:1.5")]
    [InlineData("a:s:1")]
    [InlineData("b:i:1")]
    public void GetInt_NotAnIntegerEntry_ReturnsNull(string line)
    {
        Assert.Null(RdpFile.Parse(line).GetInt("a"));
    }

    [Fact]
    public void GetString_IntegerEntryOrMissingKey_ReturnsNull()
    {
        var file = RdpFile.Parse("a:i:1\r\nempty:s:");

        Assert.Null(file.GetString("a"));
        Assert.Null(file.GetString("missing"));
        Assert.Equal(string.Empty, file.GetString("empty"));
    }

    [Fact]
    public void Set_ReplacesInPlaceAndAppendsNewKeys()
    {
        var file = RdpFile.Parse("a:i:1\r\nb:s:x");

        file.Set("A", 5);
        file.Set("c", "value:with:colons");
        file.Set("b", 2);

        Assert.Equal(
            [new RdpFileEntry("A", 'i', "5"), new RdpFileEntry("b", 'i', "2"), new RdpFileEntry("c", 's', "value:with:colons")],
            file.Entries);
        Assert.Equal("value:with:colons", file.GetString("c"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a:b")]
    [InlineData("a\r\nb")]
    [InlineData("a\nb")]
    public void Set_InvalidKey_Throws(string key)
    {
        var file = new RdpFile();

        Assert.Throws<ArgumentException>(() => file.Set(key, 1));
        Assert.Throws<ArgumentException>(() => file.Set(key, "x"));
        Assert.Empty(file.Entries);
    }

    [Theory]
    [InlineData("line\r\nbreak")]
    [InlineData("line\nbreak")]
    [InlineData("line\rbreak")]
    public void Set_ValueWithLineBreak_Throws(string value)
    {
        Assert.Throws<ArgumentException>(() => new RdpFile().Set("a", value));
    }

    [Fact]
    public void ToText_WritesOneCrlfLinePerEntry()
    {
        var file = new RdpFile();
        file.Set("full address", "web-01.example.test:3390");
        file.Set("screen mode id", 1);
        file.Set("drivestoredirect", string.Empty);

        Assert.Equal("full address:s:web-01.example.test:3390\r\nscreen mode id:i:1\r\ndrivestoredirect:s:\r\n", file.ToText());
    }

    [Fact]
    public void ParseThenToText_KeepsEntries()
    {
        const string Text = "screen mode id:i:2\r\nfull address:s:[2001:db8::1]:3390\r\npassword 51:b:0102\r\nalternate shell:s:\r\n";

        var again = RdpFile.Parse(RdpFile.Parse(Text).ToText());

        Assert.Equal(RdpFile.Parse(Text).Entries, again.Entries);
        Assert.Equal(Text, RdpFile.Parse(Text).ToText());
    }
}
