namespace NextCommander.Core.Vfs;

/// <summary>An earlier copy of a file or folder kept by the server, readable at <see cref="Path"/> through the same provider.</summary>
public sealed record RemoteVersion(VfsPath Path, DateTime Kept);

/// <summary>
/// A provider whose server keeps earlier copies of its files (SMB: the share's snapshots, Windows' "Previous Versions" /
/// Samba's shadow_copy2; user's request, 20 December 2026).
/// </summary>
public interface IPreviousVersionsSupport
{
    /// <summary>The earlier copies of <paramref name="path"/>, the newest first, one per content; empty when the server keeps none.</summary>
    Task<IReadOnlyList<RemoteVersion>> PreviousVersionsAsync(VfsPath path, CancellationToken cancellationToken);
}
