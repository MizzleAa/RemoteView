using System.Globalization;
using Microsoft.Extensions.Logging;

namespace RemoteView.Infrastructure.Tests;

/// <summary>
/// ST-03 ("7일 단위로 롤링한다"): daily log files older than <see cref="Logging.RetentionDays"/> days are deleted when the
/// app opens its log, newer ones are kept, and files that are not RemoteView logs are never touched.
/// </summary>
/// <remarks>
/// Serilog dates the files with the real clock (it takes no TimeProvider), so the files are dated relative to today
/// with a margin of days on both sides of the limit: the outcome does not depend on the time the test runs.
/// </remarks>
public sealed class LoggingRetentionTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;

    public LoggingRetentionTests() =>
        _paths = new AppPaths(_temp.Combine("data"), _temp.Combine("data", "logs"), AppDataLocation.EnvironmentOverride);

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Create_DeletesDailyLogsOlderThanTheRetention_AndKeepsTheRest()
    {
        Directory.CreateDirectory(_paths.LogDirectory);
        var today = DateTime.Now.Date;
        var expired = LogFile(today.AddDays(-(Logging.RetentionDays + 23)));
        var recent = LogFile(today.AddDays(-2));
        var unrelated = Path.Combine(_paths.LogDirectory, "notes-20200101.log");
        File.WriteAllText(expired, "old");
        File.WriteAllText(recent, "recent");
        File.WriteAllText(unrelated, "not a RemoteView log");

        using (var factory = Logging.Create(_paths))
        {
            factory.CreateLogger("t").LogInformation("retention-marker");
        }

        Assert.False(File.Exists(expired), "A log older than the retention period was kept.");
        Assert.True(File.Exists(recent));
        Assert.True(File.Exists(unrelated));
        Assert.Equal(7, Logging.RetentionDays);
    }

    private string LogFile(DateTime day) =>
        Path.Combine(_paths.LogDirectory, Logging.FileNamePrefix + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log");
}
