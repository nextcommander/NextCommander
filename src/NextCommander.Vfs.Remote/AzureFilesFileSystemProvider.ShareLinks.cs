using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote;

/// <summary>Share links of Azure Files: a read-only service SAS of the file, signed with the account key.</summary>
public sealed partial class AzureFilesFileSystemProvider : IShareLinkSupport
{
    /// <summary>Files of an account-key connection (an Entra ID sign-in cannot sign a File service SAS).</summary>
    public ShareLinkKind ShareLinkKindOf(VfsPath path) =>
        CanHandle(path) && Split(path.Path).Name.Length > 0 && !ConnectionOf(path).AzureEntraId ? ShareLinkKind.Expiring : ShareLinkKind.None;

    public Task<ShareLink> CreateShareLinkAsync(VfsPath path, TimeSpan lifetime, CancellationToken cancellationToken) =>
        UseAsync(path, async client =>
        {
            var (share, name) = Split(path.Path);
            var (url, expires) = await AzureBlobFileSystemProvider.ShareUrlAsync(client, files: true, share, name, lifetime, cancellationToken).ConfigureAwait(false);
            return Logged(new ShareLink(path, url, expires, false));
        }, cancellationToken);
}
