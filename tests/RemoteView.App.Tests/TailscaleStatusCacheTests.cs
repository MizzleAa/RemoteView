using RemoteView.App.Services;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Tailscale;

namespace RemoteView.App.Tests;

/// <summary>
/// The app's one Tailscale gateway (docs/plans/VPN.md D4, §5.4.1): requests at the same time share one check, a recent
/// result is reused only within the asked age, one request's cancellation never ends the shared check, and [Tailscale
/// 열기] forgets the last result — also a result of a check that was already running.
/// </summary>
public sealed class TailscaleStatusCacheTests
{
    private static readonly TailscaleSnapshot Stopped = TailscaleSamples.InState(TailscaleBackendState.Stopped);
    private static readonly TailscaleSnapshot Running = TailscaleSamples.Running();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ConcurrentRequests_ShareOneCheck()
    {
        var tailscale = new FakeTailscale();
        var cache = new TailscaleStatusCache(tailscale, new ManualTimeProvider());

        var first = cache.GetAsync(TimeSpan.Zero, Token);
        var second = cache.GetAsync(TimeSpan.Zero, Token);
        var third = cache.GetAsync(TimeSpan.FromSeconds(2), Token);

        Assert.Equal(1, tailscale.Checks);
        Assert.False(first.IsCompleted);
        tailscale.Finish(0, Running);
        Assert.Same(Running, await first);
        Assert.Same(Running, await second);
        Assert.Same(Running, await third);

        // The shared check is never cancellable by one request.
        Assert.False(Assert.Single(tailscale.Tokens).CanBeCanceled);
    }

    [Fact]
    public async Task RecentResult_IsReusedWithinTheAskedAge_ThenCheckedAgain()
    {
        var tailscale = new FakeTailscale();
        var time = new ManualTimeProvider();
        var cache = new TailscaleStatusCache(tailscale, time);
        var first = cache.GetAsync(TimeSpan.Zero, Token);
        tailscale.Finish(0, Stopped);
        await first;

        time.Advance(TimeSpan.FromSeconds(1.5));
        Assert.Same(Stopped, await cache.GetAsync(TimeSpan.FromSeconds(2), Token));
        Assert.Equal(1, tailscale.Checks);

        // A fresh check (zero age) never reuses it.
        var fresh = cache.GetAsync(TimeSpan.Zero, Token);
        Assert.Equal(2, tailscale.Checks);
        tailscale.Finish(1, Running);
        Assert.Same(Running, await fresh);

        // Older than the asked age: checked again.
        time.Advance(TimeSpan.FromSeconds(2.5));
        var late = cache.GetAsync(TimeSpan.FromSeconds(2), Token);
        Assert.Equal(3, tailscale.Checks);
        tailscale.Finish(2, Stopped);
        Assert.Same(Stopped, await late);
    }

    /// <summary>
    /// Review fix n1: a result's age is measured on the monotonic clock. The wall clock set forward makes no fresh result
    /// old; set back, it makes no old result fresh (a wall-clock age would be negative — "fresh" for as long as it went back).
    /// </summary>
    [Fact]
    public async Task Age_IsMeasuredOnTheMonotonicClock_NotTheWallClock()
    {
        var tailscale = new FakeTailscale();
        var time = new ManualTimeProvider();
        var cache = new TailscaleStatusCache(tailscale, time);
        var first = cache.GetAsync(TimeSpan.Zero, Token);
        tailscale.Finish(0, Stopped);
        await first;

        time.Now += TimeSpan.FromHours(1);
        Assert.Same(Stopped, await cache.GetAsync(TimeSpan.FromSeconds(2), Token));
        Assert.Equal(1, tailscale.Checks);

        time.Now -= TimeSpan.FromDays(1);
        time.Advance(TimeSpan.FromSeconds(3));
        var late = cache.GetAsync(TimeSpan.FromSeconds(2), Token);
        Assert.Equal(2, tailscale.Checks);
        tailscale.Finish(1, Running);
        Assert.Same(Running, await late);
    }

    [Fact]
    public async Task ACheckThatAnswersAtOnce_IsKeptAndNotLeftRunning()
    {
        var tailscale = new FakeTailscale { AnswerAtOnce = Running };
        var cache = new TailscaleStatusCache(tailscale, new ManualTimeProvider());

        Assert.Same(Running, await cache.GetAsync(TimeSpan.Zero, Token));
        Assert.Same(Running, await cache.GetAsync(TimeSpan.FromSeconds(2), Token));
        Assert.Equal(1, tailscale.Checks);

        // Nothing was left "running": a fresh request checks again.
        Assert.Same(Running, await cache.GetAsync(TimeSpan.Zero, Token));
        Assert.Equal(2, tailscale.Checks);
    }

    [Fact]
    public async Task CancelledRequest_StopsOnlyItsOwnWait()
    {
        var tailscale = new FakeTailscale();
        var cache = new TailscaleStatusCache(tailscale, new ManualTimeProvider());
        using var cancel = new CancellationTokenSource();

        var cancelled = cache.GetAsync(TimeSpan.Zero, cancel.Token);
        var other = cache.GetAsync(TimeSpan.Zero, Token);
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        Assert.False(other.IsCompleted);
        tailscale.Finish(0, Running);
        Assert.Same(Running, await other);
        Assert.Equal(1, tailscale.Checks);
    }

    [Fact]
    public async Task AlreadyCancelledRequest_StartsNothing()
    {
        var tailscale = new FakeTailscale();
        var cache = new TailscaleStatusCache(tailscale, new ManualTimeProvider());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.GetAsync(TimeSpan.Zero, new CancellationToken(canceled: true)));

        Assert.Equal(0, tailscale.Checks);
    }

    /// <summary>
    /// [Tailscale 열기]: the user is about to change the state, so neither the last result nor the result of a check that
    /// was running then may answer a later request — the waiters of that check still get it.
    /// </summary>
    [Fact]
    public async Task OpenApp_ForgetsTheLastResult_AndTheResultOfACheckThatWasRunning()
    {
        var tailscale = new FakeTailscale();
        var time = new ManualTimeProvider();
        var cache = new TailscaleStatusCache(tailscale, time);
        var done = cache.GetAsync(TimeSpan.Zero, Token);
        tailscale.Finish(0, Stopped);
        await done;

        Assert.True(cache.OpenApp());
        Assert.Equal(1, tailscale.OpenAppCalls);
        var afterOpen = cache.GetAsync(TimeSpan.FromMinutes(1), Token);
        Assert.Equal(2, tailscale.Checks);

        // A check runs while the app is opened again: its waiter gets its result, nobody later does.
        Assert.True(cache.OpenApp());
        var newer = cache.GetAsync(TimeSpan.FromMinutes(1), Token);
        Assert.Equal(3, tailscale.Checks);
        tailscale.Finish(1, Stopped);
        Assert.Same(Stopped, await afterOpen);
        Assert.False(newer.IsCompleted);
        tailscale.Finish(2, Running);
        Assert.Same(Running, await newer);
        Assert.Same(Running, await cache.GetAsync(TimeSpan.FromMinutes(1), Token));
        Assert.Equal(3, tailscale.Checks);
    }

    [Fact]
    public void OpenApp_SaysWhetherTheAppStarted()
    {
        var tailscale = new FakeTailscale { OpenAppResult = false };
        var cache = new TailscaleStatusCache(tailscale, new ManualTimeProvider());

        Assert.False(cache.OpenApp());
        Assert.Equal(1, tailscale.OpenAppCalls);
        Assert.Equal(0, tailscale.Checks);
    }

    /// <summary>This PC's Tailscale as the test drives it: every check waits for <see cref="Finish"/> unless <see cref="AnswerAtOnce"/>.</summary>
    private sealed class FakeTailscale : ITailscale
    {
        private readonly List<TaskCompletionSource<TailscaleSnapshot>> _checks = [];

        public TailscaleSnapshot? AnswerAtOnce { get; init; }

        public bool OpenAppResult { get; init; } = true;

        public int Checks => _checks.Count + AnsweredAtOnce;

        public int AnsweredAtOnce { get; private set; }

        public List<CancellationToken> Tokens { get; } = [];

        public int OpenAppCalls { get; private set; }

        public Task<TailscaleSnapshot> CheckAsync(CancellationToken cancellationToken = default)
        {
            Tokens.Add(cancellationToken);
            if (AnswerAtOnce is { } snapshot)
            {
                AnsweredAtOnce++;
                return Task.FromResult(snapshot);
            }

            var check = new TaskCompletionSource<TailscaleSnapshot>();
            _checks.Add(check);
            return check.Task;
        }

        public void Finish(int index, TailscaleSnapshot snapshot) => _checks[index].SetResult(snapshot);

        public bool OpenApp()
        {
            OpenAppCalls++;
            return OpenAppResult;
        }
    }
}
