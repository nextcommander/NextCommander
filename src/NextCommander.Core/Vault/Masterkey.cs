using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NextCommander.Core.Vault;

/// <summary>The password does not open the vault.</summary>
public sealed class VaultPasswordException : Exception
{
    public VaultPasswordException()
        : base("The password is wrong.")
    {
    }

    public VaultPasswordException(string message)
        : base(message)
    {
    }

    public VaultPasswordException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// A vault's two 256-bit master keys: the encryption key (AES) and the MAC key. Kept in <c>masterkey.cryptomator</c>,
/// wrapped (RFC 3394) with a key derived from the password by scrypt. <see cref="Dispose"/> zeroes them.
/// </summary>
public sealed class Masterkey : IDisposable
{
    public const string FileName = "masterkey.cryptomator";

    /// <summary>The masterkey file format Cryptomator 1.5+ writes.</summary>
    public const int FileVersion = 999;

    public const int DefaultScryptCost = 32768;

    public const int DefaultScryptBlockSize = 8;

    private const int SaltLength = 8;

    private readonly byte[] _encKey;
    private readonly byte[] _macKey;
    private bool _disposed;

    public Masterkey(byte[] encKey, byte[] macKey)
    {
        if (encKey.Length != 32 || macKey.Length != 32)
        {
            throw new ArgumentException("A master key has 32 bytes.");
        }
        _encKey = encKey;
        _macKey = macKey;
    }

    public static Masterkey Generate() => new(RandomNumberGenerator.GetBytes(32), RandomNumberGenerator.GetBytes(32));

    public ReadOnlySpan<byte> EncKey
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _encKey;
        }
    }

    public ReadOnlySpan<byte> MacKey
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _macKey;
        }
    }

    public bool IsDisposed => _disposed;

    /// <summary>The raw key Cryptomator signs vault.cryptomator with: encryption key followed by the MAC key.</summary>
    internal byte[] Raw()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return [.. _encKey, .. _macKey];
    }

    public void Dispose()
    {
        _disposed = true;
        CryptographicOperations.ZeroMemory(_encKey);
        CryptographicOperations.ZeroMemory(_macKey);
    }

    /// <summary>The password as the key derivation gets it: UTF-8 of the NFC form.</summary>
    private static byte[] PasswordBytes(string password) => Encoding.UTF8.GetBytes(password.Normalize(NormalizationForm.FormC));

    /// <summary>The contents of <c>masterkey.cryptomator</c> holding these keys under <paramref name="password"/>.</summary>
    public byte[] ToFile(string password, int scryptCost = DefaultScryptCost, int scryptBlockSize = DefaultScryptBlockSize)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var passwordBytes = PasswordBytes(password);
        var kek = Scrypt.DeriveKey(passwordBytes, salt, scryptCost, scryptBlockSize, 1, 32);
        try
        {
            using var buffer = new MemoryStream();
            using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("version", FileVersion);
                writer.WriteString("scryptSalt", Convert.ToBase64String(salt));
                writer.WriteNumber("scryptCostParam", scryptCost);
                writer.WriteNumber("scryptBlockSize", scryptBlockSize);
                writer.WriteString("primaryMasterKey", Convert.ToBase64String(AesKeyWrap.Wrap(kek, _encKey)));
                writer.WriteString("hmacMasterKey", Convert.ToBase64String(AesKeyWrap.Wrap(kek, _macKey)));
                writer.WriteString("versionMac", Convert.ToBase64String(VersionMac(_macKey, FileVersion)));
                writer.WriteEndObject();
            }
            return buffer.ToArray();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    /// <summary>
    /// Opens the keys of a <c>masterkey.cryptomator</c>. A wrong password raises <see cref="VaultPasswordException"/>,
    /// a file that is not one <see cref="InvalidDataException"/>.
    /// </summary>
    public static Masterkey FromFile(ReadOnlySpan<byte> file, string password)
    {
        byte[] salt, encWrapped, macWrapped, versionMac;
        int cost, blockSize, version;
        try
        {
            var reader = new Utf8JsonReader(file);
            using var json = JsonDocument.ParseValue(ref reader);
            var root = json.RootElement;
            version = root.GetProperty("version").GetInt32();
            salt = Convert.FromBase64String(root.GetProperty("scryptSalt").GetString()!);
            cost = root.GetProperty("scryptCostParam").GetInt32();
            blockSize = root.GetProperty("scryptBlockSize").GetInt32();
            encWrapped = Convert.FromBase64String(root.GetProperty("primaryMasterKey").GetString()!);
            macWrapped = Convert.FromBase64String(root.GetProperty("hmacMasterKey").GetString()!);
            versionMac = Convert.FromBase64String(root.GetProperty("versionMac").GetString()!);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or NullReferenceException)
        {
            throw new InvalidDataException("The file " + FileName + " is damaged.", ex);
        }
        // limits so that a damaged file cannot ask for gigabytes
        if (cost is < 2 or > 1 << 20 || blockSize is < 1 or > 64)
        {
            throw new InvalidDataException("The file " + FileName + " has unsupported scrypt parameters.");
        }

        var passwordBytes = PasswordBytes(password);
        var kek = Scrypt.DeriveKey(passwordBytes, salt, cost, blockSize, 1, 32);
        byte[]? encKey = null;
        try
        {
            encKey = AesKeyWrap.Unwrap(kek, encWrapped);
            var macKey = AesKeyWrap.Unwrap(kek, macWrapped);
            var key = new Masterkey(encKey, macKey);
            if (!CryptographicOperations.FixedTimeEquals(VersionMac(macKey, version), versionMac))
            {
                key.Dispose();
                throw new InvalidDataException("The version of " + FileName + " was changed.");
            }
            return key;
        }
        catch (CryptographicException ex)
        {
            if (encKey is not null)
            {
                CryptographicOperations.ZeroMemory(encKey);
            }
            throw new VaultPasswordException("The password is wrong.", ex);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidDataException("The file " + FileName + " is damaged.", ex);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }

    private static byte[] VersionMac(ReadOnlySpan<byte> macKey, int version)
    {
        Span<byte> data = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(data, version);
        return HMACSHA256.HashData(macKey, data);
    }
}
