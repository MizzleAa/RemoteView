using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using Microsoft.Extensions.Logging;
using RemoteView.Infrastructure;

namespace RemoteView.App.Services;

/// <summary>Version and folders shown in the settings modal.</summary>
public sealed record AppInfo(string Version, string DataDirectory, string LogDirectory, AppDataLocation Location)
{
    public static AppInfo Create(AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var assembly = typeof(AppInfo).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "0.0.0";
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        return new AppInfo(plus < 0 ? version : version[..plus], paths.DataDirectory, paths.LogDirectory, paths.Location);
    }
}

/// <summary>The pages of the Windows Settings app the app opens (VP-04, docs/plans/VPN.md D9). There are no others.</summary>
public enum WindowsSettingsPage
{
    /// <summary><c>ms-settings:remotedesktop</c>: System → Remote Desktop.</summary>
    RemoteDesktop,

    /// <summary><c>ms-settings:powersleep</c>: System → Power (sleep).</summary>
    PowerAndSleep,
}

/// <summary>Opens things outside the app (Explorer, the default browser, a page of the Windows Settings app).</summary>
public interface ISystemLauncher
{
    /// <summary>Opens <paramref name="path"/> in Explorer. Returns false when it could not be opened.</summary>
    bool OpenFolder(string path);

    /// <summary>
    /// Opens an https page in the default browser (the official component pages, GR-06). Anything but an absolute https
    /// address is refused: false, and nothing is started. Returns false (and logs) when it could not be opened; the caller
    /// then shows the address so it can be copied.
    /// </summary>
    bool OpenUrl(Uri url);

    /// <summary>
    /// Opens a fixed page of the Windows Settings app (VP-04): only the two of <see cref="WindowsSettingsPage"/> exist — the
    /// app reads and shows, it never changes a system setting. False (and a log line with the page's name) when it could
    /// not be opened or <paramref name="page"/> is not one of them.
    /// </summary>
    bool OpenSettingsPage(WindowsSettingsPage page);
}

public sealed class SystemLauncher : ISystemLauncher
{
    private readonly ILogger<SystemLauncher> _logger;
    private readonly Func<ProcessStartInfo, bool> _start;

    public SystemLauncher(ILogger<SystemLauncher> logger)
        : this(logger, StartProcess)
    {
    }

    /// <summary>Tests: <paramref name="start"/> stands in for Process.Start (it returns whether a process started).</summary>
    internal SystemLauncher(ILogger<SystemLauncher> logger, Func<ProcessStartInfo, bool> start)
    {
        _logger = logger;
        _start = start;
    }

    /// <summary>True for an absolute https address without a user name (the only links the app opens).</summary>
    public static bool IsAllowedUrl(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return url.IsAbsoluteUri
            && string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)
            && url.UserInfo.Length == 0
            && url.Host.Length > 0;
    }

    public bool OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            return _start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            _logger.LogWarning(ex, "Folder could not be opened");
            return false;
        }
    }

    public bool OpenUrl(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!IsAllowedUrl(url))
        {
            // Never the address itself (it could carry anything): only what kind of address it was.
            _logger.LogWarning("A link was not opened: only https pages are opened ({Scheme})", url.IsAbsoluteUri ? url.Scheme : "relative");
            return false;
        }

        try
        {
            // The shell hands the https address to the default browser.
            if (!_start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true }))
            {
                _logger.LogWarning("A page of {Host} could not be opened in the default browser", url.Host);
                return false;
            }

            _logger.LogInformation("Opened a page of {Host} in the default browser", url.Host);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            // Never the exception itself: a failed shell start puts its file name — the whole address with its query —
            // into the message (review fix A2). Only what kind of failure it was, and its code.
            _logger.LogWarning(
                "A page of {Host} could not be opened in the default browser ({Error}, code {Code})",
                url.Host,
                ex.GetType().Name,
                ex is Win32Exception win32 ? win32.NativeErrorCode : ex.HResult);
            return false;
        }
    }

    /// <summary>The address of <paramref name="page"/>, or null when it is not one of the fixed pages.</summary>
    public static string? SettingsPageAddress(WindowsSettingsPage page) => page switch
    {
        WindowsSettingsPage.RemoteDesktop => "ms-settings:remotedesktop",
        WindowsSettingsPage.PowerAndSleep => "ms-settings:powersleep",
        _ => null,
    };

    public bool OpenSettingsPage(WindowsSettingsPage page)
    {
        if (SettingsPageAddress(page) is not { } address)
        {
            _logger.LogWarning("A Windows settings page was not opened: {Page} is not one of the app's pages", page);
            return false;
        }

        try
        {
            // The shell hands the ms-settings: address to the Windows Settings app.
            if (!_start(new ProcessStartInfo(address) { UseShellExecute = true }))
            {
                _logger.LogWarning("Windows settings page {Page} could not be opened", page);
                return false;
            }

            _logger.LogInformation("Opened Windows settings page {Page}", page);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(
                "Windows settings page {Page} could not be opened ({Error}, code {Code})",
                page,
                ex.GetType().Name,
                ex is Win32Exception win32 ? win32.NativeErrorCode : ex.HResult);
            return false;
        }
    }

    private static bool StartProcess(ProcessStartInfo start)
    {
        // A shell launch may hand the work to a running process and return no process object: that is a success too.
        using var process = Process.Start(start);
        return process is not null || start.UseShellExecute;
    }
}
