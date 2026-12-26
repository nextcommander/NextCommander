using System.Diagnostics;
using System.Globalization;
using NextCommander.Platform.Windows;

namespace NextCommander.Platform;

/// <summary>A program that has a file open (or a folder as its working folder).</summary>
public sealed record FileUser(int ProcessId, string Name);

/// <summary>
/// "Who is using it?" (user's request, 19 December 2026): the programs that keep a file or something inside a folder
/// open, so the user can close them before deleting or moving it. Windows asks the Restart Manager (a folder: its files,
/// <see cref="MaxFolderFiles"/> at most), Linux reads /proc (the open files and working folders of the processes the
/// user may see), macOS asks lsof.
/// </summary>
public static class FileUsers
{
    /// <summary>A folder's files given to the Restart Manager at most.</summary>
    public const int MaxFolderFiles = 2_000;

    /// <summary>Tests: the users in place of the system's answer.</summary>
    public static Func<string, IReadOnlyList<FileUser>>? Override { get; set; }

    public static bool Available => Override is not null || OperatingSystem.IsWindows() || OperatingSystem.IsLinux() || OperatingSystem.IsMacOS();

    /// <summary>The programs using <paramref name="path"/> (a file, or anything in a folder), each once, by name.</summary>
    public static IReadOnlyList<FileUser> Of(string path)
    {
        if (Override is { } fake)
        {
            return fake(path);
        }
        var full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar);
        IEnumerable<FileUser> found = OperatingSystem.IsWindows() ? Windows(full)
            : OperatingSystem.IsLinux() ? FromProc("/proc", full, Environment.ProcessId)
            : OperatingSystem.IsMacOS() ? Lsof(full)
            : [];
        return [.. found.DistinctBy(u => u.ProcessId).OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    private static IEnumerable<FileUser> Windows(string full)
    {
        var files = Directory.Exists(full)
            ? Directory.EnumerateFiles(full, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Take(MaxFolderFiles).ToList()
            : [full];
        return FileLocks.Holders(files).Select(h => new FileUser(h.ProcessId, h.Name));
    }

    /// <summary>
    /// Linux: the processes under <paramref name="proc"/> whose open files (fd/*) or working folder (cwd) is
    /// <paramref name="full"/> or inside it; this program itself left out.
    /// </summary>
    public static IEnumerable<FileUser> FromProc(string proc, string full, int self)
    {
        string[] processes;
        try
        {
            processes = Directory.GetDirectories(proc);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            yield break;
        }
        foreach (var process in processes)
        {
            if (!int.TryParse(Path.GetFileName(process), NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id == self)
            {
                continue;
            }
            if (Targets(process).Any(t => IsAtOrIn(t, full)))
            {
                yield return new FileUser(id, NameOf(process));
            }
        }
    }

    private static IEnumerable<string> Targets(string process)
    {
        var links = new List<string>();
        try
        {
            links.AddRange(Directory.GetFileSystemEntries(Path.Combine(process, "fd")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        links.Add(Path.Combine(process, "cwd"));
        foreach (var link in links)
        {
            string? target = null;
            try
            {
                target = new FileInfo(link).LinkTarget;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
            if (target is { Length: > 0 } && target[0] == '/')
            {
                yield return target.EndsWith(" (deleted)", StringComparison.Ordinal) ? target[..^10] : target;
            }
        }
    }

    private static bool IsAtOrIn(string target, string full) =>
        target == full || (target.StartsWith(full, StringComparison.Ordinal) && target.Length > full.Length && target[full.Length] == '/');

    private static string NameOf(string process)
    {
        try
        {
            return File.ReadAllText(Path.Combine(process, "comm")).Trim();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Path.GetFileName(process);
        }
    }

    /// <summary>macOS: lsof's processes (-F pc: "p&lt;pid&gt;" then "c&lt;name&gt;"), a folder with its whole tree (+D).</summary>
    private static IEnumerable<FileUser> Lsof(string full)
    {
        var start = new ProcessStartInfo("/usr/sbin/lsof") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in Directory.Exists(full) ? new[] { "-Fpc", "+D", full } : ["-Fpc", "--", full])
        {
            start.ArgumentList.Add(argument);
        }
        string output;
        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return [];
            }
            var read = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(30_000))
            {
                process.Kill();
                return [];
            }
            output = read.Result;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return [];
        }
        return ParseLsof(output).Where(u => u.ProcessId != Environment.ProcessId);
    }

    /// <summary>lsof -F pc output: a "p" line then its "c" line per process.</summary>
    public static IEnumerable<FileUser> ParseLsof(string output)
    {
        int? id = null;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line[0] == 'p' && int.TryParse(line.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
            {
                id = pid;
            }
            else if (line[0] == 'c' && id is { } current)
            {
                yield return new FileUser(current, line[1..]);
                id = null;
            }
        }
    }
}
