using Microsoft.Win32;
using RemoteView.Infrastructure.Components;

namespace RemoteView.Infrastructure.Tests;

/// <summary>
/// A registry the test describes: string and DWORD values and keys (names case-insensitive, like Windows). Records every
/// value read. The real registry is never touched.
/// </summary>
internal sealed class FakeRegistry : IRegistryReader
{
    private readonly Dictionary<(RegistryHive, string, string), object> _values = [];
    private readonly HashSet<(RegistryHive, string)> _keys = [];

    public List<(RegistryHive Hive, string SubKey, string? ValueName)> Reads { get; } = [];

    public void Set(RegistryHive hive, string subKey, string? valueName, string value)
    {
        _values[Key(hive, subKey, valueName)] = value;
        AddKey(hive, subKey);
    }

    public void SetDword(RegistryHive hive, string subKey, string valueName, int value)
    {
        _values[Key(hive, subKey, valueName)] = value;
        AddKey(hive, subKey);
    }

    public void Remove(RegistryHive hive, string subKey, string? valueName) => _values.Remove(Key(hive, subKey, valueName));

    public void AddKey(RegistryHive hive, string subKey) => _keys.Add((hive, subKey.ToUpperInvariant()));

    public string? GetString(RegistryHive hive, string subKey, string? valueName)
    {
        Reads.Add((hive, subKey, valueName));
        return _values.GetValueOrDefault(Key(hive, subKey, valueName)) as string;
    }

    public int? GetInt32(RegistryHive hive, string subKey, string valueName)
    {
        Reads.Add((hive, subKey, valueName));
        return _values.GetValueOrDefault(Key(hive, subKey, valueName)) is int value ? value : null;
    }

    public bool KeyExists(RegistryHive hive, string subKey) => _keys.Contains((hive, subKey.ToUpperInvariant()));

    private static (RegistryHive, string, string) Key(RegistryHive hive, string subKey, string? valueName) =>
        (hive, subKey.ToUpperInvariant(), (valueName ?? string.Empty).ToUpperInvariant());
}

/// <summary>
/// Files and known folders the test describes (paths case-insensitive). Records every existence check and version read.
/// The real file system is never touched.
/// </summary>
internal sealed class FakeFiles : IFileProbe
{
    public const string ProgramFiles = @"C:\Program Files";
    public const string ProgramFilesX86 = @"C:\Program Files (x86)";
    public const string LocalAppData = @"C:\Users\dummy\AppData\Local";

    private readonly Dictionary<string, string?> _files = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<Environment.SpecialFolder, string> Folders { get; } = new()
    {
        [Environment.SpecialFolder.ProgramFiles] = ProgramFiles,
        [Environment.SpecialFolder.ProgramFilesX86] = ProgramFilesX86,
        [Environment.SpecialFolder.LocalApplicationData] = LocalAppData,
    };

    public List<string> ExistsChecks { get; } = [];

    public List<string> VersionReads { get; } = [];

    public void Add(string path, string? version) => _files[path] = version;

    public void Remove(string path) => _files.Remove(path);

    public bool FileExists(string path)
    {
        ExistsChecks.Add(path);
        return _files.ContainsKey(path);
    }

    public string? GetFileVersion(string path)
    {
        VersionReads.Add(path);
        return _files.GetValueOrDefault(path);
    }

    public string GetFolderPath(Environment.SpecialFolder folder) => Folders.GetValueOrDefault(folder, string.Empty);
}
