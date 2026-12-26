using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace NextCommander.Core.Ssh;

/// <summary>
/// An OpenSSH public key: "type base64 [comment]" as in a .pub file, authorized_keys or known_hosts. The blob is the
/// key in SSH's wire format; its SHA-256 is the fingerprint OpenSSH shows, its numbers give the size.
/// </summary>
public sealed record SshPublicKey(string Type, string Base64, string Comment)
{
    /// <summary>The key in SSH's wire format (empty when the text is not base64).</summary>
    public byte[] Blob
    {
        get
        {
            try
            {
                return Convert.FromBase64String(Base64);
            }
            catch (FormatException)
            {
                return [];
            }
        }
    }

    /// <summary>"SHA256:..." as <c>ssh-keygen -l</c> writes it (base64 without padding).</summary>
    public string Fingerprint => FingerprintOf(Blob);

    public static string FingerprintOf(byte[] blob) => "SHA256:" + Convert.ToBase64String(SHA256.HashData(blob)).TrimEnd('=');

    /// <summary>"ED25519", "RSA", "ECDSA", "DSA", "ED25519-SK" ... as ssh-keygen names them.</summary>
    public string Kind => KindOf(Type);

    public static string KindOf(string type) => type switch
    {
        "ssh-ed25519" => "ED25519",
        "ssh-rsa" or "rsa-sha2-256" or "rsa-sha2-512" => "RSA",
        "ssh-dss" => "DSA",
        "sk-ssh-ed25519@openssh.com" => "ED25519-SK",
        "sk-ecdsa-sha2-nistp256@openssh.com" => "ECDSA-SK",
        "ssh-ed448" => "ED448",
        _ when type.StartsWith("ecdsa-sha2-", StringComparison.Ordinal) => "ECDSA",
        _ when type.Contains("-cert-v01@openssh.com", StringComparison.Ordinal) => KindOf(type.Replace("-cert-v01@openssh.com", string.Empty, StringComparison.Ordinal)) + "-CERT",
        _ => type.ToUpperInvariant(),
    };

    /// <summary>The key's size in bits (RSA / DSA by their modulus, the curves by their name); 0 when unknown.</summary>
    public int Bits
    {
        get
        {
            switch (Type)
            {
                case "ssh-ed25519" or "sk-ssh-ed25519@openssh.com":
                    return 256;
                case "ssh-ed448":
                    return 456;
                case "ecdsa-sha2-nistp256" or "sk-ecdsa-sha2-nistp256@openssh.com":
                    return 256;
                case "ecdsa-sha2-nistp384":
                    return 384;
                case "ecdsa-sha2-nistp521":
                    return 521;
                case "ssh-rsa":
                    // string type, mpint e, mpint n
                    return BitsOf(Field(Blob, 2));
                case "ssh-dss":
                    // string type, mpint p, ...
                    return BitsOf(Field(Blob, 1));
                default:
                    return 0;
            }
        }
    }

    /// <summary>The line of a .pub file / authorized_keys: "type base64 comment".</summary>
    public string Line => Comment.Length > 0 ? $"{Type} {Base64} {Comment}" : $"{Type} {Base64}";

    /// <summary>Two keys are the same key when type and data are (the comment does not count).</summary>
    public bool SameKey(SshPublicKey other) => Type == other.Type && Base64 == other.Base64;

    /// <summary>"type base64 [comment]" (leading options of authorized_keys are not read here); null when it is not one.</summary>
    public static SshPublicKey? Parse(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }
        var parts = line.Trim().Split([' ', '\t'], 3, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !LooksLikeType(parts[0]) || !IsBase64(parts[1]))
        {
            return null;
        }
        return new SshPublicKey(parts[0], parts[1], parts.Length > 2 ? parts[2].Trim() : string.Empty);
    }

    /// <summary>A key from its blob (the type is read from it).</summary>
    public static SshPublicKey? FromBlob(byte[] blob, string comment = "")
    {
        if (Field(blob, 0) is not { Length: > 0 } type)
        {
            return null;
        }
        return new SshPublicKey(System.Text.Encoding.ASCII.GetString(type), Convert.ToBase64String(blob), comment);
    }

    internal static bool LooksLikeType(string word) =>
        word.StartsWith("ssh-", StringComparison.Ordinal) || word.StartsWith("ecdsa-", StringComparison.Ordinal)
        || word.StartsWith("sk-", StringComparison.Ordinal) || word.StartsWith("rsa-sha2-", StringComparison.Ordinal);

    internal static bool IsBase64(string text)
    {
        if (text.Length < 16 || text.Length % 4 != 0)
        {
            return false;
        }
        Span<byte> buffer = new byte[text.Length];
        return Convert.TryFromBase64String(text, buffer, out _);
    }

    /// <summary>The <paramref name="index"/>-th length-prefixed field of an SSH blob; null when the blob ends first.</summary>
    internal static byte[]? Field(byte[] blob, int index)
    {
        var at = 0;
        for (var i = 0; ; i++)
        {
            if (at + 4 > blob.Length)
            {
                return null;
            }
            var length = BinaryPrimitives.ReadUInt32BigEndian(blob.AsSpan(at));
            if (length > (uint)(blob.Length - at - 4))
            {
                return null;
            }
            if (i == index)
            {
                return blob.AsSpan(at + 4, (int)length).ToArray();
            }
            at += 4 + (int)length;
        }
    }

    private static int BitsOf(byte[]? mpint) =>
        mpint is null or { Length: 0 } ? 0 : (int)new BigInteger(mpint, isUnsigned: true, isBigEndian: true).GetBitLength();
}
