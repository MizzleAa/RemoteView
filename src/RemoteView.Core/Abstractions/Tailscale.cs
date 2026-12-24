using RemoteView.Core.Tailscale;

namespace RemoteView.Core.Abstractions;

/// <summary>How far one check of this PC's Tailscale got (docs/plans/VPN.md §5.2).</summary>
public enum TailscaleAvailability
{
    /// <summary>No Tailscale service on this PC: nothing was run.</summary>
    NotInstalled,

    /// <summary>Installed, but the service is not running (stopped or paused): nothing was run.</summary>
    ServiceNotRunning,

    /// <summary>Installed and not known to be stopped, but the status could not be read (<see cref="TailscaleSnapshot.Failure"/> says why).</summary>
    Unavailable,

    /// <summary>The status was read (<see cref="TailscaleSnapshot.Status"/>).</summary>
    Ready,
}

/// <summary>Why the status could not be read (<see cref="TailscaleAvailability.Unavailable"/>), for the log and the text.</summary>
public enum TailscaleFailure
{
    /// <summary>No failure.</summary>
    None,

    /// <summary>The command-line program (<c>tailscale.exe</c>) is not in the installation folder.</summary>
    CliMissing,

    /// <summary>The command-line program could not be started.</summary>
    StartFailed,

    /// <summary>It did not finish in time and was ended.</summary>
    TimedOut,

    /// <summary>It printed more than the limit and was ended.</summary>
    TooLarge,

    /// <summary>It ended with a non-zero exit code (for example when the service cannot be reached or another account uses it).</summary>
    ExitCode,

    /// <summary>It printed something that is not a status.</summary>
    Unreadable,
}

/// <summary>The result of one check of this PC's Tailscale. Immutable; <see cref="object.ToString"/> has no names or addresses.</summary>
/// <param name="Availability">How far the check got.</param>
/// <param name="Version">The installed version (of the service's executable), or null when unknown or not installed.</param>
/// <param name="HasApp">The Tailscale app (GUI) is installed, so [Tailscale 열기] can start it.</param>
/// <param name="Status">The status; only when <paramref name="Availability"/> is <see cref="TailscaleAvailability.Ready"/>.</param>
/// <param name="Failure">Why the status could not be read; only when <paramref name="Availability"/> is <see cref="TailscaleAvailability.Unavailable"/>.</param>
public sealed record TailscaleSnapshot(
    TailscaleAvailability Availability,
    string? Version,
    bool HasApp,
    TailscaleStatus? Status,
    TailscaleFailure Failure = TailscaleFailure.None)
{
    /// <summary>Tailscale is installed on this PC (anything but <see cref="TailscaleAvailability.NotInstalled"/>).</summary>
    public bool IsInstalled => Availability != TailscaleAvailability.NotInstalled;
}

/// <summary>
/// This PC's Tailscale (Infrastructure's <c>LocalTailscale</c>): a read-only check and starting the Tailscale app, nothing
/// else. No command that changes Tailscale's state is ever run (D2, ADR-0007).
/// </summary>
public interface ITailscale
{
    /// <summary>
    /// Installation (service key and files) → service state (service control manager) → one run of
    /// <c>tailscale status --json</c>. Does not block the calling thread: the work runs on the thread pool and is awaited.
    /// Never throws for a missing, stopped or failing Tailscale; when <paramref name="cancellationToken"/> is cancelled,
    /// a running process tree is ended and the task is cancelled (<see cref="OperationCanceledException"/>).
    /// </summary>
    Task<TailscaleSnapshot> CheckAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts the Tailscale app (GUI) without arguments and does not wait. False (and a log line) when it is not installed
    /// or could not be started. Any thread.
    /// </summary>
    bool OpenApp();
}
