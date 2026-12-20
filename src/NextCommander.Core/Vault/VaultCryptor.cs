using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace NextCommander.Core.Vault;

/// <summary>
/// The encryption of a Cryptomator vault of format 8 with SIV_GCM: names (AES-SIV, the parent folder's id as
/// associated data), folder ids (AES-SIV, SHA-1, Base32) and file contents (a 68-byte header holding a content key
/// under AES-GCM, then chunks of 32 KiB, each AES-GCM with its number and the header nonce as associated data).
/// </summary>
public sealed class VaultCryptor : IDisposable
{
    public const int HeaderSize = NonceSize + HeaderPayloadSize + TagSize;

    public const int ChunkSize = 32 * 1024;

    public const int NonceSize = 12;

    public const int TagSize = 16;

    public const int ChunkOverhead = NonceSize + TagSize;

    public const int CiphertextChunkSize = ChunkSize + ChunkOverhead;

    private const int HeaderPayloadSize = 8 + 32;

    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    private readonly Masterkey _key;

    public VaultCryptor(Masterkey key)
    {
        _key = key;
    }

    public bool IsDisposed => _key.IsDisposed;

    public void Dispose() => _key.Dispose();

    // ---------------------------------------------------------------- names and folders

    /// <summary>The encrypted name of <paramref name="name"/> in the folder <paramref name="parentDirId"/>, with ".c9r".</summary>
    public string EncryptName(string name, string parentDirId)
    {
        var bytes = Encoding.UTF8.GetBytes(name.Normalize(NormalizationForm.FormC));
        var encrypted = AesSiv.Encrypt(_key.MacKey, _key.EncKey, bytes, Encoding.UTF8.GetBytes(parentDirId));
        return ToBase64Url(encrypted) + ".c9r";
    }

    /// <summary>The name an encrypted one (without ".c9r") stands for; a <see cref="CryptographicException"/> when it is not one of this folder.</summary>
    public string DecryptName(string encrypted, string parentDirId)
    {
        byte[] data;
        try
        {
            data = FromBase64Url(encrypted);
        }
        catch (FormatException ex)
        {
            throw new CryptographicException("The name is not an encrypted one.", ex);
        }
        return Encoding.UTF8.GetString(AesSiv.Decrypt(_key.MacKey, _key.EncKey, data, Encoding.UTF8.GetBytes(parentDirId)));
    }

    /// <summary>The storage folder of a folder id, relative to the vault: "d", the first 2 characters, the other 30.</summary>
    public (string Group, string Folder) DirectoryPath(string dirId)
    {
        var encrypted = AesSiv.Encrypt(_key.MacKey, _key.EncKey, Encoding.UTF8.GetBytes(dirId));
#pragma warning disable CA5350 // the vault format names folders by SHA-1 (not a security use here)
        var hash = Base32(SHA1.HashData(encrypted));
#pragma warning restore CA5350
        return (hash[..2], hash[2..]);
    }

    /// <summary>The name of the ".c9s" folder standing for a long encrypted name (with ".c9r").</summary>
    public static string ShortenedName(string encryptedName)
    {
#pragma warning disable CA5350 // the vault format names long names by SHA-1
        return ToBase64Url(SHA1.HashData(Encoding.UTF8.GetBytes(encryptedName))) + ".c9s";
#pragma warning restore CA5350
    }

    // ---------------------------------------------------------------- contents

    /// <summary>A new file header: its 68 bytes, its nonce and the content key.</summary>
    public (byte[] Header, byte[] Nonce, byte[] ContentKey) NewHeader()
    {
        var contentKey = RandomNumberGenerator.GetBytes(32);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        Span<byte> payload = stackalloc byte[HeaderPayloadSize];
        payload[..8].Fill(0xFF);
        contentKey.CopyTo(payload[8..]);
        var header = new byte[HeaderSize];
        nonce.CopyTo(header, 0);
        using (var gcm = new AesGcm(_key.EncKey, TagSize))
        {
            gcm.Encrypt(nonce, payload, header.AsSpan(NonceSize, HeaderPayloadSize), header.AsSpan(NonceSize + HeaderPayloadSize, TagSize));
        }
        CryptographicOperations.ZeroMemory(payload);
        return (header, nonce, contentKey);
    }

    /// <summary>The header's nonce and content key; an <see cref="InvalidDataException"/> when it cannot be authenticated.</summary>
    public (byte[] Nonce, byte[] ContentKey) DecryptHeader(ReadOnlySpan<byte> header)
    {
        if (header.Length < HeaderSize)
        {
            throw new InvalidDataException("The encrypted file is too short.");
        }
        Span<byte> payload = stackalloc byte[HeaderPayloadSize];
        try
        {
            using var gcm = new AesGcm(_key.EncKey, TagSize);
            gcm.Decrypt(header[..NonceSize], header.Slice(NonceSize, HeaderPayloadSize), header.Slice(NonceSize + HeaderPayloadSize, TagSize), payload);
        }
        catch (CryptographicException ex)
        {
            throw new InvalidDataException("The header of the encrypted file is damaged.", ex);
        }
        var key = payload[8..].ToArray();
        CryptographicOperations.ZeroMemory(payload);
        return (header[..NonceSize].ToArray(), key);
    }

    /// <summary>Encrypts one chunk into <paramref name="output"/> (its length + <see cref="ChunkOverhead"/> bytes).</summary>
    public static void EncryptChunk(AesGcm contentCipher, ReadOnlySpan<byte> headerNonce, long chunkNumber, ReadOnlySpan<byte> plaintext, Span<byte> output)
    {
        var nonce = output[..NonceSize];
        RandomNumberGenerator.Fill(nonce);
        Span<byte> aad = stackalloc byte[8 + NonceSize];
        BinaryPrimitives.WriteInt64BigEndian(aad, chunkNumber);
        headerNonce.CopyTo(aad[8..]);
        contentCipher.Encrypt(nonce, plaintext, output.Slice(NonceSize, plaintext.Length), output.Slice(NonceSize + plaintext.Length, TagSize), aad);
    }

    /// <summary>Decrypts one stored chunk into <paramref name="output"/>; returns its length.</summary>
    public static int DecryptChunk(AesGcm contentCipher, ReadOnlySpan<byte> headerNonce, long chunkNumber, ReadOnlySpan<byte> chunk, Span<byte> output)
    {
        if (chunk.Length < ChunkOverhead || chunk.Length > CiphertextChunkSize)
        {
            throw new InvalidDataException($"Chunk {chunkNumber} of the encrypted file has a wrong length.");
        }
        var length = chunk.Length - ChunkOverhead;
        Span<byte> aad = stackalloc byte[8 + NonceSize];
        BinaryPrimitives.WriteInt64BigEndian(aad, chunkNumber);
        headerNonce.CopyTo(aad[8..]);
        try
        {
            contentCipher.Decrypt(chunk[..NonceSize], chunk.Slice(NonceSize, length), chunk.Slice(NonceSize + length, TagSize), output[..length], aad);
        }
        catch (CryptographicException ex)
        {
            throw new InvalidDataException($"Chunk {chunkNumber} of the encrypted file is damaged.", ex);
        }
        return length;
    }

    /// <summary>The cleartext size of a stored file of <paramref name="ciphertextSize"/> bytes (0 for one too short to be one).</summary>
    public static long CleartextSize(long ciphertextSize)
    {
        var body = ciphertextSize - HeaderSize;
        if (body <= 0)
        {
            return 0;
        }
        var full = body / CiphertextChunkSize;
        var rest = body % CiphertextChunkSize;
        return full * ChunkSize + (rest > ChunkOverhead ? rest - ChunkOverhead : 0);
    }

    public static long CiphertextSize(long cleartextSize)
    {
        var full = cleartextSize / ChunkSize;
        var rest = cleartextSize % ChunkSize;
        return HeaderSize + full * CiphertextChunkSize + (rest > 0 ? rest + ChunkOverhead : 0);
    }

    // ---------------------------------------------------------------- encodings

    /// <summary>Base64 with the URL alphabet and its padding, as Cryptomator writes names.</summary>
    internal static string ToBase64Url(ReadOnlySpan<byte> data) => Convert.ToBase64String(data).Replace('+', '-').Replace('/', '_');

    internal static byte[] FromBase64Url(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        return Convert.FromBase64String(s);
    }

    /// <summary>Base32 (RFC 4648) without padding.</summary>
    internal static string Base32(ReadOnlySpan<byte> data)
    {
        var result = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                result.Append(Base32Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0)
        {
            result.Append(Base32Alphabet[(buffer << (5 - bits)) & 31]);
        }
        return result.ToString();
    }
}
