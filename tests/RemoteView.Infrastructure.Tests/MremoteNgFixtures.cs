using System.Security;
using System.Security.Cryptography;
using System.Text;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Paddings;
using Org.BouncyCastle.Crypto.Parameters;

namespace RemoteView.Infrastructure.Tests;

/// <summary>
/// Encrypts like mRemoteNG with BouncyCastle (and DPAPI), independently of the app's GcmCipher/MremoteNgCrypto
/// (docs/plans/M4.md appendix A.2). Only dummy passwords are used.
/// </summary>
internal static class MremoteNgTestCrypto
{
    public const string DefaultPassword = "mR3m";

    /// <summary>base64(salt ‖ nonce ‖ ciphertext ‖ tag), AAD = salt, key = PBKDF2-HMAC-SHA1(Pkcs5PasswordToBytes(password)).</summary>
    public static string EncryptGcm(string plaintext, string password, int iterations = 1000, byte[]? salt = null, byte[]? nonce = null)
    {
        salt ??= RandomNumberGenerator.GetBytes(16);
        return EncryptGcmWithKey(plaintext, DeriveGcmKey(password, salt, iterations), salt, nonce);
    }

    /// <summary>BouncyCastle PBKDF2 (Pkcs5S2ParametersGenerator, SHA-1) as mRemoteNG's Pkcs5S2KeyGenerator.</summary>
    public static byte[] DeriveGcmKey(string password, byte[] salt, int iterations)
    {
        var generator = new Pkcs5S2ParametersGenerator();
        generator.Init(PbeParametersGenerator.Pkcs5PasswordToBytes(password.ToCharArray()), salt, iterations);
        return ((KeyParameter)generator.GenerateDerivedMacParameters(256)).GetKey();
    }

    /// <summary>Encrypts with a key derived once (fast fixtures with many values; the app still derives per value).</summary>
    public static string EncryptGcmWithKey(string plaintext, byte[] key, byte[] salt, byte[]? nonce = null)
    {
        nonce ??= RandomNumberGenerator.GetBytes(16);
        var cipher = new GcmBlockCipher(new AesEngine());
        cipher.Init(true, new AeadParameters(new KeyParameter(key), 128, nonce, salt));
        var input = Encoding.UTF8.GetBytes(plaintext);
        var output = new byte[cipher.GetOutputSize(input.Length)];
        var length = cipher.ProcessBytes(input, 0, input.Length, output, 0);
        cipher.DoFinal(output, length);
        return Convert.ToBase64String([.. salt, .. nonce, .. output]);
    }

    /// <summary>base64(IV ‖ AES-128-CBC/PKCS7), key = MD5(UTF-8 password).</summary>
    public static string EncryptCbc(string plaintext, string password)
    {
        var digest = new MD5Digest();
        var passwordBytes = Encoding.UTF8.GetBytes(password);
        digest.BlockUpdate(passwordBytes, 0, passwordBytes.Length);
        var key = new byte[digest.GetDigestSize()];
        digest.DoFinal(key, 0);

        var iv = RandomNumberGenerator.GetBytes(16);
        var cipher = new PaddedBufferedBlockCipher(new CbcBlockCipher(new AesEngine()), new Pkcs7Padding());
        cipher.Init(true, new ParametersWithIV(new KeyParameter(key), iv));
        var output = cipher.DoFinal(Encoding.UTF8.GetBytes(plaintext));
        return Convert.ToBase64String([.. iv, .. output]);
    }

    /// <summary>mRemoteNG 1.78.2 DPAPI: CurrentUser, no entropy. With <paramref name="entropy"/> it stands for another account's data.</summary>
    public static string EncryptDpapi(string plaintext, byte[]? entropy = null) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plaintext), entropy, DataProtectionScope.CurrentUser));
}

/// <summary>How a fixture is encrypted.</summary>
internal sealed record MremoteNgScheme(string Kind, string Password = MremoteNgTestCrypto.DefaultPassword, int Iterations = 1000)
{
    public static MremoteNgScheme Gcm(string password = MremoteNgTestCrypto.DefaultPassword, int iterations = 1000) => new("gcm", password, iterations);

    public static MremoteNgScheme Cbc(string password = MremoteNgTestCrypto.DefaultPassword) => new("cbc", password);

    public static MremoteNgScheme Dpapi { get; } = new("dpapi");

    public string Encrypt(string plaintext) => Kind switch
    {
        "gcm" => MremoteNgTestCrypto.EncryptGcm(plaintext, Password, Iterations),
        "cbc" => MremoteNgTestCrypto.EncryptCbc(plaintext, Password),
        "dpapi" => MremoteNgTestCrypto.EncryptDpapi(plaintext),
        _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
    };

    public string Marker => Kind == "dpapi" || Password == MremoteNgTestCrypto.DefaultPassword ? "ThisIsNotProtected" : "ThisIsProtected";
}

/// <summary>Builds synthetic confCons.xml text (the format of docs/plans/M4.md appendix A.1, written from scratch).</summary>
internal static class MremoteNgXmlFixture
{
    /// <summary>A whole document. <paramref name="body"/> is the root's inner XML (Node elements).</summary>
    public static string Document(
        MremoteNgScheme scheme,
        string body,
        string confVersion = "2.6",
        bool fullFileEncryption = false,
        bool withNamespace = true,
        string engine = "AES",
        string mode = "GCM",
        string? protectedValue = null)
    {
        var root = withNamespace ? "mrng:Connections" : "Connections";
        var attributes = new StringBuilder();
        if (withNamespace)
        {
            attributes.Append(" xmlns:mrng=\"http://mremoteng.org\"");
        }

        attributes.Append(" Name=\"Connections\" Export=\"false\"");
        attributes.Append($" EncryptionEngine=\"{engine}\" BlockCipherMode=\"{mode}\" KdfIterations=\"{scheme.Iterations}\"");
        attributes.Append($" FullFileEncryption=\"{(fullFileEncryption ? "true" : "false")}\"");
        if (scheme.Kind == "dpapi")
        {
            attributes.Append(" KeyProtection=\"Dpapi\"");
        }

        attributes.Append($" Protected=\"{Escape(protectedValue ?? scheme.Encrypt(scheme.Marker))}\" ConfVersion=\"{confVersion}\"");
        var content = fullFileEncryption ? scheme.Encrypt(body) : body;
        return $"<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<{root}{attributes}>{content}</{root}>";
    }

    /// <summary>A connection node.</summary>
    public static string Connection(string name, params (string Name, string Value)[] attributes) =>
        $"<Node Name=\"{Escape(name)}\" Type=\"Connection\"{Attributes(attributes)} />";

    /// <summary>A container node with <paramref name="children"/> (Node elements).</summary>
    public static string Container(string name, string children, params (string Name, string Value)[] attributes) =>
        $"<Node Name=\"{Escape(name)}\" Type=\"Container\" Expanded=\"true\"{Attributes(attributes)}>{children}</Node>";

    private static string Attributes((string Name, string Value)[] attributes) =>
        string.Concat(attributes.Select(attribute => $" {attribute.Name}=\"{Escape(attribute.Value)}\""));

    private static string Escape(string value) => SecurityElement.Escape(value) ?? string.Empty;
}
