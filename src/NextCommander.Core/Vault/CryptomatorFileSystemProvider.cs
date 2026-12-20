using System.Collections.Concurrent;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Vault;

/// <summary>
/// Cryptomator vaults as folders: <c>vault://&lt;the vault folder's path text, '/' written as '|'&gt;/&lt;path inside&gt;</c>.
/// The vault's files are reached through the registry, so a vault on a server or a cloud drive works too. A vault is
/// unlocked on first use through <see cref="AskPassword"/> (or <see cref="UnlockAsync"/>) and stays unlocked until
/// <see cref="Lock"/> / <see cref="LockAll"/>. Enter on a vault's <c>vault.cryptomator</c> opens it; ".." from its root
/// goes back to the vault's folder.
/// </summary>
public sealed class CryptomatorFileSystemProvider(ProviderRegistry registry) : IFileSystemProvider, IContainerProvider, IOriginProvider, IDisposable
{
    public const string VaultScheme = "vault";

    private readonly ConcurrentDictionary<string, CryptomatorVault> _vaults = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _unlockGate = new(1, 1);

    /// <summary>
    /// Asks the password of the vault in a folder; <c>retry</c> is true after a wrong one. Null = cancelled
    /// (<see cref="OperationCanceledException"/>). Without the hook a locked vault raises <see cref="VaultLockedException"/>.
    /// </summary>
    public Func<VfsPath, bool, CancellationToken, Task<string?>>? AskPassword { get; set; }

    public string Scheme => VaultScheme;

    public ProviderCapabilities Capabilities =>
        ProviderCapabilities.Read | ProviderCapabilities.Write | ProviderCapabilities.Rename | ProviderCapabilities.SetTimes;

    // ---------------------------------------------------------------- paths

    /// <summary>The root of the vault in <paramref name="vaultFolder"/>.</summary>
    public static VfsPath RootOf(VfsPath vaultFolder) => VfsPath.Create(VaultScheme, Encode(vaultFolder.ToString()), "/");

    /// <summary>The folder holding the vault a vault path belongs to.</summary>
    public static VfsPath VaultFolderOf(VfsPath path) =>
        path.Scheme == VaultScheme && path.Authority.Length > 0
            ? VfsPath.Parse(Decode(path.Authority))
            : throw new ArgumentException("Not a path in a vault: " + path, nameof(path));

    internal static string Encode(string text) =>
        text.Replace("%", "%25", StringComparison.Ordinal).Replace("|", "%7C", StringComparison.Ordinal).Replace('/', '|');

    internal static string Decode(string authority) =>
        authority.Replace('|', '/').Replace("%7C", "|", StringComparison.Ordinal).Replace("%25", "%", StringComparison.Ordinal);

    // ---------------------------------------------------------------- containers

    public bool CanOpen(VfsEntry file, bool force) => !file.IsDirectory && CanOpen(file.Name);

    public bool CanOpen(string fileName) => string.Equals(fileName, VaultConfig.FileName, StringComparison.OrdinalIgnoreCase);

    /// <summary>The root of the vault whose vault.cryptomator is <paramref name="file"/>.</summary>
    public VfsPath GetRoot(VfsPath file) => RootOf(file.Parent ?? throw new ArgumentException("A vault file has a folder.", nameof(file)));

    public (VfsPath Folder, string FocusName)? OriginOf(VfsPath root)
    {
        if (root.Scheme != VaultScheme || root.Authority.Length == 0 || root.Path != "/")
        {
            return null;
        }
        try
        {
            return (VaultFolderOf(root), VaultConfig.FileName);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    // ---------------------------------------------------------------- unlocking

    public bool IsUnlocked(VfsPath vaultFolder) => _vaults.TryGetValue(Encode(vaultFolder.ToString()), out var v) && !v.IsLocked;

    /// <summary>Unlocks a vault with a password (<see cref="VaultPasswordException"/> when it is wrong).</summary>
    public async Task UnlockAsync(VfsPath vaultFolder, string password, CancellationToken cancellationToken)
    {
        var vault = await CryptomatorVault.UnlockAsync(registry, vaultFolder, password, cancellationToken).ConfigureAwait(false);
        Keep(Encode(vaultFolder.ToString()), vault);
    }

    /// <summary>Makes a new vault in an empty folder and keeps it unlocked; returns its root.</summary>
    public async Task<VfsPath> CreateVaultAsync(VfsPath folder, string password, CancellationToken cancellationToken, int scryptCost = Masterkey.DefaultScryptCost)
    {
        var vault = await CryptomatorVault.CreateAsync(registry, folder, password, cancellationToken, scryptCost).ConfigureAwait(false);
        Keep(Encode(folder.ToString()), vault);
        return RootOf(folder);
    }

    private void Keep(string key, CryptomatorVault vault)
    {
        if (_vaults.TryGetValue(key, out var old))
        {
            old.Lock();
        }
        _vaults[key] = vault;
    }

    /// <summary>Forgets the keys of one vault (zeroed); the next use asks again.</summary>
    public void Lock(VfsPath vaultFolder)
    {
        if (_vaults.TryRemove(Encode(vaultFolder.ToString()), out var vault))
        {
            vault.Lock();
        }
    }

    public void LockAll()
    {
        foreach (var key in _vaults.Keys)
        {
            if (_vaults.TryRemove(key, out var vault))
            {
                vault.Lock();
            }
        }
    }

    /// <summary>The folders of the unlocked vaults.</summary>
    public IReadOnlyList<VfsPath> UnlockedVaults => [.. _vaults.Values.Where(v => !v.IsLocked).Select(v => v.Folder)];

    public void Dispose()
    {
        LockAll();
        _unlockGate.Dispose();
    }

    private async Task<CryptomatorVault> VaultOfAsync(VfsPath path, CancellationToken cancellationToken)
    {
        if (path.Scheme != VaultScheme || path.Authority.Length == 0)
        {
            throw new DirectoryNotFoundException(path.ToString());
        }
        if (_vaults.TryGetValue(path.Authority, out var vault) && !vault.IsLocked)
        {
            return vault;
        }
        await _unlockGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_vaults.TryGetValue(path.Authority, out vault) && !vault.IsLocked)
            {
                return vault;
            }
            var folder = VaultFolderOf(path);
            // a vault this program cannot read is refused before the password is asked
            await CryptomatorVault.ReadConfigAsync(registry, folder, cancellationToken).ConfigureAwait(false);
            var ask = AskPassword ?? throw new VaultLockedException("The vault in " + folder.ToDisplayString() + " is locked.");
            var retry = false;
            while (true)
            {
                var password = await ask(folder, retry, cancellationToken).ConfigureAwait(false) ?? throw new OperationCanceledException("The vault was not unlocked.");
                try
                {
                    vault = await CryptomatorVault.UnlockAsync(registry, folder, password, cancellationToken).ConfigureAwait(false);
                    Keep(path.Authority, vault);
                    return vault;
                }
                catch (VaultPasswordException)
                {
                    retry = true;
                }
            }
        }
        finally
        {
            _unlockGate.Release();
        }
    }

    // ---------------------------------------------------------------- the file system

    public async Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken) =>
        await (await VaultOfAsync(directory, cancellationToken).ConfigureAwait(false)).ListAsync(directory, cancellationToken).ConfigureAwait(false);

    public async Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken) =>
        await (await VaultOfAsync(path, cancellationToken).ConfigureAwait(false)).GetEntryAsync(path, cancellationToken).ConfigureAwait(false);

    public async Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) =>
        await (await VaultOfAsync(path, cancellationToken).ConfigureAwait(false)).OpenReadAsync(path, cancellationToken).ConfigureAwait(false);

    public async Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken) =>
        await (await VaultOfAsync(path, cancellationToken).ConfigureAwait(false)).OpenWriteAsync(path, overwrite, cancellationToken).ConfigureAwait(false);

    public async Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) =>
        await (await VaultOfAsync(path, cancellationToken).ConfigureAwait(false)).CreateDirectoryAsync(path, cancellationToken).ConfigureAwait(false);

    public async Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken) =>
        await (await VaultOfAsync(path, cancellationToken).ConfigureAwait(false)).DeleteAsync(path, recursive, cancellationToken).ConfigureAwait(false);

    public async Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken)
    {
        if (source.Scheme != destination.Scheme || source.Authority != destination.Authority)
        {
            throw new CrossDeviceMoveException("Only moves inside the same vault are done in place.");
        }
        await (await VaultOfAsync(source, cancellationToken).ConfigureAwait(false)).MoveAsync(source, destination, overwrite, cancellationToken).ConfigureAwait(false);
    }

    public async Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken) =>
        await (await VaultOfAsync(path, cancellationToken).ConfigureAwait(false)).SetTimesAsync(path, creationTime, lastWriteTime, cancellationToken).ConfigureAwait(false);
}

/// <summary>A vault is locked and nothing can ask for its password.</summary>
public sealed class VaultLockedException : IOException
{
    public VaultLockedException()
    {
    }

    public VaultLockedException(string message)
        : base(message)
    {
    }

    public VaultLockedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
