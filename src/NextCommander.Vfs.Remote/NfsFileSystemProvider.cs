using System.Net.Sockets;
using System.Runtime.InteropServices;
using DiscUtils.Nfs;
using NextCommander.Core.Config;
using NextCommander.Core.Net;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Remote;

/// <summary>One NFS client: the server, the user it acts as and the exports mounted so far.</summary>
public sealed class NfsSession : IDisposable
{
    internal NfsSession(string host, RpcUnixCredential credential)
    {
        Host = host;
        Credential = credential;
    }

    internal string Host { get; }

    internal RpcUnixCredential Credential { get; }

    /// <summary>The mounted exports by their path on the server ("/srv/nfs").</summary>
    internal Dictionary<string, NfsFileSystem> Exports { get; } = new(StringComparer.Ordinal);

    /// <summary>Set when a call failed on the connection itself (the session is not reused).</summary>
    internal bool Broken { get; set; }

    public void Dispose()
    {
        foreach (var export in Exports.Values)
        {
            try
            {
                export.Dispose();
            }
            catch (Exception ex) when (ex is IOException or SocketException or RpcException or ObjectDisposedException)
            {
            }
        }
        Exports.Clear();
    }
}

/// <summary>
/// NFS exports (<c>nfs://host/export/folder/file</c>, user's request, 6 December 2026) through DiscUtils' NFSv3 client,
/// the same on Windows, Linux and macOS without mounting. The root lists the server's exports; an export's path is one
/// folder name with its separators as "|" ("/srv/nfs" → "srv|nfs"). There is no password: the server trusts the user
/// and group numbers sent (AUTH_UNIX), this computer's own unless the connection gives others. The NFS service's port
/// comes from the server's portmapper (111). Many servers take requests only from ports below 1024 (the "secure" export
/// option): without root rights the export needs "insecure" there.
/// </summary>
public sealed partial class NfsFileSystemProvider(RemoteHooks hooks) : RemoteProviderBase<NfsSession>(hooks)
{
    /// <summary>The portmapper's port, where an NFS server answers first.</summary>
    public const int PortmapperPort = 111;

    /// <summary>The numbers of "nobody", sent where this computer has no Unix user (Windows).</summary>
    public const int Nobody = 65534;

    public override string Scheme => "nfs";

    protected override bool NeedsPassword(RemoteConnection connection) => false;

    /// <summary>The user and group numbers a connection acts as: its own, else this computer's user (nobody on Windows).</summary>
    public static (int Uid, int Gid) IdsOf(RemoteConnection connection)
    {
        var (uid, gid) = OperatingSystem.IsWindows() ? (Nobody, Nobody) : ((int)GetUid(), (int)GetGid());
        return (connection.NfsUid ?? uid, connection.NfsGid ?? gid);
    }

    [LibraryImport("libc", EntryPoint = "getuid")]
    private static partial uint GetUid();

    [LibraryImport("libc", EntryPoint = "getgid")]
    private static partial uint GetGid();

    /// <summary>An export's path on the server ("/srv/nfs") as the folder name of the root ("srv|nfs").</summary>
    public static string SegmentOf(string export) => export.Trim('/').Replace('/', '|');

    /// <summary>The root's folder name ("srv|nfs") as the export's path on the server ("/srv/nfs").</summary>
    public static string ExportOf(string segment) => "/" + segment.Replace('|', '/');

    /// <summary>"/srv|nfs/a/b.txt" → ("/srv/nfs", @"a\b.txt"); the root → ("", "").</summary>
    public static (string Export, string Name) Split(string path)
    {
        var trimmed = path.Trim('/');
        if (trimmed.Length == 0)
        {
            return (string.Empty, string.Empty);
        }
        var slash = trimmed.IndexOf('/');
        var segment = slash < 0 ? trimmed : trimmed[..slash];
        var name = slash < 0 ? string.Empty : trimmed[(slash + 1)..];
        return (ExportOf(segment), name.Replace('/', '\\'));
    }

    protected override async Task<NfsSession> ConnectAsync(RemoteConnection connection, string? password, string? trustedFingerprint, CancellationToken cancellationToken)
    {
        // DiscUtils' calls cannot be cancelled and wait long for a server that does not answer: the portmapper is tried first
        var timeout = TimeSpan.FromSeconds(connection.TimeoutSeconds > 0 ? connection.TimeoutSeconds : 15);
        using (var probe = new TcpClient())
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            limit.CancelAfter(timeout);
            try
            {
                await probe.ConnectAsync(connection.Host, PortmapperPort, limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new IOException($"NFS: {connection.Host} did not answer in {timeout.TotalSeconds:0} seconds (port {PortmapperPort}).");
            }
            catch (SocketException ex)
            {
                throw new IOException($"NFS: could not connect to {connection.Host} (port {PortmapperPort}): {ex.Message}", ex);
            }
        }
        var (uid, gid) = IdsOf(connection);
        ConnectionLog.Info(connection, $"NFS user {uid}, group {gid}.");
        return new NfsSession(connection.Host, new RpcUnixCredential(uid, gid));
    }

    protected override bool IsAlive(NfsSession client) => !client.Broken;

    protected override ValueTask CloseAsync(NfsSession client)
    {
        client.Dispose();
        return ValueTask.CompletedTask;
    }

    protected override bool IsAuthenticationFailure(Exception ex) => false;

    protected override bool IsConnectionFailure(Exception ex) => ex is SocketException or RpcException or ObjectDisposedException;

    protected override Exception? Translate(Exception ex, string path) => ex switch
    {
        Nfs3Exception nfs => Error(nfs.NfsStatus, path, nfs),
        RpcException => new IOException($"NFS: {path}: {ex.Message}", ex),
        SocketException => new IOException($"NFS: {ex.Message}", ex),
        _ => null,
    };

    private static Exception Error(Nfs3Status status, string path, Exception inner) => status switch
    {
        Nfs3Status.NoSuchEntity or Nfs3Status.StaleFileHandle => new FileNotFoundException($"Not found: {path}", path, inner),
        Nfs3Status.AccessDenied or Nfs3Status.NotOwner => new UnauthorizedAccessException($"Access denied: {path}", inner),
        Nfs3Status.FileExists => new IOException($"Already exists: {path}", inner),
        Nfs3Status.DirectoryNotEmpty => new IOException($"Folder is not empty: {path}", inner),
        Nfs3Status.NoSpaceAvailable or Nfs3Status.QuotaHardLimitExceeded => new IOException($"Disk full: {path}", inner),
        Nfs3Status.ReadOnlyFileSystem => new UnauthorizedAccessException($"The export is read-only: {path}", inner),
        _ => new IOException($"NFS: {path}: {status}", inner),
    };

    /// <summary>The export of a path, mounted on first use (a refused mount says what the server may want).</summary>
    private static NfsFileSystem Export(NfsSession session, string export, string path)
    {
        if (session.Exports.TryGetValue(export, out var fs))
        {
            return fs;
        }
        try
        {
            fs = new NfsFileSystem(session.Host, session.Credential, export);
        }
        catch (Exception ex) when (ex is Nfs3Exception or RpcException or UnauthorizedAccessException)
        {
            throw new UnauthorizedAccessException(
                $"NFS: the server did not let this computer mount {export} ({ex.Message}). The export may allow only some addresses, or only ports below 1024 (add \"insecure\" to it on the server).",
                ex);
        }
        catch (SocketException ex)
        {
            session.Broken = true;
            throw new IOException($"NFS: could not mount {export}: {ex.Message}", ex);
        }
        session.Exports[export] = fs;
        return fs;
    }

    private static DateTime Local(DateTime utc) => utc.Year > 1970 ? DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime() : DateTime.MinValue;

    private static string NameOf(string inner) => inner[(inner.LastIndexOf('\\') + 1)..];

    private static string Join(string parent, string name) => parent.Length == 0 ? name : parent + "\\" + name;

    // ---------------------------------------------------------------- file system

    public override Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken) =>
        UseAsync<IReadOnlyList<VfsEntry>>(directory, session => Task.Run<IReadOnlyList<VfsEntry>>(() =>
        {
            var (export, name) = Split(directory.Path);
            var result = new List<VfsEntry>();
            if (export.Length == 0)
            {
                foreach (var path in NfsFileSystem.GetExports(session.Host).Order(StringComparer.Ordinal))
                {
                    var segment = SegmentOf(path);
                    result.Add(ToEntry(directory, "/" + segment, segment, isDirectory: true, isLink: false, 0, DateTime.MinValue));
                }
                return result;
            }
            var fs = Export(session, export, directory.Path);
            var parent = directory.Path.TrimEnd('/');
            foreach (var folder in fs.GetDirectories(name, "*.*", SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var child = NameOf(folder);
                result.Add(ToEntry(directory, parent + "/" + child, child, isDirectory: true, isLink: false, 0, Local(fs.GetLastWriteTimeUtc(folder))));
            }
            foreach (var file in fs.GetFiles(name, "*.*", SearchOption.TopDirectoryOnly))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var child = NameOf(file);
                result.Add(ToEntry(directory, parent + "/" + child, child, isDirectory: false, isLink: false, fs.GetFileLength(file), Local(fs.GetLastWriteTimeUtc(file))));
            }
            return result;
        }, cancellationToken), cancellationToken);

    public override async Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken)
    {
        var (export, name) = Split(path.Path);
        if (export.Length == 0)
        {
            return new VfsEntry { Name = path.Authority, Path = path, IsDirectory = true, LastWriteTime = DateTime.MinValue };
        }
        try
        {
            return await UseAsync(path, session => Task.Run(() =>
            {
                var fs = Export(session, export, path.Path);
                if (name.Length == 0)
                {
                    return ToEntry(path, path.Path, path.Name, isDirectory: true, isLink: false, 0, DateTime.MinValue);
                }
                if (fs.FileExists(name))
                {
                    return ToEntry(path, path.Path, path.Name, isDirectory: false, isLink: false, fs.GetFileLength(name), Local(fs.GetLastWriteTimeUtc(name)));
                }
                return fs.DirectoryExists(name)
                    ? ToEntry(path, path.Path, path.Name, isDirectory: true, isLink: false, 0, Local(fs.GetLastWriteTimeUtc(name)))
                    : null;
            }, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    public override Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) =>
        OpenStreamAsync(path, session => Task.Run<Stream>(() =>
        {
            var (export, name) = Split(path.Path);
            if (name.Length == 0)
            {
                throw new FileNotFoundException($"Not found: {path.Path}", path.Path);
            }
            return Export(session, export, path.Path).OpenFile(name, FileMode.Open, FileAccess.Read);
        }, cancellationToken), afterClose: null, cancellationToken);

    public override Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken) =>
        OpenStreamAsync(path, session => Task.Run<Stream>(() =>
        {
            var (export, name) = Split(path.Path);
            if (export.Length == 0 || name.Length == 0)
            {
                throw new IOException("NFS: files are written into an export.");
            }
            var fs = Export(session, export, path.Path);
            if (!overwrite && fs.Exists(name))
            {
                throw new IOException($"Already exists: {path.Path}");
            }
            return fs.OpenFile(name, overwrite ? FileMode.Create : FileMode.CreateNew, FileAccess.Write);
        }, cancellationToken), afterClose: null, cancellationToken);

    public override async Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken)
    {
        var (export, name) = Split(path.Path);
        if (export.Length == 0 || name.Length == 0)
        {
            return; // exports are made on the server
        }
        await UseAsync(path, session => Task.Run(() =>
        {
            var fs = Export(session, export, path.Path);
            var built = string.Empty;
            foreach (var part in name.Split('\\'))
            {
                built = Join(built, part);
                if (!fs.DirectoryExists(built))
                {
                    fs.CreateDirectory(built);
                }
            }
        }, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    public override async Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken)
    {
        var (export, name) = Split(path.Path);
        if (name.Length == 0)
        {
            throw new UnauthorizedAccessException("NFS: exports are removed on the server.");
        }
        var entry = await GetEntryAsync(path, cancellationToken).ConfigureAwait(false) ?? throw new FileNotFoundException($"Not found: {path.Path}", path.Path);
        Task DeleteFile(VfsPath file) => UseAsync(file, session => Task.Run(() =>
            Export(session, export, file.Path).DeleteFile(Split(file.Path).Name), cancellationToken), cancellationToken);
        Task DeleteFolder(VfsPath folder) => UseAsync(folder, session => Task.Run(() =>
            Export(session, export, folder.Path).DeleteDirectory(Split(folder.Path).Name), cancellationToken), cancellationToken);
        if (!entry.IsDirectory)
        {
            await DeleteFile(path).ConfigureAwait(false);
            return;
        }
        if (!recursive && (await ListAsync(path, cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            throw new IOException($"Folder is not empty: {path.Name}");
        }
        await DeleteTreeAsync(path, DeleteFile, DeleteFolder, cancellationToken).ConfigureAwait(false);
    }

    public override async Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken)
    {
        var (fromExport, fromName) = Split(source.Path);
        var (toExport, toName) = Split(destination.Path);
        if (!CanHandle(destination) || source.Authority != destination.Authority || fromExport != toExport)
        {
            throw new CrossDeviceMoveException("Moving between exports is done by copying.");
        }
        if (fromName.Length == 0 || toName.Length == 0)
        {
            throw new IOException("NFS: exports cannot be renamed.");
        }
        await UseAsync(source, session => Task.Run(() =>
        {
            var fs = Export(session, fromExport, source.Path);
            if (fs.DirectoryExists(fromName))
            {
                if (overwrite && fs.DirectoryExists(toName) && !fs.GetFileSystemEntries(toName).Any())
                {
                    fs.DeleteDirectory(toName);
                }
                fs.MoveDirectory(fromName, toName);
            }
            else
            {
                fs.MoveFile(fromName, toName, overwrite);
            }
        }, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    public override async Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken)
    {
        var (export, name) = Split(path.Path);
        if (name.Length == 0 || lastWriteTime is not { } time)
        {
            return; // NFS keeps no creation time
        }
        await UseAsync(path, session => Task.Run(() =>
            Export(session, export, path.Path).SetLastWriteTimeUtc(name, time.ToUniversalTime()), cancellationToken), cancellationToken).ConfigureAwait(false);
    }
}
