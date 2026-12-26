using System.Text;
using Avalonia.Headless.XUnit;
using NextCommander.Core.Vault;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>Encrypted vaults (Cryptomator format) from Files > Encryption (user's request, 20 December 2026).</summary>
public sealed class VaultUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task A_new_vault_opens_locks_and_opens_again_with_its_password()
    {
        var (_, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()));
        _fx.Dialogs.NextPrompt = "Safe";
        _fx.Dialogs.Passwords.Enqueue("secret 1");
        _fx.Dialogs.Passwords.Enqueue("secret 1");

        await vm.ExecuteAsync("nc_NewVault");

        var root = vm.Left.CurrentPath!;
        Assert.Equal(CryptomatorFileSystemProvider.VaultScheme, root.Scheme);
        Assert.True(File.Exists(Path.Combine(_fx.L("Safe"), VaultConfig.FileName)));
        var note = root.Combine("note.txt");
        await using (var write = await vm.Vaults!.OpenWriteAsync(note, overwrite: false, CancellationToken.None))
        {
            await write.WriteAsync(Encoding.UTF8.GetBytes("inside the vault"));
        }

        await vm.ExecuteAsync("nc_LockVaults");
        Assert.Equal(VfsPath.Local(_fx.L()).ToString(), vm.Left.CurrentPath!.ToString());
        Assert.False(vm.Vaults.IsUnlocked(VfsPath.Local(_fx.L("Safe"))));

        // Enter on the vault's folder: a wrong password is asked again, the right one opens it decrypted
        _fx.Dialogs.Passwords.Enqueue("wrong");
        _fx.Dialogs.Passwords.Enqueue("secret 1");
        var index = vm.Left.Items.ToList().FindIndex(i => i.Entry?.Name == "Safe");
        vm.Left.MoveCursorTo(index);
        await vm.Left.OpenCursorAsync();

        Assert.Equal(root.ToString(), vm.Left.CurrentPath!.ToString());
        Assert.Contains(vm.Left.Items, i => i.Entry?.Name == "note.txt");
        await using var read = await vm.Vaults.OpenReadAsync(note, CancellationToken.None);
        using var reader = new StreamReader(read);
        Assert.Equal("inside the vault", await reader.ReadToEndAsync());
    }
}
