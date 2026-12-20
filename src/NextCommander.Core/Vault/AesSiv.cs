using System.Security.Cryptography;

namespace NextCommander.Core.Vault;

/// <summary>
/// AES-SIV (RFC 5297): deterministic authenticated encryption, S2V with AES-CMAC and AES-CTR. The key of the RFC is
/// K1 (S2V, the MAC key) followed by K2 (CTR); Cryptomator keeps them apart (its siv-mode library's
/// <c>encrypt(ctrKey, macKey, ...)</c>, with the vault's encryption key for CTR and its MAC key for S2V). The output is
/// the 16-byte synthetic IV followed by the ciphertext.
/// </summary>
public static class AesSiv
{
    /// <summary>With the RFC's single key (MAC key half first, CTR key half second; 32, 48 or 64 bytes).</summary>
    public static byte[] EncryptWithKey(ReadOnlySpan<byte> key, ReadOnlySpan<byte> plaintext, params ReadOnlySpan<byte[]> associatedData)
    {
        var half = SplitKey(key);
        return Encrypt(key[..half], key[half..], plaintext, associatedData);
    }

    public static byte[] DecryptWithKey(ReadOnlySpan<byte> key, ReadOnlySpan<byte> ciphertext, params ReadOnlySpan<byte[]> associatedData)
    {
        var half = SplitKey(key);
        return Decrypt(key[..half], key[half..], ciphertext, associatedData);
    }

    public static byte[] Encrypt(ReadOnlySpan<byte> macKey, ReadOnlySpan<byte> ctrKey, ReadOnlySpan<byte> plaintext, params ReadOnlySpan<byte[]> associatedData)
    {
        using var mac = Aes.Create();
        mac.Key = macKey.ToArray();
        using var ctr = Aes.Create();
        ctr.Key = ctrKey.ToArray();
        var result = new byte[16 + plaintext.Length];
        S2V(mac, plaintext, associatedData, result.AsSpan(0, 16));
        Ctr(ctr, result.AsSpan(0, 16), plaintext, result.AsSpan(16));
        return result;
    }

    /// <summary>The plaintext; a <see cref="CryptographicException"/> when the ciphertext or its associated data was changed.</summary>
    public static byte[] Decrypt(ReadOnlySpan<byte> macKey, ReadOnlySpan<byte> ctrKey, ReadOnlySpan<byte> ciphertext, params ReadOnlySpan<byte[]> associatedData)
    {
        if (ciphertext.Length < 16)
        {
            throw new CryptographicException("The ciphertext is too short.");
        }
        using var mac = Aes.Create();
        mac.Key = macKey.ToArray();
        using var ctr = Aes.Create();
        ctr.Key = ctrKey.ToArray();
        var iv = ciphertext[..16];
        var plaintext = new byte[ciphertext.Length - 16];
        Ctr(ctr, iv, ciphertext[16..], plaintext);
        Span<byte> check = stackalloc byte[16];
        S2V(mac, plaintext, associatedData, check);
        if (!CryptographicOperations.FixedTimeEquals(check, iv))
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw new CryptographicException("The ciphertext could not be authenticated.");
        }
        return plaintext;
    }

    private static int SplitKey(ReadOnlySpan<byte> key) =>
        key.Length is 32 or 48 or 64 ? key.Length / 2 : throw new ArgumentException("An AES-SIV key has 32, 48 or 64 bytes.", nameof(key));

    private static void S2V(Aes mac, ReadOnlySpan<byte> plaintext, ReadOnlySpan<byte[]> associatedData, Span<byte> v)
    {
        Span<byte> d = stackalloc byte[16];
        Span<byte> zero = stackalloc byte[16];
        zero.Clear();
        AesCmac.Compute(mac, zero, d);
        Span<byte> t = stackalloc byte[16];
        foreach (var data in associatedData)
        {
            Double(d);
            AesCmac.Compute(mac, data, t);
            Xor(d, t);
        }
        if (plaintext.Length >= 16)
        {
            var last = plaintext.ToArray();
            Xor(last.AsSpan(last.Length - 16), d);
            AesCmac.Compute(mac, last, v);
            CryptographicOperations.ZeroMemory(last);
        }
        else
        {
            Double(d);
            t.Clear();
            plaintext.CopyTo(t);
            t[plaintext.Length] = 0x80;
            Xor(d, t);
            AesCmac.Compute(mac, d, v);
        }
    }

    private static void Ctr(Aes ctr, ReadOnlySpan<byte> iv, ReadOnlySpan<byte> input, Span<byte> output)
    {
        Span<byte> counter = stackalloc byte[16];
        iv.CopyTo(counter);
        // the two bits the RFC clears so that implementations can use a 64- or 32-bit counter
        counter[8] &= 0x7F;
        counter[12] &= 0x7F;
        Span<byte> stream = stackalloc byte[16];
        for (var offset = 0; offset < input.Length; offset += 16)
        {
            ctr.EncryptEcb(counter, stream, PaddingMode.None);
            var n = Math.Min(16, input.Length - offset);
            for (var i = 0; i < n; i++)
            {
                output[offset + i] = (byte)(input[offset + i] ^ stream[i]);
            }
            for (var i = 15; i >= 0 && ++counter[i] == 0; i--)
            {
            }
        }
        CryptographicOperations.ZeroMemory(stream);
    }

    /// <summary>Doubling in GF(2^128) (dbl of the RFC).</summary>
    internal static void Double(Span<byte> block)
    {
        var carry = (block[0] & 0x80) != 0;
        for (var i = 0; i < 15; i++)
        {
            block[i] = (byte)((block[i] << 1) | (block[i + 1] >> 7));
        }
        block[15] = (byte)(block[15] << 1);
        if (carry)
        {
            block[15] ^= 0x87;
        }
    }

    internal static void Xor(Span<byte> target, ReadOnlySpan<byte> other)
    {
        for (var i = 0; i < other.Length; i++)
        {
            target[i] ^= other[i];
        }
    }
}

/// <summary>AES-CMAC (RFC 4493).</summary>
internal static class AesCmac
{
    public static void Compute(Aes aes, ReadOnlySpan<byte> message, Span<byte> mac)
    {
        Span<byte> k1 = stackalloc byte[16];
        k1.Clear();
        aes.EncryptEcb(k1, k1, PaddingMode.None);
        AesSiv.Double(k1);
        Span<byte> k2 = stackalloc byte[16];
        k1.CopyTo(k2);
        AesSiv.Double(k2);

        var blocks = Math.Max(1, (message.Length + 15) / 16);
        var complete = message.Length > 0 && message.Length % 16 == 0;
        Span<byte> x = stackalloc byte[16];
        x.Clear();
        for (var i = 0; i < blocks - 1; i++)
        {
            AesSiv.Xor(x, message.Slice(i * 16, 16));
            aes.EncryptEcb(x, x, PaddingMode.None);
        }
        Span<byte> last = stackalloc byte[16];
        last.Clear();
        var rest = message[((blocks - 1) * 16)..];
        rest.CopyTo(last);
        if (complete)
        {
            AesSiv.Xor(last, k1);
        }
        else
        {
            last[rest.Length] = 0x80;
            AesSiv.Xor(last, k2);
        }
        AesSiv.Xor(x, last);
        aes.EncryptEcb(x, mac, PaddingMode.None);
        CryptographicOperations.ZeroMemory(k1);
        CryptographicOperations.ZeroMemory(k2);
    }
}
