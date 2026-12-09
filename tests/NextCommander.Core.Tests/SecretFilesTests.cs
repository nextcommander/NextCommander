using System.Text.Json;
using NextCommander.Core.Config;
using NextCommander.Platform;

namespace NextCommander.Core.Tests;

/// <summary>The files that hold passwords, or the key to them, are for their owner only (Linux and macOS: from the first byte).</summary>
public sealed class SecretFilesTests : IDisposable
{
    private const UnixFileMode OwnerFile = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "nc-secretfiles-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private string Folder(string name)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void A_private_file_is_made_for_its_owner_and_replaces_an_old_one()
    {
        var file = Path.Combine(Folder("f"), "x.bin");
        File.WriteAllText(file, "old, and longer than the new one");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }

        PrivateFiles.WriteAllText(file, "new");

        Assert.Equal("new", File.ReadAllText(file));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(OwnerFile, File.GetUnixFileMode(file));
        }
    }

    [Fact]
    public void Restrict_takes_the_other_users_rights_away_from_an_older_file()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var file = Path.Combine(Folder("r"), "secrets.json");
        File.WriteAllText(file, "{}");
        File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        PrivateFiles.Restrict(file);

        Assert.Equal(OwnerFile, File.GetUnixFileMode(file));
    }

    [Fact]
    public async Task The_secret_store_keeps_its_files_for_the_owner_and_still_round_trips()
    {
        var folder = Path.Combine(_root, "store");
        var store = new SecretStore(folder);
        Assert.True(await store.SetAsync("sftp://me@host", "p@ss"));

        Assert.Equal("p@ss", await new SecretStore(folder).GetAsync("sftp://me@host"));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(OwnerFile, File.GetUnixFileMode(Path.Combine(folder, "secrets.json")));
            Assert.Equal(OwnerFile, File.GetUnixFileMode(Path.Combine(folder, "secrets.key")));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(folder));
        }
    }

    [Fact]
    public async Task Files_an_older_version_wrote_with_the_default_rights_are_narrowed_when_the_store_opens()
    {
        var folder = Folder("older");
        var first = new SecretStore(folder);
        await first.SetAsync("id", "secret");
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        foreach (var name in new[] { "secrets.json", "secrets.key" })
        {
            File.SetUnixFileMode(Path.Combine(folder, name), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
        }

        var reopened = new SecretStore(folder);

        Assert.Equal("secret", await reopened.GetAsync("id"));
        Assert.Equal(OwnerFile, File.GetUnixFileMode(Path.Combine(folder, "secrets.json")));
        Assert.Equal(OwnerFile, File.GetUnixFileMode(Path.Combine(folder, "secrets.key")));
    }

    [Fact]
    public async Task An_export_with_passwords_is_for_the_owner_and_imports_back_with_the_same_passwords()
    {
        var source = Folder("source");
        File.WriteAllText(Path.Combine(source, "settings.json"), JsonSerializer.Serialize(new AppSettings(), SettingsStore.JsonOptions));
        var store = new SecretStore(source);
        await store.SetAsync("sftp://me@host", "p@ss");
        var zip = Path.Combine(_root, "out", "backup.zip");

        SettingsTransfer.Export(source, zip, includePasswords: true, includeMachineKey: true);

        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(OwnerFile, File.GetUnixFileMode(zip));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(zip)!));
        }
        var target = Folder("target");
        SettingsTransfer.Import(zip, target);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(OwnerFile, File.GetUnixFileMode(Path.Combine(target, "secrets.json")));
            Assert.Equal(OwnerFile, File.GetUnixFileMode(Path.Combine(target, "secrets.key")));
        }
        Assert.Equal("p@ss", await new SecretStore(target).GetAsync("sftp://me@host"));
    }

    [Fact]
    public void The_backup_an_import_makes_of_the_current_secrets_is_for_the_owner()
    {
        var source = Folder("src");
        var current = Folder("current");
        File.WriteAllText(Path.Combine(source, "settings.json"), JsonSerializer.Serialize(new AppSettings(), SettingsStore.JsonOptions));
        File.WriteAllText(Path.Combine(current, "settings.json"), JsonSerializer.Serialize(new AppSettings(), SettingsStore.JsonOptions));
        File.WriteAllText(Path.Combine(current, "secrets.json"), "{\"Secrets\":{}}");
        File.WriteAllBytes(Path.Combine(current, "secrets.key"), new byte[32]);
        var zip = Path.Combine(_root, "in.zip");
        SettingsTransfer.Export(source, zip, includePasswords: false);

        var backup = SettingsTransfer.Import(zip, current);

        Assert.True(File.Exists(backup));
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(OwnerFile, File.GetUnixFileMode(backup));
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(backup)!));
        }
    }
}
