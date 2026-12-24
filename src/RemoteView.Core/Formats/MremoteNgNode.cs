namespace RemoteView.Core.Formats;

/// <summary>
/// One <c>Node</c> element of a mRemoteNG <c>confCons.xml</c>: a container (folder) or a connection, as read, before
/// any mapping. <see cref="Attributes"/> holds only the attributes the mapper uses (docs/plans/M4.md §4.6) and their
/// <c>Inherit*</c> flags; names ignore case. Encrypted values (<c>Password</c>, <c>RDGatewayPassword</c>) stay encrypted.
/// </summary>
public sealed class MremoteNgNode
{
    /// <summary>The <c>Name</c> attribute (empty when missing).</summary>
    public required string Name { get; init; }

    /// <summary><c>Type="Container"</c>. Every other or missing type is a connection, as in mRemoteNG.</summary>
    public required bool IsContainer { get; init; }

    /// <summary>The whitelisted attributes (case-insensitive names). A missing attribute is not in the dictionary.</summary>
    public required IReadOnlyDictionary<string, string> Attributes { get; init; }

    /// <summary>The child nodes of a container in file order. Always empty for a connection (mRemoteNG ignores them).</summary>
    public IReadOnlyList<MremoteNgNode> Children { get; init; } = [];

    /// <summary>The value of <paramref name="attribute"/>, or null when it is missing.</summary>
    public string? Get(string attribute) => Attributes.TryGetValue(attribute, out var value) ? value : null;

    public override string ToString() => $"MremoteNgNode {{ Name = {Name}, IsContainer = {IsContainer}, Children = {Children.Count} }}";
}
