using System.Runtime.InteropServices;

namespace NextCommander.Vfs.Local;

/// <summary>
/// Files only in the cloud (user's request, 19 December 2026: iCloud Drive's status): on macOS a sync client's placeholder
/// is "dataless" (SF_DATALESS in st_flags: iCloud Drive and every File Provider client, OneDrive, Dropbox, Google Drive);
/// on Windows the cloud files API marks it with the recall attributes.
/// </summary>
public static class CloudFlags
{
    // FILE_ATTRIBUTE_RECALL_ON_OPEN / RECALL_ON_DATA_ACCESS
    internal const FileAttributes RecallOnOpen = (FileAttributes)0x40000;
    internal const FileAttributes RecallOnDataAccess = (FileAttributes)0x400000;

    private const uint SfDataless = 0x40000000;

    // struct stat of macOS (64-bit inodes, the only one on arm64): st_size at 96, st_flags at 116, 144 bytes
    private const int StatSize = 144;
    private const int SizeOffset = 96;
    private const int BlocksOffset = 104; // st_blocks: 512-byte blocks on the disk
    private const int FlagsOffset = 116;

    /// <summary>macOS: the file or folder is only in the cloud (stat does not download it); false elsewhere or when it cannot be read.</summary>
    public static bool IsDataless(string path) => OperatingSystem.IsMacOS() && Flags(path) is { } flags && (flags & SfDataless) != 0;

    /// <summary>The st_flags of the path itself (not a link's target); null off macOS or when it cannot be read.</summary>
    public static uint? Flags(string path) => Stat(path) is { } stat ? stat.Flags : null;

    /// <summary>The size and flags lstat gives (tests compare the size with the file's to check the offsets).</summary>
    public static (long Size, uint Flags)? Stat(string path) => Read(path) is { } stat ? (stat.Size, stat.Flags) : null;

    /// <summary>
    /// The bytes of the file on the disk (st_blocks × 512) and its size; a download from the cloud fills the first as
    /// it goes (user's request, 20 December 2026: the download ring). Null off macOS or when it cannot be read.
    /// </summary>
    public static (long Allocated, long Size)? Allocation(string path) => Read(path) is { } stat ? (stat.Blocks * 512, stat.Size) : null;

    private static (long Size, long Blocks, uint Flags)? Read(string path)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }
        var buffer = new byte[StatSize];
        try
        {
            if (lstat(System.Text.Encoding.UTF8.GetBytes(path + "\0"), buffer) != 0)
            {
                return null;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
        return (BitConverter.ToInt64(buffer, SizeOffset), BitConverter.ToInt64(buffer, BlocksOffset), BitConverter.ToUInt32(buffer, FlagsOffset));
    }

#pragma warning disable SYSLIB1054 // DllImport: one libc call
    [DllImport("libc", SetLastError = false)]
    private static extern int lstat(byte[] path, [Out] byte[] buffer);
#pragma warning restore SYSLIB1054
}
