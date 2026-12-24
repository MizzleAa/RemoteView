using Microsoft.Extensions.Logging;
using RemoteView.Core.Model;

namespace RemoteView.Infrastructure.Tests;

public sealed class LoggingTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly AppPaths _paths;

    public LoggingTests() =>
        _paths = new AppPaths(_temp.Combine("data"), _temp.Combine("data", "logs"), AppDataLocation.EnvironmentOverride);

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Create_WritesDailyFileInLogDirectory()
    {
        using (var factory = Logging.Create(_paths))
        {
            factory.CreateLogger("RemoteView.Tests").LogInformation("Rdp host handle created {Handle}", 42);
        }

        var file = Assert.Single(Directory.GetFiles(_paths.LogDirectory, "remoteview-*.log"));
        var text = File.ReadAllText(file);
        Assert.Contains("Rdp host handle created 42", text, StringComparison.Ordinal);
        Assert.Contains("[INF]", text, StringComparison.Ordinal);
        Assert.Contains("RemoteView.Tests", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_MinimumLevel_FiltersLowerLevels()
    {
        using (var factory = Logging.Create(_paths, LogLevel.Warning))
        {
            var logger = factory.CreateLogger("t");
            logger.LogInformation("dropped-info-marker");
            logger.LogWarning("kept-warning-marker");
        }

        var text = File.ReadAllText(Assert.Single(Directory.GetFiles(_paths.LogDirectory)));
        Assert.DoesNotContain("dropped-info-marker", text, StringComparison.Ordinal);
        Assert.Contains("kept-warning-marker", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_SecretsAreMasked()
    {
        var secret = new ProtectedSecret("dpapi-user-v1", "QUJDREVGR0hJSktMTU5PUA==");
        using (var factory = Logging.Create(_paths))
        {
            var logger = factory.CreateLogger("t");
            logger.LogInformation("Connecting with {Password}", DummySecrets.Password);
            logger.LogInformation("Gateway {GatewayPassword} profile {ClientSecret}", DummySecrets.GatewayPassword, DummySecrets.ProfilePassword);
            logger.LogInformation("Secret object {@Value} and {Text}", secret, secret);
        }

        var file = Assert.Single(Directory.GetFiles(_paths.LogDirectory));
        DummySecrets.AssertFileHasNoPlaintext(file, DummySecrets.Password, DummySecrets.GatewayPassword, DummySecrets.ProfilePassword);
        var text = File.ReadAllText(file);
        Assert.DoesNotContain(secret.Data, text, StringComparison.Ordinal);
        Assert.Contains(ProtectedSecret.Mask, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_IncludesThreadId()
    {
        using (var factory = Logging.Create(_paths))
        {
            factory.CreateLogger("t").LogInformation("thread-marker");
        }

        var text = File.ReadAllText(Assert.Single(Directory.GetFiles(_paths.LogDirectory)));
        Assert.Contains($"({Environment.CurrentManagedThreadId})", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LogLevel.Trace, Serilog.Events.LogEventLevel.Verbose)]
    [InlineData(LogLevel.Debug, Serilog.Events.LogEventLevel.Debug)]
    [InlineData(LogLevel.Information, Serilog.Events.LogEventLevel.Information)]
    [InlineData(LogLevel.Warning, Serilog.Events.LogEventLevel.Warning)]
    [InlineData(LogLevel.Error, Serilog.Events.LogEventLevel.Error)]
    [InlineData(LogLevel.Critical, Serilog.Events.LogEventLevel.Fatal)]
    public void ToSerilogLevel_MapsEveryLevel(LogLevel level, Serilog.Events.LogEventLevel expected)
    {
        Assert.Equal(expected, Logging.ToSerilogLevel(level));
    }

    [Fact]
    public void ToSerilogLevel_None_TurnsLoggingOff()
    {
        Assert.True(Logging.ToSerilogLevel(LogLevel.None) > Serilog.Events.LogEventLevel.Fatal);
    }
}
