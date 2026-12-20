using System.Buffers.Binary;
using System.Text;

namespace NextCommander.Core.Ssh;

/// <summary>Whether a private key needs a passphrase.</summary>
public enum KeyProtection
{
    /// <summary>No private key (a lone .pub) or a format not read.</summary>
    Unknown,
    None,
    Passphrase,
}

/// <summary>
/// A key of the SSH folder: the private key file and / or its .pub (a lone public key has no private file). The public
/// key comes from the .pub, else from the private key when its format carries it unencrypted (OpenSSH's own).
/// </summary>
public sealed record SshKeyPair
{
    /// <summary>The file name without ".pub" ("id_ed25519").</summary>
    public required string Name { get; init; }

    public string? PrivatePath { get; init; }

    public string? PublicPath { get; init; }

    public SshPublicKey? PublicKey { get; init; }

    public KeyProtection Protection { get; init; }

    /// <summary>"OpenSSH", "PEM", "PKCS#8", "PuTTY": the private key's format.</summary>
    public string Format { get; init; } = string.Empty;

    /// <summary>The private key's (else the public key's) last change and creation, local time.</summary>
    public DateTime Modified { get; init; }

    public DateTime Created { get; init; }

    public bool HasPrivateKey => PrivatePath is not null;

    /// <summary>The comment of the .pub, else the one in an unencrypted OpenSSH private key.</summary>
    public string Comment => PublicKey?.Comment ?? string.Empty;

    /// <summary>The line to give a server: the .pub's (or the one read from the private key).</summary>
    public string? PublicLine => PublicKey?.Line;
}

/// <summary>
/// The keys of an SSH folder (~/.ssh): every private key file (OpenSSH, PEM, PKCS#8, PuTTY) with its .pub, and .pub
/// files without a private key. known_hosts, config, authorized_keys and other files are left out.
/// </summary>
public static class SshKeyFolder
{
    /// <summary>~/.ssh of this user.</summary>
    public static string Default => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ssh");

    /// <summary>The largest file read as a key (keys are a few KB).</summary>
    public const int MaxKeyFileSize = 64 * 1024;

    public static IReadOnlyList<SshKeyPair> Scan(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return [];
        }
        var files = new DirectoryInfo(folder).EnumerateFiles().Where(f => f.Length <= MaxKeyFileSize).ToList();
        var pubs = files.Where(f => f.Name.EndsWith(".pub", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(f => f.Name[..^4], StringComparer.Ordinal);
        var result = new List<SshKeyPair>();
        var paired = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            if (file.Name.EndsWith(".pub", StringComparison.OrdinalIgnoreCase) || ReadPrivate(file.FullName) is not { } key)
            {
                continue;
            }
            var name = file.Name.EndsWith(".ppk", StringComparison.OrdinalIgnoreCase) ? file.Name[..^4] : file.Name;
            pubs.TryGetValue(file.Name, out var pub);
            if (pub is null && !ReferenceEquals(name, file.Name))
            {
                pubs.TryGetValue(name, out pub);
            }
            if (pub is not null)
            {
                paired.Add(pub.Name);
            }
            var fromPub = pub is null ? null : ReadPublic(pub.FullName);
            result.Add(new SshKeyPair
            {
                Name = file.Name,
                PrivatePath = file.FullName,
                PublicPath = pub?.FullName,
                PublicKey = fromPub ?? key.Public,
                Protection = key.Protection,
                Format = key.Format,
                Modified = file.LastWriteTime,
                Created = file.CreationTime,
            });
        }
        foreach (var pub in pubs.Values.Where(p => !paired.Contains(p.Name)))
        {
            if (ReadPublic(pub.FullName) is { } key)
            {
                result.Add(new SshKeyPair
                {
                    Name = pub.Name[..^4],
                    PublicPath = pub.FullName,
                    PublicKey = key,
                    Modified = pub.LastWriteTime,
                    Created = pub.CreationTime,
                });
            }
        }
        return [.. result.OrderBy(k => k.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The first key line of a .pub file; null when it holds none.</summary>
    public static SshPublicKey? ReadPublic(string path)
    {
        try
        {
            return File.ReadLines(path).Select(SshPublicKey.Parse).FirstOrDefault(k => k is not null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>What a private key file says about itself without its passphrase.</summary>
    public sealed record PrivateKeyInfo(string Format, KeyProtection Protection, SshPublicKey? Public);

    /// <summary>A private key file's format, protection and (OpenSSH: always, PuTTY: always) public key; null when it is not one.</summary>
    public static PrivateKeyInfo? ReadPrivate(string path)
    {
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return ParsePrivate(text);
    }

    public static PrivateKeyInfo? ParsePrivate(string text)
    {
        if (text.StartsWith("PuTTY-User-Key-File-", StringComparison.Ordinal))
        {
            return ParsePutty(text);
        }
        var begin = text.IndexOf("-----BEGIN ", StringComparison.Ordinal);
        if (begin < 0)
        {
            return null;
        }
        var headerEnd = text.IndexOf("-----", begin + 11, StringComparison.Ordinal);
        if (headerEnd < 0)
        {
            return null;
        }
        var label = text[(begin + 11)..headerEnd];
        if (!label.EndsWith("PRIVATE KEY", StringComparison.Ordinal))
        {
            return null;
        }
        switch (label)
        {
            case "OPENSSH PRIVATE KEY":
                return ParseOpenSsh(Body(text, headerEnd + 5));
            case "ENCRYPTED PRIVATE KEY":
                return new PrivateKeyInfo("PKCS#8", KeyProtection.Passphrase, null);
            case "PRIVATE KEY":
                return new PrivateKeyInfo("PKCS#8", KeyProtection.None, null);
            default:
                // RSA / DSA / EC PRIVATE KEY: "Proc-Type: 4,ENCRYPTED" when it has a passphrase
                var encrypted = text.Contains("Proc-Type: 4,ENCRYPTED", StringComparison.Ordinal);
                return new PrivateKeyInfo("PEM", encrypted ? KeyProtection.Passphrase : KeyProtection.None, null);
        }
    }

    /// <summary>The base64 between the header line and "-----END".</summary>
    private static string Body(string text, int from)
    {
        var end = text.IndexOf("-----END", from, StringComparison.Ordinal);
        var body = end < 0 ? text[from..] : text[from..end];
        var builder = new StringBuilder(body.Length);
        foreach (var c in body)
        {
            if (!char.IsWhiteSpace(c))
            {
                builder.Append(c);
            }
        }
        return builder.ToString();
    }

    private static readonly byte[] s_openSshMagic = "openssh-key-v1\0"u8.ToArray();

    /// <summary>
    /// openssh-key-v1: magic, string cipher, string kdf, string kdf options, uint32 count, string public key, string
    /// private part (encrypted unless the cipher is "none"; its comment then follows the keys).
    /// </summary>
    private static PrivateKeyInfo? ParseOpenSsh(string base64)
    {
        byte[] data;
        try
        {
            data = Convert.FromBase64String(base64);
        }
        catch (FormatException)
        {
            return null;
        }
        if (!data.AsSpan().StartsWith(s_openSshMagic))
        {
            return null;
        }
        var rest = data[s_openSshMagic.Length..];
        var cipher = SshPublicKey.Field(rest, 0);
        if (cipher is null)
        {
            return null;
        }
        var cipherName = Encoding.ASCII.GetString(cipher);
        var protection = cipherName == "none" ? KeyProtection.None : KeyProtection.Passphrase;
        // the count is a bare uint32 after three strings: read past it by hand
        var at = 0;
        for (var i = 0; i < 3; i++)
        {
            if (at + 4 > rest.Length)
            {
                return new PrivateKeyInfo("OpenSSH", protection, null);
            }
            var length = BinaryPrimitives.ReadUInt32BigEndian(rest.AsSpan(at));
            if (length > (uint)(rest.Length - at - 4))
            {
                return new PrivateKeyInfo("OpenSSH", protection, null);
            }
            at += 4 + (int)length;
        }
        if (at + 4 > rest.Length)
        {
            return new PrivateKeyInfo("OpenSSH", protection, null);
        }
        var keys = rest[(at + 4)..];
        var blob = SshPublicKey.Field(keys, 0);
        var comment = string.Empty;
        if (protection == KeyProtection.None && SshPublicKey.Field(keys, 1) is { } secret)
        {
            comment = CommentOf(secret, blob) ?? string.Empty;
        }
        return new PrivateKeyInfo("OpenSSH", protection, blob is null ? null : SshPublicKey.FromBlob(blob, comment));
    }

    /// <summary>
    /// The comment of an unencrypted private part: uint32 check, uint32 check, then the key (type and its fields), then
    /// string comment. The key's field count follows from its type.
    /// </summary>
    private static string? CommentOf(byte[] secret, byte[]? publicBlob)
    {
        if (secret.Length < 8 || publicBlob is null || SshPublicKey.Field(publicBlob, 0) is not { } typeBytes)
        {
            return null;
        }
        var type = Encoding.ASCII.GetString(typeBytes);
        // the fields of the private key after its type string
        var fields = type switch
        {
            "ssh-ed25519" => 2,
            "ssh-rsa" => 6,
            "ssh-dss" => 5,
            "sk-ssh-ed25519@openssh.com" => 5,
            "sk-ecdsa-sha2-nistp256@openssh.com" => 6,
            _ when type.StartsWith("ecdsa-sha2-", StringComparison.Ordinal) => 3,
            _ => -1,
        };
        if (fields < 0)
        {
            return null;
        }
        var body = secret[8..];
        if (type.StartsWith("sk-", StringComparison.Ordinal))
        {
            // sk keys: a flags byte sits between application and key handle; not worth reading for a comment
            return null;
        }
        var comment = SshPublicKey.Field(body, fields + 1);
        return comment is null ? null : Encoding.UTF8.GetString(comment);
    }

    /// <summary>PuTTY's .ppk: "Encryption: none", "Comment: ...", the public blob in "Public-Lines".</summary>
    private static PrivateKeyInfo? ParsePutty(string text)
    {
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        string? Value(string name) => lines.FirstOrDefault(l => l.StartsWith(name + ": ", StringComparison.Ordinal))?[(name.Length + 2)..].Trim();
        var protection = Value("Encryption") == "none" ? KeyProtection.None : KeyProtection.Passphrase;
        SshPublicKey? key = null;
        var start = lines.FindIndex(l => l.StartsWith("Public-Lines: ", StringComparison.Ordinal));
        if (start >= 0 && int.TryParse(lines[start][14..].Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var count)
            && start + count < lines.Count)
        {
            try
            {
                key = SshPublicKey.FromBlob(Convert.FromBase64String(string.Concat(lines.Skip(start + 1).Take(count))), Value("Comment") ?? string.Empty);
            }
            catch (FormatException)
            {
                key = null;
            }
        }
        return new PrivateKeyInfo("PuTTY", protection, key);
    }

    /// <summary>The file names a new key may have: a plain name, not taken (neither it nor its .pub).</summary>
    public static string? NameProblem(string folder, string name)
    {
        name = name.Trim();
        if (name.Length == 0)
        {
            return "Enter a file name for the key.";
        }
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Contains('/', StringComparison.Ordinal) || name.Contains('\\', StringComparison.Ordinal)
            || name is "." or ".." || name.EndsWith(".pub", StringComparison.OrdinalIgnoreCase))
        {
            return "The name cannot be used for a file.";
        }
        if (name is "known_hosts" or "config" or "authorized_keys" or "known_hosts.old")
        {
            return "This name belongs to another SSH file.";
        }
        if (File.Exists(Path.Combine(folder, name)) || File.Exists(Path.Combine(folder, name + ".pub")))
        {
            return "A key with this name exists already.";
        }
        return null;
    }

    /// <summary>"id_ed25519", else "id_ed25519_2", ...: the first name not taken.</summary>
    public static string FreeName(string folder, string baseName)
    {
        if (NameProblem(folder, baseName) is null)
        {
            return baseName;
        }
        for (var i = 2; ; i++)
        {
            var name = $"{baseName}_{i}";
            if (NameProblem(folder, name) is null)
            {
                return name;
            }
        }
    }
}
