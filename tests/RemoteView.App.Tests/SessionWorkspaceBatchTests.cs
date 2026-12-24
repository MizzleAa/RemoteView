using RemoteView.App.Sessions;
using RemoteView.Core.Model;

namespace RemoteView.App.Tests;

/// <summary>
/// Batch connect (CM-05, M4 D7): the first connection opens at once, every further new session one
/// <see cref="SessionWorkspace.BatchConnectInterval"/> later, in the given order; open connections are shown in their turn
/// without a wait, deleted ones are skipped, the pending count follows every turn, and the queue stops when the user
/// cancels it (M4 6a: [중지], also against a turn the timer already handed over) or the app starts closing. Later turns
/// run on the app's UI thread context the workspace was given, never on the timer's thread (review fixes m4, A3).
/// </summary>
public sealed class SessionWorkspaceBatchTests
{
    private static readonly TimeSpan Interval = SessionWorkspace.BatchConnectInterval;

    [Fact]
    public void OpenSequentially_OpensInOrderOneIntervalApart()
    {
        var app = TestApp.WithSample();
        var start = app.Time.Now;
        var openedAt = new List<(string Name, DateTimeOffset At)>();
        app.Sessions.SessionsChanged += (_, _) =>
        {
            foreach (var created in app.Factory.Created.Skip(openedAt.Count))
            {
                openedAt.Add((created.DisplayName, app.Time.Now));
            }
        };

        var queued = app.Sessions.OpenSequentially([TestApp.Files01, TestApp.Web01, TestApp.Build01]);

        Assert.Equal(3, queued);
        Assert.Equal(["file-01"], openedAt.Select(entry => entry.Name));
        app.Time.Advance(Interval - TimeSpan.FromMilliseconds(1));
        Assert.Single(app.Factory.Created);

        app.Time.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(["file-01", "web-01", "build-01"], openedAt.Select(entry => entry.Name));
        Assert.Equal([start, start + Interval, start + Interval + Interval], openedAt.Select(entry => entry.At));
        Assert.Equal(0, app.Time.PendingTimers);
        Assert.Equal([TestApp.Build01, TestApp.Web01, TestApp.Files01], app.Settings.Current.RecentConnectionIds.Take(3));
        Assert.Contains(app.WorkspaceLog.Entries, entry => entry.Message == "Batch connect: 3 connections queued, 1000 ms apart");
    }

    [Fact]
    public void OpenSequentially_SkipsOpenAndDeleted()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Db01));
        var db = app.Sessions.Sessions.Single();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.JumpHost)); // The active session now.

        app.Sessions.OpenSequentially([TestApp.Web01, TestApp.Db01, TestApp.Files01, TestApp.Build01]);
        Assert.Equal(["db-01", "jump-host", "web-01"], app.Factory.Created.Select(created => created.DisplayName));

        // db-01 is open: shown in its turn right after web-01 opened, without a session of its own or a wait.
        app.Time.Advance(Interval);
        Assert.Equal(["db-01", "jump-host", "web-01", "file-01"], app.Factory.Created.Select(created => created.DisplayName));

        // build-01 is deleted before its turn: skipped, and nothing waits any more.
        app.Catalog.Delete(TestApp.Build01);
        app.Time.Advance(Interval);

        Assert.Equal(4, app.Factory.Created.Count);
        Assert.Equal(0, app.Time.PendingTimers);
        Assert.Same(db, app.Sessions.FindByConnection(TestApp.Db01));
        Assert.Contains(app.WorkspaceLog.Entries, entry => entry.Message.Contains("was deleted meanwhile; skipped", StringComparison.Ordinal));
    }

    [Fact]
    public void OpenSequentially_AlreadyOpen_IsShownInItsTurn()
    {
        var app = TestApp.WithSample();
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Web01));
        app.Sessions.Open(app.Catalog.Resolve(TestApp.Db01));
        Assert.Equal("db-01", app.Sessions.ActiveSession?.Title);

        var queued = app.Sessions.OpenSequentially([TestApp.Web01]);

        Assert.Equal(1, queued);
        Assert.Equal("web-01", app.Sessions.ActiveSession?.Title);
        Assert.Equal(2, app.Factory.Created.Count);
        Assert.Equal(0, app.Time.PendingTimers);
    }

    [Fact]
    public void OpenSequentially_SecondRequest_JoinsTheQueueOnce()
    {
        var app = TestApp.WithSample();

        app.Sessions.OpenSequentially([TestApp.Web01, TestApp.Db01]);
        var queued = app.Sessions.OpenSequentially([TestApp.Db01, TestApp.Files01, Guid.NewGuid(), TestApp.Operations]);
        app.Time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal(1, queued); // db-01 is queued already; an unknown id and a folder are not connections.
        Assert.Equal(["web-01", "db-01", "file-01"], app.Factory.Created.Select(created => created.DisplayName));
    }

    [Fact]
    public void OpenSequentially_ResolvesTheSettingsWhenItsTurnComes()
    {
        var app = TestApp.WithSample();
        app.Sessions.OpenSequentially([TestApp.Web01, TestApp.Db01]);

        app.Catalog.Update(app.Catalog.Find(TestApp.Db01)! with { Name = "db-renamed" });
        app.Time.Advance(Interval);

        Assert.Equal("db-renamed", app.Factory.Created[1].DisplayName);
    }

    [Fact]
    public async Task OpenSequentially_StopsWhenShuttingDown()
    {
        var app = TestApp.WithSample();
        app.Sessions.OpenSequentially([TestApp.Web01, TestApp.Db01, TestApp.Files01]);
        Assert.Single(app.Factory.Created);

        await app.Sessions.CloseAllAsync();
        app.Time.Advance(TimeSpan.FromSeconds(10));

        Assert.Single(app.Factory.Created);
        Assert.Equal(0, app.Time.PendingTimers);
        Assert.Equal(0, app.Sessions.OpenSequentially([TestApp.Build01]));
        Assert.Contains(app.WorkspaceLog.Entries, entry => entry.Message.Contains("Batch connect stopped: the app is closing (2 connections", StringComparison.Ordinal));
    }

    [Fact]
    public async Task OpenSequentially_TimerOnAnotherThread_HandsTheTurnToTheUiContext()
    {
        var app = TestApp.WithSample();
        var ui = new RecordingContext();
        app.UiContext = ui;
        app.Sessions.OpenSequentially([TestApp.Web01, TestApp.Db01]);

        // The app's timer fires on the thread pool: the next open is handed to the UI context, not run there.
        await Task.Run(() => app.Time.Advance(Interval), TestContext.Current.CancellationToken);
        Assert.Single(app.Factory.Created);
        var posted = Assert.Single(ui.Posted);

        posted();

        Assert.Equal(["web-01", "db-01"], app.Factory.Created.Select(created => created.DisplayName));
    }

    /// <summary>
    /// Review fixes m4 and A3: the workspace uses the app's one UI thread context, given by the composition root — not the
    /// context of the thread that creates it (at startup that one carries Send priority), nor that of whoever starts a
    /// batch — so a later turn never runs on the timer's thread.
    /// </summary>
    [Fact]
    public async Task Workspace_UsesTheGivenUiContext_NotTheCreatingThreadsOne()
    {
        var app = TestApp.WithSample();
        var ui = new RecordingContext();
        var creating = new RecordingContext();
        SessionWorkspace? workspace = null;
        OnContext(creating, () => workspace = app.CreateWorkspace(new Services.UiThreadContext(ui)));

        // Started from a thread without either context: the first connection opens at once, on the caller's thread.
        await Task.Run(() => workspace!.OpenSequentially([TestApp.Web01, TestApp.Db01]), TestContext.Current.CancellationToken);
        Assert.Single(app.Factory.Created);

        await Task.Run(() => app.Time.Advance(Interval), TestContext.Current.CancellationToken);
        Assert.Single(app.Factory.Created); // Not opened on the timer's thread…
        Assert.Empty(creating.Posted); // …nor handed to the context it was created on…
        var posted = Assert.Single(ui.Posted);

        posted(); // …but on the app's UI context.

        Assert.Equal(["web-01", "db-01"], app.Factory.Created.Select(created => created.DisplayName));
    }

    /// <summary>
    /// Review fixes m4 and A3: an app without a UI context (composed off the UI thread) refuses a batch instead of letting
    /// the timer open sessions — RDP ActiveX — on the thread pool, even when the creating thread had a context. Single
    /// connections still open on the caller's thread.
    /// </summary>
    [Fact]
    public void OpenSequentially_WorkspaceGivenNoUiContext_Throws_AndOpensNothing()
    {
        var app = TestApp.WithSample();
        SessionWorkspace? created = null;
        OnContext(new RecordingContext(), () => created = app.CreateWorkspace(new Services.UiThreadContext(null)));
        var workspace = created!;

        var error = Assert.Throws<InvalidOperationException>(() => workspace.OpenSequentially([TestApp.Web01, TestApp.Db01]));

        Assert.Contains("UI thread", error.Message, StringComparison.Ordinal);
        Assert.Empty(app.Factory.Created);
        Assert.Equal(0, workspace.PendingBatchCount);
        Assert.Equal(0, app.Time.PendingTimers);

        workspace.Open(app.Catalog.Resolve(TestApp.Web01));
        Assert.Single(app.Factory.Created);
    }

    [Fact]
    public void PendingBatchCount_CountsDownWithEveryTurn_AndBatchChangedFollows()
    {
        var app = TestApp.WithSample();
        var counts = new List<int>();
        app.Sessions.BatchChanged += (_, _) => counts.Add(app.Sessions.PendingBatchCount);

        app.Sessions.OpenSequentially([TestApp.Web01, TestApp.Db01, TestApp.Files01]);
        Assert.Equal(2, app.Sessions.PendingBatchCount); // web-01 opened at once.
        app.Sessions.OpenSequentially([TestApp.JumpHost]); // Joins the waiting batch.
        app.Time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal([2, 3, 2, 1, 0], counts);
        Assert.Equal(0, app.Sessions.PendingBatchCount);
    }

    [Fact]
    public void OpenSequentially_AnOpenThatFails_KeepsTheRestOnSchedule()
    {
        var app = TestApp.WithSample();
        app.Factory.FailFor = "db-01";
        app.Sessions.OpenSequentially([TestApp.Web01, TestApp.Db01, TestApp.Files01]);

        // db-01's turn throws (the app's handler reports it); file-01 still gets its own turn one interval later.
        Assert.Throws<InvalidOperationException>(() => app.Time.Advance(Interval));
        Assert.Equal(1, app.Sessions.PendingBatchCount);
        Assert.Equal(1, app.Time.PendingTimers);
        app.Time.Advance(Interval);

        Assert.Equal(["web-01", "file-01"], app.Factory.Created.Select(created => created.DisplayName));
        Assert.Equal(0, app.Sessions.PendingBatchCount);
        Assert.Equal(0, app.Time.PendingTimers);
    }

    [Fact]
    public void CancelBatch_DropsTheRest_AndKeepsTheOpenSessions()
    {
        var app = TestApp.WithSample();
        app.Sessions.OpenSequentially([TestApp.Web01, TestApp.Db01, TestApp.Files01]);
        app.Time.Advance(Interval);
        Assert.Equal(2, app.Factory.Created.Count);
        var changed = 0;
        app.Sessions.BatchChanged += (_, _) => changed++;

        var dropped = app.Sessions.CancelBatch();
        app.Time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal(1, dropped);
        Assert.Equal(1, changed);
        Assert.Equal(0, app.Sessions.PendingBatchCount);
        Assert.Equal(0, app.Time.PendingTimers);
        Assert.Equal(["web-01", "db-01"], app.Sessions.Sessions.Select(session => session.Title)); // The open tabs stay.
        Assert.Equal(2, app.Factory.Created.Count);
        Assert.Contains(app.WorkspaceLog.Entries, entry => entry.Message == "Batch connect stopped by the user (1 connections not opened)");
    }

    [Fact]
    public void CancelBatch_NothingRunning_ReturnsZeroWithoutAnEvent()
    {
        var app = TestApp.WithSample();
        var changed = 0;
        app.Sessions.BatchChanged += (_, _) => changed++;
        app.Sessions.OpenSequentially([TestApp.Web01]); // Opens at once; nothing waits.
        changed = 0;

        Assert.Equal(0, app.Sessions.CancelBatch());
        Assert.Equal(0, changed);
        Assert.DoesNotContain(app.WorkspaceLog.Entries, entry => entry.Message.Contains("stopped by the user", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CancelBatch_TurnAlreadyHandedToTheUiThread_DoesNotShortenTheNextBatch()
    {
        var app = TestApp.WithSample();
        var ui = new RecordingContext();
        app.UiContext = ui;
        app.Sessions.OpenSequentially([TestApp.Web01, TestApp.Db01]);

        // The interval passed and the timer handed db-01's turn to the UI thread, but [중지] came first…
        await Task.Run(() => app.Time.Advance(Interval), TestContext.Current.CancellationToken);
        Assert.Single(ui.Posted);
        Assert.Equal(1, app.Sessions.CancelBatch());

        // …and a new batch started right after: build-01 opens at once, jump-host waits for its own interval.
        app.Sessions.OpenSequentially([TestApp.Build01, TestApp.JumpHost]);
        Assert.Equal(["web-01", "build-01"], app.Factory.Created.Select(created => created.DisplayName));

        // The stale turn arrives now: it neither opens db-01 nor moves jump-host up.
        ui.Posted[0]();
        Assert.Equal(["web-01", "build-01"], app.Factory.Created.Select(created => created.DisplayName));
        Assert.Equal(1, app.Sessions.PendingBatchCount);
        Assert.Equal(1, app.Time.PendingTimers);

        // jump-host's own turn, one interval after build-01.
        await Task.Run(() => app.Time.Advance(Interval), TestContext.Current.CancellationToken);
        ui.Posted[1]();
        Assert.Equal(["web-01", "build-01", "jump-host"], app.Factory.Created.Select(created => created.DisplayName));
    }

    /// <summary>Runs <paramref name="action"/> with <paramref name="context"/> as the current context (the UI thread's).</summary>
    private static void OnContext(SynchronizationContext context, Action action)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            action();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact]
    public void OpenSequentially_Nothing_ReturnsZeroWithoutATimer()
    {
        var app = TestApp.WithSample();

        Assert.Equal(0, app.Sessions.OpenSequentially([]));
        Assert.Equal(0, app.Sessions.OpenSequentially([TestApp.Development]));
        Assert.Empty(app.Factory.Created);
        Assert.Equal(0, app.Time.PendingTimers);
    }

    /// <summary>Records what is posted to it (a stand-in for the UI thread's context).</summary>
    private sealed class RecordingContext : SynchronizationContext
    {
        private readonly Lock _gate = new();

        public List<Action> Posted { get; } = [];

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (_gate)
            {
                Posted.Add(() => d(state));
            }
        }
    }
}
