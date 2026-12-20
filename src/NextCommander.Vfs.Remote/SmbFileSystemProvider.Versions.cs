using System.Globalization;
using System.Text;
using NextCommander.Core.Vfs;
using SMBLibrary;

namespace NextCommander.Vfs.Remote;

/// <summary>
/// The snapshots of an SMB share (user's request, 20 December 2026): FSCTL_SRV_ENUMERATE_SNAPSHOTS on the share's root
/// lists their "@GMT-yyyy.MM.dd-HH.mm.ss" tokens; a file of a snapshot is read at "/share/@GMT-…/folder/file" (the
/// token as the first part of the path, which Samba's shadow_copy2 and Windows servers take), so it opens, views and
/// copies like any file of the share.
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

    /// <summary>A path inside a snapshot (its second part is a token).</summary>
    public static bool IsSnapshotPath(string path)
    {
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && TimeOf(parts[1]) is not null;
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
