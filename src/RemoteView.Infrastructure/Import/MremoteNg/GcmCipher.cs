using System.Buffers.Binary;
using System.Security.Cryptography;

namespace RemoteView.Infrastructure.Import.MremoteNg;

/// <summary>
/// AES-GCM as specified in NIST SP 800-38D, for nonces of any length. .NET's <see cref="AesGcm"/> accepts only 96-bit
/// nonces, but mRemoteNG writes 128-bit nonces, whose pre-counter block J0 is derived with GHASH (SP 800-38D §7.1,
/// step 2). The AES block function is <see cref="SymmetricAlgorithm.EncryptEcb(ReadOnlySpan{byte}, Span{byte}, PaddingMode)"/>;
/// counter blocks are encrypted in batches. Decryption checks the 128-bit tag in constant time before any plaintext is
/// produced. Verified in GcmCipherTests (McGrew–Viega vectors, .NET AesGcm, BouncyCastle). Stateless and thread-safe.
/// </summary>
internal static class GcmCipher
{
    public const int BlockSize = 16;

    /// <summary>The only tag length accepted (128 bits, as mRemoteNG writes).</summary>
    public const int TagSize = 16;

    /// <summary>Counter blocks encrypted per AES call.</summary>
    private const int BatchBlocks = 256;

    /// <summary>The GHASH reduction constant R = 11100001 ‖ 0^120 (SP 800-38D §6.3), upper 64 bits.</summary>
    private const ulong ReductionHigh = 0xE100000000000000UL;

    /// <summary>Encrypts <paramref name="plaintext"/>; writes the tag to <paramref name="tag"/> and returns the ciphertext.</summary>
    /// <exception cref="ArgumentException">The key is not 16, 24 or 32 bytes, the nonce is empty, or the tag is not 16 bytes.</exception>
    public static byte[] Encrypt(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> associatedData,
        Span<byte> tag)
    {
        Validate(key, nonce, tag.Length);
        using var aes = CreateAes(key);
        var (hHigh, hLow) = HashSubkey(aes);
        Span<byte> j0 = stackalloc byte[BlockSize];
        DeriveJ0(hHigh, hLow, nonce, j0);

        var ciphertext = new byte[plaintext.Length];
        Gctr(aes, j0, plaintext, ciphertext);
        ComputeTag(aes, hHigh, hLow, j0, associatedData, ciphertext, tag);
        return ciphertext;
    }

    /// <summary>
    /// Verifies the tag over <paramref name="associatedData"/> and <paramref name="ciphertext"/> (constant-time compare),
    /// then decrypts. No plaintext is produced when the tag does not match.
    /// </summary>
    /// <exception cref="AuthenticationTagMismatchException">The data, the associated data, the nonce, the key or the tag is wrong.</exception>
    /// <exception cref="ArgumentException">The key is not 16, 24 or 32 bytes, the nonce is empty, or the tag is not 16 bytes.</exception>
    public static byte[] Decrypt(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag,
        ReadOnlySpan<byte> associatedData)
    {
        Validate(key, nonce, tag.Length);
        using var aes = CreateAes(key);
        var (hHigh, hLow) = HashSubkey(aes);
        Span<byte> j0 = stackalloc byte[BlockSize];
        DeriveJ0(hHigh, hLow, nonce, j0);

        Span<byte> expected = stackalloc byte[TagSize];
        ComputeTag(aes, hHigh, hLow, j0, associatedData, ciphertext, expected);
        var authentic = CryptographicOperations.FixedTimeEquals(expected, tag);
        CryptographicOperations.ZeroMemory(expected);
        if (!authentic)
        {
            throw new AuthenticationTagMismatchException();
        }

        var plaintext = new byte[ciphertext.Length];
        Gctr(aes, j0, ciphertext, plaintext);
        return plaintext;
    }

    private static void Validate(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, int tagLength)
    {
        if (key.Length is not (16 or 24 or 32))
        {
            throw new ArgumentException("The AES key must be 16, 24 or 32 bytes.", nameof(key));
        }

        if (nonce.IsEmpty)
        {
            throw new ArgumentException("The nonce must not be empty.", nameof(nonce));
        }

        if (tagLength != TagSize)
        {
            throw new ArgumentException("The tag must be 16 bytes.", "tag");
        }
    }

    private static Aes CreateAes(ReadOnlySpan<byte> key)
    {
        var aes = Aes.Create();
        var copy = key.ToArray();
        try
        {
            aes.Key = copy;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(copy);
        }

        return aes;
    }

    /// <summary>H = CIPH_K(0^128).</summary>
    private static (ulong High, ulong Low) HashSubkey(Aes aes)
    {
        Span<byte> zero = stackalloc byte[BlockSize];
        Span<byte> block = stackalloc byte[BlockSize];
        zero.Clear();
        aes.EncryptEcb(zero, block, PaddingMode.None);
        var subkey = (BinaryPrimitives.ReadUInt64BigEndian(block), BinaryPrimitives.ReadUInt64BigEndian(block[8..]));
        CryptographicOperations.ZeroMemory(block);
        return subkey;
    }

    /// <summary>
    /// J0 = IV ‖ 0^31 ‖ 1 for a 96-bit IV; otherwise GHASH_H(IV ‖ 0^(s+64) ‖ [len(IV)]_64), which is GHASH over an
    /// empty AAD and the IV as data.
    /// </summary>
    private static void DeriveJ0(ulong hHigh, ulong hLow, ReadOnlySpan<byte> nonce, Span<byte> j0)
    {
        if (nonce.Length == 12)
        {
            nonce.CopyTo(j0);
            j0[12..].Clear();
            j0[15] = 1;
            return;
        }

        ulong yHigh = 0, yLow = 0;
        Absorb(ref yHigh, ref yLow, hHigh, hLow, nonce);
        yLow ^= (ulong)nonce.Length * 8;
        Multiply(ref yHigh, ref yLow, hHigh, hLow);
        BinaryPrimitives.WriteUInt64BigEndian(j0, yHigh);
        BinaryPrimitives.WriteUInt64BigEndian(j0[8..], yLow);
    }

    /// <summary>T = GCTR_K(J0, S), S = GHASH_H(A ‖ 0^v ‖ C ‖ 0^u ‖ [len(A)]_64 ‖ [len(C)]_64).</summary>
    private static void ComputeTag(
        Aes aes,
        ulong hHigh,
        ulong hLow,
        ReadOnlySpan<byte> j0,
        ReadOnlySpan<byte> associatedData,
        ReadOnlySpan<byte> ciphertext,
        Span<byte> tag)
    {
        ulong sHigh = 0, sLow = 0;
        Absorb(ref sHigh, ref sLow, hHigh, hLow, associatedData);
        Absorb(ref sHigh, ref sLow, hHigh, hLow, ciphertext);
        sHigh ^= (ulong)associatedData.Length * 8;
        sLow ^= (ulong)ciphertext.Length * 8;
        Multiply(ref sHigh, ref sLow, hHigh, hLow);

        Span<byte> mask = stackalloc byte[BlockSize];
        aes.EncryptEcb(j0, mask, PaddingMode.None);
        BinaryPrimitives.WriteUInt64BigEndian(tag, sHigh ^ BinaryPrimitives.ReadUInt64BigEndian(mask));
        BinaryPrimitives.WriteUInt64BigEndian(tag[8..], sLow ^ BinaryPrimitives.ReadUInt64BigEndian(mask[8..]));
        CryptographicOperations.ZeroMemory(mask);
    }

    /// <summary>GHASH blocks of <paramref name="data"/> into Y (the last partial block is padded with zeros).</summary>
    private static void Absorb(ref ulong yHigh, ref ulong yLow, ulong hHigh, ulong hLow, ReadOnlySpan<byte> data)
    {
        Span<byte> last = stackalloc byte[BlockSize];
        while (!data.IsEmpty)
        {
            scoped ReadOnlySpan<byte> block;
            if (data.Length >= BlockSize)
            {
                block = data[..BlockSize];
                data = data[BlockSize..];
            }
            else
            {
                last.Clear();
                data.CopyTo(last);
                block = last;
                data = [];
            }

            yHigh ^= BinaryPrimitives.ReadUInt64BigEndian(block);
            yLow ^= BinaryPrimitives.ReadUInt64BigEndian(block[8..]);
            Multiply(ref yHigh, ref yLow, hHigh, hLow);
        }
    }

    /// <summary>
    /// X = X • H in GF(2^128) with GCM's bit order (SP 800-38D §6.3, Algorithm 1). Branch-free: the time does not depend
    /// on the values.
    /// </summary>
    private static void Multiply(ref ulong xHigh, ref ulong xLow, ulong hHigh, ulong hLow)
    {
        ulong zHigh = 0, zLow = 0, vHigh = hHigh, vLow = hLow;
        for (var i = 0; i < 128; i++)
        {
            var word = i < 64 ? xHigh : xLow;
            var bit = 0UL - ((word >> (63 - (i & 63))) & 1UL);
            zHigh ^= vHigh & bit;
            zLow ^= vLow & bit;

            var carry = 0UL - (vLow & 1UL);
            vLow = (vLow >> 1) | (vHigh << 63);
            vHigh = (vHigh >> 1) ^ (ReductionHigh & carry);
        }

        xHigh = zHigh;
        xLow = zLow;
    }

    /// <summary>GCTR_K(inc32(J0), input): XOR with CIPH_K of consecutive counter blocks (the low 32 bits wrap).</summary>
    private static void Gctr(Aes aes, ReadOnlySpan<byte> j0, ReadOnlySpan<byte> input, Span<byte> output)
    {
        if (input.IsEmpty)
        {
            return;
        }

        var counter = BinaryPrimitives.ReadUInt32BigEndian(j0[12..]);
        var blocks = new byte[BatchBlocks * BlockSize];
        var stream = new byte[BatchBlocks * BlockSize];
        try
        {
            var offset = 0;
            while (offset < input.Length)
            {
                var count = Math.Min(BatchBlocks, (input.Length - offset + BlockSize - 1) / BlockSize);
                for (var b = 0; b < count; b++)
                {
                    counter = unchecked(counter + 1);
                    var block = blocks.AsSpan(b * BlockSize, BlockSize);
                    j0[..12].CopyTo(block);
                    BinaryPrimitives.WriteUInt32BigEndian(block[12..], counter);
                }

                var length = count * BlockSize;
                aes.EncryptEcb(blocks.AsSpan(0, length), stream.AsSpan(0, length), PaddingMode.None);
                var take = Math.Min(length, input.Length - offset);
                for (var i = 0; i < take; i++)
                {
                    output[offset + i] = (byte)(input[offset + i] ^ stream[i]);
                }

                offset += take;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(stream);
        }
    }
}
