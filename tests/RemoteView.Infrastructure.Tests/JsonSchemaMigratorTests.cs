using System.Text.Json.Nodes;
using RemoteView.Core.Abstractions;
using RemoteView.Infrastructure.Storage;

namespace RemoteView.Infrastructure.Tests;

public sealed class JsonSchemaMigratorTests
{
    [Fact]
    public void Migrate_CurrentVersion_LeavesDocumentUnchanged()
    {
        var root = JsonNode.Parse("""{ "schemaVersion": 1, "nodes": [] }""")!.AsObject();
        var migrator = new JsonSchemaMigrator(1, []);

        var original = migrator.Migrate(root, "connections.json");

        Assert.Equal(1, original);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""{ "schemaVersion": 1, "nodes": [] }"""), root));
    }

    [Fact]
    public void Migrate_OlderVersion_AppliesStepsInOrderAndUpdatesVersion()
    {
        var root = JsonNode.Parse("""{ "schemaVersion": 1, "hosts": ["a"] }""")!.AsObject();
        var applied = new List<int>();
        var migrator = new JsonSchemaMigrator(3,
        [
            new JsonSchemaMigration(2, doc =>
            {
                applied.Add(2);
                doc["renamed"] = doc["items"]!.DeepClone();
                doc.Remove("items");
            }),
            new JsonSchemaMigration(1, doc =>
            {
                applied.Add(1);
                doc["items"] = doc["hosts"]!.DeepClone();
                doc.Remove("hosts");
            }),
        ]);

        var original = migrator.Migrate(root, null);

        Assert.Equal(1, original);
        Assert.Equal([1, 2], applied);
        Assert.Equal(3, root["schemaVersion"]!.GetValue<int>());
        Assert.Equal("a", root["renamed"]![0]!.GetValue<string>());
        Assert.Null(root["hosts"]);
    }

    [Fact]
    public void Migrate_NewerVersion_ThrowsUnsupported()
    {
        var root = JsonNode.Parse("""{ "schemaVersion": 4 }""")!.AsObject();

        var ex = Assert.Throws<DataStoreException>(() => new JsonSchemaMigrator(3, []).Migrate(root, "x.json"));

        Assert.Equal(DataStoreErrorKind.UnsupportedSchemaVersion, ex.Kind);
        Assert.Equal("x.json", ex.FilePath);
        Assert.Equal(4, root["schemaVersion"]!.GetValue<int>());
    }

    [Fact]
    public void Migrate_MissingStep_ThrowsInvalidFormat()
    {
        var root = JsonNode.Parse("""{ "schemaVersion": 1 }""")!.AsObject();
        var migrator = new JsonSchemaMigrator(3, [new JsonSchemaMigration(1, _ => { })]);

        var ex = Assert.Throws<DataStoreException>(() => migrator.Migrate(root, null));

        Assert.Equal(DataStoreErrorKind.InvalidFormat, ex.Kind);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "schemaVersion": null }""")]
    [InlineData("""{ "schemaVersion": 0 }""")]
    [InlineData("""{ "schemaVersion": -1 }""")]
    [InlineData("""{ "schemaVersion": "1" }""")]
    [InlineData("""{ "schemaVersion": 1.5 }""")]
    [InlineData("""{ "schemaVersion": {} }""")]
    public void Migrate_MissingOrInvalidVersion_ThrowsInvalidFormat(string json)
    {
        var root = JsonNode.Parse(json)!.AsObject();

        var ex = Assert.Throws<DataStoreException>(() => new JsonSchemaMigrator(1, []).Migrate(root, null));

        Assert.Equal(DataStoreErrorKind.InvalidFormat, ex.Kind);
    }

    [Fact]
    public void Constructor_VersionBelowOne_Throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new JsonSchemaMigrator(0, []));
    }

    [Fact]
    public void ShippedStores_HaveMigrationStepForEveryOlderVersion()
    {
        AssertComplete(JsonConnectionStore.Migrations, Core.Model.ConnectionDocument.CurrentSchemaVersion);
        AssertComplete(JsonAppSettingsStore.Migrations, JsonAppSettingsStore.CurrentSchemaVersion);

        static void AssertComplete(IReadOnlyList<JsonSchemaMigration> migrations, int current)
        {
            Assert.Equal(Enumerable.Range(1, current - 1), migrations.Select(m => m.FromVersion).Order());
        }
    }
}
