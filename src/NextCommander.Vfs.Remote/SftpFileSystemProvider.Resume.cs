using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote;

/// <summary>A cut-off copy to an SFTP server goes on where it stopped (user's request, 20 December 2026).</summary>
public sealed partial class SftpFileSystemProvider : IResumableWrites
{
    public Task<Stream> OpenWriteAfterAsync(VfsPath path, long length, CancellationToken cancellationToken) =>
        OpenStreamAsync(path, async client =>
        {
            var stream = await client.OpenAsync(path.Path, FileMode.Open, FileAccess.Write, cancellationToken).ConfigureAwait(false);
            stream.Seek(length, SeekOrigin.Begin);
            return stream;
        }, null, cancellationToken);
}
