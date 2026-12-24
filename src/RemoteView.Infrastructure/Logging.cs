using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using RemoteView.Core.Model;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Extensions.Logging;

namespace RemoteView.Infrastructure;

/// <summary>
/// Serilog file logging behind <see cref="ILoggerFactory"/>: one file per day in <see cref="AppPaths.LogDirectory"/>,
/// kept for 7 days. Secrets are masked (ProtectedSecret values and properties named like password/secret).
/// Dispose the factory on exit to flush.
/// </summary>
public static class Logging
{
    public const string FileNamePrefix = "remoteview-";
    public const int RetentionDays = 7;
    public const long FileSizeLimitBytes = 10L * 1024 * 1024;

    private const string OutputTemplate =
        "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] ({ThreadId}) {SourceContext}: {Message:lj}{NewLine}{Exception}";

    public static ILoggerFactory Create(AppPaths paths, LogLevel minimumLevel = LogLevel.Information)
    {
        ArgumentNullException.ThrowIfNull(paths);
        Directory.CreateDirectory(paths.LogDirectory);

        var logger = new LoggerConfiguration()
            .MinimumLevel.Is(ToSerilogLevel(minimumLevel))
            .Enrich.FromLogContext()
            .Enrich.With(new ThreadIdEnricher(), new SensitivePropertyMasker())
            .Destructure.ByTransforming<ProtectedSecret>(static _ => ProtectedSecret.Mask)
            .WriteTo.File(
                Path.Combine(paths.LogDirectory, FileNamePrefix + ".log"),
                outputTemplate: OutputTemplate,
                formatProvider: CultureInfo.InvariantCulture,
                fileSizeLimitBytes: FileSizeLimitBytes,
                rollingInterval: RollingInterval.Day,
                rollOnFileSizeLimit: true,
                retainedFileCountLimit: 31,
                encoding: new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                retainedFileTimeLimit: TimeSpan.FromDays(RetentionDays))
            .CreateLogger();

        return new SerilogLoggerFactory(logger, dispose: true);
    }

    internal static LogEventLevel ToSerilogLevel(LogLevel level) => level switch
    {
        LogLevel.Trace => LogEventLevel.Verbose,
        LogLevel.Debug => LogEventLevel.Debug,
        LogLevel.Information => LogEventLevel.Information,
        LogLevel.Warning => LogEventLevel.Warning,
        LogLevel.Error => LogEventLevel.Error,
        LogLevel.Critical => LogEventLevel.Fatal,
        _ => LevelAlias.Off,
    };

    /// <summary>Adds the managed thread id (useful to check that COM calls stay on the UI thread).</summary>
    private sealed class ThreadIdEnricher : ILogEventEnricher
    {
        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory) =>
            logEvent.AddPropertyIfAbsent(propertyFactory.CreateProperty("ThreadId", Environment.CurrentManagedThreadId));
    }

    /// <summary>Safety net: masks top-level properties whose name looks like a secret.</summary>
    private sealed class SensitivePropertyMasker : ILogEventEnricher
    {
        private static readonly string[] Markers = ["password", "passwd", "secret", "passphrase"];

        public void Enrich(LogEvent logEvent, ILogEventPropertyFactory propertyFactory)
        {
            List<string>? sensitive = null;
            foreach (var name in logEvent.Properties.Keys)
            {
                if (Markers.Any(marker => name.Contains(marker, StringComparison.OrdinalIgnoreCase)))
                {
                    (sensitive ??= []).Add(name);
                }
            }

            if (sensitive is null)
            {
                return;
            }

            foreach (var name in sensitive)
            {
                logEvent.AddOrUpdateProperty(new LogEventProperty(name, new ScalarValue(ProtectedSecret.Mask)));
            }
        }
    }
}
