#if DEBUG
using System.IO;
using Microsoft.Extensions.Logging;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Tailscale;

namespace RemoteView.App.Services;

/// <summary>
/// UI tests only (Debug builds, <see cref="TestSwitches.Tailscale"/>, docs/plans/VPN.md §5.7): this PC's Tailscale as the
/// test describes it. No process is ever started and the PC's real Tailscale is never read — also when one is installed.
/// A status file goes through the real <see cref="TailscaleStatusParser"/> (its <c>BackendState</c> too). Every check logs
/// one line like the real one ("Tailscale checked …": the state and the counts, never a name or an address); [Tailscale
/// 열기] logs "Test Tailscale: the app would open".
/// </summary>
internal sealed class TestTailscale(TestTailscaleSetting setting, ILogger<TestTailscale> logger) : ITailscale
{
    /// <summary>The version of an installed test Tailscale (the component check says the same).</summary>
    public const string Version = "1.0.0.0";

    public Task<TailscaleSnapshot> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<TailscaleSnapshot>(cancellationToken);
        }

        // Off the UI thread like the real check (the status file is read there).
        return Task.Run(
            () =>
            {
                var snapshot = Describe();
                logger.LogInformation(
                    "Tailscale checked (test switch {Mode}): {Availability}, {Status}",
                    setting.Mode,
                    snapshot.Availability,
                    snapshot.Status?.ToString() ?? "no status");
                return snapshot;
            },
            cancellationToken);
    }

    public bool OpenApp()
    {
        if (setting.Mode == TestTailscaleMode.Missing)
        {
            logger.LogWarning("Test Tailscale: not installed; no app to open");
            return false;
        }

        logger.LogInformation("Test Tailscale: the app would open");
        return true;
    }

    /// <summary>What the switch describes (the status file is read now).</summary>
    internal TailscaleSnapshot Describe() => setting.Mode switch
    {
        TestTailscaleMode.Missing => new(TailscaleAvailability.NotInstalled, null, false, null),
        TestTailscaleMode.ServiceStopped => new(TailscaleAvailability.ServiceNotRunning, Version, true, null),
        TestTailscaleMode.Stopped => Ready(new TailscaleStatus { BackendState = TailscaleBackendState.Stopped }),
        TestTailscaleMode.NeedsLogin => Ready(new TailscaleStatus { BackendState = TailscaleBackendState.NeedsLogin }),
        TestTailscaleMode.NeedsApproval => Ready(new TailscaleStatus { BackendState = TailscaleBackendState.NeedsMachineAuth }),
        TestTailscaleMode.StatusFile => FromFile(setting.StatusFile),
        _ => Unreadable(),
    };

    private static TailscaleSnapshot Ready(TailscaleStatus status) => new(TailscaleAvailability.Ready, Version, true, status);

    private static TailscaleSnapshot Unreadable() =>
        new(TailscaleAvailability.Unavailable, Version, true, null, TailscaleFailure.Unreadable);

    /// <summary>The file's text through the real parser; a missing or unreadable file, or text that is no status, is unreadable.</summary>
    private static TailscaleSnapshot FromFile(string? path)
    {
        try
        {
            return path is not null && File.Exists(path) && TailscaleStatusParser.TryParse(File.ReadAllText(path), out var status)
                ? Ready(status)
                : Unreadable();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Unreadable();
        }
    }
}
#endif
