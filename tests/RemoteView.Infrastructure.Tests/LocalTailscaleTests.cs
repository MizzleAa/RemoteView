using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Tailscale;
using RemoteView.Infrastructure.Tailscale;

namespace RemoteView.Infrastructure.Tests;

/// <summary>
/// VP-01 / docs/plans/VPN.md D2, §5.3 and §5.6: this PC's Tailscale with a fake registry, fake files, a fake service
/// control manager and a fake process runner. Nothing real is touched: no Tailscale, registry, service, process or
/// network. The status JSON is made up (rv-test-* devices, tailnet-test.ts.net, 100.64.0.x, a fake login link).
/// </summary>
public sealed class LocalTailscaleTests
{
    private const string ServiceKey = @"SYSTEM\CurrentControlSet\Services\Tailscale";
    private const string Folder = FakeFiles.ProgramFiles + @"\Tailscale";
    private const string Daemon = Folder + @"\tailscaled.exe";
    private const string Cli = Folder + @"\tailscale.exe";
    private const string App = Folder + @"\tailscale-ipn.exe";
    private const string OtherFolder = @"D:\Apps\Tailscale";

    private const string RunningJson = """
        {
          "BackendState": "Running",
          "AuthURL": "https://login.tailscale.com/a/rv-test-0000",
          "Self": { "HostName": "RV-TEST-A", "DNSName": "rv-test-a.tailnet-test.ts.net.", "OS": "windows", "TailscaleIPs": ["100.64.0.11", "fd7a:115c:a1e0::b"], "Online": true },
          "CurrentTailnet": { "Name": "rv-test-user@example.invalid", "MagicDNSSuffix": "tailnet-test.ts.net", "MagicDNSEnabled": true },
          "User": { "1": { "LoginName": "rv-test-user@example.invalid" } },
          "Peer": {
            "nodekey:0000000000000000000000000000000000000000000000000000000000000002": { "HostName": "RV-TEST-B", "DNSName": "rv-test-b.tailnet-test.ts.net.", "OS": "windows", "TailscaleIPs": ["100.64.0.12"], "Online": true },
            "nodekey:0000000000000000000000000000000000000000000000000000000000000003": { "HostName": "rv-test-phone", "DNSName": "rv-test-phone.tailnet-test.ts.net.", "OS": "iOS", "TailscaleIPs": ["100.64.0.13"], "Online": false }
          }
        }
        """;

    /// <summary>Text from the made-up output and the paths: none of it may reach the log (§5.6).</summary>
    private static readonly string[] NeverLogged =
    [
        "rv-test",
        "RV-TEST",
        "tailnet-test",
        "100.64.",
        "fd7a",
        "login.tailscale.com",
        "example.invalid",
        "nodekey",
        "BackendState",
        @"C:\",
        @"D:\",
        "tailscale.exe",
        "tailscale-ipn.exe",
        "tailscaled.exe",
    ];

    private readonly FakeRegistry _registry = new();
    private readonly FakeFiles _files = new();
    private readonly FakeServices _services = new();
    private readonly FakeRunner _runner = new();
    private readonly List<ProcessStartInfo> _started = [];
    private readonly ListLogger<LocalTailscale> _logger = new();
    private Func<ProcessStartInfo, bool> _startApp = static _ => true;

    // ---- CheckAsync: installation → service → one run of the CLI ------------------------------------------------------

    [Fact]
    public async Task NotInstalled_RunsNothing()
    {
        // Files alone (a leftover folder) are not an installation.
        _files.Add(Cli, "1.90.4.0");

        var snapshot = await Create().CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new TailscaleSnapshot(TailscaleAvailability.NotInstalled, null, false, null), snapshot);
        Assert.False(snapshot.IsInstalled);
        Assert.Empty(_services.Queries);
        Assert.Empty(_runner.Runs);
        Assert.Empty(_started);
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.StartsWith("Tailscale checked: NotInstalled, ", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServiceNotRunning_RunsNothing()
    {
        Install();
        _services.State = ServiceRunState.NotRunning;

        var snapshot = await Create().CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new TailscaleSnapshot(TailscaleAvailability.ServiceNotRunning, "1.90.4.0", true, null), snapshot);
        Assert.Equal(["Tailscale"], _services.Queries);
        Assert.Empty(_runner.Runs);
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.StartsWith("Tailscale checked: ServiceNotRunning, ", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ServiceStateUnknown_StillAsksTheCli()
    {
        // Missing, or this user may not query the service: the CLI says what it knows.
        Install();
        _services.State = ServiceRunState.Unknown;
        _runner.Result = Exited(RunningJson);

        var snapshot = await Create().CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(TailscaleAvailability.Ready, snapshot.Availability);
        Assert.Single(_runner.Runs);
    }

    [Fact]
    public async Task Ready_ParsesTheStatus()
    {
        Install();
        _runner.Result = Exited(RunningJson);

        var snapshot = await Create().CheckAsync(TestContext.Current.CancellationToken);

        Assert.True(TailscaleStatusParser.TryParse(RunningJson, out var expected));
        Assert.Equal(new TailscaleSnapshot(TailscaleAvailability.Ready, "1.90.4.0", true, expected), snapshot);
        Assert.Equal(TailscaleFailure.None, snapshot.Failure);
        Assert.Equal(TailscaleBackendState.Running, snapshot.Status!.BackendState);
        Assert.Equal(2, snapshot.Status.Peers.Count);
    }

    [Fact]
    public async Task Ready_WithoutTheApp_HasNoApp()
    {
        Install(app: false);
        _runner.Result = Exited(RunningJson);

        var snapshot = await Create().CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(TailscaleAvailability.Ready, snapshot.Availability);
        Assert.False(snapshot.HasApp);
    }

    [Fact]
    public async Task CliMissing_IsUnavailable_AndRunsNothing()
    {
        Install(cli: false);

        var snapshot = await Create().CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new TailscaleSnapshot(TailscaleAvailability.Unavailable, "1.90.4.0", true, null, TailscaleFailure.CliMissing), snapshot);
        Assert.Empty(_runner.Runs);
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.StartsWith("Tailscale status could not be read: CliMissing ", entry.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CliFailures_AreUnavailable()
    {
        (ProcessRunResult Result, TailscaleFailure Expected)[] cases =
        [
            (new ProcessRunResult(ProcessRunStatus.StartFailed, ErrorCode: 5), TailscaleFailure.StartFailed),
            (new ProcessRunResult(ProcessRunStatus.TimedOut, OutputLength: 12), TailscaleFailure.TimedOut),
            (new ProcessRunResult(ProcessRunStatus.TooLarge, OutputLength: TailscaleStatusParser.MaxLength + 1), TailscaleFailure.TooLarge),

            // A non-zero exit code is a failure even with a status-looking output (another user's Tailscale, no service).
            (new ProcessRunResult(ProcessRunStatus.Exited, 1, RunningJson, RunningJson.Length), TailscaleFailure.ExitCode),
            (new ProcessRunResult(ProcessRunStatus.Exited, -1, string.Empty), TailscaleFailure.ExitCode),
            (Exited("rv-test-b.tailnet-test.ts.net 100.64.0.12 is not JSON"), TailscaleFailure.Unreadable),
            (Exited(string.Empty), TailscaleFailure.Unreadable),
            (Exited("[]"), TailscaleFailure.Unreadable),
        ];

        foreach (var (result, expected) in cases)
        {
            var logger = new ListLogger<LocalTailscale>();
            _runner.Result = result;
            Install();

            var snapshot = await Create(logger).CheckAsync(TestContext.Current.CancellationToken);

            Assert.Equal(new TailscaleSnapshot(TailscaleAvailability.Unavailable, "1.90.4.0", true, null, expected), snapshot);
            var entry = Assert.Single(logger.Entries);
            Assert.Equal(LogLevel.Warning, entry.Level);
            Assert.StartsWith($"Tailscale status could not be read: {expected} (exit code {result.ExitCode}, error {result.ErrorCode}, {result.OutputLength} chars), ", entry.Message, StringComparison.Ordinal);
            AssertNothingSecret(entry);
        }
    }

    [Fact]
    public async Task RunsOnlyTheCli_WithStatusJson_NoWindow()
    {
        Install();
        _runner.Result = Exited(RunningJson);

        await Create().CheckAsync(TestContext.Current.CancellationToken);

        // The full path of the installation's CLI, the two fixed arguments, 5 seconds, the parser's limit.
        var run = Assert.Single(_runner.Runs);
        Assert.Equal(Cli, run.FileName);
        Assert.True(Path.IsPathFullyQualified(run.FileName));
        Assert.Equal(["status", "--json"], run.Arguments);
        Assert.Equal(TimeSpan.FromSeconds(5), run.Timeout);
        Assert.Equal(4 * 1024 * 1024, run.MaxOutputLength);
        Assert.Equal(TailscaleStatusParser.MaxLength, run.MaxOutputLength);

        // The arguments are a constant; no command that changes Tailscale's state is ever there (D2).
        Assert.Equal(["status", "--json"], LocalTailscale.CliArguments);
        string[] stateChanging = ["up", "down", "login", "logout", "set", "switch", "serve", "funnel", "file", "ping", "debug", "cert", "web", "update"];
        Assert.Empty(LocalTailscale.CliArguments.Intersect(stateChanging, StringComparer.OrdinalIgnoreCase));

        // The real runner starts it with no shell and no window (WindowsProcessRunnerTests runs it).
        var startInfo = WindowsProcessRunner.CreateStartInfo(run.FileName, run.Arguments);
        Assert.False(startInfo.UseShellExecute);
        Assert.True(startInfo.CreateNoWindow);
        Assert.Equal(["status", "--json"], startInfo.ArgumentList);
        Assert.Equal(string.Empty, startInfo.Arguments);
    }

    [Fact]
    public void Constants_AreTheDocumentedNames()
    {
        Assert.Equal("Tailscale", LocalTailscale.ServiceName);
        Assert.Equal("tailscaled.exe", LocalTailscale.DaemonExecutable);
        Assert.Equal("tailscale.exe", LocalTailscale.CliExecutable);
        Assert.Equal("tailscale-ipn.exe", LocalTailscale.AppExecutable);
        Assert.Equal(TimeSpan.FromSeconds(5), LocalTailscale.Timeout);
        Assert.Equal(ServiceKey, TailscaleInstallation.ServiceKey);
    }

    [Theory]
    [InlineData("\"" + OtherFolder + "\\tailscaled.exe\"", OtherFolder)]
    [InlineData("\"" + OtherFolder + "\\tailscaled.exe\" --flag", OtherFolder)]
    [InlineData(OtherFolder + @"\tailscaled.exe --flag", OtherFolder)]
    [InlineData(OtherFolder + @"\TAILSCALED.EXE", OtherFolder)]
    [InlineData("tailscaled.exe", Folder)]
    [InlineData(@"Tailscale\tailscaled.exe", Folder)]
    [InlineData(@"\Apps\Tailscale\tailscaled.exe", Folder)]
    [InlineData(OtherFolder + @"\other.exe", Folder)]
    [InlineData(@"\\server\share\Tailscale\tailscaled.exe", Folder)]
    [InlineData(@"\\?\D:\Apps\Tailscale\tailscaled.exe", Folder)]
    [InlineData("", Folder)]
    [InlineData(null, Folder)]

    // Review fix n3: read as stored, and an environment variable — which this process's user controls — is never
    // believed: %ProgramFiles%\Tailscale instead, and the other folder is never even looked at.
    [InlineData(@"%ProgramFiles%\Tailscale\tailscaled.exe", Folder)]
    [InlineData("\"%SystemDrive%\\Apps\\Tailscale\\tailscaled.exe\"", Folder)]
    [InlineData(@"D:\Apps\%TAILSCALE_HOME%\..\Tailscale\tailscaled.exe", Folder)]
    [InlineData(OtherFolder + @"\tailscaled.exe --state=%LOCALAPPDATA%\x", Folder)]
    public async Task FindsTheFolderFromTheServiceOrProgramFiles_NeverThePath(string? imagePath, string expectedFolder)
    {
        // Both folders have everything; only one may be used, and only by full path.
        foreach (var folder in (string[])[Folder, OtherFolder])
        {
            _files.Add(folder + @"\tailscaled.exe", "1.90.4.0");
            _files.Add(folder + @"\tailscale.exe", "1.90.4.0");
            _files.Add(folder + @"\tailscale-ipn.exe", "1.90.4.0");
        }

        _registry.AddKey(RegistryHive.LocalMachine, ServiceKey);
        if (imagePath is not null)
        {
            _registry.Set(RegistryHive.LocalMachine, ServiceKey, "ImagePath", imagePath);
        }

        _runner.Result = Exited(RunningJson);
        var tailscale = Create();

        await tailscale.CheckAsync(TestContext.Current.CancellationToken);
        Assert.True(tailscale.OpenApp());

        Assert.Equal(expectedFolder + @"\tailscale.exe", Assert.Single(_runner.Runs).FileName);
        Assert.Equal(expectedFolder + @"\tailscale-ipn.exe", Assert.Single(_started).FileName);
        Assert.NotEmpty(_files.ExistsChecks);
        Assert.All(_files.ExistsChecks, path => Assert.StartsWith(expectedFolder + @"\", path, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task NoKnownFolder_IsInstalledButUnavailable_AndRunsNothing()
    {
        _registry.AddKey(RegistryHive.LocalMachine, ServiceKey);
        _files.Folders[Environment.SpecialFolder.ProgramFiles] = string.Empty;
        _files.Add("tailscale.exe", "1.90.4.0");

        var tailscale = Create();
        var snapshot = await tailscale.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(new TailscaleSnapshot(TailscaleAvailability.Unavailable, null, false, null, TailscaleFailure.CliMissing), snapshot);
        Assert.False(tailscale.OpenApp());
        Assert.Empty(_runner.Runs);
        Assert.Empty(_started);
        Assert.Empty(_files.ExistsChecks);
    }

    [Fact]
    public async Task CheckAsync_DoesNotBlockTheCaller()
    {
        Install();
        _runner.Result = Exited(RunningJson);
        using var gate = new ManualResetEventSlim();
        _services.Gate = gate;

        var check = Create().CheckAsync(TestContext.Current.CancellationToken);

        // The service query waits for the gate on another thread; the caller already has the task.
        Assert.False(check.IsCompleted);
        gate.Set();
        Assert.Equal(TailscaleAvailability.Ready, (await check).Availability);
    }

    [Fact]
    public async Task Cancelled_WhileRunning_Throws()
    {
        Install();
        using var cancellation = new CancellationTokenSource();
        _runner.Behavior = async token =>
        {
            await cancellation.CancelAsync();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Exited(RunningJson);
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().CheckAsync(cancellation.Token));
        Assert.True(Assert.Single(_runner.Runs).Token.IsCancellationRequested);
    }

    [Fact]
    public async Task Cancelled_Before_RunsNothing()
    {
        Install();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create().CheckAsync(cancellation.Token));
        Assert.Empty(_runner.Runs);
    }

    // ---- OpenApp: the app without arguments --------------------------------------------------------------------------

    [Fact]
    public void OpenApp_StartsTheAppWithoutArguments()
    {
        Install();

        Assert.True(Create().OpenApp());

        var startInfo = Assert.Single(_started);
        Assert.Equal(App, startInfo.FileName);
        Assert.Empty(startInfo.ArgumentList);
        Assert.Equal(string.Empty, startInfo.Arguments);
        Assert.False(startInfo.UseShellExecute);
        Assert.Equal(Folder, startInfo.WorkingDirectory);
        Assert.Empty(_runner.Runs);
        Assert.Empty(_services.Queries);
        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Equal("Tailscale app opened", entry.Message);
    }

    /// <summary>Review fix n4: starting the app needs its path only — no file version is read, the service executable is not looked for.</summary>
    [Fact]
    public void OpenApp_ReadsNoFileVersion()
    {
        Install();

        Assert.True(Create().OpenApp());

        Assert.Equal(App, Assert.Single(_started).FileName);
        Assert.Empty(_files.VersionReads);
        Assert.DoesNotContain(Daemon, _files.ExistsChecks, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void OpenApp_WithoutTheApp_IsFalse()
    {
        Assert.False(Create().OpenApp());

        Install(app: false);
        Assert.False(Create().OpenApp());

        Assert.Empty(_started);
        Assert.Equal(2, _logger.Entries.Count);
        Assert.All(_logger.Entries, entry => Assert.Equal(LogLevel.Warning, entry.Level));
    }

    [Fact]
    public void OpenApp_StartFails_IsFalse_AndLogsTheTypeAndCodeOnly()
    {
        Install();
        Func<ProcessStartInfo, bool>[] failures =
        [
            static _ => false,
            static startInfo => throw new Win32Exception(5, "Access denied: " + startInfo.FileName),
            static startInfo => throw new InvalidOperationException("Cannot start " + startInfo.FileName),
        ];

        foreach (var failure in failures)
        {
            _startApp = failure;
            Assert.False(Create().OpenApp());
        }

        Assert.Equal(3, _logger.Entries.Count);
        Assert.All(_logger.Entries, entry => Assert.Equal(LogLevel.Warning, entry.Level));
        Assert.Contains(_logger.Entries, entry => entry.Message.Contains("Win32Exception, error 5", StringComparison.Ordinal));
        Assert.Contains(_logger.Entries, entry => entry.Message.Contains("InvalidOperationException", StringComparison.Ordinal));
        Assert.All(_logger.Entries, entry => Assert.Null(entry.Exception));
        Assert.All(_logger.Entries, AssertNothingSecret);
    }

    // ---- Log policy (§5.6) --------------------------------------------------------------------------------------------

    [Fact]
    public async Task Logs_HaveNoNamesAddressesOrLoginLink()
    {
        Install();
        _runner.Result = Exited(RunningJson);

        var snapshot = await Create().CheckAsync(TestContext.Current.CancellationToken);

        var entry = Assert.Single(_logger.Entries);
        Assert.Equal(LogLevel.Information, entry.Level);
        Assert.Matches(@"^Tailscale checked: Ready, backend Running, 2 devices \(1 online\), MagicDNS on, \d+ ms$", entry.Message);
        AssertNothingSecret(entry);

        // The snapshot's own text is log-safe too.
        foreach (var text in (string[])[snapshot.ToString(), snapshot.Status!.ToString()])
        {
            Assert.DoesNotContain("rv-test", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("100.64.", text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("""{ "BackendState": "Stopped", "CurrentTailnet": { "MagicDNSEnabled": false } }""", "backend Stopped, 0 devices (0 online), MagicDNS off")]
    [InlineData("""{ "BackendState": "NeedsLogin", "AuthURL": "https://login.tailscale.com/a/rv-test-0000" }""", "backend NeedsLogin, 0 devices (0 online), MagicDNS unknown")]
    public async Task Logs_StateAndCounts_ForEveryState(string json, string expected)
    {
        Install();
        _runner.Result = Exited(json);

        await Create().CheckAsync(TestContext.Current.CancellationToken);

        var entry = Assert.Single(_logger.Entries);
        Assert.Contains(expected, entry.Message, StringComparison.Ordinal);
        AssertNothingSecret(entry);
    }

    private static ProcessRunResult Exited(string output) => new(ProcessRunStatus.Exited, 0, output, output.Length);

    private static void AssertNothingSecret(LogEntry entry)
    {
        foreach (var text in NeverLogged)
        {
            Assert.DoesNotContain(text, entry.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    private LocalTailscale Create(ListLogger<LocalTailscale>? logger = null) =>
        new(_registry, _files, _services, _runner, startInfo =>
        {
            _started.Add(startInfo);
            return _startApp(startInfo);
        }, logger ?? _logger);

    /// <summary>The usual installation in <c>%ProgramFiles%\Tailscale</c>, registered as the service's executable.</summary>
    private void Install(bool cli = true, bool app = true)
    {
        _registry.Set(RegistryHive.LocalMachine, ServiceKey, "ImagePath", "\"" + Daemon + "\"");
        _files.Add(Daemon, "1.90.4.0");
        if (cli)
        {
            _files.Add(Cli, "1.90.4.0");
        }

        if (app)
        {
            _files.Add(App, "1.90.4.0");
        }
    }

    private sealed class FakeServices : IServiceStatusReader
    {
        private readonly List<string> _queries = [];

        public ServiceRunState State { get; set; } = ServiceRunState.Running;

        /// <summary>When set, a query waits for it (at most 10 seconds).</summary>
        public ManualResetEventSlim? Gate { get; set; }

        public IReadOnlyList<string> Queries
        {
            get
            {
                lock (_queries)
                {
                    return [.. _queries];
                }
            }
        }

        public ServiceRunState GetState(string serviceName)
        {
            Gate?.Wait(TimeSpan.FromSeconds(10));
            lock (_queries)
            {
                _queries.Add(serviceName);
            }

            return State;
        }
    }

    private sealed class FakeRunner : IProcessRunner
    {
        private readonly List<Run> _runs = [];

        public ProcessRunResult Result { get; set; } = new(ProcessRunStatus.Exited, 0, "{}", 2);

        /// <summary>When set, decides the result (the run's token is passed).</summary>
        public Func<CancellationToken, Task<ProcessRunResult>>? Behavior { get; set; }

        public IReadOnlyList<Run> Runs
        {
            get
            {
                lock (_runs)
                {
                    return [.. _runs];
                }
            }
        }

        public async Task<ProcessRunResult> RunAsync(string fileName, IReadOnlyList<string> arguments, TimeSpan timeout, int maxOutputLength, CancellationToken cancellationToken)
        {
            lock (_runs)
            {
                _runs.Add(new Run(fileName, [.. arguments], timeout, maxOutputLength, cancellationToken));
            }

            return Behavior is null ? Result : await Behavior(cancellationToken);
        }

        public sealed record Run(string FileName, IReadOnlyList<string> Arguments, TimeSpan Timeout, int MaxOutputLength, CancellationToken Token);
    }
}
