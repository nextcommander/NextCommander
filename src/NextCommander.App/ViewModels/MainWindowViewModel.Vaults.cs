using NextCommander.Core.Commands;
using NextCommander.Core.Localization;
using NextCommander.Core.Vault;
using NextCommander.Core.Vfs;
using Nc = NextCommander.App.Services.Design.Nc;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Encrypted vaults in Cryptomator's format (user's request, 20 December 2026): <c>vault://</c> through
/// <see cref="CryptomatorFileSystemProvider"/>; Enter on a vault's folder (or its vault.cryptomator) opens it after its
/// password, Files > Encryption makes a new one and locks the open ones.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>The vault provider of the program (null before <see cref="CreateVaults"/>).</summary>
    public CryptomatorFileSystemProvider? Vaults { get; private set; }

    private void CreateVaults(ProviderRegistry registry)
    {
        Vaults = registry.Providers.OfType<CryptomatorFileSystemProvider>().FirstOrDefault();
        if (Vaults is null)
        {
            Vaults = new CryptomatorFileSystemProvider(registry);
            registry.Register(Vaults);
        }
        Vaults.AskPassword = (folder, again, _) => Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
            _dialogs.PromptPasswordAsync("Encrypted vault", again
                ? Localizer.T("Wrong password. The password of the vault \"{0}\":").Replace("{0}", folder.Name, StringComparison.Ordinal)
                : Localizer.T("The password of the vault \"{0}\":").Replace("{0}", folder.Name, StringComparison.Ordinal)));
    }

    private void RegisterVaultCommands(CommandRegistry c)
    {
        c.Register("nc_NewVault", "Make a new encrypted vault (Cryptomator format) in the active panel's folder (parameter: its name)", name => NewVaultAsync(name));
        c.Register("nc_LockVaults", "Lock every open encrypted vault", _ => LockVaultsAsync());
    }

    /// <summary>A vault opened by Enter on its folder: the folder holds vault.cryptomator (local folders only, no extra reads elsewhere).</summary>
    internal static bool IsVaultFolder(VfsEntry entry) =>
        entry is { IsDirectory: true, IsLink: false } && entry.Path.IsLocal && File.Exists(Path.Combine(entry.Path.Path, VaultConfig.FileName));

    private async Task NewVaultAsync(string? name)
    {
        var panel = ActivePanel;
        if (panel.CurrentPath is not { } here || Vaults is null)
        {
            return;
        }
        name = string.IsNullOrWhiteSpace(name)
            ? await _dialogs.PromptAsync("New encrypted vault", "The name of the vault's folder:", "Vault", false,
                new Views.Dialogs.PromptOptions(Icon: Nc.Icons.Lock, ConfirmText: "Next"))
            : name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }
        var password = await _dialogs.PromptPasswordAsync("New encrypted vault", "A password for the vault (it cannot be recovered when lost):");
        if (string.IsNullOrEmpty(password))
        {
            return;
        }
        if (await _dialogs.PromptPasswordAsync("New encrypted vault", "The same password again:") != password)
        {
            await _dialogs.ShowMessageAsync("New encrypted vault", "The passwords do not match.");
            return;
        }
        var folder = here.Combine(name.Trim());
        try
        {
            var provider = _registry.Resolve(folder);
            if (await provider.GetEntryAsync(folder, CancellationToken.None) is null)
            {
                await provider.CreateDirectoryAsync(folder, CancellationToken.None);
            }
            var root = await Vaults.CreateVaultAsync(folder, password, CancellationToken.None);
            await panel.NavigateAsync(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            await _dialogs.ShowMessageAsync("New encrypted vault", ex.Message);
        }
    }

    private async Task LockVaultsAsync()
    {
        if (Vaults is null)
        {
            return;
        }
        // panels inside a vault go back to the folder holding it first
        foreach (var panel in LeftSide.Tabs.Concat(RightSide.Tabs).ToList())
        {
            if (panel.CurrentPath is { Scheme: CryptomatorFileSystemProvider.VaultScheme } inside)
            {
                var folder = CryptomatorFileSystemProvider.VaultFolderOf(inside);
                await panel.NavigateAsync(folder.Parent ?? folder);
            }
        }
        Vaults.LockAll();
    }
}
