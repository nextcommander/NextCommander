using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NextCommander.Core.Vault;

/// <summary>
/// <c>vault.cryptomator</c>: a JWT signed with the master keys (HS256 over "header.payload", key = encryption key
/// followed by the MAC key). The header names the key (<c>masterkeyfile:masterkey.cryptomator</c>), the payload the
/// vault format, the cipher combination and the length from which names are shortened.
/// </summary>
public sealed class VaultConfig
{
    public const string FileName = "vault.cryptomator";

    public const int SupportedFormat = 8;

    public const string SupportedCipherCombo = "SIV_GCM";

    public const int DefaultShorteningThreshold = 220;

    private const string MasterkeyFilePrefix = "masterkeyfile:";

    private VaultConfig(string token, string keyId, string algorithm, int format, string cipherCombo, int shorteningThreshold, string? id)
    {
        Token = token;
        KeyId = keyId;
        Algorithm = algorithm;
        Format = format;
        CipherCombo = cipherCombo;
        ShorteningThreshold = shorteningThreshold;
        Id = id;
    }

    public string Token { get; }

    public string KeyId { get; }

    public string Algorithm { get; }

    public int Format { get; }

    public string CipherCombo { get; }

    public int ShorteningThreshold { get; }

    public string? Id { get; }

    /// <summary>The name of the masterkey file the key id points to (beside vault.cryptomator).</summary>
    public string MasterkeyFileName
    {
        get
        {
            if (!KeyId.StartsWith(MasterkeyFilePrefix, StringComparison.Ordinal))
            {
                throw new NotSupportedException("This vault is unlocked by a key this program does not support (" + KeyId + ").");
            }
            var name = KeyId[MasterkeyFilePrefix.Length..];
            return name.Length == 0 || name.Contains('/', StringComparison.Ordinal) || name.Contains('\\', StringComparison.Ordinal) || name is "." or ".."
                ? throw new InvalidDataException("The file " + FileName + " names a wrong masterkey file.")
                : name;
        }
    }

    /// <summary>A new configuration of format 8 with SIV_GCM, signed with <paramref name="key"/>.</summary>
    public static string Create(Masterkey key, int shorteningThreshold = DefaultShorteningThreshold)
    {
        var header = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string>
        {
            ["kid"] = MasterkeyFilePrefix + Masterkey.FileName,
            ["typ"] = "JWT",
            ["alg"] = "HS256",
        });
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteNumber("format", SupportedFormat);
            writer.WriteNumber("shorteningThreshold", shorteningThreshold);
            writer.WriteString("jti", Guid.NewGuid().ToString());
            writer.WriteString("cipherCombo", SupportedCipherCombo);
            writer.WriteEndObject();
        }
        var signed = Base64Url(header) + "." + Base64Url(buffer.ToArray());
        var raw = key.Raw();
        try
        {
            return signed + "." + Base64Url(HMACSHA256.HashData(raw, Encoding.ASCII.GetBytes(signed)));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    /// <summary>Reads the token without checking its signature (that needs the keys: <see cref="Verify"/>).</summary>
    public static VaultConfig Parse(string token)
    {
        token = token.Trim();
        var parts = token.Split('.');
        if (parts.Length != 3)
        {
            throw new InvalidDataException("The file " + FileName + " is damaged.");
        }
        try
        {
            using var header = JsonDocument.Parse(FromBase64Url(parts[0]));
            using var payload = JsonDocument.Parse(FromBase64Url(parts[1]));
            var keyId = header.RootElement.TryGetProperty("kid", out var kid) ? kid.GetString() ?? string.Empty : string.Empty;
            var algorithm = header.RootElement.GetProperty("alg").GetString() ?? string.Empty;
            var format = payload.RootElement.GetProperty("format").GetInt32();
            var combo = payload.RootElement.TryGetProperty("cipherCombo", out var c) ? c.GetString() ?? string.Empty : string.Empty;
            var threshold = payload.RootElement.TryGetProperty("shorteningThreshold", out var t) ? t.GetInt32() : DefaultShorteningThreshold;
            var id = payload.RootElement.TryGetProperty("jti", out var j) ? j.GetString() : null;
            return new VaultConfig(token, keyId, algorithm, format, combo, threshold, id);
        }
        catch (Exception ex) when (ex is JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            throw new InvalidDataException("The file " + FileName + " is damaged.", ex);
        }
    }

    /// <summary>Refuses formats this program cannot read (before asking for the password).</summary>
    public void CheckSupported()
    {
        if (Format != SupportedFormat)
        {
            throw new NotSupportedException($"This vault has the format {Format}; only Cryptomator's format {SupportedFormat} (Cryptomator 1.6 and later) can be opened. Cryptomator itself can upgrade older vaults.");
        }
        if (!string.Equals(CipherCombo, SupportedCipherCombo, StringComparison.Ordinal))
        {
            throw new NotSupportedException($"This vault uses the cipher combination {CipherCombo}; only {SupportedCipherCombo} is supported.");
        }
        if (ShorteningThreshold < 36)
        {
            throw new InvalidDataException("The file " + FileName + " has a wrong shortening threshold.");
        }
    }

    /// <summary>Checks the signature with the unlocked keys; a changed configuration raises <see cref="InvalidDataException"/>.</summary>
    public void Verify(Masterkey key)
    {
        var parts = Token.Split('.');
        var data = Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]);
        var raw = key.Raw();
        try
        {
            byte[] expected = Algorithm switch
            {
                "HS256" => HMACSHA256.HashData(raw, data),
                "HS384" => HMACSHA384.HashData(raw, data),
                "HS512" => HMACSHA512.HashData(raw, data),
                _ => throw new NotSupportedException("The file " + FileName + " is signed with " + Algorithm + ", which is not supported."),
            };
            byte[] signature;
            try
            {
                signature = FromBase64Url(parts[2]);
            }
            catch (FormatException ex)
            {
                throw new InvalidDataException("The file " + FileName + " is damaged.", ex);
            }
            if (!CryptographicOperations.FixedTimeEquals(expected, signature))
            {
                throw new InvalidDataException("The signature of " + FileName + " does not match its keys: the file was changed.");
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(raw);
        }
    }

    internal static string Base64Url(ReadOnlySpan<byte> data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    internal static byte[] FromBase64Url(string text)
    {
        var s = text.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        return Convert.FromBase64String(s);
    }
}
