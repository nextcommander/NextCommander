using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using NextCommander.Core.Tags;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Local;

/// <summary>
/// Finder's tags (user's request, 19 December 2026): on macOS the tags of a local file live in the file itself
/// (<see cref="FinderTagList.AttributeName"/>), so the program and Finder show the same ones and they go along with any
/// copy or move. A tag the file has keeps its Finder color; a new one gets the color of the program's tag of that name
/// (<see cref="ColorOf"/>), the nearest of Finder's seven.
/// </summary>
public sealed class FinderTags : IFileTagSource
{
    private const int NoFollow = 1; // XATTR_NOFOLLOW: a link's own tags
    private const int NoAttribute = 93; // ENOATTR

    private static readonly byte[] s_name = Encoding.UTF8.GetBytes(FinderTagList.AttributeName + "\0");

    /// <summary>The Finder color of the tags seen on files, by name (a tag the program has no color for is drawn in it).</summary>
    public static ConcurrentDictionary<string, int> SeenColors { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Finder color (1-7) of the program's tag of that name, or 0.</summary>
    public Func<string, int> ColorOf { get; set; } = _ => 0;

    /// <summary>Tests: the paths a Spotlight search would give, in place of mdfind.</summary>
    public Func<string, IReadOnlyList<string>>? SearchOverride { get; set; }

    /// <summary>The tags live in the files on this system (macOS).</summary>
    public static bool Supported => OperatingSystem.IsMacOS();

    public bool Handles(VfsPath path) => Supported && path.IsLocal;

    public IReadOnlyList<string> Read(VfsPath path) => [.. ReadTags(path.Path).Select(t => t.Name)];

    /// <summary>The tags with their colors as the file has them.</summary>
    public static IReadOnlyList<FinderTag> ReadTags(string path)
    {
        if (!Supported)
        {
            return [];
        }
        try
        {
            var file = Utf8(path);
            var size = getxattr(file, s_name, null, 0, 0, NoFollow);
            if (size <= 0)
            {
                return [];
            }
            var buffer = new byte[size];
            var read = getxattr(file, s_name, buffer, (nuint)buffer.Length, 0, NoFollow);
            if (read <= 0)
            {
                return [];
            }
            var tags = FinderTagList.Read(buffer.AsSpan(0, (int)read));
            foreach (var tag in tags.Where(t => t.Color > 0))
            {
                SeenColors[tag.Name] = tag.Color;
            }
            return tags;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return [];
        }
    }

    public bool Write(VfsPath path, IReadOnlyList<string> tags)
    {
        if (!Handles(path))
        {
            return false;
        }
        var old = ReadTags(path.Path);
        var list = tags.Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(name => old.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) is { Name: not null } kept
                ? kept
                : new FinderTag(name, ColorOf(name)))
            .ToList();
        return WriteTags(path.Path, list);
    }

    /// <summary>Sets the tags with their colors; no tags removes the attribute.</summary>
    public static bool WriteTags(string path, IReadOnlyList<FinderTag> tags)
    {
        if (!Supported)
        {
            return false;
        }
        try
        {
            var file = Utf8(path);
            if (tags.Count == 0)
            {
                return removexattr(file, s_name, NoFollow) == 0 || Marshal.GetLastPInvokeError() == NoAttribute;
            }
            var data = FinderTagList.Write(tags);
            foreach (var tag in tags.Where(t => t.Color > 0))
            {
                SeenColors[tag.Name] = tag.Color;
            }
            return setxattr(file, s_name, data, (nuint)data.Length, 0, NoFollow) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    public void Copy(VfsPath from, VfsPath to)
    {
        if (Handles(from) && Handles(to) && ReadTags(from.Path) is { Count: > 0 } tags)
        {
            WriteTags(to.Path, tags);
        }
    }

    public IReadOnlyList<VfsPath> PathsWith(string tag)
    {
        if (!Supported && SearchOverride is null)
        {
            return [];
        }
        var paths = SearchOverride?.Invoke(tag) ?? Spotlight(tag);
        return [.. paths.Where(p => p.Length > 0).Select(VfsPath.Local)];
    }

    /// <summary>The files Spotlight knows with the tag (mdfind; empty when it does not answer within 10 seconds).</summary>
    private static List<string> Spotlight(string tag)
    {
        try
        {
            var start = new ProcessStartInfo("/usr/bin/mdfind") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            start.ArgumentList.Add($"kMDItemUserTags == \"{tag.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)}\"");
            using var process = Process.Start(start);
            if (process is null)
            {
                return [];
            }
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(10_000))
            {
                process.Kill();
                return [];
            }
            return [.. output.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries)];
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return [];
        }
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + "\0");

#pragma warning disable SYSLIB1054 // DllImport: the extended attribute calls of libc
    [DllImport("libc", SetLastError = true)]
    private static extern nint getxattr(byte[] path, byte[] name, byte[]? value, nuint size, uint position, int options);

    [DllImport("libc", SetLastError = true)]
    private static extern int setxattr(byte[] path, byte[] name, byte[] value, nuint size, uint position, int options);

    [DllImport("libc", SetLastError = true)]
    private static extern int removexattr(byte[] path, byte[] name, int options);
#pragma warning restore SYSLIB1054
}
