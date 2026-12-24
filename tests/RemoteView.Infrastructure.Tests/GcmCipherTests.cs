using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using RemoteView.Infrastructure.Import.MremoteNg;

namespace RemoteView.Infrastructure.Tests;

/// <summary>
/// M4 R1: the app's own AES-GCM (NIST SP 800-38D) for mRemoteNG's 128-bit nonces. Checked against the published
/// vectors, .NET <see cref="AesGcm"/> (96-bit nonces only) and BouncyCastle <see cref="GcmBlockCipher"/> (any nonce).
/// Random inputs use fixed seeds (deterministic).
/// </summary>
public sealed class GcmCipherTests
{
    private const string P60 =
        "d9313225f88406e5a55909c5aff5269a86a7a9531534f7da2e4c303d8a318a721c3c0c95956809532fcf0e2449a6b525b16aedf5aa0de657ba637b39";

    private const string P64 = P60 + "1aafd255";
    private const string A20 = "feedfacedeadbeeffeedfacedeadbeefabaddad2";
    private const string K128 = "feffe9928665731c6d6a8f9467308308";
    private const string IV96 = "cafebabefacedbaddecaf888";
    private const string IV64 = "cafebabefacedbad";

    /// <summary>60-byte IV of Test Cases 6, 12 and 18.</summary>
    private const string IV480 =
        "9313225df88406e555909c5aff5269aa6a7a9538534f7da1e4c303d2a318a728c3c0c95156809539fcf0e2429a6b525416aedbf5a0de6a57a637b39b";

    /// <summary>
    /// McGrew &amp; Viega, "The Galois/Counter Mode of Operation (GCM)" (revised 2005), Appendix B, Test Cases 1–18
    /// (the vectors NIST SP 800-38D refers to). Columns: case, key, plaintext, AAD, IV, ciphertext, tag.
    /// </summary>
    public static TheoryData<string, string, string, string, string, string, string> McGrewViegaVectors => new()
    {
        { "1", new string('0', 32), "", "", new string('0', 24), "", "58e2fccefa7e3061367f1d57a4e7455a" },
        { "2", new string('0', 32), new string('0', 32), "", new string('0', 24), "0388dace60b6a392f328c2b971b2fe78", "ab6e47d42cec13bdf53a67b21257bddf" },
        {
            "3", K128, P64, "", IV96,
            "42831ec2217774244b7221b784d0d49ce3aa212f2c02a4e035c17e2329aca12e21d514b25466931c7d8f6a5aac84aa051ba30b396a0aac973d58e091473f5985",
            "4d5c2af327cd64a62cf35abd2ba6fab4"
        },
        {
            "4", K128, P60, A20, IV96,
            "42831ec2217774244b7221b784d0d49ce3aa212f2c02a4e035c17e2329aca12e21d514b25466931c7d8f6a5aac84aa051ba30b396a0aac973d58e091",
            "5bc94fbc3221a5db94fae95ae7121a47"
        },
        {
            "5", K128, P60, A20, IV64,
            "61353b4c2806934a777ff51fa22a4755699b2a714fcdc6f83766e5f97b6c742373806900e49f24b22b097544d4896b424989b5e1ebac0f07c23f4598",
            "3612d2e79e3b0785561be14aaca2fccb"
        },
        {
            "6", K128, P60, A20, IV480,
            "8ce24998625615b603a033aca13fb894be9112a5c3a211a8ba262a3cca7e2ca701e4a9a4fba43c90ccdcb281d48c7c6fd62875d2aca417034c34aee5",
            "619cc5aefffe0bfa462af43c1699d050"
        },
        { "7", new string('0', 48), "", "", new string('0', 24), "", "cd33b28ac773f74ba00ed1f312572435" },
        { "8", new string('0', 48), new string('0', 32), "", new string('0', 24), "98e7247c07f0fe411c267e4384b0f600", "2ff58d80033927ab8ef4d4587514f0fb" },
        {
            "9", K128 + "feffe9928665731c", P64, "", IV96,
            "3980ca0b3c00e841eb06fac4872a2757859e1ceaa6efd984628593b40ca1e19c7d773d00c144c525ac619d18c84a3f4718e2448b2fe324d9ccda2710acade256",
            "9924a7c8587336bfb118024db8674a14"
        },
        {
            "10", K128 + "feffe9928665731c", P60, A20, IV96,
            "3980ca0b3c00e841eb06fac4872a2757859e1ceaa6efd984628593b40ca1e19c7d773d00c144c525ac619d18c84a3f4718e2448b2fe324d9ccda2710",
            "2519498e80f1478f37ba55bd6d27618c"
        },
        {
            "11", K128 + "feffe9928665731c", P60, A20, IV64,
            "0f10f599ae14a154ed24b36e25324db8c566632ef2bbb34f8347280fc4507057fddc29df9a471f75c66541d4d4dad1c9e93a19a58e8b473fa0f062f7",
            "65dcc57fcf623a24094fcca40d3533f8"
        },
        {
            "12", K128 + "feffe9928665731c", P60, A20, IV480,
            "d27e88681ce3243c4830165a8fdcf9ff1de9a1d8e6b447ef6ef7b79828666e4581e79012af34ddd9e2f037589b292db3e67c036745fa22e7e9b7373b",
            "dcf566ff291c25bbb8568fc3d376a6d9"
        },
        { "13", new string('0', 64), "", "", new string('0', 24), "", "530f8afbc74536b9a963b4f1c4cb738b" },
        { "14", new string('0', 64), new string('0', 32), "", new string('0', 24), "cea7403d4d606b6e074ec5d3baf39d18", "d0d1c8a799996bf0265b98b5d48ab919" },
        {
            "15", K128 + K128, P64, "", IV96,
            "522dc1f099567d07f47f37a32a84427d643a8cdcbfe5c0c97598a2bd2555d1aa8cb08e48590dbb3da7b08b1056828838c5f61e6393ba7a0abcc9f662898015ad",
            "b094dac5d93471bdec1a502270e3cc6c"
        },
        {
            "16", K128 + K128, P60, A20, IV96,
            "522dc1f099567d07f47f37a32a84427d643a8cdcbfe5c0c97598a2bd2555d1aa8cb08e48590dbb3da7b08b1056828838c5f61e6393ba7a0abcc9f662",
            "76fc6ece0f4e1768cddf8853bb2d551b"
        },
        {
            "17", K128 + K128, P60, A20, IV64,
            "c3762df1ca787d32ae47c13bf19844cbaf1ae14d0b976afac52ff7d79bba9de0feb582d33934a4f0954cc2363bc73f7862ac430e64abe499f47c9b1f",
            "3a337dbf46a792c45e454913fe2ea8f2"
        },
        {
            "18", K128 + K128, P60, A20, IV480,
            "5a8def2f0c9e53f1f75d7853659e2a20eeb2b22aafde6419a058ab4f6f746bf40fc0c3b780f244452da3ebf1c5d82cdea2418997200ef82e44ae7e3f",
            "a44a8266ee1c8eb0c8b5d4cf5ae9f19a"
        },
    };

    [Theory]
    [MemberData(nameof(McGrewViegaVectors))]
    public void Encrypt_McGrewViegaVectors_MatchCiphertextAndTag(string testCase, string key, string plaintext, string aad, string iv, string ciphertext, string tag)
    {
        var actualTag = new byte[GcmCipher.TagSize];

        var actual = GcmCipher.Encrypt(Hex(key), Hex(iv), Hex(plaintext), Hex(aad), actualTag);

        Assert.True(ciphertext == Convert.ToHexStringLower(actual), $"ciphertext of test case {testCase}");
        Assert.True(tag == Convert.ToHexStringLower(actualTag), $"tag of test case {testCase}");
    }

    [Theory]
    [MemberData(nameof(McGrewViegaVectors))]
    public void Decrypt_McGrewViegaVectors_ReturnPlaintext(string testCase, string key, string plaintext, string aad, string iv, string ciphertext, string tag)
    {
        var actual = GcmCipher.Decrypt(Hex(key), Hex(iv), Hex(ciphertext), Hex(tag), Hex(aad));

        Assert.True(plaintext == Convert.ToHexStringLower(actual), $"plaintext of test case {testCase}");
    }

    [Theory]
    [InlineData(16, 0, 0)]
    [InlineData(16, 1, 0)]
    [InlineData(16, 15, 13)]
    [InlineData(24, 16, 16)]
    [InlineData(32, 17, 1)]
    [InlineData(32, 4096, 20)]
    [InlineData(32, 5000, 100)]
    public void Encrypt_96BitNonce_MatchesDotNetAesGcm(int keySize, int length, int aadLength)
    {
        var random = new Random(keySize * 1_000_003 + length * 31 + aadLength);
        var (key, nonce, plaintext, aad) = (Bytes(random, keySize), Bytes(random, 12), Bytes(random, length), Bytes(random, aadLength));
        var expected = new byte[length];
        var expectedTag = new byte[16];
        using (var reference = new AesGcm(key, 16))
        {
            reference.Encrypt(nonce, plaintext, expected, expectedTag, aad);
        }

        var tag = new byte[16];
        var actual = GcmCipher.Encrypt(key, nonce, plaintext, aad, tag);

        Assert.Equal(expected, actual);
        Assert.Equal(expectedTag, tag);
        Assert.Equal(plaintext, GcmCipher.Decrypt(key, nonce, expected, expectedTag, aad));
    }

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(8, 16, 16)]
    [InlineData(13, 33, 7)]
    [InlineData(16, 0, 16)]
    [InlineData(16, 1, 16)]
    [InlineData(16, 48, 16)]
    [InlineData(16, 4111, 16)]
    [InlineData(17, 100, 0)]
    [InlineData(60, 60, 20)]
    [InlineData(100, 300, 33)]
    public void Encrypt_AnyNonceLength_MatchesBouncyCastle(int nonceLength, int length, int aadLength)
    {
        var random = new Random(nonceLength * 7919 + length * 13 + aadLength);
        var (key, nonce, plaintext, aad) = (Bytes(random, 32), Bytes(random, nonceLength), Bytes(random, length), Bytes(random, aadLength));
        var expected = BouncyCastleEncrypt(key, nonce, plaintext, aad);

        var tag = new byte[16];
        var actual = GcmCipher.Encrypt(key, nonce, plaintext, aad, tag);

        Assert.Equal(expected, actual.Concat(tag).ToArray());
    }

    [Theory]
    [InlineData(16, 0)]
    [InlineData(16, 18)]
    [InlineData(16, 2048)]
    [InlineData(60, 77)]
    public void Decrypt_BouncyCastleOutput_ReturnsPlaintext(int nonceLength, int length)
    {
        var random = new Random(nonceLength * 104_729 + length);
        var (key, nonce, plaintext, aad) = (Bytes(random, 32), Bytes(random, nonceLength), Bytes(random, length), Bytes(random, 16));
        var sealedBytes = BouncyCastleEncrypt(key, nonce, plaintext, aad);

        var actual = GcmCipher.Decrypt(key, nonce, sealedBytes.AsSpan(0, length), sealedBytes.AsSpan(length), aad);

        Assert.Equal(plaintext, actual);
    }

    [Fact]
    public void Decrypt_LargeInputAcrossCounterBatches_MatchesBouncyCastle()
    {
        var random = new Random(42);
        var (key, nonce, plaintext, aad) = (Bytes(random, 32), Bytes(random, 16), Bytes(random, 1_048_576 + 5), Bytes(random, 16));
        var sealedBytes = BouncyCastleEncrypt(key, nonce, plaintext, aad);

        var actual = GcmCipher.Decrypt(key, nonce, sealedBytes.AsSpan(0, plaintext.Length), sealedBytes.AsSpan(plaintext.Length), aad);

        Assert.Equal(plaintext, actual);
    }

    [Theory]
    [InlineData("tag")]
    [InlineData("ciphertext")]
    [InlineData("aad")]
    [InlineData("nonce")]
    [InlineData("key")]
    public void Decrypt_TamperedInput_ThrowsWithoutPlaintext(string part)
    {
        var random = new Random(7);
        var (key, nonce, plaintext, aad) = (Bytes(random, 32), Bytes(random, 16), Bytes(random, 40), Bytes(random, 16));
        var tag = new byte[16];
        var ciphertext = GcmCipher.Encrypt(key, nonce, plaintext, aad, tag);
        var target = part switch
        {
            "tag" => tag,
            "ciphertext" => ciphertext,
            "aad" => aad,
            "nonce" => nonce,
            _ => key,
        };
        target[^1] ^= 0x01;

        byte[]? result = null;
        Assert.Throws<AuthenticationTagMismatchException>(() => result = GcmCipher.Decrypt(key, nonce, ciphertext, tag, aad));
        Assert.Null(result);
    }

    [Fact]
    public void Decrypt_TruncatedTag_IsRejected()
    {
        var key = new byte[32];
        var nonce = new byte[16];
        var tag = new byte[16];
        var ciphertext = GcmCipher.Encrypt(key, nonce, [1, 2, 3], [], tag);

        Assert.Throws<ArgumentException>(() => GcmCipher.Decrypt(key, nonce, ciphertext, tag.AsSpan(0, 12), []));
    }

    [Theory]
    [InlineData(15, 16, 16)]
    [InlineData(33, 16, 16)]
    [InlineData(32, 0, 16)]
    [InlineData(32, 16, 12)]
    [InlineData(32, 16, 17)]
    public void Encrypt_InvalidKeyNonceOrTag_ThrowsArgumentException(int keySize, int nonceSize, int tagSize)
    {
        var tag = new byte[tagSize];

        Assert.Throws<ArgumentException>(() => GcmCipher.Encrypt(new byte[keySize], new byte[nonceSize], [1], [], tag));
    }

    /// <summary>BouncyCastle GCM: ciphertext ‖ 128-bit tag.</summary>
    internal static byte[] BouncyCastleEncrypt(byte[] key, byte[] nonce, byte[] plaintext, byte[] aad)
    {
        var cipher = new GcmBlockCipher(new AesEngine());
        cipher.Init(true, new AeadParameters(new KeyParameter(key), 128, nonce, aad));
        var output = new byte[cipher.GetOutputSize(plaintext.Length)];
        var length = cipher.ProcessBytes(plaintext, 0, plaintext.Length, output, 0);
        cipher.DoFinal(output, length);
        return output;
    }

    private static byte[] Hex(string value) => Convert.FromHexString(value);

    private static byte[] Bytes(Random random, int length)
    {
        var bytes = new byte[length];
        random.NextBytes(bytes);
        return bytes;
    }
}
