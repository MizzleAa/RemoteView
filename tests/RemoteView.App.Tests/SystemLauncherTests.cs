using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using RemoteView.App.Services;

namespace RemoteView.App.Tests;

/// <summary>
/// GR-06, D9: the app opens only https pages, through the shell (the default browser). A stand-in records what would be
/// started: nothing is ever opened by these tests.
/// </summary>
public sealed class SystemLauncherTests
{
    [Theory]
    [InlineData("http://www.google.com/chrome/")]
    [InlineData("file:///C:/Windows/System32/calc.exe")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://example.com/setup.exe")]
    [InlineData("ms-settings:defaultapps")]
    [InlineData("https://user@www.google.com/chrome/")]
    public void OpenUrl_OnlyHttps(string address)
    {
        var started = new List<ProcessStartInfo>();
        var launcher = new SystemLauncher(new TestLogger<SystemLauncher>(), start =>
        {
            started.Add(start);
            return true;
        });

        Assert.False(launcher.OpenUrl(new Uri(address)));
        Assert.False(launcher.OpenUrl(new Uri("chrome/", UriKind.Relative)));
        Assert.Empty(started);

        Assert.True(launcher.OpenUrl(new Uri("https://www.google.com/chrome/")));
        var https = Assert.Single(started);
        Assert.True(https.UseShellExecute);
        Assert.Equal("https://www.google.com/chrome/", https.FileName);
        Assert.Empty(https.ArgumentList);
    }

    [Fact]
    public void OpenUrl_ShellFails_ReturnsFalseAndLogsTheHostOnly()
    {
        var log = new TestLogger<SystemLauncher>();
        var launcher = new SystemLauncher(log, _ => throw new Win32Exception(1155, "No application is associated."));

        Assert.False(launcher.OpenUrl(new Uri("https://www.google.com/chrome/?ref=rv#top")));

        var entry = Assert.Single(log.Entries);
        Assert.Contains("www.google.com", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("ref=rv", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("/chrome/", entry.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Review fix A2: a failed shell start puts its file name — the whole address with its path and query — into the
    /// exception message, so the exception is never logged: only its kind and code (and the host).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OpenUrl_ShellFails_NeverLogsTheExceptionOrItsAddress(bool win32)
    {
        const string Address = "https://remotedesktop.google.com/access/session/rv-secret-device-0123456789?token=rv-secret-query#rv-fragment";
        Exception failure = win32
            ? new Win32Exception(2, "An error occurred trying to start process '" + Address + "'. The system cannot find the file specified.")
            : new InvalidOperationException("Cannot start '" + Address + "'.");
        var log = new TestLogger<SystemLauncher>();
        var launcher = new SystemLauncher(log, _ => throw failure);

        Assert.False(launcher.OpenUrl(new Uri(Address)));

        var entry = Assert.Single(log.Entries);
        Assert.Null(entry.Exception);
        Assert.Contains("remotedesktop.google.com", entry.Message, StringComparison.Ordinal);
        Assert.Contains(failure.GetType().Name, entry.Message, StringComparison.Ordinal);
        Assert.Contains(win32 ? "code 2" : "code " + failure.HResult, entry.Message, StringComparison.Ordinal);
        foreach (var secret in new[] { "/access/session", "rv-secret-device", "token=", "rv-secret-query", "rv-fragment", "cannot find" })
        {
            Assert.DoesNotContain(secret, entry.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// VP-04 (docs/plans/VPN.md D9): the app opens two Windows Settings pages and no other — through the shell, by their
    /// fixed ms-settings addresses — and logs the page's name only. It never changes a setting.
    /// </summary>
    [Fact]
    public void OpenSettingsPage_OnlyTheTwoFixedPages()
    {
        var started = new List<ProcessStartInfo>();
        var log = new TestLogger<SystemLauncher>();
        var launcher = new SystemLauncher(log, start =>
        {
            started.Add(start);
            return true;
        });

        Assert.True(launcher.OpenSettingsPage(WindowsSettingsPage.RemoteDesktop));
        Assert.True(launcher.OpenSettingsPage(WindowsSettingsPage.PowerAndSleep));
        Assert.False(launcher.OpenSettingsPage((WindowsSettingsPage)99));

        Assert.Equal(["ms-settings:remotedesktop", "ms-settings:powersleep"], started.Select(start => start.FileName));
        Assert.All(started, start =>
        {
            Assert.True(start.UseShellExecute);
            Assert.Empty(start.ArgumentList);
            Assert.Empty(start.Arguments);
        });
        Assert.Equal(2, Enum.GetValues<WindowsSettingsPage>().Length);
        Assert.Contains(log.Entries, entry => entry.Message == "Opened Windows settings page RemoteDesktop");
        Assert.Contains(log.Entries, entry => entry.Message == "Opened Windows settings page PowerAndSleep");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenSettingsPage_Fails_IsFalse_AndLogsThePageOnly(bool throws)
    {
        var log = new TestLogger<SystemLauncher>();
        var launcher = new SystemLauncher(log, _ => throws ? throw new Win32Exception(1155, "No application is associated with ms-settings:remotedesktop.") : false);

        Assert.False(launcher.OpenSettingsPage(WindowsSettingsPage.RemoteDesktop));

        var entry = Assert.Single(log.Entries);
        Assert.Null(entry.Exception);
        Assert.Contains("RemoteDesktop", entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("No application", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OpenFolder_StartsExplorerWithThePathAsItsOnlyArgument()
    {
        var started = new List<ProcessStartInfo>();
        var launcher = new SystemLauncher(new TestLogger<SystemLauncher>(), start =>
        {
            started.Add(start);
            return true;
        });
        var folder = Path.Combine(Path.GetTempPath(), "RemoteView.Tests", Guid.NewGuid().ToString("N"));

        try
        {
            Assert.True(launcher.OpenFolder(folder));
        }
        finally
        {
            Directory.Delete(folder);
        }

        var explorer = Assert.Single(started);
        Assert.Equal("explorer.exe", explorer.FileName);
        Assert.Equal([folder], explorer.ArgumentList);
        Assert.False(explorer.UseShellExecute);
    }
}
