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
                return SmbAcl.Read(descriptor, IsDirectory(store, handle, path.Path), ServerNames(session, path, SmbAcl.SidsOf(descriptor)),
                    typed => LookupLater(path, typed));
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
                if (SmbAcl.Change(current, change, isDirectory, parentDacl, typed => ServerSid(session, path, typed),
                    ServerNames(session, path, SmbAcl.SidsOf(current))) is { } write)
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

    // ---------------------------------------------------------------- the server's own account names (LSA)

    /// <summary>Names typed in the permissions window and found by the server (per server: "authority|name" → SID or none).</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, SID?> _typedNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The session's LSA, opened on first use (IPC$, \PIPE\lsarpc); null when the server offers none.</summary>
    private SmbLsa? LsaOf(SmbSession session, VfsPath path)
    {
        if (!session.LsaTried)
        {
            session.LsaTried = true;
            try
            {
                session.Lsa = SmbLsa.Open(Share(session, "IPC$", path.Path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException or ArgumentException)
            {
                session.Lsa = null;
            }
            Core.Net.ConnectionLog.Info(ConnectionOf(path), session.Lsa is null
                ? "The server names no accounts (LSA): its own accounts are shown as SIDs."
                : "The server's account names come from its LSA.");
        }
        return session.Lsa;
    }

    /// <summary>The server's names of SIDs ("S-1-5-21-..." → "SERVER\name"); empty when it gives none.</summary>
    private Dictionary<string, string> ServerNames(SmbSession session, VfsPath path, IEnumerable<SID> sids)
    {
        try
        {
            return LsaOf(session, path)?.Names(sids) ?? [];
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException)
        {
            Core.Net.ConnectionLog.Info(ConnectionOf(path), "The server's LSA did not name the accounts: " + ex.Message);
            return [];
        }
    }

    /// <summary>The server's SID of a typed name; null when it does not know it.</summary>
    private SID? ServerSid(SmbSession session, VfsPath path, string name)
    {
        try
        {
            return LsaOf(session, path)?.Sid(name);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// A name typed in the permissions window, checked with the server (a short call on a pooled session, kept per server):
    /// the window asks while the user types a rule's user.
    /// </summary>
    private SID? LookupLater(VfsPath path, string name) =>
        _typedNames.GetOrAdd(path.Authority + "|" + name.Trim(), _ =>
        {
            try
            {
                return UseAsync(path, session => Task.Run(() => ServerSid(session, path, name.Trim())), CancellationToken.None).GetAwaiter().GetResult();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                return null;
            }
        });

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
