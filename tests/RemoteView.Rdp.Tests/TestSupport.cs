using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Rdp.Tests;

/// <summary>Dummy secrets only (never real credentials).</summary>
internal static class DummySecrets
{
    public const string Password = "Dummy-Pa55w0rd!RV";
    public const string GatewayPassword = "Dummy-Gateway-Pa55!RV";
}

/// <summary>Builders. The host is <c>rv-smoke.invalid</c>: it never resolves (RFC 6761), so nothing real is contacted.</summary>
internal static class TestConnections
{
    public const string SmokeHost = "rv-smoke.invalid";

    public static ResolvedConnection Default(string host = SmokeHost, int port = 3389) =>
        InheritanceResolver.ResolveForQuickConnect(SettingsSet.Default, host, port);

    public static ResolvedConnection WithPassword(FakeCredentialProtector protector, string password = DummySecrets.Password) =>
        Default() with
        {
            Credentials = new CredentialsSettings
            {
                Mode = CredentialMode.Direct,
                UserName = "smoke-user",
                Password = protector.Protect(password),
            },
        };
}

/// <summary>
/// Reversible fake of DPAPI. <see cref="Undecryptable"/> behaves like a secret from another Windows user or PC.
/// </summary>
internal sealed class FakeCredentialProtector : ICredentialProtector
{
    public const string Scheme = "test-v1";

    public static ProtectedSecret Undecryptable { get; } = new("dpapi-user-v1", "b3RoZXItdXNlci1vci1wYw==");

    public int UnprotectCalls { get; private set; }

    public ProtectedSecret Protect(string plain) =>
        new(Scheme, Convert.ToBase64String(Encoding.UTF8.GetBytes(new string(plain.Reverse().ToArray()))));

    public string Unprotect(ProtectedSecret secret)
    {
        UnprotectCalls++;
        if (secret.Scheme != Scheme)
        {
            throw new CryptographicException("Key not valid for use in specified state.");
        }

        return new string(Encoding.UTF8.GetString(Convert.FromBase64String(secret.Data)).Reverse().ToArray());
    }
}

/// <summary>Collects formatted log messages and their structured properties (thread-safe).</summary>
internal sealed class CapturingLoggerFactory : ILoggerFactory
{
    /// <summary>
    /// Name fragments that make Infrastructure's log masker (<c>Logging.SensitivePropertyMasker</c>) replace a property
    /// value with the mask. Keep in sync with it: a diagnostic value under such a name would vanish from the log file.
    /// </summary>
    public static readonly string[] MaskedPropertyMarkers = ["password", "passwd", "secret", "passphrase"];

    private readonly Lock _gate = new();
    private readonly List<LogEntry> _entries = [];

    public IReadOnlyList<LogEntry> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public string AllText => string.Join(Environment.NewLine, Entries.Select(entry => entry.ToString()));

    public int Count(string fragment) => Entries.Count(entry => entry.Message.Contains(fragment, StringComparison.Ordinal));

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    private void Add(LogEntry entry)
    {
        lock (_gate)
        {
            _entries.Add(entry);
        }
    }

    public sealed record LogEntry(
        string Category,
        LogLevel Level,
        string Message,
        Exception? Exception,
        IReadOnlyList<KeyValuePair<string, object?>> Properties)
    {
        /// <summary>The value of a message-template property, or null.</summary>
        public object? Property(string name) => Properties.FirstOrDefault(p => p.Key == name).Value;

        public override string ToString() => $"[{Level}] {Category}: {Message}{(Exception is null ? string.Empty : " " + Exception)}";
    }

    private sealed class Logger(CapturingLoggerFactory owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            owner.Add(new LogEntry(
                category,
                logLevel,
                formatter(state, exception),
                exception,
                state as IReadOnlyList<KeyValuePair<string, object?>> ?? []));
    }
}

/// <summary>A clock and timers that only move when <see cref="Advance"/> is called. Timer callbacks run inline.</summary>
internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = start;

    public ManualTimeProvider()
        : this(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero))
    {
    }

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => _now;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        _timers.Add(timer);
        return timer;
    }

    public void Advance(TimeSpan by)
    {
        var target = _now + by;
        while (_timers.Where(timer => timer.Due is { } due && due <= target).MinBy(timer => timer.Due) is { } next)
        {
            _now = next.Due!.Value;
            next.Fire();
        }

        _now = target;
    }

    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        private TimeSpan _period = Timeout.InfiniteTimeSpan;

        public DateTimeOffset? Due { get; private set; }

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            Due = dueTime == Timeout.InfiniteTimeSpan ? null : owner._now + dueTime;
            _period = period;
            return true;
        }

        public void Fire()
        {
            Due = _period == Timeout.InfiniteTimeSpan || _period == TimeSpan.Zero ? null : Due + _period;
            callback(state);
        }

        public void Dispose()
        {
            Due = null;
            owner._timers.Remove(this);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Queues posted work until <see cref="RunPending"/>; owned by the creating thread.</summary>
internal sealed class ManualDispatcher : IUiDispatcher
{
    private readonly int _threadId = Environment.CurrentManagedThreadId;
    private readonly Queue<Action> _queue = new();

    public int Pending => _queue.Count;

    public bool CheckAccess() => Environment.CurrentManagedThreadId == _threadId;

    public void Post(Action action) => _queue.Enqueue(action);

    /// <summary>Runs queued work, including work queued meanwhile.</summary>
    public void RunPending()
    {
        while (_queue.TryDequeue(out var action))
        {
            action();
        }
    }
}

/// <summary>Runs code on a new STA thread (WinForms controls and the RDP ActiveX need one).</summary>
internal static class StaThread
{
    public static void Run(Action body, TimeSpan? timeout = null)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                body();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        })
        {
            IsBackground = true,
            Name = "RemoteView.Rdp.Tests STA",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        if (!thread.Join(timeout ?? TimeSpan.FromSeconds(60)))
        {
            throw new TimeoutException("The STA test thread did not finish in time.");
        }

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
