using System.Buffers.Binary;
using System.Security.Cryptography;

namespace NextCommander.Core.Vault;

/// <summary>AES key wrap (RFC 3394) with its integrity check: how Cryptomator stores the master keys under the password's key.</summary>
public static class AesKeyWrap
{
    private const ulong DefaultIv = 0xA6A6A6A6A6A6A6A6UL;

    public static byte[] Wrap(ReadOnlySpan<byte> kek, ReadOnlySpan<byte> keyData)
    {
        if (keyData.Length < 16 || keyData.Length % 8 != 0)
        {
            throw new ArgumentException("The key data must be a multiple of 8 bytes, at least 16.", nameof(keyData));
        }
        using var aes = Aes.Create();
        aes.Key = kek.ToArray();
        var n = keyData.Length / 8;
        var result = new byte[keyData.Length + 8];
        keyData.CopyTo(result.AsSpan(8));
        var a = DefaultIv;
        Span<byte> block = stackalloc byte[16];
        Span<byte> output = stackalloc byte[16];
        for (var j = 0; j < 6; j++)
        {
            for (var i = 1; i <= n; i++)
            {
                BinaryPrimitives.WriteUInt64BigEndian(block, a);
                result.AsSpan(i * 8, 8).CopyTo(block[8..]);
                aes.EncryptEcb(block, output, PaddingMode.None);
                a = BinaryPrimitives.ReadUInt64BigEndian(output) ^ (ulong)(n * j + i);
                output[8..].CopyTo(result.AsSpan(i * 8, 8));
            }
        }
        BinaryPrimitives.WriteUInt64BigEndian(result, a);
        CryptographicOperations.ZeroMemory(block);
        CryptographicOperations.ZeroMemory(output);
        return result;
    }

    /// <summary>The unwrapped key; a <see cref="CryptographicException"/> when the check fails (another key encrypted it).</summary>
    public static byte[] Unwrap(ReadOnlySpan<byte> kek, ReadOnlySpan<byte> wrapped)
    {
        if (wrapped.Length < 24 || wrapped.Length % 8 != 0)
        {
            throw new CryptographicException("The wrapped key has a wrong length.");
        }
        using var aes = Aes.Create();
        aes.Key = kek.ToArray();
        var n = wrapped.Length / 8 - 1;
        var r = new byte[n * 8];
        wrapped[8..].CopyTo(r);
        var a = BinaryPrimitives.ReadUInt64BigEndian(wrapped);
        Span<byte> block = stackalloc byte[16];
        Span<byte> output = stackalloc byte[16];
        for (var j = 5; j >= 0; j--)
        {
            for (var i = n; i >= 1; i--)
            {
                BinaryPrimitives.WriteUInt64BigEndian(block, a ^ (ulong)(n * j + i));
                r.AsSpan((i - 1) * 8, 8).CopyTo(block[8..]);
                aes.DecryptEcb(block, output, PaddingMode.None);
                a = BinaryPrimitives.ReadUInt64BigEndian(output);
                output[8..].CopyTo(r.AsSpan((i - 1) * 8, 8));
            }
        }
        CryptographicOperations.ZeroMemory(block);
        CryptographicOperations.ZeroMemory(output);
        if (a != DefaultIv)
        {
            CryptographicOperations.ZeroMemory(r);
            throw new CryptographicException("The wrapped key does not belong to this key.");
        }
        return r;
    }
}
