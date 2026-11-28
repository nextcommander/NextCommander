using NextCommander.Core.Vfs;
using static NextCommander.Core.Vfs.PosixShell;

namespace NextCommander.Plugin.Docker;

/// <summary>
/// Permissions of the files of running containers and of volumes (user's request, 28 November 2026): stat in the
/// container's shell (owner and group by the container's own names), chmod / chown / chgrp as the exec user (the
/// container's own user, else the one the settings name; a volume's helper runs as root).
/// </summary>
public sealed partial class DockerFileSystemProvider : IPermissionSupport
{
    /// <summary>Files and folders of a container or a volume (not the container and volume lists).</summary>
    public PermissionKind PermissionKindOf(VfsPath path)
    {
        if (path.Scheme != DockerScheme || path.Authority.Length == 0)
        {
            return PermissionKind.None;
        }
        var parts = path.Path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? PermissionKind.None : PermissionKind.Unix;
    }

    public async Task<FilePermissions> GetPermissionsAsync(VfsPath path, CancellationToken cancellationToken)
    {
        var target = await TargetAsync(path, cancellationToken).ConfigureAwait(false);
        return await ReadPermissionsAsync(target, path, cancellationToken).ConfigureAwait(false);
    }

    public async Task SetPermissionsAsync(VfsPath path, bool isDirectory, PermissionChange change, CancellationToken cancellationToken)
    {
        RequireContainer(path);
        var target = await TargetAsync(path, cancellationToken).ConfigureAwait(false);
        var current = change.Set != 0 || change.Clear != 0
            ? (await ReadPermissionsAsync(target, path, cancellationToken).ConfigureAwait(false)).Mode ?? 0
            : 0;
        if (ChangePermissionsCommand(target.Path, change, current) is { } command)
        {
            await ShellAsync(target, path, command, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<FilePermissions> ReadPermissionsAsync(Target target, VfsPath path, CancellationToken cancellationToken)
    {
        if (target.Container is null)
        {
            throw new NotSupportedException("The container and volume lists have no permissions.");
        }
        var output = await ShellAsync(target, path, PermissionsCommand(target.Path), cancellationToken).ConfigureAwait(false);
        return ParsePermissions(output) ?? throw new IOException($"docker: the container's stat gave no permissions for {path.Path}.");
    }
}
