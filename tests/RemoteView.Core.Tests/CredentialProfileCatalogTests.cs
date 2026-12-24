using RemoteView.Core.Model;
using RemoteView.Core.Services;

namespace RemoteView.Core.Tests;

/// <summary>CM-07: credential profiles in the catalog (add, update, usage, delete D2) and their resolution (D1).</summary>
public sealed class CredentialProfileCatalogTests
{
    private static readonly ProtectedSecret Secret = new("dpapi-user-v1", "QUJDREVGR0hJSktMTU5PUA==");

    private readonly InMemoryConnectionStore _store = new();
    private readonly ConnectionCatalog _catalog;
    private readonly List<CatalogChangedEventArgs> _events = [];

    public CredentialProfileCatalogTests()
    {
        _catalog = new ConnectionCatalog(_store);
        _catalog.Changed += (_, e) => _events.Add(e);
    }

    [Fact]
    public void AddProfile_StoresTrimmedCopyAndRaisesProfilesChanged()
    {
        var input = new CredentialProfile { Id = Guid.NewGuid(), Name = "  운영 관리자 ", UserName = " dummy-admin ", Domain = "   ", Password = Secret };

        var stored = _catalog.AddProfile(input);

        Assert.Equal(input with { Name = "운영 관리자", UserName = "dummy-admin", Domain = null }, stored);
        Assert.Equal(stored, _catalog.FindProfile(input.Id));
        Assert.Equal([stored], _catalog.CredentialProfiles);
        var change = Assert.Single(_events);
        Assert.Equal(CatalogChangeKind.ProfilesChanged, change.Kind);
        Assert.Empty(change.NodeIds);
    }

    [Fact]
    public void AddProfile_KeepsInsertionOrderAndReplacesTheListInstance()
    {
        var first = _catalog.AddProfile(Profile("b"));
        var held = _catalog.CredentialProfiles;

        var second = _catalog.AddProfile(Profile("a"));

        Assert.Equal([first, second], _catalog.CredentialProfiles);
        Assert.Equal([first], held);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AddProfile_BlankName_Throws(string name)
    {
        Assert.Throws<ArgumentException>(() => _catalog.AddProfile(Profile(name)));
        Assert.Empty(_catalog.CredentialProfiles);
        Assert.Empty(_events);
    }

    [Theory]
    [InlineData("ops")]
    [InlineData("OPS")]
    [InlineData("  Ops  ")]
    public void AddProfile_DuplicateNameIgnoringCaseAndSpaces_Throws(string name)
    {
        _catalog.AddProfile(Profile("Ops"));

        Assert.Throws<ArgumentException>(() => _catalog.AddProfile(Profile(name)));
        Assert.Single(_catalog.CredentialProfiles);
    }

    [Fact]
    public void AddProfile_EmptyOrDuplicateId_Throws()
    {
        var existing = _catalog.AddProfile(Profile("ops"));

        Assert.Throws<ArgumentException>(() => _catalog.AddProfile(Profile("empty") with { Id = Guid.Empty }));
        Assert.Throws<ArgumentException>(() => _catalog.AddProfile(Profile("other") with { Id = existing.Id }));
        Assert.Throws<ArgumentNullException>(() => _catalog.AddProfile(null!));
        Assert.Single(_catalog.CredentialProfiles);
    }

    [Fact]
    public void FindProfile_Unknown_ReturnsNull()
    {
        _catalog.AddProfile(Profile("ops"));

        Assert.Null(_catalog.FindProfile(Guid.NewGuid()));
    }

    [Fact]
    public void UpdateProfile_ReplacesInPlaceAndRaisesProfilesChanged()
    {
        var a = _catalog.AddProfile(Profile("a"));
        var b = _catalog.AddProfile(Profile("b"));
        _events.Clear();

        var updated = _catalog.UpdateProfile(a with { Name = " a2 ", UserName = "dummy-new", Password = null });

        Assert.Equal("a2", updated.Name);
        Assert.Null(updated.Password);
        Assert.Equal([updated, b], _catalog.CredentialProfiles);
        var change = Assert.Single(_events);
        Assert.Equal(CatalogChangeKind.ProfilesChanged, change.Kind);
        Assert.Empty(change.NodeIds);
    }

    [Fact]
    public void UpdateProfile_SameNameDifferentCase_IsAllowed()
    {
        var a = _catalog.AddProfile(Profile("ops"));

        Assert.Equal("OPS", _catalog.UpdateProfile(a with { Name = "OPS" }).Name);
    }

    [Fact]
    public void UpdateProfile_UnknownIdOrTakenName_ThrowsAndChangesNothing()
    {
        var a = _catalog.AddProfile(Profile("a"));
        _catalog.AddProfile(Profile("b"));
        var before = _catalog.CredentialProfiles;
        _events.Clear();

        Assert.Throws<KeyNotFoundException>(() => _catalog.UpdateProfile(Profile("new")));
        Assert.Throws<ArgumentException>(() => _catalog.UpdateProfile(a with { Name = " B " }));
        Assert.Throws<ArgumentException>(() => _catalog.UpdateProfile(a with { Name = "" }));

        Assert.Same(before, _catalog.CredentialProfiles);
        Assert.Empty(_events);
    }

    [Fact]
    public void UpdateProfile_EveryReferencingConnectionResolvesNewValues()
    {
        var profile = _catalog.AddProfile(Profile("ops") with { UserName = "dummy-old", Password = Secret });
        var folder = _catalog.AddFolder("ops", null);
        _catalog.Update(folder with { Settings = UsingProfile(profile.Id) });
        var viaFolder = _catalog.AddConnection(TestData.Connection("via-folder", folder.Id));
        var direct = _catalog.AddConnection(TestData.Connection("direct") with { Settings = UsingProfile(profile.Id) });
        var unrelated = _catalog.AddConnection(TestData.Connection("unrelated"));
        var newSecret = new ProtectedSecret("dpapi-user-v1", "WllaWllaWllaWllaWllaWg==");

        _catalog.UpdateProfile(profile with { UserName = "dummy-new", Domain = "EXAMPLE", Password = newSecret });

        var expected = new CredentialsSettings { Mode = CredentialMode.Direct, UserName = "dummy-new", Domain = "EXAMPLE", Password = newSecret };
        Assert.Equal(expected, _catalog.Resolve(viaFolder.Id).Credentials);
        Assert.Equal(expected, _catalog.Resolve(direct.Id).Credentials);
        Assert.Equal(profile.Id, _catalog.Resolve(viaFolder.Id).CredentialProfileId);
        Assert.Equal(SettingOrigin.Folder(folder.Id, "ops"), _catalog.Resolve(viaFolder.Id).Origins[SettingsGroup.Credentials]);
        Assert.Equal(SettingsSet.Default.Credentials, _catalog.Resolve(unrelated.Id).Credentials);
        Assert.Null(_catalog.Resolve(unrelated.Id).CredentialProfileId);
    }

    [Fact]
    public void Resolve_Draft_ExpandsTheCatalogsProfile()
    {
        var profile = _catalog.AddProfile(Profile("ops") with { UserName = "dummy-ops" });
        var draft = TestData.Connection() with { Settings = UsingProfile(profile.Id) };

        var resolved = _catalog.Resolve(draft);

        Assert.Equal(CredentialMode.Direct, resolved.Credentials.Mode);
        Assert.Equal("dummy-ops", resolved.Credentials.UserName);
    }

    [Fact]
    public void CountProfileUsage_CountsNodesWhoseOwnGroupUsesTheProfile()
    {
        var profile = _catalog.AddProfile(Profile("ops"));
        var other = _catalog.AddProfile(Profile("other"));
        var folder = _catalog.AddFolder("ops", null);
        _catalog.Update(folder with { Settings = UsingProfile(profile.Id) });
        _catalog.AddConnection(TestData.Connection("inherits", folder.Id));
        _catalog.AddConnection(TestData.Connection("own") with { Settings = UsingProfile(profile.Id) });
        _catalog.AddConnection(TestData.Connection("other") with { Settings = UsingProfile(other.Id) });
        _catalog.AddConnection(TestData.Connection("leftover-id") with
        {
            Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Prompt, ProfileId = profile.Id } },
        });

        Assert.Equal(2, _catalog.CountProfileUsage(profile.Id));
        Assert.Equal(1, _catalog.CountProfileUsage(other.Id));
        Assert.Equal(0, _catalog.CountProfileUsage(Guid.NewGuid()));
    }

    [Fact]
    public void DeleteProfile_SwitchesReferencesToPrompt()
    {
        var profile = _catalog.AddProfile(Profile("ops") with { UserName = "dummy-ops", Domain = "EXAMPLE", Password = Secret });
        var keep = _catalog.AddProfile(Profile("keep"));
        var folder = _catalog.AddFolder("ops", null);
        _catalog.Update(folder with { Settings = UsingProfile(profile.Id) with { Display = new DisplaySettings { ColorDepth = ColorDepth.Bpp16 } } });
        var viaFolder = _catalog.AddConnection(TestData.Connection("via-folder", folder.Id));
        var own = _catalog.AddConnection(TestData.Connection("own") with { Settings = UsingProfile(profile.Id) });
        var other = _catalog.AddConnection(TestData.Connection("other") with { Settings = UsingProfile(keep.Id) });
        _events.Clear();

        var switched = _catalog.DeleteProfile(profile.Id);

        Assert.Equal([folder.Id, own.Id], switched);
        Assert.Null(_catalog.FindProfile(profile.Id));
        Assert.Equal([keep], _catalog.CredentialProfiles);
        var prompt = new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = "dummy-ops", Domain = "EXAMPLE" };
        var folderSettings = Assert.IsType<FolderNode>(_catalog.Find(folder.Id)).Settings;
        Assert.Equal(prompt, folderSettings.Credentials);
        Assert.Equal(ColorDepth.Bpp16, folderSettings.Display!.ColorDepth);
        Assert.Equal(prompt, Assert.IsType<ConnectionNode>(_catalog.Find(own.Id)).Settings.Credentials);
        Assert.Equal(prompt, _catalog.Resolve(viaFolder.Id).Credentials);
        Assert.Null(_catalog.Resolve(viaFolder.Id).CredentialProfileId);
        Assert.Equal(UsingProfile(keep.Id), Assert.IsType<ConnectionNode>(_catalog.Find(other.Id)).Settings);
        var change = Assert.Single(_events);
        Assert.Equal(CatalogChangeKind.ProfilesChanged, change.Kind);
        Assert.Equal([folder.Id, own.Id], change.NodeIds);
        Assert.Equal(0, _catalog.CountProfileUsage(profile.Id));
    }

    [Fact]
    public void DeleteProfile_UsedByDefaults_SwitchesDefaultsToo()
    {
        var profile = _catalog.AddProfile(Profile("ops") with { UserName = "dummy-ops" });
        _catalog.Defaults = SettingsSet.Default with { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = profile.Id } };

        var switched = _catalog.DeleteProfile(profile.Id);

        Assert.Empty(switched);
        Assert.Equal(new CredentialsSettings { Mode = CredentialMode.Prompt, UserName = "dummy-ops" }, _catalog.Defaults.Credentials);
    }

    [Fact]
    public void DeleteProfile_Unknown_ReturnsEmptyWithoutEvent()
    {
        _catalog.AddProfile(Profile("ops"));
        _events.Clear();

        Assert.Empty(_catalog.DeleteProfile(Guid.NewGuid()));
        Assert.Empty(_events);
        Assert.Single(_catalog.CredentialProfiles);
    }

    [Fact]
    public void AddConnection_MissingProfile_ThrowsAndAddsNothing()
    {
        var connection = TestData.Connection() with { Settings = UsingProfile(Guid.NewGuid()) };

        Assert.Throws<ArgumentException>(() => _catalog.AddConnection(connection));
        Assert.Equal(0, _catalog.Count);
    }

    [Fact]
    public void AddConnection_ProfileModeWithoutId_FailsValidation()
    {
        var connection = TestData.Connection() with
        {
            Settings = new SettingsOverrides { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile } },
        };

        var ex = Assert.Throws<ArgumentException>(() => _catalog.AddConnection(connection));
        Assert.Contains(ValidationFields.CredentialsProfile, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Update_NewMissingProfileReference_Throws()
    {
        var profile = _catalog.AddProfile(Profile("ops"));
        var folder = _catalog.AddFolder("ops", null);
        var connection = _catalog.AddConnection(TestData.Connection() with { Settings = UsingProfile(profile.Id) });

        Assert.Throws<ArgumentException>(() => _catalog.Update(connection with { Settings = UsingProfile(Guid.NewGuid()) }));
        Assert.Throws<ArgumentException>(() => _catalog.Update(folder with { Settings = UsingProfile(Guid.NewGuid()) }));
        Assert.Equal(connection, _catalog.Find(connection.Id));
        Assert.Equal(folder, _catalog.Find(folder.Id));
    }

    [Fact]
    public void Load_MissingProfileReference_IsKept_ResolvesToPrompt_AndDoesNotBlockOtherEdits()
    {
        var missing = Guid.NewGuid();
        var connection = TestData.Connection("damaged") with { Settings = UsingProfile(missing) };
        var catalog = new ConnectionCatalog(new InMemoryConnectionStore(new ConnectionDocument { Nodes = [connection] }));
        catalog.Load();

        Assert.Equal(CredentialMode.Prompt, catalog.Resolve(connection.Id).Credentials.Mode);
        Assert.Equal(missing, catalog.Resolve(connection.Id).CredentialProfileId);

        var renamed = catalog.Update(connection with { Name = "renamed" });

        Assert.Equal("renamed", renamed.Name);
        Assert.Equal(UsingProfile(missing), Assert.IsType<ConnectionNode>(renamed).Settings);
        Assert.Equal("copy", catalog.Duplicate(connection.Id, "copy").Name);
    }

    [Fact]
    public void Load_ProfilesWithEmptyOrDuplicateIds_GetNewIds()
    {
        var id = Guid.NewGuid();
        var catalog = new ConnectionCatalog(new InMemoryConnectionStore(new ConnectionDocument
        {
            CredentialProfiles =
            [
                new CredentialProfile { Id = id, Name = "first" },
                new CredentialProfile { Id = id, Name = "second" },
                new CredentialProfile { Id = Guid.Empty, Name = "empty" },
            ],
        }));

        catalog.Load();

        var profiles = catalog.CredentialProfiles;
        Assert.Equal(["first", "second", "empty"], profiles.Select(p => p.Name));
        Assert.Equal(id, profiles[0].Id);
        Assert.Equal(3, profiles.Select(p => p.Id).Distinct().Count());
        Assert.DoesNotContain(Guid.Empty, profiles.Select(p => p.Id));
    }

    [Fact]
    public async Task SaveAsync_IncludesProfiles()
    {
        var profile = _catalog.AddProfile(Profile("ops") with { Password = Secret });

        await _catalog.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal([profile], Assert.Single(_store.Saved).CredentialProfiles);

        // Profiles need schema 2 or later; this build writes 3 (M7 added the connection protocol).
        Assert.Equal(3, _store.Saved[0].SchemaVersion);
    }

    private static CredentialProfile Profile(string name) => new() { Id = Guid.NewGuid(), Name = name };

    private static SettingsOverrides UsingProfile(Guid profileId) =>
        new() { Credentials = new CredentialsSettings { Mode = CredentialMode.Profile, ProfileId = profileId } };
}
