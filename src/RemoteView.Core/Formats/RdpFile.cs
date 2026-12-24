using System.Globalization;
using System.Text;

namespace RemoteView.Core.Formats;

/// <summary>One <c>key:type:value</c> line of an .rdp file. <see cref="Type"/> is 'i' (integer), 's' (string) or 'b' (binary).</summary>
public readonly record struct RdpFileEntry(string Key, char Type, string Value);

/// <summary>
/// The text of an mstsc .rdp file (CM-10): <c>key:type:value</c> lines. Pure (no IO); Infrastructure reads and writes
/// the bytes. Keys are case-insensitive and a repeated key keeps its first position with the last value.
/// </summary>
public sealed class RdpFile
{
    public const char IntegerType = 'i';
    public const char StringType = 's';
    public const char BinaryType = 'b';

    private readonly List<RdpFileEntry> _entries = [];
    private readonly Dictionary<string, int> _index = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>An empty file.</summary>
    public RdpFile()
    {
    }

    /// <summary>Entries in file order (one per key).</summary>
    public IReadOnlyList<RdpFileEntry> Entries => _entries.AsReadOnly();

    /// <summary>Lines that were ignored because they are not <c>key:type:value</c> with a known type (blank lines are not counted).</summary>
    public int IgnoredLines { get; private set; }

    /// <summary>
    /// Parses .rdp text. A line is split at its first two colons only (values may contain colons). Keys and types are
    /// trimmed; values are kept as written. Lines without two colons, with an empty key or an unknown type are ignored.
    /// </summary>
    public static RdpFile Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var file = new RdpFile();
        var content = text.AsSpan();
        if (content.Length > 0 && content[0] == '﻿')
        {
            content = content[1..];
        }

        foreach (var range in content.SplitAny('\r', '\n'))
        {
            var line = content[range];
            if (line.IsWhiteSpace())
            {
                continue;
            }

            if (!TryParseLine(line, out var entry))
            {
                file.IgnoredLines++;
                continue;
            }

            file.Put(entry);
        }

        return file;
    }

    /// <summary>The value of a string ('s') entry, or null when the key is missing or has another type.</summary>
    public string? GetString(string key) =>
        TryGet(key, out var entry) && entry.Type == StringType ? entry.Value : null;

    /// <summary>The value of an integer ('i') entry, or null when the key is missing, has another type or is not a number.</summary>
    public int? GetInt(string key) =>
        TryGet(key, out var entry) && entry.Type == IntegerType &&
        int.TryParse(entry.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;

    /// <summary>Sets an integer entry (replacing the value of an existing key in place).</summary>
    /// <exception cref="ArgumentException">The key is blank or contains a colon or a line break.</exception>
    public void Set(string key, int value) => Put(new RdpFileEntry(CheckKey(key), IntegerType, value.ToString(CultureInfo.InvariantCulture)));

    /// <summary>Sets a string entry (replacing the value of an existing key in place).</summary>
    /// <exception cref="ArgumentException">The key is blank or contains a colon or a line break, or the value contains a line break.</exception>
    public void Set(string key, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.AsSpan().IndexOfAny('\r', '\n') >= 0)
        {
            throw new ArgumentException("An .rdp value cannot contain a line break.", nameof(value));
        }

        Put(new RdpFileEntry(CheckKey(key), StringType, value));
    }

    /// <summary>The file text: one <c>key:type:value</c> line per entry, each ending with CRLF.</summary>
    public string ToText()
    {
        var builder = new StringBuilder();
        foreach (var entry in _entries)
        {
            builder.Append(entry.Key).Append(':').Append(entry.Type).Append(':').Append(entry.Value).Append("\r\n");
        }

        return builder.ToString();
    }

    private static bool TryParseLine(ReadOnlySpan<char> line, out RdpFileEntry entry)
    {
        entry = default;
        var first = line.IndexOf(':');
        if (first < 0)
        {
            return false;
        }

        var afterKey = line[(first + 1)..];
        var second = afterKey.IndexOf(':');
        if (second < 0)
        {
            return false;
        }

        var key = line[..first].Trim();
        var type = afterKey[..second].Trim();
        if (key.IsEmpty || type.Length != 1)
        {
            return false;
        }

        var typeChar = char.ToLowerInvariant(type[0]);
        if (typeChar is not (IntegerType or StringType or BinaryType))
        {
            return false;
        }

        entry = new RdpFileEntry(key.ToString(), typeChar, afterKey[(second + 1)..].ToString());
        return true;
    }

    private static string CheckKey(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var trimmed = key.Trim();
        if (trimmed.Length == 0 || trimmed.AsSpan().IndexOfAny(':', '\r', '\n') >= 0)
        {
            throw new ArgumentException("An .rdp key must not be blank or contain a colon or a line break.", nameof(key));
        }

        return trimmed;
    }

    private bool TryGet(string key, out RdpFileEntry entry)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (_index.TryGetValue(key.Trim(), out var position))
        {
            entry = _entries[position];
            return true;
        }

        entry = default;
        return false;
    }

    private void Put(RdpFileEntry entry)
    {
        if (_index.TryGetValue(entry.Key, out var position))
        {
            _entries[position] = entry;
        }
        else
        {
            _index.Add(entry.Key, _entries.Count);
            _entries.Add(entry);
        }
    }
}
