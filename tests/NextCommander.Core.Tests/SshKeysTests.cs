using System.Buffers.Binary;
using System.Text;
using NextCommander.Core.Ssh;

namespace NextCommander.Core.Tests;

public sealed class SshKeysTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nc-sshkeys-" + Guid.NewGuid().ToString("N"));

    public SshKeysTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // left for the temp cleaner
        }
    }

    // ---- SSH wire format helpers

    private static void Put(MemoryStream stream, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        stream.Write(length);
        stream.Write(data);
    }

    private static void Put(MemoryStream stream, string text) => Put(stream, Encoding.UTF8.GetBytes(text));

    internal static byte[] Ed25519Blob(byte seed)
    {
        var blob = new MemoryStream();
        Put(blob, "ssh-ed25519");
        Put(blob, Enumerable.Repeat(seed, 32).ToArray());
        return blob.ToArray();
    }

    private static byte[] RsaBlob(int bits)
    {
        var blob = new MemoryStream();
        Put(blob, "ssh-rsa");
        Put(blob, [1, 0, 1]);
        var modulus = new byte[bits / 8 + 1];
        modulus[1] = 0xC5; // top bit set: a leading zero byte keeps the mpint positive
        modulus[^1] = 1;
        Put(blob, modulus);
        return blob.ToArray();
    }

    /// <summary>An openssh-key-v1 file with an ed25519 key (cipher "none" or an encrypted one).</summary>
    internal static string OpenSshPrivate(byte[] publicBlob, string comment, bool encrypted)
    {
        var data = new MemoryStream();
        data.Write("openssh-key-v1\0"u8);
        Put(data, encrypted ? "aes256-ctr" : "none");
        Put(data, encrypted ? "bcrypt" : "none");
        Put(data, encrypted ? new byte[] { 0, 0, 0, 16, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 0, 0, 0, 16 } : []);
        data.Write(new byte[] { 0, 0, 0, 1 });
        Put(data, publicBlob);
        var secret = new MemoryStream();
        secret.Write(new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 });
        Put(secret, "ssh-ed25519");
        Put(secret, publicBlob[(4 + 11 + 4)..]);
        Put(secret, new byte[64]);
        Put(secret, comment);
        for (byte pad = 1; secret.Length % 8 != 0; pad++)
        {
            secret.WriteByte(pad);
        }
        Put(data, encrypted ? new byte[secret.Length] : secret.ToArray());
        var base64 = Convert.ToBase64String(data.ToArray());
        var lines = Enumerable.Range(0, (base64.Length + 69) / 70).Select(i => base64.Substring(i * 70, Math.Min(70, base64.Length - i * 70)));
        return "-----BEGIN OPENSSH PRIVATE KEY-----\n" + string.Join('\n', lines) + "\n-----END OPENSSH PRIVATE KEY-----\n";
    }

    [Fact]
    public void Public_keys_are_parsed_with_their_size_and_fingerprint()
    {
        var blob = Ed25519Blob(7);
        var key = SshPublicKey.Parse($"ssh-ed25519 {Convert.ToBase64String(blob)} alex@laptop  work")!;
        Assert.Equal("ED25519", key.Kind);
        Assert.Equal(256, key.Bits);
        Assert.Equal("alex@laptop  work", key.Comment);
        Assert.StartsWith("SHA256:", key.Fingerprint, StringComparison.Ordinal);
        Assert.DoesNotContain("=", key.Fingerprint, StringComparison.Ordinal);
        Assert.Equal(SshPublicKey.FingerprintOf(blob), key.Fingerprint);

        var rsa = SshPublicKey.Parse("ssh-rsa " + Convert.ToBase64String(RsaBlob(4096)))!;
        Assert.Equal("RSA", rsa.Kind);
        Assert.Equal(4096, rsa.Bits);
        Assert.Equal(string.Empty, rsa.Comment);

        Assert.Null(SshPublicKey.Parse("# a comment"));
        Assert.Null(SshPublicKey.Parse("ssh-ed25519 not-base64!"));
        Assert.Null(SshPublicKey.Parse(string.Empty));
        Assert.Equal("ECDSA", SshPublicKey.KindOf("ecdsa-sha2-nistp384"));
    }

    [Fact]
    public void The_folder_lists_pairs_lone_public_keys_and_protection()
    {
        var a = Ed25519Blob(1);
        var b = Ed25519Blob(2);
        var c = Ed25519Blob(3);
        File.WriteAllText(Path.Combine(_dir, "id_ed25519"), OpenSshPrivate(a, "inside@key", encrypted: false));
        File.WriteAllText(Path.Combine(_dir, "id_ed25519.pub"), $"ssh-ed25519 {Convert.ToBase64String(a)} from@pub\n");
        File.WriteAllText(Path.Combine(_dir, "work"), OpenSshPrivate(b, "secret", encrypted: true)); // no .pub
        File.WriteAllText(Path.Combine(_dir, "old_rsa"), "-----BEGIN RSA PRIVATE KEY-----\nProc-Type: 4,ENCRYPTED\nDEK-Info: AES-128-CBC,00\n\nAAAA\n-----END RSA PRIVATE KEY-----\n");
        File.WriteAllText(Path.Combine(_dir, "lone.pub"), $"ssh-ed25519 {Convert.ToBase64String(c)} lone@host\n");
        File.WriteAllText(Path.Combine(_dir, "known_hosts"), $"example.com ssh-ed25519 {Convert.ToBase64String(c)}\n");
        File.WriteAllText(Path.Combine(_dir, "config"), "Host *\n  User me\n");

        var keys = SshKeyFolder.Scan(_dir);
        Assert.Equal(["id_ed25519", "lone", "old_rsa", "work"], keys.Select(k => k.Name));

        var main = keys[0];
        Assert.Equal(KeyProtection.None, main.Protection);
        Assert.Equal("OpenSSH", main.Format);
        Assert.Equal("from@pub", main.Comment); // the .pub's comment wins
        Assert.NotNull(main.PublicPath);
        Assert.Equal(SshPublicKey.FingerprintOf(a), main.PublicKey!.Fingerprint);

        var lone = keys[1];
        Assert.False(lone.HasPrivateKey);
        Assert.Equal(KeyProtection.Unknown, lone.Protection);

        var pem = keys[2];
        Assert.Equal(KeyProtection.Passphrase, pem.Protection);
        Assert.Equal("PEM", pem.Format);
        Assert.Null(pem.PublicKey);

        var work = keys[3];
        Assert.Equal(KeyProtection.Passphrase, work.Protection);
        Assert.Equal(SshPublicKey.FingerprintOf(b), work.PublicKey!.Fingerprint); // read from the private key's open part
        Assert.Equal(string.Empty, work.Comment); // encrypted with the secret part

        // a private key without .pub and without encryption gives its comment
        File.Delete(Path.Combine(_dir, "id_ed25519.pub"));
        Assert.Equal("inside@key", SshKeyFolder.Scan(_dir)[0].Comment);
    }

    [Fact]
    public void New_names_are_checked_and_a_free_one_is_found()
    {
        File.WriteAllText(Path.Combine(_dir, "id_ed25519"), "x");
        File.WriteAllText(Path.Combine(_dir, "id_ed25519_2.pub"), "x");
        Assert.Equal("id_ed25519_3", SshKeyFolder.FreeName(_dir, "id_ed25519"));
        Assert.NotNull(SshKeyFolder.NameProblem(_dir, "id_ed25519"));
        Assert.NotNull(SshKeyFolder.NameProblem(_dir, "a/b"));
        Assert.NotNull(SshKeyFolder.NameProblem(_dir, "known_hosts"));
        Assert.NotNull(SshKeyFolder.NameProblem(_dir, "x.pub"));
        Assert.NotNull(SshKeyFolder.NameProblem(_dir, " "));
        Assert.Null(SshKeyFolder.NameProblem(_dir, "deploy_key"));
    }

    [Fact]
    public void Known_hosts_lines_with_markers_ports_patterns_and_hashes()
    {
        var key = Convert.ToBase64String(Ed25519Blob(4));
        var salt = Enumerable.Range(1, 20).Select(i => (byte)i).ToArray();
        var path = Path.Combine(_dir, "known_hosts");
        File.WriteAllText(path, string.Join('\n',
            "# comment",
            string.Empty,
            $"github.com,140.82.121.4 ssh-ed25519 {key}",
            $"[git.example.com]:2222 ssh-rsa {Convert.ToBase64String(RsaBlob(2048))} note here",
            $"@cert-authority *.corp.example,!bad.corp.example ssh-ed25519 {key}",
            $"{KnownHosts.Hash("secret.example", salt)} ssh-ed25519 {key}",
            $"{KnownHosts.Hash("[secret.example]:2200", salt)} ssh-ed25519 {key}",
            "broken line",
            string.Empty));

        var entries = KnownHosts.ReadFile(path);
        Assert.Equal([3, 4, 5, 6, 7], entries.Select(e => e.LineNumber));
        Assert.True(entries[0].Matches("github.com"));
        Assert.True(entries[0].Matches("140.82.121.4"));
        Assert.False(entries[0].Matches("github.com", 2222));
        Assert.True(entries[1].Matches("git.example.com", 2222));
        Assert.False(entries[1].Matches("git.example.com"));
        Assert.Equal("note here", entries[1].Comment);
        Assert.Equal("RSA", entries[1].Kind);
        Assert.Equal("@cert-authority", entries[2].Marker);
        Assert.True(entries[2].Matches("WWW.corp.example"));
        Assert.False(entries[2].Matches("bad.corp.example")); // negated
        Assert.True(entries[3].IsHashed);
        Assert.True(entries[3].Matches("secret.example"));
        Assert.False(entries[3].Matches("other.example"));
        Assert.True(entries[4].Matches("secret.example", 2200));
        Assert.False(entries[0].IsHashed);
        Assert.False(entries[3].Contains("secret")); // a hashed host is not found by its text
        Assert.True(entries[3].Contains("ED25519"));

        Assert.Equal(("h", 22), KnownHosts.ParseHost("h"));
        Assert.Equal(("h", 2222), KnownHosts.ParseHost("h:2222"));
        Assert.Equal(("h", 2222), KnownHosts.ParseHost("[h]:2222"));
        Assert.Equal(("::1", 22), KnownHosts.ParseHost("::1"));
    }

    [Fact]
    public void Removing_lines_keeps_the_others_and_an_old_copy()
    {
        var key = Convert.ToBase64String(Ed25519Blob(5));
        var path = Path.Combine(_dir, "known_hosts");
        var text = $"a.example ssh-ed25519 {key}\r\n# keep me\r\nb.example ssh-ed25519 {key}\r\nc.example ssh-ed25519 {key}\r\n";
        File.WriteAllText(path, text);
        Assert.Equal(1, KnownHosts.RemoveLines(path, [3]));
        Assert.Equal($"a.example ssh-ed25519 {key}\r\n# keep me\r\nc.example ssh-ed25519 {key}\r\n", File.ReadAllText(path));
        Assert.Equal(text, File.ReadAllText(path + ".old"));
        Assert.Equal(0, KnownHosts.RemoveLines(path, [99]));
    }

    [Fact]
    public void The_programs_own_hosts_are_entries_too()
    {
        var store = new Dictionary<string, string> { ["sftp:files.example:22"] = "SHA256:abc", ["ftps:ftp.example:990"] = "SHA256:def" };
        var entries = KnownHosts.FromProgram(store);
        Assert.Equal(["ftp.example:990", "files.example:22"], entries.Select(e => e.Hosts));
        Assert.True(entries[1].Matches("files.example"));
        Assert.False(entries[1].Matches("files.example", 2222));
        Assert.True(entries[0].Matches("ftp.example", 990));
        Assert.Equal("sftp:files.example:22", entries[1].ProgramKey);
    }

    [Fact]
    public void Authorized_keys_finds_a_key_behind_options_and_appends_on_a_new_line()
    {
        var key = SshPublicKey.Parse($"ssh-ed25519 {Convert.ToBase64String(Ed25519Blob(6))} me@here")!;
        var other = SshPublicKey.Parse($"ssh-ed25519 {Convert.ToBase64String(Ed25519Blob(8))} you@there")!;
        var file = $"from=\"10.0.0.0/8\",no-pty {key.Type} {key.Base64} old comment\n";
        Assert.True(AuthorizedKeys.Contains(file, key));
        Assert.False(AuthorizedKeys.Contains(file, other));
        Assert.Equal("a" + "\n" + other.Line + "\n", AuthorizedKeys.Append("a", other.Line));
        Assert.Equal(other.Line + "\n", AuthorizedKeys.Append(string.Empty, other.Line));
        var command = AuthorizedKeys.ShellCommand(key);
        Assert.Contains("chmod 700", command, StringComparison.Ordinal);
        Assert.Contains("chmod 600", command, StringComparison.Ordinal);
        Assert.Contains("'" + key.Line + "'", command, StringComparison.Ordinal);
    }

    [Fact]
    public void Keygen_arguments_carry_kind_comment_and_passphrase()
    {
        Assert.Equal(["-q", "-t", "ed25519", "-f", "/k", "-C", "c", "-N", ""], SshKeyGen.NewKeyArguments(NewKeyKind.Ed25519, "/k", "c", string.Empty));
        Assert.Equal(["-q", "-t", "rsa", "-b", "4096", "-f", "/k", "-C", "c", "-N", "pw"], SshKeyGen.NewKeyArguments(NewKeyKind.Rsa4096, "/k", "c", "pw"));
        Assert.Equal(["-q", "-p", "-f", "/k", "-P", "old", "-N", "new"], SshKeyGen.ChangePassphraseArguments("/k", "old", "new"));
    }

    [Fact]
    public async Task A_failing_keygen_says_its_words()
    {
        var keygen = new SshKeyGen("ssh-keygen", (_, _, _) => Task.FromResult((1, "Failed to load key: incorrect passphrase supplied\n")));
        var error = await Assert.ThrowsAsync<IOException>(() => keygen.ChangePassphraseAsync("/k", "a", "b", CancellationToken.None));
        Assert.Equal("Failed to load key: incorrect passphrase supplied", error.Message);
    }

    /// <summary>The installed ssh-keygen (skipped without one): its keys read as it describes them.</summary>
    [Fact]
    public async Task Real_ssh_keygen_keys_are_read_as_it_describes_them()
    {
        if (SshKeyGen.Find() is not { } program)
        {
            return;
        }
        var keygen = new SshKeyGen(program);
        var plain = Path.Combine(_dir, "plain");
        var locked = Path.Combine(_dir, "locked");
        await keygen.CreateAsync(NewKeyKind.Ed25519, plain, "plain@test", string.Empty, CancellationToken.None);
        await keygen.CreateAsync(NewKeyKind.Ecdsa, locked, "locked@test", "pass phrase", CancellationToken.None);
        File.Delete(locked + ".pub");

        var keys = SshKeyFolder.Scan(_dir).ToDictionary(k => k.Name);
        Assert.Equal(KeyProtection.None, keys["plain"].Protection);
        Assert.Equal("plain@test", keys["plain"].Comment);
        Assert.Equal(KeyProtection.Passphrase, keys["locked"].Protection);
        Assert.Equal(521, keys["locked"].PublicKey!.Bits);

        var described = await RunAsync(program, "-l", "-f", plain + ".pub");
        Assert.Contains(keys["plain"].PublicKey!.Fingerprint, described, StringComparison.Ordinal);
        Assert.StartsWith("256 ", described, StringComparison.Ordinal);

        await keygen.ChangePassphraseAsync(locked, "pass phrase", string.Empty, CancellationToken.None);
        Assert.Equal(KeyProtection.None, SshKeyFolder.ReadPrivate(locked)!.Protection);
        Assert.Equal("locked@test", SshKeyFolder.ReadPrivate(locked)!.Public!.Comment);
        await keygen.ChangePassphraseAsync(plain, string.Empty, "first", CancellationToken.None);
        Assert.Equal(KeyProtection.Passphrase, SshKeyFolder.ReadPrivate(plain)!.Protection);
        await Assert.ThrowsAsync<IOException>(() => keygen.ChangePassphraseAsync(plain, "wrong", "x", CancellationToken.None));
    }

    private static async Task<string> RunAsync(string program, params string[] arguments)
    {
        var start = new System.Diagnostics.ProcessStartInfo(program) { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = System.Diagnostics.Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return output;
    }
}
