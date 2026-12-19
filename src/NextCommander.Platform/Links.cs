using System.Diagnostics;
using System.Runtime.InteropServices;

namespace NextCommander.Platform;

/// <summary>The kinds of link <see cref="Links.Create"/> makes.</summary>
public enum LinkKind
{
    /// <summary>A symbolic link holding the target's full path.</summary>
    Symbolic,

    /// <summary>A symbolic link holding the way from the link's folder to the target (moves with both).</summary>
    SymbolicRelative,

    /// <summary>A second name of the same file (files only, the same disk).</summary>
    Hard,

    /// <summary>Windows: a junction to a folder (no administrator rights or Developer Mode needed).</summary>
    Junction,
}

/// <summary>
/// Creating links (user's request, 19 December 2026): symbolic links (absolute or relative), hard links and, on
/// Windows, junctions. Windows makes symbolic links only for administrators or with Developer Mode on
/// (<see cref="NeedsPrivilege"/>); a junction needs neither.
/// </summary>
public static partial class Links
{
    /// <summary>The kinds that can link to <paramref name="target"/> on this system.</summary>
    public static IReadOnlyList<LinkKind> KindsFor(bool targetIsFolder) =>
        [LinkKind.Symbolic, LinkKind.SymbolicRelative, .. targetIsFolder ? (OperatingSystem.IsWindows() ? [LinkKind.Junction] : Array.Empty<LinkKind>()) : [LinkKind.Hard]];

    /// <summary>What a symbolic link of the kind holds: the full path, or the way from the link's folder.</summary>
    public static string LinkText(LinkKind kind, string link, string target) =>
        kind == LinkKind.SymbolicRelative
            ? Path.GetRelativePath(Path.GetDirectoryName(Path.GetFullPath(link))!, Path.GetFullPath(target))
            : Path.GetFullPath(target);

    /// <summary>Makes <paramref name="link"/> pointing at <paramref name="target"/>; an <see cref="IOException"/> says why not.</summary>
    public static void Create(LinkKind kind, string link, string target)
    {
        if (Path.Exists(link))
        {
            throw new IOException($"{Path.GetFileName(link)} is there already.");
        }
        var isFolder = Directory.Exists(target);
        switch (kind)
        {
            case LinkKind.Symbolic or LinkKind.SymbolicRelative:
                try
                {
                    if (isFolder)
                    {
                        Directory.CreateSymbolicLink(link, LinkText(kind, link, target));
                    }
                    else
                    {
                        File.CreateSymbolicLink(link, LinkText(kind, link, target));
                    }
                }
                catch (Exception e) when (OperatingSystem.IsWindows() && NeedsPrivilege(e))
                {
                    throw new IOException(isFolder
                        ? "Windows makes symbolic links only for administrators or with Developer Mode on (Settings > System > For developers). A junction works without them."
                        : "Windows makes symbolic links only for administrators or with Developer Mode on (Settings > System > For developers).", e);
                }
                break;
            case LinkKind.Hard when isFolder:
                throw new IOException("A hard link can only be made to a file.");
            case LinkKind.Hard:
                HardLink(link, target);
                break;
            case LinkKind.Junction when !OperatingSystem.IsWindows() || !isFolder:
                throw new IOException("A junction can only be made to a folder, on Windows.");
            case LinkKind.Junction:
                Junction(link, target);
                break;
        }
    }

    /// <summary>Windows' "a required privilege is not held" (ERROR_PRIVILEGE_NOT_HELD, 1314).</summary>
    private static bool NeedsPrivilege(Exception e) =>
        e is UnauthorizedAccessException || (e is IOException io && (io.HResult & 0xFFFF) == 1314);

    private static void HardLink(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            if (!CreateHardLinkW(link, target, IntPtr.Zero))
            {
                throw new IOException(Marshal.GetLastPInvokeErrorMessage());
            }
        }
        else if (link_unix(target, link) != 0)
        {
            var error = Marshal.GetLastPInvokeError();
            throw new IOException(error == 18 ? "A hard link must be on the same disk as its file." : Marshal.GetPInvokeErrorMessage(error));
        }
    }

    private static void Junction(string link, string target)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe"))
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var argument in new[] { "/c", "mklink", "/J", link, Path.GetFullPath(target) })
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start) ?? throw new IOException("cmd did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit(30_000);
        if (process.ExitCode != 0)
        {
            throw new IOException((error.Result + output.Result).Trim() is { Length: > 0 } said ? said : "mklink ended with " + process.ExitCode + ".");
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLinkW(string link, string target, IntPtr security);

    [LibraryImport("libc", EntryPoint = "link", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int link_unix(string target, string link);
}
