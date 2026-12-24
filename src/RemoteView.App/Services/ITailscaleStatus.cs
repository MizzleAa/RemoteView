using RemoteView.Core.Abstractions;

namespace RemoteView.App.Services;

/// <summary>
/// The app's one gateway to this PC's Tailscale (docs/plans/VPN.md D4, §5.4.1): the settings' '외부 접속' section, the
/// 'Tailscale 기기' modal and the session hints ask here, never <see cref="ITailscale"/> themselves. Requests that come at
/// the same time wait for one check (single flight). A request's cancellation only stops its own wait: the shared check
/// runs on (it has its own five-second limit). Nothing checks at startup or on a timer. UI thread only.
/// </summary>
public interface ITailscaleStatus
{
    /// <summary>
    /// The result of a check that finished at most <paramref name="maxAge"/> ago, or the check that is running, or a new
    /// one. <see cref="TimeSpan.Zero"/> never reuses a finished result (it joins a running check). Never throws for a
    /// missing, stopped or failing Tailscale; a cancelled request ends with <see cref="OperationCanceledException"/>.
    /// </summary>
    Task<TailscaleSnapshot> GetAsync(TimeSpan maxAge, CancellationToken cancellationToken = default);

    /// <summary>
    /// [Tailscale 열기]: forgets the last result (the user is about to change the state in the Tailscale app, so no request
    /// may reuse it) and starts the Tailscale app. False when it is not installed or could not be started.
    /// </summary>
    bool OpenApp();
}

/// <summary>
/// <see cref="ITailscaleStatus"/> over <see cref="ITailscale"/>: one running check at a time, the last result with the time
/// it finished — on the monotonic clock of <see cref="TimeProvider"/> (<see cref="TimeProvider.GetTimestamp"/>), so a wall
/// clock set back or forward never makes an old result look fresh or a new one look old (review fix n1). [Tailscale
/// 열기] starts a new generation: a check that was already running still answers the requests that wait for it, but its
/// result is not kept and new requests start a check of their own. Logs nothing — <see cref="ITailscale"/> logs every
/// check (states and counts only, VPN.md §5.6).
/// </summary>
public sealed class TailscaleStatusCache(ITailscale tailscale, TimeProvider time) : ITailscaleStatus
{
    private readonly ITailscale _tailscale = tailscale ?? throw new ArgumentNullException(nameof(tailscale));
    private readonly TimeProvider _time = time ?? throw new ArgumentNullException(nameof(time));

    /// <summary>The check that runs now (of the current generation), or null.</summary>
    private Task<TailscaleSnapshot>? _running;

    /// <summary>The result of the last finished check of the current generation, and its monotonic timestamp.</summary>
    private (TailscaleSnapshot Snapshot, long At)? _last;

    /// <summary>Raised by <see cref="OpenApp"/>: what started before it is never kept.</summary>
    private int _generation;

    public Task<TailscaleSnapshot> GetAsync(TimeSpan maxAge, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<TailscaleSnapshot>(cancellationToken);
        }

        if (maxAge > TimeSpan.Zero && _last is { } last && _time.GetElapsedTime(last.At) <= maxAge)
        {
            return Task.FromResult(last.Snapshot);
        }

        var shared = _running ?? Start();
        return cancellationToken.CanBeCanceled ? shared.WaitAsync(cancellationToken) : shared;
    }

    public bool OpenApp()
    {
        _generation++;
        _last = null;
        _running = null;
        return _tailscale.OpenApp();
    }

    /// <summary>A new shared check. Its own token is never cancelled: one request must not end it for the others.</summary>
    private Task<TailscaleSnapshot> Start()
    {
        var shared = CompleteAsync(_tailscale.CheckAsync(CancellationToken.None), _generation);
        if (!shared.IsCompleted)
        {
            _running = shared;
        }

        return shared;
    }

    /// <summary>Keeps the result of <paramref name="check"/> when no [Tailscale 열기] came in between.</summary>
    private async Task<TailscaleSnapshot> CompleteAsync(Task<TailscaleSnapshot> check, int generation)
    {
        try
        {
            var snapshot = await check;
            if (generation == _generation)
            {
                _last = (snapshot, _time.GetTimestamp());
            }

            return snapshot;
        }
        finally
        {
            if (generation == _generation)
            {
                _running = null;
            }
        }
    }
}
