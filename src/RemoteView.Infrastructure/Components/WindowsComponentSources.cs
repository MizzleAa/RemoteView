using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace RemoteView.Infrastructure.Components;

/// <summary>Reads the registry in the 64-bit view, read-only. Access errors count as "missing".</summary>
internal sealed class WindowsRegistryReader : IRegistryReader
{
    public string? GetString(RegistryHive hive, string subKey, string? valueName)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = root.OpenSubKey(subKey, writable: false);

            // As stored: a REG_EXPAND_SZ value is not expanded with this process's environment (review fix n3), which the
            // user controls — run as an administrator, a path from it could point the app at a user's folder.
            return key?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    public int? GetInt32(RegistryHive hive, string subKey, string valueName)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = root.OpenSubKey(subKey, writable: false);

            // REG_DWORD comes back as int; any other kind (REG_SZ, REG_QWORD, binary) is not a DWORD.
            return key?.GetValue(valueName) is int value ? value : null;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
    }

    public bool KeyExists(RegistryHive hive, string subKey)
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = root.OpenSubKey(subKey, writable: false);
            return key is not null;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }
}

/// <summary>File existence, file versions and known folders of this PC.</summary>
internal sealed class WindowsFileProbe : IFileProbe
{
    public bool FileExists(string path) => File.Exists(path);

    public string? GetFileVersion(string path)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            if (info.FileMajorPart == 0 && info.FileMinorPart == 0 && info.FileBuildPart == 0 && info.FilePrivatePart == 0)
            {
                return null;
            }

            return string.Create(
                CultureInfo.InvariantCulture,
                $"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}.{info.FilePrivatePart}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // FileNotFoundException is an IOException.
            return null;
        }
    }

    public string GetFolderPath(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
}

/// <summary>
/// The executable that opens a URL scheme, from shlwapi <c>AssocQueryStringW(ASSOCSTR_EXECUTABLE, scheme, "open")</c>
/// as a protocol, so Windows applies the user's default-app choice itself.
/// </summary>
internal sealed partial class ShellUrlAssociation : IUrlAssociation
{
    /// <summary>ASSOCF_IS_PROTOCOL: the association string is a URL scheme (Windows 8 and later).</summary>
    private const uint AssocfIsProtocol = 0x00001000;

    /// <summary>ASSOCF_INIT_IGNOREUNKNOWN: fail instead of answering with the "Unknown" (Open with) program.</summary>
    private const uint AssocfInitIgnoreUnknown = 0x00000400;

    private const int AssocstrExecutable = 2;
    private const int SOk = 0;
    private const int SFalse = 1;

    /// <summary>A path longer than this (in characters, with the terminating null) is not believed.</summary>
    private const uint MaxLength = 32_768;

    public string? GetExecutable(string scheme)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        try
        {
            // First call: no buffer, the length (with the terminating null) comes back with S_FALSE.
            uint length = 0;
            if (Query(scheme, null, ref length) != SFalse || length is 0 or > MaxLength)
            {
                return null;
            }

            var buffer = new char[length];
            if (Query(scheme, buffer, ref length) != SOk)
            {
                return null;
            }

            // The text ends at the terminating null (the returned length counts it).
            var written = buffer.AsSpan(0, (int)Math.Min(length, (uint)buffer.Length));
            var end = written.IndexOf('\0');
            var text = (end < 0 ? written : written[..end]).ToString();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static unsafe int Query(string scheme, char[]? buffer, ref uint length)
    {
        fixed (char* output = buffer)
        {
            return AssocQueryStringW(AssocfIsProtocol | AssocfInitIgnoreUnknown, AssocstrExecutable, scheme, "open", output, ref length);
        }
    }

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial int AssocQueryStringW(uint flags, int str, string pszAssoc, string? pszExtra, char* pszOut, ref uint pcchOut);
}
