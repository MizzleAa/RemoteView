using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;

namespace RemoteView.Core.Tests;

/// <summary>Builders with dummy values only (documentation hosts, no real accounts or passwords).</summary>
internal static class TestData
{
    public static ConnectionNode Connection(string name = "web-01", Guid? parentId = null, string host = "web-01.example.test") =>
        new() { Id = Guid.NewGuid(), ParentId = parentId, Name = name, Host = host };

    public static FolderNode Folder(string name, Guid? parentId = null, SettingsOverrides? settings = null) =>
        new() { Id = Guid.NewGuid(), ParentId = parentId, Name = name, Settings = settings ?? SettingsOverrides.Empty };
}

/// <summary>In-memory <see cref="IConnectionStore"/> that records saves.</summary>
internal sealed class InMemoryConnectionStore : IConnectionStore
{
    private readonly Lock _gate = new();

    public InMemoryConnectionStore(ConnectionDocument? initial = null) => Document = initial ?? new ConnectionDocument();

    public ConnectionDocument Document { get; private set; }

    public List<ConnectionDocument> Saved { get; } = [];

    public Func<ConnectionDocument, Task>? BeforeSave { get; set; }

    public Exception? LoadException { get; set; }

    public ConnectionDocument Load() => LoadException is null ? Document : throw LoadException;

    public void Save(ConnectionDocument doc)
    {
        BeforeSave?.Invoke(doc).GetAwaiter().GetResult();
        lock (_gate)
        {
            Saved.Add(doc);
            Document = doc;
        }
    }
}
