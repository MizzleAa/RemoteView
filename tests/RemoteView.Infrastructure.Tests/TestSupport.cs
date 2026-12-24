using System.Collections.Concurrent;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Extensions.Logging;

namespace RemoteView.Infrastructure.Tests;

/// <summary>A unique folder under %TEMP%\RemoteView.Tests, deleted on dispose. Tests never touch %APPDATA%.</summary>
internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RemoteView.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: a file may still be open briefly (for example a log file).
        }
        catch (UnauthorizedAccessException)
        {
            // Same as above.
        }
    }
}

/// <summary>One log call: level, formatted message and the exception passed to the logger (if any).</summary>
internal sealed record LogEntry(LogLevel Level, string Message, Exception? Exception);

/// <summary>Collects log calls.</summary>
internal sealed class ListLogger<T> : ILogger<T>
{
    private readonly ConcurrentQueue<LogEntry> _entries = new();

    public IReadOnlyCollection<LogEntry> Entries => _entries;

    /// <summary>Formatted messages, each followed by its exception (if any).</summary>
    public IReadOnlyCollection<string> Messages => [.. _entries.Select(entry => entry.Message + entry.Exception)];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        _entries.Enqueue(new LogEntry(logLevel, formatter(state, exception), exception));
}

/// <summary>
/// Denies the current Windows user listing a folder until disposed. Files in it can still be added, opened by name and
/// replaced, so a save goes through while <c>Directory.GetFiles</c> fails with <see cref="UnauthorizedAccessException"/>:
/// the real failure that pruning old backups has to survive. Only this folder's own ACL changes (not inherited).
/// </summary>
internal sealed class DenyDirectoryListing : IDisposable
{
    private readonly DirectoryInfo _directory;
    private readonly FileSystemAccessRule _rule;

    public DenyDirectoryListing(string directory)
    {
        using var identity = WindowsIdentity.GetCurrent();
        _directory = new DirectoryInfo(directory);
        _rule = new FileSystemAccessRule(identity.User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var security = _directory.GetAccessControl();
        security.AddAccessRule(_rule);
        _directory.SetAccessControl(security);
    }

    public void Dispose()
    {
        var security = _directory.GetAccessControl();
        security.RemoveAccessRule(_rule);
        _directory.SetAccessControl(security);
    }
}

/// <summary>A clock that only moves when told to.</summary>
internal sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>Dummy secrets (never real credentials) and helpers to search files for them in several encodings.</summary>
internal static class DummySecrets
{
    public const string Password = "Dummy-Pa55w0rd!RV";
    public const string GatewayPassword = "Dummy-Gateway-Pa55!RV";
    public const string ProfilePassword = "Dummy-Profile-Pa55!RV";

    /// <summary>Plain, UTF-16, base64 (UTF-8 and UTF-16) and JSON-escaped forms of <paramref name="secret"/>.</summary>
    public static IEnumerable<string> Forms(string secret)
    {
        yield return secret;
        yield return Convert.ToBase64String(Encoding.UTF8.GetBytes(secret));
        yield return Convert.ToBase64String(Encoding.Unicode.GetBytes(secret));
        yield return System.Text.Json.JsonSerializer.Serialize(secret).Trim('"');
    }

    public static void AssertFileHasNoPlaintext(string path, params string[] secrets)
    {
        var bytes = File.ReadAllBytes(path);
        var utf8 = Encoding.UTF8.GetString(bytes);
        var utf16 = Encoding.Unicode.GetString(bytes);
        foreach (var secret in secrets)
        {
            foreach (var form in Forms(secret))
            {
                Assert.DoesNotContain(form, utf8, StringComparison.Ordinal);
                Assert.DoesNotContain(form, utf16, StringComparison.Ordinal);
            }
        }
    }
}
