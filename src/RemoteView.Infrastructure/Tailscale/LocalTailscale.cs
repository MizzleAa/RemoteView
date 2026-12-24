using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Tailscale;
using RemoteView.Infrastructure.Components;

namespace RemoteView.Infrastructure.Tailscale;

/// <summary>
/// This PC's Tailscale, read-only (VP-01, ADR-0007, docs/plans/VPN.md D2 and §5.3). It reads the service key and files,
/// asks the service control manager, and runs <c>tailscale.exe status --json</c> with fixed arguments from the full path
/// of the installation folder (no shell, no window, 5 seconds, 4M characters). [Tailscale 열기] starts the Tailscale app
/// without arguments. No command that changes Tailscale's state is ever run. The log has the state and counts only: no
/// device names, addresses, tailnet, account, login link, output or paths (§5.6).
/// </summary>
public sealed class LocalTailscale : ITailscale
{
    /// <summary>The only arguments ever passed to the command-line program.</summary>
    internal static readonly IReadOnlyList<string> CliArguments = ["status", "--json"];

    /// <summary>How long one status run may take before its process tree is ended.</summary>
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    internal const string ServiceName = "Tailscale";
    internal const string DaemonExecutable = "tailscaled.exe";
    internal const string CliExecutable = "tailscale.exe";
    internal const string AppExecutable = "tailscale-ipn.exe";

    private readonly IRegistryReader _registry;
    private readonly IFileProbe _files;
    private readonly IServiceStatusReader _services;
    private readonly IProcessRunner _runner;
    private readonly Func<ProcessStartInfo, bool> _startApp;
    private readonly ILogger _logger;

    /// <summary>This PC's Tailscale.</summary>
    public LocalTailscale(ILogger<LocalTailscale>? logger = null)
        : this(new WindowsRegistryReader(), new WindowsFileProbe(), new WindowsServiceStatus(), new WindowsProcessRunner(), StartApp, logger)
    {
    }

    internal LocalTailscale(
        IRegistryReader registry,
        IFileProbe files,
        IServiceStatusReader services,
        IProcessRunner runner,
        Func<ProcessStartInfo, bool> startApp,
        ILogger? logger)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(startApp);
        _registry = registry;
        _files = files;
        _services = services;
        _runner = runner;
        _startApp = startApp;
        _logger = logger ?? NullLogger.Instance;
    }

    public Task<TailscaleSnapshot> CheckAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => CheckCoreAsync(cancellationToken), cancellationToken);

    public bool OpenApp()
    {
        // The app's path only: no file version is read (review fix n4).
        var installation = TailscaleInstallation.Locate(_registry, _files, readVersion: false);
        if (installation?.AppPath is null)
        {
            _logger.LogWarning("Tailscale app could not be opened: {Reason}", installation is null ? "not installed" : "the app is missing");
            return false;
        }

        // No arguments: turning on and signing in happen in the app (D2).
        var startInfo = new ProcessStartInfo(installation.AppPath)
        {
            UseShellExecute = false,
            WorkingDirectory = installation.Folder ?? string.Empty,
        };
        try
        {
            if (_startApp(startInfo))
            {
                _logger.LogInformation("Tailscale app opened");
                return true;
            }

            _logger.LogWarning("Tailscale app could not be opened: no process was started");
            return false;
        }
        catch (Win32Exception ex)
        {
            // The type and the error code only: a start failure message may contain the path.
            _logger.LogWarning("Tailscale app could not be opened ({ExceptionType}, error {ErrorCode})", ex.GetType().Name, ex.NativeErrorCode);
            return false;
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning("Tailscale app could not be opened ({ExceptionType}, 0x{HResult:X8})", ex.GetType().Name, ex.HResult);
            return false;
        }
    }

    private static bool StartApp(ProcessStartInfo startInfo)
    {
        using var process = Process.Start(startInfo);
        return process is not null;
    }

    private async Task<TailscaleSnapshot> CheckCoreAsync(CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        var installation = TailscaleInstallation.Locate(_registry, _files);
        if (installation is null)
        {
            return Checked(new TailscaleSnapshot(TailscaleAvailability.NotInstalled, null, false, null), started);
        }

        if (_services.GetState(ServiceName) == ServiceRunState.NotRunning)
        {
            return Checked(new TailscaleSnapshot(TailscaleAvailability.ServiceNotRunning, installation.Version, installation.HasApp, null), started);
        }

        if (installation.CliPath is null)
        {
            return Failed(installation, TailscaleFailure.CliMissing, result: null, started);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = await _runner.RunAsync(installation.CliPath, CliArguments, Timeout, TailscaleStatusParser.MaxLength, cancellationToken).ConfigureAwait(false);
        var failure = result.Status switch
        {
            ProcessRunStatus.StartFailed => TailscaleFailure.StartFailed,
            ProcessRunStatus.TimedOut => TailscaleFailure.TimedOut,
            ProcessRunStatus.TooLarge => TailscaleFailure.TooLarge,
            _ when result.ExitCode != 0 => TailscaleFailure.ExitCode,
            _ => TailscaleFailure.None,
        };
        if (failure != TailscaleFailure.None)
        {
            return Failed(installation, failure, result, started);
        }

        if (!TailscaleStatusParser.TryParse(result.Output, out var status))
        {
            return Failed(installation, TailscaleFailure.Unreadable, result, started);
        }

        return Checked(new TailscaleSnapshot(TailscaleAvailability.Ready, installation.Version, installation.HasApp, status), started);
    }

    /// <summary>One Information line: the availability and, when read, the state and counts (never names or addresses).</summary>
    private TailscaleSnapshot Checked(TailscaleSnapshot snapshot, long started)
    {
        var elapsedMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (snapshot.Status is { } status)
        {
            _logger.LogInformation(
                "Tailscale checked: {Availability}, backend {BackendState}, {Peers} devices ({Online} online), MagicDNS {MagicDns}, {ElapsedMs} ms",
                snapshot.Availability,
                status.BackendState,
                status.Peers.Count,
                status.OnlinePeerCount,
                status.MagicDnsEnabled switch { true => "on", false => "off", null => "unknown" },
                elapsedMs);
        }
        else
        {
            _logger.LogInformation("Tailscale checked: {Availability}, {ElapsedMs} ms", snapshot.Availability, elapsedMs);
        }

        return snapshot;
    }

    /// <summary>One Warning line: the failure, the exit code and the output length only (never the output or standard error).</summary>
    private TailscaleSnapshot Failed(TailscaleInstallation installation, TailscaleFailure failure, ProcessRunResult? result, long started)
    {
        _logger.LogWarning(
            "Tailscale status could not be read: {Failure} (exit code {ExitCode}, error {ErrorCode}, {Chars} chars), {ElapsedMs} ms",
            failure,
            result?.ExitCode ?? 0,
            result?.ErrorCode ?? 0,
            result?.OutputLength ?? 0,
            (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        return new TailscaleSnapshot(TailscaleAvailability.Unavailable, installation.Version, installation.HasApp, null, failure);
    }
}
