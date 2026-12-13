namespace NextCommander.Core.Vfs;

/// <summary>A name from a server, archive or plugin that would leave the folder it is put into.</summary>
public sealed class UnsafeEntryNameException(string name)
    : IOException($"The name '{Printable(name)}' would leave its folder and is not used.")
{
    public string EntryName { get; } = name;

    private static string Printable(string name) => string.Concat(name.Select(c => char.IsControl(c) ? '?' : c));
}

/// <summary>
/// Names that come from another system are data, never paths: one that holds a separator, is "." / "..", is rooted or
/// names a stream or device on this system must not reach a local path.
/// </summary>
public static class EntryNames
{
    private static readonly string[] s_deviceNames =
        ["CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
         "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"];

    /// <summary>A single name of a file or folder.</summary>
    public static bool IsSafe(string? name) => IsSafe(name, OperatingSystem.IsWindows());

    internal static bool IsSafe(string? name, bool windows)
    {
        if (string.IsNullOrEmpty(name) || name is "." or "..")
        {
            return false;
        }
        foreach (var c in name)
        {
            if (c is '/' or '\0' || (windows && c is '\\' or ':'))
            {
                return false;
            }
        }
        if (!windows)
        {
            return true;
        }
        // Windows drops trailing dots and spaces: "..  " and "..." mean ".."
        var core = name.TrimEnd(' ', '.');
        if (core.Length == 0)
        {
            return false;
        }
        var stem = core.Split('.')[0].TrimEnd(' ');
        return !s_deviceNames.Contains(stem, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A relative path of safe names (several levels, for names that keep the folders they came from): no ".." or
    /// "." level, not rooted, no drive or stream form.
    /// </summary>
    public static bool IsSafeRelative(string? path) => IsSafeRelative(path, OperatingSystem.IsWindows());

    internal static bool IsSafeRelative(string? path, bool windows)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }
        var parts = windows ? path.Split('/', '\\') : path.Split('/');
        if (parts[0].Length == 0 && parts.Length > 1)
        {
            return false; // rooted
        }
        foreach (var part in parts)
        {
            if (part.Length == 0 && parts.Length > 1)
            {
                continue; // "a//b"
            }
            if (!IsSafe(part, windows))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>The same check for a path of a server (always "/" levels; a "\" is turned into one like <see cref="VfsPath.Combine"/> does).</summary>
    internal static bool IsSafeRemoteRelative(string path)
    {
        foreach (var part in path.Replace('\\', '/').Split('/'))
        {
            if (part is "." or "..")
            {
                return false;
            }
        }
        return path.Length > 0;
    }

    /// <summary>
    /// A file name for a temp copy of an entry: the last level of the name with what a file name cannot hold replaced.
    /// Never empty, "." or "..".
    /// </summary>
    public static string Leaf(string? name)
    {
        var last = (name ?? string.Empty).Split('/', '\\')[^1];
        var invalid = Path.GetInvalidFileNameChars();
        var clean = string.Concat(last.Select(c => Array.IndexOf(invalid, c) >= 0 || c == ':' ? '_' : c));
        return IsSafe(clean) ? clean : "_" + clean.TrimStart('.', ' ');
    }

    /// <summary>
    /// A name a listing may show: not empty, ".", "..", or holding a "/" or a NUL (and on Windows not made of dots and
    /// spaces only). A "\" or ":" stays visible (S3 keys hold ":"), but <see cref="IsSafe"/> keeps it out of local paths.
    /// </summary>
    public static bool IsListable(string? name) => IsListable(name, OperatingSystem.IsWindows());

    internal static bool IsListable(string? name, bool windows) =>
        !string.IsNullOrEmpty(name) && name is not ("." or "..") && !name.AsSpan().ContainsAny('/', '\0')
        && (!windows || name.TrimEnd(' ', '.').Length > 0);

    /// <summary>The entries a listing may show; <paramref name="dropped"/> hears of each other one.</summary>
    public static IReadOnlyList<VfsEntry> OnlyListable(IReadOnlyList<VfsEntry> entries, Action<VfsEntry>? dropped = null)
    {
        List<VfsEntry>? kept = null;
        for (var i = 0; i < entries.Count; i++)
        {
            if (IsListable(entries[i].Name))
            {
                kept?.Add(entries[i]);
                continue;
            }
            dropped?.Invoke(entries[i]);
            kept ??= [.. entries.Take(i)];
        }
        return kept ?? entries;
    }

    /// <summary>
    /// A symbolic link from another system is recreated here only when it points down from its own folder: a rooted
    /// target or one with a ".." level would let a later copy through it write anywhere.
    /// </summary>
    public static bool IsSafeLinkTarget(string? target)
    {
        if (string.IsNullOrEmpty(target) || target.Contains('\0') || target[0] is '/' or '\\'
            || (target.Length > 1 && target[1] == ':' && char.IsAsciiLetter(target[0])))
        {
            return false;
        }
        return !target.Split('/', '\\').Contains("..");
    }

    /// <summary>A folder's listing for a walk: entries whose names would leave it are left out, as in the panels.</summary>
    public static async Task<IReadOnlyList<VfsEntry>> ListListableAsync(this IFileSystemProvider provider, VfsPath directory, CancellationToken cancellationToken) =>
        OnlyListable(await provider.ListAsync(directory, cancellationToken).ConfigureAwait(false));
}
