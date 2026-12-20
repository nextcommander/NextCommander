using Avalonia.Headless.XUnit;
using NextCommander.App.Views.Connections;
using NextCommander.Core.Config;
using NextCommander.Core.Ssh;

namespace NextCommander.App.Tests;

/// <summary>The SSH key manager over a temp folder and a fake ssh-keygen (never ~/.ssh, never the real trash).</summary>
public sealed class SshKeysUiTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nc-sshkeys-ui-" + Guid.NewGuid().ToString("N"));
    private readonly List<IReadOnlyList<string>> _runs = [];
    private readonly List<string> _trashed = [];
    private readonly List<string> _copied = [];
    private int _saves;

    public SshKeysUiTests() => Directory.CreateDirectory(Path.Combine(_dir, "ssh"));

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

    private string Folder => Path.Combine(_dir, "ssh");

    private static string PublicLine(byte seed, string comment)
    {
        var blob = new List<byte> { 0, 0, 0, 11 };
        blob.AddRange("ssh-ed25519"u8.ToArray());
        blob.AddRange(new byte[] { 0, 0, 0, 32 });
        blob.AddRange(Enumerable.Repeat(seed, 32));
        return $"ssh-ed25519 {Convert.ToBase64String([.. blob])} {comment}";
    }

    /// <summary>ssh-keygen as a fake: -t writes a PEM private key and a .pub, -p with the old passphrase "wrong" fails.</summary>
    private Task<(int, string)> FakeKeygen(string program, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        _runs.Add(arguments);
        var path = arguments[arguments.ToList().IndexOf("-f") + 1];
        if (arguments.Contains("-t"))
        {
            var passphrase = arguments[arguments.ToList().IndexOf("-N") + 1];
            File.WriteAllText(path, "-----BEGIN RSA PRIVATE KEY-----\n" + (passphrase.Length > 0 ? "Proc-Type: 4,ENCRYPTED\n" : string.Empty) + "AAAA\n-----END RSA PRIVATE KEY-----\n");
            File.WriteAllText(path + ".pub", PublicLine(9, arguments[arguments.ToList().IndexOf("-C") + 1]) + "\n");
            return Task.FromResult((0, string.Empty));
        }
        return Task.FromResult(arguments[arguments.ToList().IndexOf("-P") + 1] == "wrong" ? (1, "Failed to load key: incorrect passphrase supplied") : (0, string.Empty));
    }

    private SshKeysWindow Window(AppSettings settings, Func<RemoteConnection, string, CancellationToken, Task<AuthorizedKeyResult>>? install = null) => new(new SshKeysRequest
    {
        Folder = Folder,
        Settings = settings,
        Save = () => _saves++,
        KeyGen = new SshKeyGen("ssh-keygen", FakeKeygen),
        CopyText = text =>
        {
            _copied.Add(text);
            return Task.CompletedTask;
        },
        MoveToTrash = path =>
        {
            _trashed.Add(path);
            File.Delete(path);
            return Task.CompletedTask;
        },
        Install = install,
    });

    [AvaloniaFact]
    public async Task A_new_key_is_made_checked_copied_and_deleted_to_the_trash()
    {
        File.WriteAllText(Path.Combine(Folder, "lone.pub"), PublicLine(1, "lone@host") + "\n");
        var window = Window(new AppSettings());
        Assert.Equal(["lone"], window.Keys.Select(k => k.Name));

        window.StartNewKey();
        Assert.True(window.FormOpen);
        Assert.False(await window.CreateKeyAsync(NewKeyKind.Ed25519, "id_test", "me@pc", "secret1", "secret2"));
        Assert.NotEmpty(window.FormProblem);
        Assert.False(await window.CreateKeyAsync(NewKeyKind.Ed25519, "lone", "me@pc", string.Empty, string.Empty)); // taken
        Assert.True(await window.CreateKeyAsync(NewKeyKind.Rsa4096, "id_test", "me@pc", "secret1", "secret1"));
        Assert.False(window.FormOpen);
        Assert.Contains(_runs, r => r.Contains("rsa") && r.Contains("4096") && r.Contains("secret1"));

        var made = window.Keys.Single(k => k.Name == "id_test");
        Assert.Equal(KeyProtection.Passphrase, made.Protection);
        Assert.Equal("me@pc", made.Comment);
        await window.CopyPublicKeyAsync(made);
        Assert.Equal(PublicLine(9, "me@pc"), _copied.Single());
        Assert.NotEmpty(window.Message);

        window.StartChangePassphrase(made);
        Assert.False(await window.ChangePassphraseAsync(made, "wrong", "newpass", "newpass"));
        Assert.NotEmpty(window.FormProblem);
        Assert.True(await window.ChangePassphraseAsync(made, "secret1", string.Empty, string.Empty));

        window.AskDelete(made);
        Assert.True(window.FormOpen);
        Assert.True(await window.DeleteAsync(made));
        Assert.Equal(2, _trashed.Count); // the private key and its .pub
        Assert.Equal(["lone"], window.Keys.Select(k => k.Name));
    }

    [AvaloniaFact]
    public async Task A_key_is_installed_through_a_saved_connection_which_then_uses_it()
    {
        File.WriteAllText(Path.Combine(Folder, "id_rsa"), "-----BEGIN RSA PRIVATE KEY-----\nAAAA\n-----END RSA PRIVATE KEY-----\n");
        File.WriteAllText(Path.Combine(Folder, "id_rsa.pub"), PublicLine(3, "me@pc") + "\n");
        var server = new RemoteConnection { Name = "web", Protocol = RemoteProtocol.Sftp, Host = "web.example", User = "deploy" };
        var settings = new AppSettings { Connections = [server, new RemoteConnection { Name = "ftp", Protocol = RemoteProtocol.Ftp, Host = "f" }] };
        string? sent = null;
        var window = Window(settings, (c, line, _) =>
        {
            sent = line;
            return Task.FromResult(AuthorizedKeyResult.Added);
        });
        Assert.Equal(["web"], window.InstallTargets.Select(c => c.Name)); // SFTP / SCP only

        var key = window.Keys.Single();
        Assert.Equal(AuthorizedKeyResult.Added, await window.InstallAsync(key, server));
        Assert.Equal(PublicLine(3, "me@pc"), sent);
        Assert.True(window.FormOpen); // offers to log in with the key
        window.UseKeyFor(server, key);
        Assert.Equal(key.PrivatePath, server.KeyFile);
        Assert.False(server.UseSshAgent);
        Assert.Equal(1, _saves);

        var failing = Window(settings, (_, _, _) => throw new IOException("Permission denied"));
        Assert.Null(await failing.InstallAsync(failing.Keys.Single(), server));
        Assert.Contains("Permission denied", failing.FormProblem, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Known_hosts_are_searched_checked_and_deleted()
    {
        var key = PublicLine(5, string.Empty).Split(' ')[1];
        var salt = Enumerable.Range(1, 20).Select(i => (byte)i).ToArray();
        File.WriteAllText(Path.Combine(Folder, "known_hosts"),
            $"github.com ssh-ed25519 {key}\n{KnownHosts.Hash("hidden.example", salt)} ssh-ed25519 {key}\n");
        var settings = new AppSettings();
        settings.KnownHosts["sftp:files.example:22"] = "SHA256:abc";
        var window = Window(settings);
        Assert.Equal(3, window.Hosts.Count);

        window.SetSearch("github");
        Assert.Single(window.ShownHosts);
        window.SetSearch(string.Empty);
        window.SetCheckHost("hidden.example");
        Assert.True(Assert.Single(window.ShownHosts).IsHashed);
        Assert.NotEmpty(window.CheckResult);
        window.SetCheckHost(string.Empty);

        window.DeleteHost(window.Hosts.Single(h => h.Hosts == "github.com"));
        Assert.DoesNotContain("github.com", File.ReadAllText(Path.Combine(Folder, "known_hosts")), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(Folder, "known_hosts.old")));
        window.DeleteHost(window.Hosts.Single(h => h.Source == KnownHostSource.Program));
        Assert.Empty(settings.KnownHosts);
        Assert.Equal(1, _saves);
        Assert.Single(window.Hosts);
    }
}
