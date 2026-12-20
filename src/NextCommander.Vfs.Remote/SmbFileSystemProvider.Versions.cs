using System.Globalization;
using System.Reflection;
using System.Text;
using NextCommander.Core.Vfs;
using SMBLibrary;
using SMBLibrary.Client;
using SMBLibrary.SMB2;

namespace NextCommander.Vfs.Remote;

/// <summary>
/// The snapshots of an SMB share (user's request, 20 December 2026): FSCTL_SRV_ENUMERATE_SNAPSHOTS on the share's root
/// lists their "@GMT-yyyy.MM.dd-HH.mm.ss" tokens; a file of a snapshot is read at "/share/@GMT-…/folder/file" (the
/// token as the first part of the path, which Samba's shadow_copy2 takes; a server refusing it as a path gets the same
/// name with a TWrp create context, <see cref="SmbTimeWarp"/>), so it opens, views and copies like any file of the share.
/// </summary>
public static class SmbSnapshots
{
    /// <summary>FSCTL_SRV_ENUMERATE_SNAPSHOTS (MS-SMB2 2.2.31).</summary>
    public const uint EnumerateSnapshots = 0x00144064;

    /// <summary>The answer's fixed part: NumberOfSnapShots, NumberOfSnapShotsReturned, SnapShotArraySize.</summary>
    public const int HeaderSize = 12;

    private const string Format = "'@GMT-'yyyy.MM.dd-HH.mm.ss";

    /// <summary>(snapshots, returned, array size) of an answer; null when it is too short.</summary>
    public static (int Count, int Returned, int ArraySize)? Header(byte[] answer) =>
        answer.Length < HeaderSize ? null
            : (BitConverter.ToInt32(answer, 0), BitConverter.ToInt32(answer, 4), BitConverter.ToInt32(answer, 8));

    /// <summary>The snapshots' times (UTC) of an answer, the newest first; tokens that do not read as times are left out.</summary>
    public static IReadOnlyList<DateTime> Parse(byte[] answer)
    {
        if (Header(answer) is not { } header)
        {
            return [];
        }
        var length = Math.Min(header.ArraySize, answer.Length - HeaderSize);
        var text = Encoding.Unicode.GetString(answer, HeaderSize, length - (length & 1));
        return text.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(TimeOf).OfType<DateTime>().Distinct().OrderDescending().ToList();
    }

    /// <summary>"@GMT-2026.12.01-10.00.00" → its UTC time.</summary>
    public static DateTime? TimeOf(string token) =>
        DateTime.TryParseExact(token.Trim(), Format, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time)
            ? DateTime.SpecifyKind(time, DateTimeKind.Utc)
            : null;

    public static string Token(DateTime utc) => utc.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture);

    /// <summary>"/share/a/b.txt" at a snapshot → "/share/@GMT-…/a/b.txt"; null for the server's root or a share's root.</summary>
    public static string? PathAt(string path, DateTime utc)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length < 2 ? null : "/" + parts[0] + "/" + Token(utc) + "/" + string.Join('/', parts[1..]);
    }

    /// <summary>A share-relative name starting with a token ("@GMT-…\a\b.txt") → its time and the name below it ("a\b.txt"); null for other names.</summary>
    public static (DateTime Time, string Name)? SplitToken(string name)
    {
        var end = name.IndexOf('\\', StringComparison.Ordinal);
        var token = end < 0 ? name : name[..end];
        return token.StartsWith("@GMT-", StringComparison.Ordinal) && TimeOf(token) is { } time
            ? (time, end < 0 ? string.Empty : name[(end + 1)..])
            : null;
    }

    /// <summary>The data of a TWrp create context: the snapshot's time as a FILETIME (MS-SMB2 2.2.13.2.7).</summary>
    public static byte[] TimeWarpData(DateTime utc) => BitConverter.GetBytes(utc.ToUniversalTime().ToFileTimeUtc());

    /// <summary>A path inside a snapshot (its second part is a token).</summary>
    public static bool IsSnapshotPath(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && TimeOf(parts[1]) is not null;
    }
}

/// <summary>
/// Opening a file of a snapshot the way Windows servers want it (user's request, 20 December 2026): an SMB2 CREATE with a
/// "TWrp" create context holding the snapshot's time. SMBLibrary's client sends no create contexts, so the request is
/// built here and sent through the file store's own (private) send and the client's (internal) wait; when those are not
/// found (another SMBLibrary), null, and the path token alone is used. <c>SmbTimeWarpTests</c> fails when they are renamed.
/// </summary>
public static class SmbTimeWarp
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

    internal static readonly MethodInfo? Send = typeof(SMB2FileStore).GetMethod("TrySendCommand", Hidden, [typeof(SMB2Command)]);
    internal static readonly FieldInfo? ClientField = typeof(SMB2FileStore).GetField("m_client", Hidden);
    internal static readonly MethodInfo? Wait = typeof(SMB2Client).GetMethod("WaitForCommand", Hidden, [typeof(ulong)]);

    public static bool Usable => Send is not null && ClientField is not null && Wait is not null;

    public static (NTStatus Status, object Handle)? Open(ISMBFileStore store, string name, DateTime utc, AccessMask access, SMBLibrary.FileAttributes attributes,
        CreateDisposition disposition, CreateOptions options)
    {
        if (!Usable || store is not SMB2FileStore smb2 || ClientField!.GetValue(smb2) is not SMB2Client client)
        {
            return null;
        }
        var request = new CreateRequest
        {
            ImpersonationLevel = ImpersonationLevel.Impersonation,
            DesiredAccess = access,
            FileAttributes = attributes,
            ShareAccess = ShareAccess.Read | ShareAccess.Write | ShareAccess.Delete,
            CreateDisposition = disposition,
            CreateOptions = options,
            Name = name,
            CreateContexts = [new CreateContext { Name = "TWrp", Data = SmbSnapshots.TimeWarpData(utc) }],
        };
        try
        {
            Send!.Invoke(smb2, [request]);
            return Wait!.Invoke(client, [request.MessageID]) switch
            {
                CreateResponse { Header.Status: NTStatus.STATUS_SUCCESS } response => (NTStatus.STATUS_SUCCESS, response.FileId),
                SMB2Command answer => (answer.Header.Status, (object)null!),
                _ => (NTStatus.STATUS_INVALID_SMB, null!),
            };
        }
        catch (TargetInvocationException)
        {
            return null;
        }
    }
}

public sealed partial class SmbFileSystemProvider : IPreviousVersionsSupport
{
    public async Task<IReadOnlyList<RemoteVersion>> PreviousVersionsAsync(VfsPath path, CancellationToken cancellationToken)
    {
        var (share, name) = Split(path.Path);
        if (share.Length == 0 || name.Length == 0 || SmbSnapshots.IsSnapshotPath(path.Path))
        {
            return [];
        }
        var times = await UseAsync(path, session => Task.Run(() =>
        {
            var store = Share(session, share, path.Path);
            var handle = Open(store, string.Empty, AccessMask.GENERIC_READ, CreateDisposition.FILE_OPEN, CreateOptions.FILE_DIRECTORY_FILE, path.Path);
            try
            {
                // first the size of the list, then the list itself
                var status = store.DeviceIOControl(handle, SmbSnapshots.EnumerateSnapshots, [], out var answer, 16);
                if (status is not NTStatus.STATUS_SUCCESS and not NTStatus.STATUS_BUFFER_OVERFLOW || SmbSnapshots.Header(answer ?? []) is not { } header)
                {
                    return (IReadOnlyList<DateTime>)[];
                }
                if (header.Count > header.Returned || header.ArraySize > (answer?.Length ?? 0) - SmbSnapshots.HeaderSize)
                {
                    status = store.DeviceIOControl(handle, SmbSnapshots.EnumerateSnapshots, [], out answer, SmbSnapshots.HeaderSize + header.ArraySize + 2);
                    if (status != NTStatus.STATUS_SUCCESS)
                    {
                        return [];
                    }
                }
                return SmbSnapshots.Parse(answer ?? []);
            }
            finally
            {
                store.CloseFile(handle);
            }
        }, cancellationToken), cancellationToken).ConfigureAwait(false);

        var versions = new List<RemoteVersion>();
        var seen = new HashSet<(DateTime, long, bool)>();
        foreach (var time in times)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (SmbSnapshots.PathAt(path.Path, time) is not { } at)
            {
                continue;
            }
            var version = VfsPath.Create(path.Scheme, path.Authority, at);
            VfsEntry? entry;
            try
            {
                entry = await GetEntryAsync(version, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            // a snapshot holding the file unchanged is the same version
            if (entry is not null && seen.Add((entry.LastWriteTime, entry.Size, entry.IsDirectory)))
            {
                versions.Add(new RemoteVersion(version, time.ToLocalTime()));
            }
        }
        return versions;
    }
}
