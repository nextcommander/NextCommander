using NextCommander.Core.Vfs;
using static NextCommander.Core.Vfs.PosixShell;

namespace NextCommander.Vfs.Remote;

/// <summary>
/// Permissions over SCP (user's request, 28 November 2026): the server's shell reads them with stat (owner and group
/// by name) and changes them with chmod / chown / chgrp, as the logged-in user may.
/// </summary>
public sealed partial class ScpFileSystemProvider : IPermissionSupport
{
    public PermissionKind PermissionKindOf(VfsPath path) => path.Path == "/" ? PermissionKind.None : PermissionKind.Unix;

    public Task<FilePermissions> GetPermissionsAsync(VfsPath path, CancellationToken cancellationToken) =>
        UseAsync(path, session => Task.Run(() => Read(session, path.Path), cancellationToken), cancellationToken);

    public Task SetPermissionsAsync(VfsPath path, bool isDirectory, PermissionChange change, CancellationToken cancellationToken) =>
        UseAsync(path, session => Task.Run(() =>
        {
            var current = change.Set != 0 || change.Clear != 0 ? Read(session, path.Path).Mode ?? 0 : 0;
            if (ChangePermissionsCommand(path.Path, change, current) is { } command)
            {
                Run(session, command, path.Path);
            }
            return true;
        }, cancellationToken), cancellationToken);

    private static FilePermissions Read(ScpSession session, string path) =>
        ParsePermissions(Run(session, PermissionsCommand(path), path))
            ?? throw new IOException($"SCP: the server's stat gave no permissions for {path}.");
}
