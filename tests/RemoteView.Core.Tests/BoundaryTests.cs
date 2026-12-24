using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

/// <summary>
/// Boundary values the first pass did not pin (MVP test pass, step 5): the host length limit through the validator
/// (CM-01), the port limits of a quick connection (CM-06), and the recent list at exactly its size (SH-03).
/// </summary>
public sealed class BoundaryTests
{
    [Fact]
    public void Validate_HostAtTheLengthLimit_IsValid_OneMoreIsInvalid()
    {
        var atLimit = TestData.Connection(host: new string('a', HostAddressParser.MaxHostLength));
        var overLimit = TestData.Connection(host: new string('a', HostAddressParser.MaxHostLength + 1));

        Assert.Empty(ConnectionValidator.Validate(atLimit));
        Assert.Equal(
            new ValidationError(ValidationFields.Host, ValidationErrorKind.Invalid),
            Assert.Single(ConnectionValidator.Validate(overLimit)));
    }

    [Theory]
    [InlineData(1, "rv-smoke.invalid:1")]
    [InlineData(3389, "rv-smoke.invalid")]
    [InlineData(65535, "rv-smoke.invalid:65535")]
    public void ResolveForQuickConnect_PortLimits_AreAcceptedAndNamed(int port, string name)
    {
        var resolved = InheritanceResolver.ResolveForQuickConnect(SettingsSet.Default, "rv-smoke.invalid", port);

        Assert.Equal(port, resolved.Port);
        Assert.Equal(name, resolved.Name);
    }

    [Fact]
    public void AddRecentConnection_ExactlyTenEntries_KeepsAll_TheEleventhDropsTheOldest()
    {
        var settings = new AppSettings();
        var ids = Enumerable.Range(1, AppSettings.MaxRecentConnections + 1).Select(i => new Guid(i, 0, 0, new byte[8])).ToList();

        foreach (var id in ids.Take(AppSettings.MaxRecentConnections))
        {
            settings.AddRecentConnection(id);
        }

        Assert.Equal(AppSettings.MaxRecentConnections, settings.RecentConnectionIds.Count);
        Assert.Equal(ids[0], settings.RecentConnectionIds[^1]);

        settings.AddRecentConnection(ids[^1]);

        Assert.Equal(AppSettings.MaxRecentConnections, settings.RecentConnectionIds.Count);
        Assert.Equal(ids[^1], settings.RecentConnectionIds[0]);
        Assert.DoesNotContain(ids[0], settings.RecentConnectionIds);
    }
}
