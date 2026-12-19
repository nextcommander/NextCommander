using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NextCommander.Platform.Windows;

/// <summary>
/// OneDrive's "Always keep on this device" and "Free up space" (user's request, 19 December 2026), as Explorer does them
/// for every Cloud Files client (OneDrive, Dropbox, Google Drive, iCloud for Windows): the pinned / unpinned attributes
/// (attrib +P -U / -P +U, a folder with everything inside), which the client follows in the background. A file is kept
/// by a client when it is a cloud placeholder: a reparse point with the IO_REPARSE_TAG_CLOUD tag.
/// </summary>
public static partial class WindowsCloudFiles
{
    private const uint ReparsePoint = 0x400;
    private const uint CloudTag = 0x9000001A; // IO_REPARSE_TAG_CLOUD; IO_REPARSE_TAG_CLOUD_1 ... _F differ in bits 12-15
    private const uint CloudTagMask = 0xFFFF0FFF;

    /// <summary>The file or folder is a placeholder of a cloud client.</summary>
    public static bool IsInCloud(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }
        var handle = FindFirstFileW(path.TrimEnd('\\'), out var data);
        if (handle == -1)
        {
            return false;
        }
        FindClose(handle);
        return IsCloudPlaceholder(data.FileAttributes, data.Reserved0);
    }

    /// <summary>A placeholder's attributes and reparse tag (FindFirstFile's dwReserved0).</summary>
    public static bool IsCloudPlaceholder(uint attributes, uint reparseTag) =>
        (attributes & ReparsePoint) != 0 && (reparseTag & CloudTagMask) == CloudTag;

    /// <summary>Always keep on this device: the client downloads it; the error, or null.</summary>
    public static string? Download(string path) => Attrib(path, "+P", "-U");

    /// <summary>Free up space: the client keeps it in the cloud only; the error, or null.</summary>
    public static string? RemoveDownload(string path) => Attrib(path, "-P", "+U");

    /// <summary>attrib's arguments for a file, or a folder and everything in it.</summary>
    public static IReadOnlyList<IReadOnlyList<string>> AttribCalls(string path, bool isFolder, string pin, string unpin) =>
        isFolder
            ? [[pin, unpin, path.TrimEnd('\\')], [pin, unpin, path.TrimEnd('\\') + "\\*", "/S", "/D"]]
            : [[pin, unpin, path]];

    private static string? Attrib(string path, string pin, string unpin)
    {
        var program = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "attrib.exe");
        foreach (var arguments in AttribCalls(path, Directory.Exists(path), pin, unpin))
        {
            var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }
            try
            {
                using var process = Process.Start(start);
                if (process is null)
                {
                    return "attrib did not start.";
                }
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(120_000))
                {
                    process.Kill();
                    return "attrib did not finish.";
                }
                var said = (error.Result + output.Result).Trim();
                if (process.ExitCode != 0 || said.Length > 0)
                {
                    return said.Length > 0 ? said : "attrib ended with " + process.ExitCode + ".";
                }
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                return e.Message;
            }
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct FindData
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint Reserved0;
        public uint Reserved1;
        public fixed char FileName[260];
        public fixed char AlternateFileName[14];
    }

    [LibraryImport("kernel32.dll", EntryPoint = "FindFirstFileW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint FindFirstFileW(string fileName, out FindData data);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FindClose(nint handle);
}
