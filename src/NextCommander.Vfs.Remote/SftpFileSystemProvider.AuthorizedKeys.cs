using System.Text;
using NextCommander.Core.Ssh;
using NextCommander.Core.Vfs;
using Renci.SshNet;

namespace NextCommander.Vfs.Remote;

/// <summary>A public key into ~/.ssh/authorized_keys through SFTP (no shell needed): the SSH key manager's Install.</summary>
public sealed partial class SftpFileSystemProvider : IAuthorizedKeysSupport
{
    public Task<AuthorizedKeyResult> AddAuthorizedKeyAsync(VfsPath server, string publicKeyLine, CancellationToken cancellationToken)
    {
        var key = SshPublicKey.Parse(publicKeyLine) ?? throw new ArgumentException("Not a public key.", nameof(publicKeyLine));
        return UseAsync(server, client => AddAsync(client, key, cancellationToken), cancellationToken);
    }

    /// <summary>The SFTP session starts in the login user's home: ~/.ssh is made there.</summary>
    private static async Task<AuthorizedKeyResult> AddAsync(SftpClient client, SshPublicKey key, CancellationToken cancellationToken)
    {
        var home = client.WorkingDirectory is { Length: > 0 } wd ? wd.TrimEnd('/') : string.Empty;
        var folder = home + "/.ssh";
        var file = folder + "/authorized_keys";
        if (!await client.ExistsAsync(folder, cancellationToken).ConfigureAwait(false))
        {
            await client.CreateDirectoryAsync(folder, cancellationToken).ConfigureAwait(false);
            client.ChangePermissions(folder, 448); // 0700
        }
        var text = string.Empty;
        var exists = await client.ExistsAsync(file, cancellationToken).ConfigureAwait(false);
        if (exists)
        {
            text = client.ReadAllText(file, Encoding.UTF8);
            if (AuthorizedKeys.Contains(text, key))
            {
                return AuthorizedKeyResult.AlreadyThere;
            }
        }
        var added = AuthorizedKeys.Append(text, key.Line)[text.Length..];
        if (exists)
        {
            // append, so the file keeps its owner, mode and every byte written before
            client.AppendAllText(file, added, new UTF8Encoding(false));
        }
        else
        {
            client.WriteAllText(file, added, new UTF8Encoding(false));
            client.ChangePermissions(file, 384); // 0600
        }
        return AuthorizedKeyResult.Added;
    }
}
