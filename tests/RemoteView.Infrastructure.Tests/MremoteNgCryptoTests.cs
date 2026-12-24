using System.Globalization;
using RemoteView.Core.Abstractions;
using RemoteView.Core.Formats;
using RemoteView.Core.Import;
using RemoteView.Infrastructure.Import.MremoteNg;

namespace RemoteView.Infrastructure.Tests;

/// <summary>
/// CM-09 decryption (docs/plans/M4.md appendix A.2–A.3, R1, R2, R7, R13). Fixtures are encrypted with BouncyCastle or
/// DPAPI by the test, independently of the app; passwords are dummies.
/// </summary>
public sealed class MremoteNgCryptoTests
{
    private const string DummyValue = "Dummy-Pa55w0rd!RV";
    private const string Latin1Password = "pässwörd-Dummy";

    /// <summary>
    /// Public known-answer vectors: the root <c>Protected</c> attribute of mRemoteNG's own test files,
    /// mRemoteNGTests/Resources/ @ 6584eaf (github.com/mRemoteNG/mRemoteNG): confCons_v2_6.xml,
    /// confCons_v2_6_passwordis_Password.xml, confCons_v2_6_5k-iterations.xml, confCons_v2_5.xml. Only these values are
    /// used (the files are not copied). Columns: ConfVersion, KdfIterations, password (null = default "mR3m"), value, plaintext.
    /// </summary>
    public static TheoryData<string, int, string?, string, string> PublicVectors => new()
    {
        { "2.6", 1000, null, "8LmIO3+MWBY0zTmfjfOEdCGxhTAwnlohb1veTGNZFt6lAYvY2UOzWyjVzkx6V93smpbP0ZOuexN15u7rvwJEjawC", "ThisIsNotProtected" },
        { "2.6", 1000, "Password", "e/T6ajrPtNNlHreSeD4QBqToTuiqtNACKiPJv7vU+l6TWCu9JNsmL+Y8lJ4aTl5YVcstXpQjxsZ9i8+YV4Gs", "ThisIsProtected" },
        { "2.6", 5000, null, "Z1IOT8h7neJ5V7es5Iv63A2WsDG6QWl10F/Rb9ljKxvCseEITty1BfMNgiaVPfm7w61uabQKqu2waDCXUpLo1OZW", "ThisIsNotProtected" },
        { "2.5", 0, null, "95syzRuZ4mRxpNkZQzoyX8SDpQXLyMq3GncO8o4SyTBoYvn3TAWgn05ZEU2DrjkM", "ThisIsNotProtected" },
    };

    [Theory]
    [MemberData(nameof(PublicVectors))]
    public void TryUnlock_PublicVectors_Succeed(string version, int iterations, string? password, string value, string plaintext)
    {
        using var crypto = MremoteNgCrypto.Create(Header(version, iterations, value));

        Assert.True(crypto.TryUnlock(password));
        Assert.True(crypto.IsUnlocked);
        Assert.Equal(plaintext, crypto.Decrypt(value));
    }

    [Theory]
    [MemberData(nameof(PublicVectors))]
    public void TryUnlock_WrongPassword_ReturnsFalse(string version, int iterations, string? password, string value, string plaintext)
    {
        _ = password;
        _ = plaintext;
        using var crypto = MremoteNgCrypto.Create(Header(version, iterations, value));

        Assert.False(crypto.TryUnlock("Wrong-Dummy-Password"));
        Assert.False(crypto.IsUnlocked);
        Assert.Throws<InvalidOperationException>(() => crypto.Decrypt(value));
    }

    [Fact]
    public void TryUnlock_DefaultPasswordOnProtectedFile_ReturnsFalse()
    {
        // confCons_v2_6_passwordis_Password.xml (see PublicVectors).
        const string Protected = "e/T6ajrPtNNlHreSeD4QBqToTuiqtNACKiPJv7vU+l6TWCu9JNsmL+Y8lJ4aTl5YVcstXpQjxsZ9i8+YV4Gs";
        using var crypto = MremoteNgCrypto.Create(Header("2.6", 1000, Protected));

        Assert.False(crypto.TryUnlock(null));
        Assert.True(crypto.TryUnlock("Password"));
    }

    [Theory]
    [InlineData("gcm")]
    [InlineData("gcm5000")]
    [InlineData("cbc")]
    public void Decrypt_BouncyCastleValues_MatchPlaintext(string kind)
    {
        var scheme = kind switch
        {
            "gcm" => MremoteNgScheme.Gcm(),
            "gcm5000" => MremoteNgScheme.Gcm(iterations: 5000),
            _ => MremoteNgScheme.Cbc(),
        };
        using var crypto = MremoteNgCrypto.Create(Header(scheme));
        Assert.True(crypto.TryUnlock(null));

        Assert.Equal(DummyValue, crypto.Decrypt(scheme.Encrypt(DummyValue)));
        Assert.Equal("관리자 암호 Dummy ✓", crypto.Decrypt(scheme.Encrypt("관리자 암호 Dummy ✓")));
    }

    [Fact]
    public void TryUnlock_Latin1Password_MatchesBouncyCastlePasswordBytes()
    {
        // BouncyCastle's Pkcs5PasswordToBytes turns 'ä' into 0xE4 (one byte per character), not UTF-8 (0xC3 0xA4).
        var scheme = MremoteNgScheme.Gcm(Latin1Password);
        using var crypto = MremoteNgCrypto.Create(Header(scheme));

        Assert.False(crypto.TryUnlock(null));
        Assert.False(crypto.TryUnlock("pÃ¤sswÃ¶rd-Dummy"));
        Assert.True(crypto.TryUnlock(Latin1Password));
        Assert.Equal(DummyValue, crypto.Decrypt(scheme.Encrypt(DummyValue)));
    }

    [Theory]
    [InlineData("암호-Dummy")]
    [InlineData("pässwörd-DummyĀ")]
    [InlineData("€-Dummy")]
    public void TryUnlock_NonLatin1Password_ReturnsFalse(string password)
    {
        // mRemoteNG cannot save a GCM file with such a password (Convert.ToByte overflows), so it can never match.
        using var crypto = MremoteNgCrypto.Create(Header(MremoteNgScheme.Gcm(Latin1Password)));

        Assert.False(crypto.TryUnlock(password));
        Assert.False(crypto.IsUnlocked);
    }

    [Fact]
    public void TryUnlock_LegacyCbcNonLatin1Password_UsesUtf8()
    {
        var scheme = MremoteNgScheme.Cbc("관리자-Dummy");
        using var crypto = MremoteNgCrypto.Create(Header(scheme));

        Assert.False(crypto.TryUnlock(null));
        Assert.True(crypto.TryUnlock("관리자-Dummy"));
        Assert.Equal(DummyValue, crypto.Decrypt(scheme.Encrypt(DummyValue)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void TryUnlock_BlankPassword_ReturnsFalse(string password)
    {
        using var crypto = MremoteNgCrypto.Create(Header(MremoteNgScheme.Gcm(Latin1Password)));

        Assert.False(crypto.TryUnlock(password));
    }

    [Theory]
    [InlineData("Serpent", "GCM", "Serpent/GCM")]
    [InlineData("Twofish", "GCM", "Twofish/GCM")]
    [InlineData("AES", "CCM", "AES/CCM")]
    [InlineData("AES", "EAX", "AES/EAX")]
    [InlineData("serpent", "eax", "Serpent/EAX")]
    [InlineData("2", "1", "Serpent/CCM")]
    [InlineData("ChaCha20", "GCM", "ChaCha20/GCM")]
    [InlineData("AES", "<GCM>", "AES/?")]
    public void Create_SerpentOrEax_ThrowsUnsupportedEncryption(string engine, string mode, string detail)
    {
        var header = Header("2.6", 1000, "x") with { EncryptionEngine = engine, BlockCipherMode = mode };

        var ex = Assert.Throws<ImportException>(() => MremoteNgCrypto.Create(header));

        Assert.Equal(ImportErrorKind.UnsupportedEncryption, ex.Kind);
        Assert.Equal(detail, ex.Detail);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", " ")]
    [InlineData("aes", "gcm")]
    [InlineData("0", "0")]
    public void Create_MissingOrDefaultEngineAndMode_IsAesGcm(string? engine, string? mode)
    {
        using var crypto = MremoteNgCrypto.Create(Header("2.6", 1000, "x") with { EncryptionEngine = engine, BlockCipherMode = mode });

        Assert.Equal(MremoteNgEncryption.AesGcm, crypto.Encryption);
    }

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(999, 1000)]
    [InlineData(1000, 1000)]
    [InlineData(5000, 5000)]
    [InlineData(1_000_000, 1_000_000)]
    public void Create_KdfIterations_UsesAtLeastTheMinimum(int iterations, int expected)
    {
        using var crypto = MremoteNgCrypto.Create(Header("2.6", iterations, "x"));

        Assert.Equal(expected, crypto.KdfIterations);
    }

    [Theory]
    [InlineData(1_000_001)]
    [InlineData(int.MaxValue)]
    public void Create_KdfIterationsAboveLimit_ThrowsUnsupportedEncryption(int iterations)
    {
        var ex = Assert.Throws<ImportException>(() => MremoteNgCrypto.Create(Header("2.6", iterations, "x")));

        Assert.Equal(ImportErrorKind.UnsupportedEncryption, ex.Kind);
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"KdfIterations={iterations}"), ex.Detail);
    }

    [Theory]
    [InlineData("2.0")]
    [InlineData("2.5")]
    public void Create_BeforeVersion26_IsLegacyCbcWhateverTheEngine(string version)
    {
        using var crypto = MremoteNgCrypto.Create(Header(version, 0, "x") with { EncryptionEngine = "Serpent", BlockCipherMode = "EAX" });

        Assert.Equal(MremoteNgEncryption.LegacyAesCbc, crypto.Encryption);
    }

    [Fact]
    public void Decrypt_Dpapi_RoundTripsForCurrentUser()
    {
        var scheme = MremoteNgScheme.Dpapi;
        using var crypto = MremoteNgCrypto.Create(Header(scheme) with { EncryptionEngine = "Serpent" });

        Assert.Equal(MremoteNgEncryption.Dpapi, crypto.Encryption);
        Assert.True(crypto.TryUnlock(null));
        Assert.Equal(DummyValue, crypto.Decrypt(scheme.Encrypt(DummyValue)));
    }

    [Fact]
    public void TryUnlock_DpapiOfAnotherAccount_ReturnsFalse()
    {
        // Data protected with other entropy cannot be unprotected without it, like another account's data.
        var other = MremoteNgTestCrypto.EncryptDpapi("ThisIsNotProtected", entropy: [1, 2, 3]);
        using var crypto = MremoteNgCrypto.Create(Header(MremoteNgScheme.Dpapi) with { Protected = other });

        Assert.False(crypto.TryUnlock(null));
        Assert.False(crypto.TryUnlock("any"));
    }

    [Fact]
    public void TryUnlock_DpapiWithoutMarker_ReturnsFalse()
    {
        using var crypto = MremoteNgCrypto.Create(Header(MremoteNgScheme.Dpapi) with { Protected = null });

        Assert.False(crypto.TryUnlock(null));
    }

    [Theory]
    [InlineData("gcm")]
    [InlineData("cbc")]
    public void Decrypt_TamperedValue_ReturnsNull(string kind)
    {
        var scheme = kind == "gcm" ? MremoteNgScheme.Gcm() : MremoteNgScheme.Cbc();
        using var crypto = MremoteNgCrypto.Create(Header(scheme));
        Assert.True(crypto.TryUnlock(null));
        var bytes = Convert.FromBase64String(scheme.Encrypt(DummyValue));
        bytes[^1] ^= 0x01;

        Assert.Null(crypto.Decrypt(Convert.ToBase64String(bytes)));
    }

    [Theory]
    [InlineData("not base64 !")]
    [InlineData("QUJD")]
    [InlineData("QUJDREVGR0hJSktMTU5PUA==")]
    public void Decrypt_NotBase64OrTooShort_ReturnsNull(string value)
    {
        foreach (var scheme in new[] { MremoteNgScheme.Gcm(), MremoteNgScheme.Cbc() })
        {
            using var crypto = MremoteNgCrypto.Create(Header(scheme));
            Assert.True(crypto.TryUnlock(null));

            Assert.Null(crypto.Decrypt(value));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Decrypt_Blank_IsEmptyPassword(string? value)
    {
        using var crypto = MremoteNgCrypto.Create(Header(MremoteNgScheme.Gcm()));
        Assert.True(crypto.TryUnlock(null));

        Assert.Equal(string.Empty, crypto.Decrypt(value));
    }

    [Fact]
    public void TryUnlock_WithoutProtectedValue_AcceptsThePassword()
    {
        // mRemoteNG accepts a file whose Protected is blank with any password; wrong ones fail per value later.
        using var crypto = MremoteNgCrypto.Create(Header("2.6", 1000, "x") with { Protected = " " });

        Assert.True(crypto.TryUnlock(null));
        Assert.Equal(DummyValue, crypto.Decrypt(MremoteNgScheme.Gcm().Encrypt(DummyValue)));
        Assert.Null(crypto.Decrypt(MremoteNgScheme.Gcm("Other-Dummy").Encrypt(DummyValue)));
    }

    [Fact]
    public void Dispose_ClearsTheKeyAndBlocksUse()
    {
        var scheme = MremoteNgScheme.Gcm();
        var crypto = MremoteNgCrypto.Create(Header(scheme));
        Assert.True(crypto.TryUnlock(null));

        crypto.Dispose();

        Assert.False(crypto.IsUnlocked);
        Assert.Throws<ObjectDisposedException>(() => crypto.Decrypt(scheme.Encrypt(DummyValue)));
        Assert.Throws<ObjectDisposedException>(() => crypto.TryUnlock(null));
    }

    [Fact]
    public void Decrypt_InParallel_IsThreadSafe()
    {
        var scheme = MremoteNgScheme.Gcm();
        using var crypto = MremoteNgCrypto.Create(Header(scheme));
        Assert.True(crypto.TryUnlock(null));
        var values = Enumerable.Range(0, 64).Select(i => (Plain: $"{DummyValue}-{i}", Encrypted: scheme.Encrypt($"{DummyValue}-{i}"))).ToArray();

        var results = values.AsParallel().Select(value => (value.Plain, Actual: crypto.Decrypt(value.Encrypted))).ToArray();

        Assert.All(results, result => Assert.Equal(result.Plain, result.Actual));
    }

    private static MremoteNgHeader Header(string version, int iterations, string? protectedValue) => new(
        decimal.Parse(version, CultureInfo.InvariantCulture),
        IsWholeFileEncrypted: false,
        EncryptionEngine: "AES",
        BlockCipherMode: "GCM",
        KdfIterations: iterations,
        FullFileEncryption: false,
        KeyProtection: null,
        Protected: protectedValue);

    private static MremoteNgHeader Header(MremoteNgScheme scheme) => scheme.Kind switch
    {
        "cbc" => Header("2.5", 0, scheme.Encrypt(scheme.Marker)),
        "dpapi" => Header("2.9", 1000, scheme.Encrypt(scheme.Marker)) with { KeyProtection = "Dpapi" },
        _ => Header("2.6", scheme.Iterations, scheme.Encrypt(scheme.Marker)),
    };
}
