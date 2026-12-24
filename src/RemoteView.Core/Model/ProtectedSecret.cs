namespace RemoteView.Core.Model;

/// <summary>
/// An encrypted secret (for example a password) as produced by <see cref="Abstractions.ICredentialProtector"/>.
/// There is no plaintext field. <see cref="ToString"/> never shows <see cref="Data"/>.
/// </summary>
/// <param name="Scheme">Protection scheme, for example <c>dpapi-user-v1</c>.</param>
/// <param name="Data">Scheme-specific protected payload (base64). Not secret by itself, but never logged.</param>
public sealed record ProtectedSecret(string Scheme, string Data)
{
    /// <summary>Masked text that is safe for logs and debugger displays.</summary>
    public const string Mask = "********";

    public override string ToString() => $"ProtectedSecret {{ Scheme = {Scheme}, Data = {Mask} }}";
}
