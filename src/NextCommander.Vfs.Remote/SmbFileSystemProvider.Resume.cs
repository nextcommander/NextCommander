using NextCommander.Core.Vfs;
using SMBLibrary;

namespace NextCommander.Vfs.Remote;

/// <summary>A cut-off copy to an SMB share goes on where it stopped (user's request, 20 December 2026).</summary>
public sealed partial class SmbFileSystemProvider : IResumableWrites
{
    public Task<Stream> OpenWriteAfterAsync(VfsPath path, long length, CancellationToken cancellationToken) =>
        OpenStreamAsync(path, session => Task.Run<Stream>(() =>
        {
            var (share, name) = Split(path.Path);
            var store = Share(session, share, path.Path);
            var handle = Open(store, name, AccessMask.GENERIC_WRITE, CreateDisposition.FILE_OPEN, CreateOptions.FILE_NON_DIRECTORY_FILE, path.Path);
            return new SmbFileStream(store, handle, (int)Math.Min(session.Client.MaxWriteSize, 1024 * 1024), writing: true, path.Path, length);
        }, cancellationToken), afterClose: null, cancellationToken);
}
