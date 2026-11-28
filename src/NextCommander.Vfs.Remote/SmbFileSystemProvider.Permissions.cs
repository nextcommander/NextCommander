using NextCommander.Core.Vfs;
using SMBLibrary;
using SMBLibrary.Client;
using FileAttributes = SMBLibrary.FileAttributes;

namespace NextCommander.Vfs.Remote;

/// <summary>
/// The access lists of files and folders on SMB shares (user's request, 28 November 2026): read and written as the
/// server's security descriptor (owner and DACL; <see cref="SmbAcl"/>), as the logged-in user may.
/// </summary>
public sealed partial class SmbFileSystemProvider : IPermissionSupport
{
    /// <summary>Files and folders of a share, its top folder too (not the list of shares).</summary>
    public PermissionKind PermissionKindOf(VfsPath path) => Split(path.Path).Share.Length == 0 ? PermissionKind.None : PermissionKind.Acl;

    public Task<FilePermissions> GetPermissionsAsync(VfsPath path, CancellationToken cancellationToken) =>
        UseAsync(path, session => Task.Run(() =>
        {
            var (share, name) = Split(path.Path);
            var store = Share(session, share, path.Path);
            var handle = Open(store, name, AccessMask.READ_CONTROL | (AccessMask)FileAccessMask.FILE_READ_ATTRIBUTES, CreateDisposition.FILE_OPEN, 0, path.Path);
            try
            {
                var descriptor = Descriptor(store, handle, path.Path, SecurityInformation.OWNER_SECURITY_INFORMATION | SecurityInformation.DACL_SECURITY_INFORMATION);
                return SmbAcl.Read(descriptor, IsDirectory(store, handle, path.Path));
            }
            finally
            {
                store.CloseFile(handle);
            }
        }, cancellationToken), cancellationToken);

    public Task SetPermissionsAsync(VfsPath path, bool isDirectory, PermissionChange change, CancellationToken cancellationToken) =>
        UseAsync(path, session => Task.Run(() =>
        {
            var (share, name) = Split(path.Path);
            var store = Share(session, share, path.Path);
            // turning inheritance on: the rules the folder above gives on (none above a share's top folder)
            ACL? parentDacl = null;
            if (change.Inherit == true && name.Length > 0)
            {
                var parentName = name.Contains('\\', StringComparison.Ordinal) ? name[..name.LastIndexOf('\\')] : string.Empty;
                var parent = Open(store, parentName, AccessMask.READ_CONTROL, CreateDisposition.FILE_OPEN, 0, path.Path);
                try
                {
                    parentDacl = Descriptor(store, parent, path.Path, SecurityInformation.DACL_SECURITY_INFORMATION).Dacl;
                }
                finally
                {
                    store.CloseFile(parent);
                }
            }
            var access = AccessMask.READ_CONTROL | AccessMask.WRITE_DAC | (change.Owner is { Length: > 0 } ? AccessMask.WRITE_OWNER : 0);
            var handle = Open(store, name, access, CreateDisposition.FILE_OPEN, 0, path.Path);
            try
            {
                var current = Descriptor(store, handle, path.Path, SecurityInformation.DACL_SECURITY_INFORMATION);
                if (SmbAcl.Change(current, change, isDirectory, parentDacl) is { } write)
                {
                    Check(store.SetSecurityInformation(handle, write.Parts, write.Descriptor), path.Path);
                }
            }
            finally
            {
                store.CloseFile(handle);
            }
            return true;
        }, cancellationToken), cancellationToken);

    private static SecurityDescriptor Descriptor(ISMBFileStore store, object handle, string path, SecurityInformation parts)
    {
        Check(store.GetSecurityInformation(out var descriptor, handle, parts), path);
        return descriptor ?? throw new IOException($"SMB: the server gave no security information for {path}.");
    }

    private static bool IsDirectory(ISMBFileStore store, object handle, string path)
    {
        Check(store.GetFileInformation(out var information, handle, FileInformationClass.FileNetworkOpenInformation), path);
        return ((FileNetworkOpenInformation)information).FileAttributes.HasFlag(FileAttributes.Directory);
    }
}
