using System.Security.Cryptography;
using System.Text;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Formats;
using RemoteView.Core.Import;

namespace RemoteView.Infrastructure.Import.MremoteNg;

/// <summary>
/// Decrypts mRemoteNG values (docs/plans/M4.md appendix A.2). The header picks the scheme:
/// <list type="bullet">
/// <item>AES-GCM (ConfVersion 2.6+): base64(salt 16 ‖ nonce 16 ‖ ciphertext ‖ tag 16), associated data = salt,
/// key = PBKDF2-HMAC-SHA1(password bytes, salt, KdfIterations, 32 bytes). Password bytes are one byte per character
/// (BouncyCastle <c>Pkcs5PasswordToBytes</c>); a character above U+00FF cannot be one, so such a password fails.</item>
/// <item>Legacy AES-128-CBC (before 2.6, and files encrypted as a whole): base64(IV 16 ‖ ciphertext), PKCS7,
/// key = MD5(UTF-8 password).</item>
/// <item>DPAPI (<c>KeyProtection="Dpapi"</c>): base64(ProtectedData of the UTF-8 text, CurrentUser, no entropy).</item>
/// </list>
/// Plaintext is UTF-8. After <see cref="TryUnlock"/>, <see cref="Decrypt"/> is thread-safe. Disposing clears the key
/// material (password bytes or the CBC key).
/// </summary>
internal sealed class MremoteNgCrypto : IDisposable
{
    /// <summary>mRemoteNG's default master password (no master password set).</summary>
    public const string DefaultPassword = "mR3m";

    public const int DefaultKdfIterations = 1000;

    /// <summary>Higher counts are refused: one PBKDF2 per password would take minutes.</summary>
    public const int MaxKdfIterations = 1_000_000;

    /// <summary>The <c>Protected</c> plaintext of a file without a master password.</summary>
    public const string NotProtectedMarker = "ThisIsNotProtected";

    /// <summary>The <c>Protected</c> plaintext of a file with a master password.</summary>
    public const string ProtectedMarker = "ThisIsProtected";

    private const int SaltSize = 16;
    private const int NonceSize = 16;
    private const int GcmKeySize = 32;
    private const int CbcBlockSize = 16;
    private const int MaxDetailLength = 32;

    private static readonly string[] Engines = ["AES", "Twofish", "Serpent"];
    private static readonly string[] Modes = ["GCM", "CCM", "EAX"];
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly string? _protected;
    private byte[]? _key;
    private bool _dpapiUnlocked;
    private bool _disposed;

    private MremoteNgCrypto(MremoteNgEncryption encryption, int kdfIterations, string? protectedValue)
    {
        Encryption = encryption;
        KdfIterations = kdfIterations;
        _protected = string.IsNullOrWhiteSpace(protectedValue) ? null : protectedValue.Trim();
    }

    public MremoteNgEncryption Encryption { get; }

    /// <summary>The PBKDF2 iteration count (GCM only): the file's value, at least 1000 (mRemoteNG ignores lower values).</summary>
    public int KdfIterations { get; }

    public bool IsUnlocked => !_disposed && (Encryption == MremoteNgEncryption.Dpapi ? _dpapiUnlocked : _key is not null);

    /// <summary>Picks the scheme from the header.</summary>
    /// <exception cref="ImportException">
    /// UnsupportedEncryption: Twofish, Serpent, CCM, EAX or an unknown engine or mode (Detail "&lt;engine&gt;/&lt;mode&gt;"), or
    /// KdfIterations above <see cref="MaxKdfIterations"/> (Detail "KdfIterations=n").
    /// </exception>
    public static MremoteNgCrypto Create(MremoteNgHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (header.IsWholeFileEncrypted)
        {
            return CreateWholeFile();
        }

        if (string.Equals(header.KeyProtection?.Trim(), "Dpapi", StringComparison.OrdinalIgnoreCase))
        {
            return new MremoteNgCrypto(MremoteNgEncryption.Dpapi, 0, header.Protected);
        }

        if (header.ConfVersion < MremoteNgHeader.FirstAeadVersion)
        {
            return new MremoteNgCrypto(MremoteNgEncryption.LegacyAesCbc, 0, header.Protected);
        }

        var engine = Canonical(header.EncryptionEngine, Engines);
        var mode = Canonical(header.BlockCipherMode, Modes);
        if (engine != Engines[0] || mode != Modes[0])
        {
            throw new ImportException(ImportErrorKind.UnsupportedEncryption, "The file's encryption is not supported.", $"{engine}/{mode}");
        }

        var iterations = Math.Max(header.KdfIterations, DefaultKdfIterations);
        if (iterations > MaxKdfIterations)
        {
            throw new ImportException(
                ImportErrorKind.UnsupportedEncryption,
                "The key derivation iteration count is above the import limit.",
                FormattableString.Invariant($"KdfIterations={iterations}"));
        }

        return new MremoteNgCrypto(MremoteNgEncryption.AesGcm, iterations, header.Protected);
    }

    /// <summary>The outer layer of a file encrypted as a whole: legacy CBC with nothing to check the password against.</summary>
    public static MremoteNgCrypto CreateWholeFile() => new(MremoteNgEncryption.LegacyAesCbc, 0, protectedValue: null);

    /// <summary>
    /// Checks <paramref name="password"/> (null = "mR3m") against <c>Protected</c> and keeps its key material on success.
    /// GCM: the value must authenticate. CBC (no authentication): it must decrypt to one of the two markers. DPAPI: the
    /// password is ignored; <c>Protected</c> must decrypt to "ThisIsNotProtected" for this Windows account. Without a
    /// <c>Protected</c> value any password is accepted (as in mRemoteNG); wrong ones then fail per value.
    /// </summary>
    public bool TryUnlock(string? password)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Encryption == MremoteNgEncryption.Dpapi)
        {
            _dpapiUnlocked = _protected is not null && DecryptDpapi(_protected) == NotProtectedMarker;
            return _dpapiUnlocked;
        }

        var candidate = DeriveKeyMaterial(password ?? DefaultPassword);
        if (candidate is null)
        {
            return false;
        }

        if (_protected is not null && !Matches(candidate))
        {
            CryptographicOperations.ZeroMemory(candidate);
            return false;
        }

        var previous = Interlocked.Exchange(ref _key, candidate);
        if (previous is not null)
        {
            CryptographicOperations.ZeroMemory(previous);
        }

        return true;
    }

    /// <summary>Decrypts one value. Blank is an empty password (""); null means it could not be decrypted.</summary>
    /// <exception cref="InvalidOperationException">Not unlocked.</exception>
    public string? Decrypt(string? base64)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // Read the key once: Decrypt runs on several threads.
        var key = _key;
        var unlocked = Encryption == MremoteNgEncryption.Dpapi ? _dpapiUnlocked : key is not null;
        if (!unlocked)
        {
            throw new InvalidOperationException("The mRemoteNG file is not unlocked.");
        }

        if (string.IsNullOrWhiteSpace(base64))
        {
            return string.Empty;
        }

        return Encryption switch
        {
            MremoteNgEncryption.Dpapi => DecryptDpapi(base64),
            MremoteNgEncryption.AesGcm => DecryptGcm(base64, key!),
            _ => DecryptCbc(base64, key!),
        };
    }

    public void Dispose()
    {
        _disposed = true;
        _dpapiUnlocked = false;
        var key = Interlocked.Exchange(ref _key, null);
        if (key is not null)
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private bool Matches(byte[] candidate)
    {
        if (Encryption == MremoteNgEncryption.AesGcm)
        {
            // An authenticated value proves the key (mRemoteNG accepts any value that decrypts).
            return DecryptGcm(_protected!, candidate) is not null;
        }

        var marker = DecryptCbc(_protected!, candidate);
        return marker is NotProtectedMarker or ProtectedMarker;
    }

    /// <summary>GCM: the password's bytes (PBKDF2 input). CBC: MD5 of the UTF-8 password. Null when it cannot be one.</summary>
    private byte[]? DeriveKeyMaterial(string password)
    {
        if (Encryption == MremoteNgEncryption.AesGcm)
        {
            // mRemoteNG refuses blank passwords, and BouncyCastle's Pkcs5PasswordToBytes cannot convert above U+00FF.
            if (string.IsNullOrWhiteSpace(password))
            {
                return null;
            }

            var bytes = new byte[password.Length];
            for (var i = 0; i < password.Length; i++)
            {
                if (password[i] > 'ÿ')
                {
                    CryptographicOperations.ZeroMemory(bytes);
                    return null;
                }

                bytes[i] = (byte)password[i];
            }

            return bytes;
        }

        if (password.Length == 0)
        {
            return null;
        }

        var utf8 = Encoding.UTF8.GetBytes(password);
        try
        {
#pragma warning disable CA5351 // MD5 is mRemoteNG's legacy key derivation; it is only read here, never written.
            return MD5.HashData(utf8);
#pragma warning restore CA5351
        }
        finally
        {
            CryptographicOperations.ZeroMemory(utf8);
        }
    }

    private string? DecryptGcm(string base64, byte[] passwordBytes)
    {
        var data = FromBase64(base64);
        if (data is null || data.Length < SaltSize + NonceSize + GcmCipher.TagSize)
        {
            return null;
        }

        var salt = data.AsSpan(0, SaltSize);
        var nonce = data.AsSpan(SaltSize, NonceSize);
        var ciphertext = data.AsSpan(SaltSize + NonceSize, data.Length - SaltSize - NonceSize - GcmCipher.TagSize);
        var tag = data.AsSpan(data.Length - GcmCipher.TagSize);
        Span<byte> key = stackalloc byte[GcmKeySize];
        try
        {
#pragma warning disable CA5379 // PBKDF2-HMAC-SHA1 is mRemoteNG's format; it is only read here, never written.
            Rfc2898DeriveBytes.Pbkdf2(passwordBytes, salt, key, KdfIterations, HashAlgorithmName.SHA1);
#pragma warning restore CA5379
            var plaintext = GcmCipher.Decrypt(key, nonce, ciphertext, tag, salt);
            try
            {
                return Encoding.UTF8.GetString(plaintext);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
        catch (AuthenticationTagMismatchException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static string? DecryptCbc(string base64, byte[] key)
    {
        var data = FromBase64(base64);
        if (data is null || data.Length < 2 * CbcBlockSize || data.Length % CbcBlockSize != 0)
        {
            return null;
        }

        byte[] plaintext;
        using (var aes = Aes.Create())
        {
            aes.Key = key;
            try
            {
                plaintext = aes.DecryptCbc(data.AsSpan(CbcBlockSize), data.AsSpan(0, CbcBlockSize), PaddingMode.PKCS7);
            }
            catch (CryptographicException)
            {
                return null;
            }
        }

        try
        {
            // CBC is not authenticated: a wrong key usually fails the padding, and otherwise mostly the UTF-8 check.
            return StrictUtf8.GetString(plaintext);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static string? DecryptDpapi(string base64)
    {
        var data = FromBase64(base64);
        if (data is null)
        {
            return null;
        }

        byte[] plaintext;
        try
        {
            plaintext = ProtectedData.Unprotect(data, optionalEntropy: null, DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException)
        {
            // Another Windows account or PC, or a removed DPAPI master key.
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(plaintext);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static byte[]? FromBase64(string value)
    {
        try
        {
            return Convert.FromBase64String(value.Trim());
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// mRemoteNG's enum reading: blank → the first value; a name (any case) or its number → that value; anything else is
    /// kept (short, safe characters only) so the error can name it.
    /// </summary>
    private static string Canonical(string? value, string[] names)
    {
        var text = value?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return names[0];
        }

        foreach (var name in names)
        {
            if (string.Equals(text, name, StringComparison.OrdinalIgnoreCase))
            {
                return name;
            }
        }

        if (int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var index) &&
            index < names.Length)
        {
            return names[index];
        }

        return text.Length <= MaxDetailLength && text.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.')
            ? text
            : "?";
    }
}
