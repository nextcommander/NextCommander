namespace NextCommander.Core.Vfs;

/// <summary>
/// A provider that can write on after the end of a file it already holds (user's request, 20 December 2026: a copy to
/// a server cut off by a crash or an exit goes on where it stopped): SFTP, FTP, SMB.
/// </summary>
public interface IResumableWrites
{
    /// <summary>
    /// A stream writing after the first <paramref name="length"/> bytes of an existing file (whose length is
    /// <paramref name="length"/>: the copy compared its end with the source first).
    /// </summary>
    Task<Stream> OpenWriteAfterAsync(VfsPath path, long length, CancellationToken cancellationToken);
}
