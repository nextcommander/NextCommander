using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using NextCommander.App.Services;
using NextCommander.Core.Vfs;
using NextCommander.Platform.Encryption;
using NextCommander.Tests.Shared;

namespace NextCommander.App.Tests;

/// <summary>Files > Encryption (user's request, 19 December 2026) with a fake age / gpg.</summary>
public sealed class EncryptionUiTests : IDisposable
{
    private readonly UiFixture _fx = new();
    private readonly ICryptoPrograms _before = FileEncryption.Programs;
    private readonly FakeCryptoPrograms _fake = new();

    public EncryptionUiTests() => FileEncryption.Programs = _fake;

    public void Dispose()
    {
        FileEncryption.Programs = _before;
        _fx.Dispose();
    }

    /// <summary>A Recycle Bin in a folder of the test, so nothing goes to the user's real one.</summary>
    private sealed class FolderTrash(string folder) : NextCommander.Core.Vfs.ITrashService
    {
        public List<string> Moved { get; } = [];

        public bool IsAvailable => true;

        public Task MoveToTrashAsync(string nativePath, CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(folder);
            File.Move(nativePath, Path.Combine(folder, Guid.NewGuid().ToString("N") + "-" + Path.GetFileName(nativePath)));
            Moved.Add(nativePath);
            return Task.CompletedTask;
        }
    }

    [AvaloniaFact]
    public async Task Files_are_encrypted_for_my_key_kept_in_the_store_and_decrypted_again()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.SecretsOverride = [];
        var trash = new FolderTrash(Path.Combine(_fx.Root, "trash"));
        vm.TrashOverride = trash;
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        var original = File.ReadAllText(_fx.L("a.txt"));
        Assert.True(ViewModels.MainWindowViewModel.EncryptAvailable(vm.Left));
        Assert.False(ViewModels.MainWindowViewModel.DecryptAvailable(vm.Left));

        _fx.Dialogs.QuickListHandler = rows => new QuickListResult(rows.Single(r => r.Value is EncryptionMethod.AgeMyKey), -1);
        _fx.Dialogs.ConfirmAnswer = true; // the original to the Recycle Bin
        await vm.ExecuteAsync("nc_Encrypt");
        Assert.True(File.Exists(_fx.L("a.txt.age")));
        Assert.False(File.Exists(_fx.L("a.txt")));
        Assert.Equal([_fx.L("a.txt")], trash.Moved);
        Assert.Contains(FakeCryptoPrograms.SecretKey, vm.SecretsOverride[FileEncryption.IdentitySecretId], StringComparison.Ordinal); // made once, kept

        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt.age");
        Assert.True(ViewModels.MainWindowViewModel.DecryptAvailable(vm.Left));
        await vm.ExecuteAsync("nc_Decrypt");
        Assert.Equal(original, File.ReadAllText(_fx.L("a.txt")));
        Assert.Single(_fake.Calls, c => c.Program.EndsWith("age-keygen", StringComparison.Ordinal) && c.Arguments.Count == 0);

        await vm.ExecuteAsync("nc_CopyMyPublicKey");
        Assert.Equal(FakeCryptoPrograms.PublicKey, await vm.Clipboard!.TryGetTextAsync());
    }

    [AvaloniaFact]
    public async Task Other_peoples_keys_are_remembered_and_passwords_must_match()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.SecretsOverride = [];
        vm.TrashOverride = new FolderTrash(Path.Combine(_fx.Root, "trash"));
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "b.log");
        const string friend = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIfriend friend@host";

        _fx.Dialogs.QuickListHandler = rows => new QuickListResult(rows.Single(r => r.Value is EncryptionMethod.AgeRecipients), -1);
        _fx.Dialogs.NextPrompt = friend;
        _fx.Dialogs.ConfirmAnswer = false; // the original stays
        await vm.ExecuteAsync("nc_Encrypt");
        Assert.StartsWith($"AGE:{FakeCryptoPrograms.PublicKey} {friend}\n", File.ReadAllText(_fx.L("b.log.age")), StringComparison.Ordinal); // mine too
        Assert.True(File.Exists(_fx.L("b.log")));
        Assert.Equal([friend], vm.Settings.EncryptionRecipients);

        _fx.Dialogs.QuickListHandler = rows => new QuickListResult(rows.Single(r => r.Value is EncryptionMethod.GpgPassword), -1);
        _fx.Dialogs.Passwords.Enqueue("one");
        _fx.Dialogs.Passwords.Enqueue("two");
        await vm.ExecuteAsync("nc_Encrypt");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("not the same", StringComparison.Ordinal));
        Assert.False(File.Exists(_fx.L("b.log.gpg")));

        _fake.HasAge = false;
        _fake.HasGpg = false;
        _fx.Dialogs.ConfirmAnswer = false;
        await vm.ExecuteAsync("nc_Encrypt");
        Assert.Contains(_fx.Dialogs.ConfirmMessages, m => m.Contains("needs age or GnuPG", StringComparison.Ordinal));
        Assert.False(ViewModels.MainWindowViewModel.EncryptAvailable(vm.Left));
    }
}
