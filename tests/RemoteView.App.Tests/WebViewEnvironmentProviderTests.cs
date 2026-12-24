using System.IO;
using RemoteView.App.GoogleRemote;
using RemoteView.App.Services;
using RemoteView.Infrastructure;

namespace RemoteView.App.Tests;

/// <summary>
/// GR-07 "로그인 정보 지우기" (docs/plans/GR.md §5.7): the in-app sessions' user data folder is deleted only while no in-app
/// session holds it; while the browser process still uses it (Chromium's lock file), the deletion waits for the next start —
/// which does it before any in-app session. Only a folder with the app's marker is ever deleted, and the app writes the
/// marker only into a folder it made or an empty one (review fix m5, re-review m5). Temporary folders only; no WebView2 is
/// started (the runtime is reported missing, environments are plain objects).
/// </summary>
public sealed class WebViewEnvironmentProviderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "RemoteView.Tests", "webview-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Folder => Path.Combine(_root, "WebView2");

    private WebViewEnvironmentProvider Provider(TestLogger<WebViewEnvironmentProvider>? log = null) =>
        new(Folder, new ManualTimeProvider(), log ?? new TestLogger<WebViewEnvironmentProvider>(), runtimeHidden: true);

    /// <summary>
    /// A provider over <paramref name="folder"/> whose environments are plain objects (no WebView2 starts) and whose browser
    /// process has already ended (as a moment after the last in-app page closed): clearing never waits for it.
    /// </summary>
    private static WebViewEnvironmentProvider ProviderOver(string folder, TestLogger<WebViewEnvironmentProvider>? log = null) =>
        new(folder, new ManualTimeProvider(), log ?? new TestLogger<WebViewEnvironmentProvider>(), runtimeHidden: true, protectedFolders: [], createEnvironment: (_, exited) =>
        {
            exited();
            return Task.FromResult(new object());
        });

    /// <summary>What a used profile of the app leaves: its marker and WebView2's profile (made-up names and contents, nothing real).</summary>
    private void FillFolder()
    {
        Directory.CreateDirectory(Path.Combine(Folder, "EBWebView", "Default", "Network"));
        File.WriteAllText(Path.Combine(Folder, "EBWebView", "Default", "Network", "Cookies"), "rv-test-cookie");
        File.WriteAllText(Path.Combine(Folder, "EBWebView", "Local State"), "{}");
        File.WriteAllText(Path.Combine(Folder, "remoteview.owner"), "rv-test");
    }

    [Fact]
    public async Task ClearAsync_NoInAppSession_DeletesTheFolder()
    {
        FillFolder();
        var log = new TestLogger<WebViewEnvironmentProvider>();
        var provider = Provider(log);

        Assert.Equal(InAppSignInClearResult.Cleared, await provider.ClearAsync());

        Assert.False(Directory.Exists(Folder));
        Assert.False(File.Exists(provider.PendingDeleteMarker));
        Assert.Contains(log.Entries, entry => entry.Message.Contains("Cleared", StringComparison.Ordinal));

        // Nothing there: nothing to do, still a success.
        Assert.Equal(InAppSignInClearResult.Cleared, await provider.ClearAsync());
    }

    [Fact]
    public async Task ClearAsync_WhileAnInAppControlExists_DeletesNothing()
    {
        FillFolder();
        var provider = Provider();
        provider.ControlCreated();

        Assert.Equal(InAppSignInClearResult.SessionsOpen, await provider.ClearAsync());
        Assert.True(Directory.Exists(Folder));
        Assert.False(File.Exists(provider.PendingDeleteMarker));

        provider.ControlDisposed();
        Assert.Equal(0, provider.OpenControls);
        Assert.Equal(InAppSignInClearResult.Cleared, await provider.ClearAsync());
    }

    /// <summary>A browser process still holds the folder (its lock file is there): nothing is deleted now, the next start does it.</summary>
    [Fact]
    public async Task ClearAsync_WhileTheBrowserStillHoldsTheFolder_DeletesItAtTheNextStart()
    {
        FillFolder();
        File.WriteAllText(Path.Combine(Folder, "EBWebView", "lockfile"), string.Empty);
        var provider = Provider();

        Assert.Equal(InAppSignInClearResult.AtNextStart, await provider.ClearAsync());
        Assert.True(File.Exists(Path.Combine(Folder, "EBWebView", "Default", "Network", "Cookies"))); // Not half deleted.
        Assert.True(File.Exists(provider.PendingDeleteMarker));

        // The browser exited (its lock file is gone); the next start deletes the folder before any in-app session.
        File.Delete(Path.Combine(Folder, "EBWebView", "lockfile"));
        var next = Provider();
        next.StartPendingClear();
        Assert.Equal(InAppSignInClearResult.Cleared, await next.ClearAsync()); // Waits for the startup deletion first.
        Assert.False(Directory.Exists(Folder));
        Assert.False(File.Exists(next.PendingDeleteMarker));
    }

    [Fact]
    public void StartPendingClear_WithoutAMarker_TouchesNothing()
    {
        FillFolder();
        var provider = Provider();

        provider.StartPendingClear();

        Assert.True(Directory.Exists(Folder));
    }

    /// <summary>
    /// A file the deletion cannot remove (open elsewhere): what can go goes now, the rest at the next start. Re-review m5:
    /// the app's marker goes last, so the half-deleted folder is still the app's when the next start comes back to it.
    /// </summary>
    [Fact]
    public async Task ClearAsync_AFileInUse_DeletesItAtTheNextStart()
    {
        FillFolder();
        var provider = Provider();
        var cookies = Path.Combine(Folder, "EBWebView", "Default", "Network", "Cookies");
        await using (new FileStream(cookies, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Equal(InAppSignInClearResult.AtNextStart, await provider.ClearAsync());
        }

        Assert.True(File.Exists(provider.PendingDeleteMarker));
        Assert.False(File.Exists(Path.Combine(Folder, "EBWebView", "Local State"))); // What could go, went.
        Assert.True(File.Exists(provider.OwnerMarker)); // Still the app's folder.
        Assert.Equal(WebViewEnvironmentProvider.FolderVerdict.Ours, WebViewEnvironmentProvider.Inspect(Folder, "WebView2", []));

        Assert.Equal(InAppSignInClearResult.Cleared, provider.DeleteFolder());
        Assert.False(Directory.Exists(Folder));
        Assert.False(File.Exists(provider.PendingDeleteMarker));
    }

    /// <summary>UI tests can report the runtime missing (REMOTEVIEW_TEST_COMPONENTS): then WebView2 is never even asked.</summary>
    [Fact]
    public void RuntimeVersion_Hidden_IsNull()
    {
        var log = new TestLogger<WebViewEnvironmentProvider>();
        Assert.Null(Provider(log).RuntimeVersion());
        Assert.Empty(log.Entries);
    }

    [Fact]
    public void Paths_FollowTheDataFolder()
    {
        var provider = Provider();
        Assert.Equal(Folder, provider.DataDirectory);
        Assert.Equal(Folder + ".delete-pending", provider.PendingDeleteMarker);
        Assert.Equal(Path.Combine(Folder, "EBWebView", "lockfile"), provider.LockFile);
        Assert.Equal(Path.Combine(Folder, "remoteview.owner"), provider.OwnerMarker);
    }

    /// <summary>
    /// Review fix m5: only the app's own folder is deleted — the one with its marker. A folder with anything in it and no
    /// marker is someone else's: nothing in it is touched.
    /// </summary>
    [Fact]
    public async Task ClearAsync_AFolderTheAppDidNotMake_DeletesNothing()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(Path.Combine(Folder, "notes.txt"), "rv-test-someone-else");
        var log = new TestLogger<WebViewEnvironmentProvider>();
        var provider = Provider(log);

        Assert.Equal(InAppSignInClearResult.NotDeleted, await provider.ClearAsync());
        Assert.True(File.Exists(Path.Combine(Folder, "notes.txt")));
        Assert.False(File.Exists(provider.PendingDeleteMarker)); // Not tried again at every start.
        Assert.Contains(log.Entries, entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning && entry.Message.Contains("not made by the app", StringComparison.Ordinal));

        // The app's marker makes it the app's folder.
        File.WriteAllText(provider.OwnerMarker, "rv-test");
        Assert.Equal(InAppSignInClearResult.Cleared, await provider.ClearAsync());
        Assert.False(Directory.Exists(Folder));
    }

    /// <summary>m5: a junction (or link) in the folder's place is never followed nor deleted: what it points to stays.</summary>
    [Fact]
    public async Task ClearAsync_AJunction_DeletesNothing()
    {
        var target = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(Path.Combine(target, "EBWebView"));
        File.WriteAllText(Path.Combine(target, "remoteview.owner"), "rv-test");
        File.WriteAllText(Path.Combine(target, "EBWebView", "Local State"), "{}");
        Directory.CreateDirectory(_root);
        CreateJunction(Folder, target);
        var provider = Provider();

        Assert.Equal(WebViewEnvironmentProvider.FolderVerdict.Link, WebViewEnvironmentProvider.Inspect(Folder, "WebView2", []));
        Assert.Equal(InAppSignInClearResult.NotDeleted, await provider.ClearAsync());
        Assert.True(Directory.Exists(Folder));
        Assert.True(File.Exists(Path.Combine(target, "EBWebView", "Local State")));

        Directory.Delete(Folder); // The junction only.
    }

    [Fact]
    public void Inspect_TellsTheAppsFolderApart()
    {
        Assert.Equal(WebViewEnvironmentProvider.FolderVerdict.Missing, WebViewEnvironmentProvider.Inspect(Folder, "WebView2", []));

        Directory.CreateDirectory(Folder);
        Assert.Equal(WebViewEnvironmentProvider.FolderVerdict.Empty, WebViewEnvironmentProvider.Inspect(Folder, "WebView2", []));

        // Re-review m5: WebView2's own profile folder alone is what every WebView2 user data folder looks like — not the app's.
        Directory.CreateDirectory(Path.Combine(Folder, "EBWebView"));
        Assert.Equal(WebViewEnvironmentProvider.FolderVerdict.NotOurs, WebViewEnvironmentProvider.Inspect(Folder, "WebView2", []));

        File.WriteAllText(Path.Combine(Folder, "other.txt"), "rv-test");
        Assert.Equal(WebViewEnvironmentProvider.FolderVerdict.NotOurs, WebViewEnvironmentProvider.Inspect(Folder, "WebView2", []));

        File.WriteAllText(Path.Combine(Folder, "remoteview.owner"), "rv-test");
        Assert.Equal(WebViewEnvironmentProvider.FolderVerdict.Ours, WebViewEnvironmentProvider.Inspect(Folder, "WebView2", []));

        // Not the expected name, or a protected folder inside: never.
        Assert.Equal(WebViewEnvironmentProvider.FolderVerdict.NotOurs, WebViewEnvironmentProvider.Inspect(Folder, "WebView3", []));
        Assert.Equal(WebViewEnvironmentProvider.FolderVerdict.NotOurs, WebViewEnvironmentProvider.Inspect(Folder, "WebView2", [Path.Combine(Folder, "Documents")]));
    }

    /// <summary>
    /// Re-review m5: REMOTEVIEW_DATA_DIR (or a portable data folder) points where another app keeps its WebView2 profile —
    /// a <c>WebView2</c> folder holding only <c>EBWebView</c>, like every WebView2 user data folder. It is not the app's:
    /// an in-app session uses it as it is, but the app never writes its marker into it, and clearing the sign-in deletes
    /// nothing in it — not then, not at a later start.
    /// </summary>
    [Fact]
    public async Task AnotherAppsProfileWhereTheDataFolderPoints_IsNeverMarkedNorDeleted()
    {
        var otherApp = Path.Combine(_root, "other-app");
        var folder = AppPaths.Resolve(name => name == AppPaths.DataDirectoryVariable ? otherApp : null, _root, _ => _root).WebViewDataDirectory;
        Assert.Equal(Path.Combine(otherApp, "WebView2"), folder);
        Directory.CreateDirectory(Path.Combine(folder, "EBWebView", "Default"));
        File.WriteAllText(Path.Combine(folder, "EBWebView", "Local State"), "{}");
        Assert.Equal(WebViewEnvironmentProvider.FolderVerdict.NotOurs, WebViewEnvironmentProvider.Inspect(folder, "WebView2", []));

        var log = new TestLogger<WebViewEnvironmentProvider>();
        var provider = ProviderOver(folder, log);
        await provider.GetEnvironmentAsync(); // An in-app session starts there…
        Assert.False(File.Exists(provider.OwnerMarker)); // …and the folder still is not the app's.
        Assert.Contains(log.Entries, entry => entry.Level == Microsoft.Extensions.Logging.LogLevel.Warning && entry.Message.Contains("not the app's own (NotOurs)", StringComparison.Ordinal));

        Assert.Equal(InAppSignInClearResult.NotDeleted, await provider.ClearAsync());
        Assert.True(File.Exists(Path.Combine(folder, "EBWebView", "Local State")));
        Assert.False(File.Exists(provider.PendingDeleteMarker));

        var later = ProviderOver(folder);
        later.StartPendingClear();
        await later.GetEnvironmentAsync();
        Assert.False(File.Exists(later.OwnerMarker));
        Assert.True(File.Exists(Path.Combine(folder, "EBWebView", "Local State")));
    }

    /// <summary>
    /// Re-review m5: the app writes its marker only into a folder it has just made, or an empty one — never into one that
    /// holds anything (a file of someone else's, or WebView2's own folder that a development build left without a marker).
    /// </summary>
    [Fact]
    public async Task TheAppMarks_OnlyAFolderItMade_OrAnEmptyOne()
    {
        var made = ProviderOver(Folder);
        await made.GetEnvironmentAsync();
        Assert.True(File.Exists(made.OwnerMarker));
        Assert.Equal(WebViewEnvironmentProvider.FolderVerdict.Ours, WebViewEnvironmentProvider.Inspect(Folder, "WebView2", []));

        var empty = Path.Combine(_root, "empty", "WebView2");
        Directory.CreateDirectory(empty);
        var emptyProvider = ProviderOver(empty);
        await emptyProvider.GetEnvironmentAsync();
        Assert.True(File.Exists(emptyProvider.OwnerMarker));

        foreach (var content in new[] { "notes.txt", "EBWebView" })
        {
            var full = Path.Combine(_root, "full-" + content, "WebView2");
            Directory.CreateDirectory(full);
            if (content == "EBWebView")
            {
                Directory.CreateDirectory(Path.Combine(full, content));
            }
            else
            {
                File.WriteAllText(Path.Combine(full, content), "rv-test");
            }

            var provider = ProviderOver(full);
            await provider.GetEnvironmentAsync();
            Assert.False(File.Exists(provider.OwnerMarker), content);
            Assert.Equal(InAppSignInClearResult.NotDeleted, await provider.ClearAsync());
            Assert.True(Path.Exists(Path.Combine(full, content)), content);
        }
    }

    /// <summary>m5: the place and name rule — never a drive's root, a protected folder or a folder that holds one.</summary>
    [Theory]
    [InlineData(@"C:\Users\someone\AppData\Local\RemoteView\WebView2", true)]
    [InlineData(@"C:\Users\someone\AppData\Local\RemoteView\WebView2\", true)]
    [InlineData(@"D:\portable\WebView2", true)]
    [InlineData(@"C:\Users\someone\AppData\Local\RemoteView\Other", false)]
    [InlineData(@"C:\", false)]
    [InlineData(@"C:\WebView2", true)]
    [InlineData(@"C:\Users\someone\WebView2", false)] // It holds a protected folder.
    [InlineData(@"C:\Users\someone\Documents\WebView2", false)] // It is one.
    [InlineData(@"relative\WebView2", false)]
    public void IsDeletablePlace_OnlyTheAppsPlace(string path, bool deletable)
    {
        string[] protectedFolders = [@"C:\Users\someone\WebView2\Desktop", @"C:\Users\someone\Documents\WebView2", @"C:\Windows"];
        Assert.Equal(deletable, WebViewEnvironmentProvider.IsDeletablePlace(path, "WebView2", protectedFolders));
    }

    /// <summary>m5: environment variables that take WebView2 elsewhere are named in the log — never their values.</summary>
    [Fact]
    public void OverriddenVariables_NamesOnly()
    {
        var environment = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["WEBVIEW2_USER_DATA_FOLDER"] = @"C:\rv-test-secret-path",
            ["WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS"] = "--rv-test-secret-switch",
            ["WEBVIEW2_RELEASE_CHANNEL_PREFERENCE"] = " ",
            ["PATH"] = @"C:\Windows",
        };

        var names = WebViewEnvironmentProvider.OverriddenVariables(name => environment.GetValueOrDefault(name));

        Assert.Equal(["WEBVIEW2_USER_DATA_FOLDER", "WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS"], names);
        Assert.Contains("WEBVIEW2_BROWSER_EXECUTABLE_FOLDER", WebViewEnvironmentProvider.OverrideVariables);
    }

    /// <summary>
    /// Review fix m4: an in-app session that starts while "로그인 정보 지우기" deletes the folder gets its environment only
    /// after the deletion — a new one, over a new folder (with the app's marker), never the old browser's or a half-deleted
    /// folder.
    /// </summary>
    [Fact]
    public async Task ANewEnvironment_WaitsForTheRunningDeletion()
    {
        FillFolder();
        var made = new List<(object Environment, bool CookiesThere)>();
        Action? browserExited = null;
        var provider = new WebViewEnvironmentProvider(Folder, new ManualTimeProvider(), new TestLogger<WebViewEnvironmentProvider>(), runtimeHidden: true, protectedFolders: [], createEnvironment: (folder, exited) =>
        {
            browserExited = exited;
            var environment = new object();
            made.Add((environment, File.Exists(Path.Combine(folder, "EBWebView", "Default", "Network", "Cookies"))));
            return Task.FromResult(environment);
        });

        var old = await provider.GetEnvironmentAsync(); // An in-app session ran (and closed): its browser process still runs.
        Assert.True(made[0].CookiesThere);

        var clearing = provider.ClearAsync(); // It waits for that browser process to let go of the folder.
        var next = provider.GetEnvironmentAsync(); // A new in-app session starts meanwhile.
        Assert.False(clearing.IsCompleted);
        Assert.False(next.IsCompleted);

        browserExited!(); // The old browser process exits: the deletion runs, then the new environment is made.
        Assert.Equal(InAppSignInClearResult.Cleared, await clearing);
        var environment = await next;

        Assert.NotSame(old, environment);
        Assert.Equal(2, made.Count);
        Assert.False(made[1].CookiesThere);
        Assert.True(File.Exists(provider.OwnerMarker));
    }

    /// <summary>A directory junction (no administrator rights needed, unlike a symbolic link).</summary>
    private static void CreateJunction(string link, string target)
    {
        using var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/J", link, target },
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        mklink.WaitForExit(10_000);
        Assert.True(Directory.Exists(link), "The junction could not be made.");
    }
}
