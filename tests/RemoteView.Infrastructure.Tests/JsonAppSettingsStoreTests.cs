using System.Text.Json;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;
using RemoteView.Infrastructure.Storage;

namespace RemoteView.Infrastructure.Tests;

public sealed class JsonAppSettingsStoreTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly JsonAppSettingsStore _store;

    public JsonAppSettingsStoreTests() => _store = new JsonAppSettingsStore(_temp.Combine("settings.json"));

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var settings = _store.Load();

        Assert.Equal(ThemeMode.System, settings.Theme);
        Assert.Empty(settings.RecentConnectionIds);
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var ids = new[] { Guid.NewGuid(), Guid.NewGuid() };
        _store.Save(new AppSettings { Theme = ThemeMode.Dark, RecentConnectionIds = [.. ids] });

        var loaded = _store.Load();

        Assert.Equal(ThemeMode.Dark, loaded.Theme);
        Assert.Equal(ids, loaded.RecentConnectionIds);
        Assert.False(File.Exists(_store.FilePath + ".tmp"));
    }

    [Fact]
    public void Save_WritesSchemaVersionFirstAndCamelCaseValues()
    {
        _store.Save(new AppSettings { Theme = ThemeMode.Light });

        using var json = JsonDocument.Parse(File.ReadAllBytes(_store.FilePath));
        var properties = json.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(["schemaVersion", "theme", "recentConnectionIds", "googleRemoteDefaultLaunch", "googleRemoteBrowser"], properties);
        Assert.Equal(1, json.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("light", json.RootElement.GetProperty("theme").GetString());
        Assert.Equal("browser", json.RootElement.GetProperty("googleRemoteDefaultLaunch").GetString());
        Assert.Equal("auto", json.RootElement.GetProperty("googleRemoteBrowser").GetString());
    }

    [Theory]
    [InlineData(GoogleRemoteLaunch.InApp, BrowserPreference.Edge, "inApp", "edge")]
    [InlineData(GoogleRemoteLaunch.Browser, BrowserPreference.Chrome, "browser", "chrome")]
    [InlineData(GoogleRemoteLaunch.Browser, BrowserPreference.Auto, "browser", "auto")]
    public void GoogleRemoteDefaults_RoundTrip(GoogleRemoteLaunch launch, BrowserPreference browser, string launchJson, string browserJson)
    {
        var id = Guid.NewGuid();
        var settings = new AppSettings { Theme = ThemeMode.Dark, RecentConnectionIds = [id], GoogleRemoteDefaultLaunch = launch, GoogleRemoteBrowser = browser };

        _store.Save(settings);
        var loaded = _store.Load();

        Assert.Equal(launch, loaded.GoogleRemoteDefaultLaunch);
        Assert.Equal(browser, loaded.GoogleRemoteBrowser);
        Assert.Equal(ThemeMode.Dark, loaded.Theme);
        Assert.Equal([id], loaded.RecentConnectionIds);
        using var json = JsonDocument.Parse(File.ReadAllBytes(_store.FilePath));
        Assert.Equal(1, json.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(launchJson, json.RootElement.GetProperty("googleRemoteDefaultLaunch").GetString());
        Assert.Equal(browserJson, json.RootElement.GetProperty("googleRemoteBrowser").GetString());
    }

    [Fact]
    public void Load_FileFromAnOlderBuild_UsesTheGoogleRemoteDefaults()
    {
        // GR D3: the version stays 1; a file without the new properties (M4 and earlier) loads with their defaults.
        File.WriteAllText(_store.FilePath, """{ "schemaVersion": 1, "theme": "dark", "recentConnectionIds": [] }""");

        var loaded = _store.Load();

        Assert.Equal(ThemeMode.Dark, loaded.Theme);
        Assert.Equal(GoogleRemoteLaunch.Browser, loaded.GoogleRemoteDefaultLaunch);
        Assert.Equal(BrowserPreference.Auto, loaded.GoogleRemoteBrowser);
    }

    [Fact]
    public void Load_UnknownProperty_IsIgnored()
    {
        // What an older build does with the new properties, and this build with a later one's.
        File.WriteAllText(_store.FilePath, """{ "schemaVersion": 1, "theme": "light", "somethingNew": { "x": 1 }, "googleRemoteBrowser": "edge" }""");

        var loaded = _store.Load();

        Assert.Equal(ThemeMode.Light, loaded.Theme);
        Assert.Equal(BrowserPreference.Edge, loaded.GoogleRemoteBrowser);
    }

    [Fact]
    public void Save_TrimsRecentListWithoutChangingCaller()
    {
        var ids = Enumerable.Range(0, 12).Select(_ => Guid.NewGuid()).ToList();
        var settings = new AppSettings { RecentConnectionIds = [ids[0], ids[0], .. ids] };

        _store.Save(settings);

        Assert.Equal(14, settings.RecentConnectionIds.Count);
        Assert.Equal(ids.Take(10), _store.Load().RecentConnectionIds);
    }

    [Fact]
    public void Load_HandEditedRecentList_IsDeduplicatedAndCapped()
    {
        var ids = Enumerable.Range(0, 11).Select(_ => Guid.NewGuid()).ToArray();
        var list = string.Join(", ", new[] { ids[0], Guid.Empty }.Concat(ids).Select(id => $"\"{id}\""));
        File.WriteAllText(_store.FilePath, $$"""{ "schemaVersion": 1, "theme": "dark", "recentConnectionIds": [{{list}}] }""");

        var loaded = _store.Load();

        Assert.Equal(ids.Take(10), loaded.RecentConnectionIds);
        Assert.Equal(ThemeMode.Dark, loaded.Theme);
    }

    [Fact]
    public void Save_DoesNotChangeTheCaller()
    {
        var settings = new AppSettings { RecentConnectionIds = [Guid.Empty], GoogleRemoteBrowser = BrowserPreference.Chrome };

        _store.Save(settings);

        Assert.Equal([Guid.Empty], settings.RecentConnectionIds);
        Assert.Equal(BrowserPreference.Chrome, _store.Load().GoogleRemoteBrowser);
        Assert.Empty(_store.Load().RecentConnectionIds);
    }

    [Fact]
    public void Load_NewerSchemaVersion_ThrowsUnsupported()
    {
        File.WriteAllText(_store.FilePath, """{ "schemaVersion": 2, "theme": "dark" }""");

        var ex = Assert.Throws<DataStoreException>(() => _store.Load());

        Assert.Equal(DataStoreErrorKind.UnsupportedSchemaVersion, ex.Kind);
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("""{ "theme": "dark" }""")]
    [InlineData("""{ "schemaVersion": 1, "theme": "purple" }""")]
    [InlineData("""{ "schemaVersion": 1, "recentConnectionIds": null }""")]
    [InlineData("""{ "schemaVersion": 1, "recentConnectionIds": ["not-a-guid"] }""")]
    [InlineData("""{ "schemaVersion": 1, "googleRemoteDefaultLaunch": "tab" }""")]
    [InlineData("""{ "schemaVersion": 1, "googleRemoteDefaultLaunch": 1 }""")]
    [InlineData("""{ "schemaVersion": 1, "googleRemoteDefaultLaunch": null }""")]
    [InlineData("""{ "schemaVersion": 1, "googleRemoteBrowser": "firefox" }""")]
    [InlineData("""{ "schemaVersion": 1, "googleRemoteBrowser": 2 }""")]
    public void Load_InvalidContent_ThrowsInvalidFormatAndKeepsFile(string content)
    {
        File.WriteAllText(_store.FilePath, content);

        var ex = Assert.Throws<DataStoreException>(() => _store.Load());

        Assert.Equal(DataStoreErrorKind.InvalidFormat, ex.Kind);
        Assert.Equal(content, File.ReadAllText(_store.FilePath));
    }
}
