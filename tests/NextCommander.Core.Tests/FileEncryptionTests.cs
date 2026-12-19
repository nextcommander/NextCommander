using NextCommander.Core.Operations;
using NextCommander.Platform.Encryption;
using NextCommander.Tests.Shared;

namespace NextCommander.Core.Tests;

/// <summary>File encryption through age and GnuPG (user's request, 19 December 2026), with a fake of the programs.</summary>
[Collection("Encryption")] // FileEncryption.Programs is global
public sealed class FileEncryptionTests : IDisposable
{
    private readonly TempDir _dir = new();
    private readonly ICryptoPrograms _before = FileEncryption.Programs;
    private readonly FakeCryptoPrograms _fake = new();

    public FileEncryptionTests() => FileEncryption.Programs = _fake;

    public void Dispose()
    {
        FileEncryption.Programs = _before;
        _dir.Dispose();
    }

    [Fact]
    public async Task Age_files_round_trip_with_the_key_and_secrets_never_go_as_arguments()
    {
        Assert.Equal([EncryptionMethod.AgeMyKey, EncryptionMethod.AgeRecipients, EncryptionMethod.GpgPassword], FileEncryption.Available());
        var identity = await FileEncryption.NewIdentityAsync(CancellationToken.None);
        Assert.Contains(FakeCryptoPrograms.SecretKey, identity, StringComparison.Ordinal);
        Assert.Equal(FakeCryptoPrograms.PublicKey, await FileEncryption.RecipientOfAsync(identity, CancellationToken.None));
        Assert.Equal(FakeCryptoPrograms.PublicKey, await FileEncryption.RecipientOfAsync(FakeCryptoPrograms.SecretKey, CancellationToken.None)); // no comment: age-keygen -y

        var plain = _dir.Write("report.txt", "secret contents");
        var encrypt = CryptoJob.Encrypt([plain], EncryptionMethod.AgeMyKey, [FakeCryptoPrograms.PublicKey], null);
        await encrypt.RunAsync();
        Assert.Equal(JobState.Completed, encrypt.State);
        Assert.Equal([plain + ".age"], encrypt.Created);

        File.Delete(plain);
        var decrypt = CryptoJob.Decrypt([plain + ".age"], identity, (_, _) => Task.FromResult<string?>(null));
        await decrypt.RunAsync();
        Assert.Equal(JobState.Completed, decrypt.State);
        Assert.Equal("secret contents", File.ReadAllText(plain));

        var wrong = CryptoJob.Decrypt([plain + ".age"], "AGE-SECRET-KEY-1OTHER", (_, _) => Task.FromResult<string?>(null));
        await wrong.RunAsync();
        Assert.Contains(wrong.Errors, e => e.Message == "The file was not encrypted for this computer's key.");
        Assert.False(File.Exists(plain + " (2)")); // nothing half written left

        Assert.DoesNotContain(_fake.Calls, c => c.Arguments.Any(a => a.Contains("SECRET", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Gpg_files_take_a_password_asked_once_for_files_sharing_it()
    {
        var a = _dir.Write("a.txt", "A");
        var b = _dir.Write("b.txt", "B");
        await CryptoJob.Encrypt([a, b], EncryptionMethod.GpgPassword, [], "pa55").RunAsync();
        Assert.True(File.Exists(a + ".gpg") && File.Exists(b + ".gpg"));
        Assert.DoesNotContain(_fake.Calls, c => c.Arguments.Contains("pa55"));

        File.Delete(a);
        File.Delete(b);
        var asked = 0;
        var decrypt = CryptoJob.Decrypt([a + ".gpg", b + ".gpg"], null, (_, _) =>
        {
            asked++;
            return Task.FromResult<string?>("pa55");
        });
        await decrypt.RunAsync();
        Assert.Equal(1, asked);
        Assert.Equal("A", File.ReadAllText(a));
        Assert.Equal("B", File.ReadAllText(b)); // the same password tried first

        var bad = CryptoJob.Decrypt([a + ".gpg"], null, (_, _) => Task.FromResult<string?>("nope"));
        await bad.RunAsync();
        Assert.Contains(bad.Errors, e => e.Message == "The password is not right.");

        var skipped = CryptoJob.Decrypt([a + ".gpg"], null, (_, _) => Task.FromResult<string?>(null));
        await skipped.RunAsync();
        Assert.Contains(a + ".gpg", skipped.Skipped);
    }

    [Fact]
    public void Names_and_keys_are_checked()
    {
        Assert.Equal("/x/a.pdf", FileEncryption.DecryptedName("/x/a.pdf.age"));
        Assert.Equal("/x/a.pdf", FileEncryption.DecryptedName("/x/a.pdf.GPG"));
        Assert.Equal("/x/a.bin.decrypted", FileEncryption.DecryptedName("/x/a.bin"));
        Assert.True(FileEncryption.IsEncrypted("x.asc"));
        Assert.Null(FileEncryption.RecipientProblem(FakeCryptoPrograms.PublicKey));
        Assert.Null(FileEncryption.RecipientProblem("ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAI user@host"));
        Assert.NotNull(FileEncryption.RecipientProblem("hello"));

        _fake.HasAge = false;
        Assert.Equal([EncryptionMethod.GpgPassword], FileEncryption.Available());
    }
}
