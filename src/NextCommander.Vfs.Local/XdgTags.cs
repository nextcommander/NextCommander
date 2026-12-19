using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using NextCommander.Core.Tags;
using NextCommander.Core.Vfs;

namespace NextCommander.Vfs.Local;

/// <summary>
/// The desktop's tags on Linux (user's request, 19 December 2026), as Finder's on macOS: the tags of a local file live
/// in its extended attribute <c>user.xdg.tags</c> (freedesktop's common attributes: the names joined by commas), which
/// KDE's Dolphin and Baloo read and write, so both show the same tags and they go along with any copy or move. A file
/// system without user attributes (FAT, some network shares) keeps its tags in tags.json (<see cref="Handles"/>).
/// </summary>
public sealed class XdgTags : IFileTagSource
{
    public const string AttributeName = "user.xdg.tags";

    private const int NoData = 61; // ENODATA: the file has no such attribute
    private const int NotSupported = 95; // ENOTSUP / EOPNOTSUPP: the file system has no user attributes

    private static readonly byte[] s_name = Encoding.UTF8.GetBytes(AttributeName + "\0");

    /// <summary>The tags live in the files on this system (Linux), or the tests' attributes are set.</summary>
    public bool Supported => AttributesOverride is not null || OperatingSystem.IsLinux();

    /// <summary>Tests: the files' attributes (path → value; a path missing = no attribute), in place of the system's.</summary>
    public ConcurrentDictionary<string, string>? AttributesOverride { get; set; }

    /// <summary>Tests: the folders whose file system has no user attributes.</summary>
    public Func<string, bool>? NoAttributesOverride { get; set; }

    /// <summary>Tests: the paths a Baloo search would give, in place of baloosearch.</summary>
    public Func<string, IReadOnlyList<string>>? SearchOverride { get; set; }

    // whether a folder's file system takes user attributes, asked once per folder
    private readonly ConcurrentDictionary<string, bool> _folders = new(StringComparer.Ordinal);

    public bool Handles(VfsPath path)
    {
        if (!Supported || !path.IsLocal || Path.GetDirectoryName(path.Path) is not { } folder)
        {
            return false;
        }
        if (_folders.TryGetValue(folder, out var takes))
        {
            return takes;
        }
        if (_folders.Count > 4096)
        {
            _folders.Clear();
        }
        takes = NoAttributesOverride is { } none ? !none(folder) : TakesAttributes(folder);
        _folders[folder] = takes;
        return takes;
    }

    public IReadOnlyList<string> Read(VfsPath path) => Parse(ReadAttribute(path.Path));

    public bool Write(VfsPath path, IReadOnlyList<string> tags) => Handles(path) && WriteAttribute(path.Path, Format(tags));

    public void Copy(VfsPath from, VfsPath to)
    {
        if (Handles(from) && Handles(to) && ReadAttribute(from.Path) is { Length: > 0 } value)
        {
            WriteAttribute(to.Path, value);
        }
    }

    public IReadOnlyList<VfsPath> PathsWith(string tag)
    {
        var paths = SearchOverride?.Invoke(tag) ?? (OperatingSystem.IsLinux() ? Baloo(tag) : []);
        // Baloo answers by words: keep the files that really have the tag
        return [.. paths.Where(p => p.Length > 0).Select(VfsPath.Local)
            .Where(p => Read(p).Contains(tag, StringComparer.OrdinalIgnoreCase))];
    }

    /// <summary>The tags of an attribute's value: the names between commas, empty ones and repeats left out.</summary>
    public static IReadOnlyList<string> Parse(string? value) =>
        string.IsNullOrEmpty(value)
            ? []
            : [.. value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The attribute's value of the tags (a comma inside a name cannot be kept: it becomes a space); empty = none.</summary>
    public static string Format(IReadOnlyList<string> tags) =>
        string.Join(',', tags.Select(t => t.Replace(',', ' ').Trim()).Where(t => t.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase));

    private string? ReadAttribute(string path)
    {
        if (AttributesOverride is { } attributes)
        {
            return attributes.GetValueOrDefault(path);
        }
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }
        try
        {
            var file = Utf8(path);
            var size = lgetxattr(file, s_name, null, 0);
            if (size <= 0)
            {
                return null;
            }
            var buffer = new byte[size];
            var read = lgetxattr(file, s_name, buffer, (nuint)buffer.Length);
            return read <= 0 ? null : Encoding.UTF8.GetString(buffer, 0, (int)read).TrimEnd('\0');
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private bool WriteAttribute(string path, string value)
    {
        if (AttributesOverride is { } attributes)
        {
            if (value.Length == 0)
            {
                attributes.TryRemove(path, out _);
            }
            else
            {
                attributes[path] = value;
            }
            return true;
        }
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }
        try
        {
            var file = Utf8(path);
            if (value.Length == 0)
            {
                return lremovexattr(file, s_name) == 0 || Marshal.GetLastPInvokeError() == NoData;
            }
            var data = Encoding.UTF8.GetBytes(value);
            return lsetxattr(file, s_name, data, (nuint)data.Length, 0) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>The folder's file system takes user attributes: reading one gives "no such attribute", not "not supported".</summary>
    private static bool TakesAttributes(string folder)
    {
        try
        {
            if (lgetxattr(Utf8(folder), s_name, null, 0) >= 0)
            {
                return true;
            }
            var error = Marshal.GetLastPInvokeError();
            return error != NotSupported;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>The files KDE's Baloo knows with the tag (baloosearch; empty without it or after 10 seconds).</summary>
    private static List<string> Baloo(string tag)
    {
        try
        {
            var start = new ProcessStartInfo("baloosearch") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            start.ArgumentList.Add("tags:" + tag);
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
            return [.. output.Result.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(p => p.StartsWith('/'))];
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return [];
        }
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text + "\0");

#pragma warning disable SYSLIB1054 // DllImport: three calls of libc
    [DllImport("libc", SetLastError = true)]
    private static extern nint lgetxattr(byte[] path, byte[] name, byte[]? value, nuint size);

    [DllImport("libc", SetLastError = true)]
    private static extern int lsetxattr(byte[] path, byte[] name, byte[] value, nuint size, int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int lremovexattr(byte[] path, byte[] name);
#pragma warning restore SYSLIB1054
}
