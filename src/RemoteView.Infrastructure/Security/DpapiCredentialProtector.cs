using System.Security.Cryptography;
using System.Text;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Model;

namespace RemoteView.Infrastructure.Security;

/// <summary>
/// DPAPI (CurrentUser scope) with app-specific entropy (ADR-0004). Secrets can only be decrypted by the same
/// Windows user on the same machine. Plaintext buffers are cleared after use.
/// </summary>
public sealed class DpapiCredentialProtector : ICredentialProtector
{
    public const string Scheme = "dpapi-user-v1";

    private static readonly byte[] Entropy = "RemoteView.CredentialProtector.v1"u8.ToArray();

    public ProtectedSecret Protect(string plain)
    {
        ArgumentNullException.ThrowIfNull(plain);
        var plainBytes = Encoding.UTF8.GetBytes(plain);
        try
        {
            var protectedBytes = ProtectedData.Protect(plainBytes, Entropy, DataProtectionScope.CurrentUser);
            return new ProtectedSecret(Scheme, Convert.ToBase64String(protectedBytes));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    public string Unprotect(ProtectedSecret secret)
    {
        ArgumentNullException.ThrowIfNull(secret);
        if (!string.Equals(secret.Scheme, Scheme, StringComparison.Ordinal))
        {
            throw new CryptographicException($"Unsupported secret scheme '{secret.Scheme}'.");
        }

        byte[] protectedBytes;
        try
        {
            protectedBytes = Convert.FromBase64String(secret.Data ?? string.Empty);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("The protected data is not valid base64.", ex);
        }

        var plainBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
        try
        {
            return Encoding.UTF8.GetString(plainBytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }
}
