using System.Globalization;

namespace NextCommander.Platform.Trash;

/// <summary>
/// Where the items the program moved into the macOS Trash came from (user's report, 20 December 2026: Restore and
/// Ctrl+Z of a delete did nothing, as macOS keeps the original places only for Finder's own moves). One line per item:
/// the time (UTC ticks), the path in the Trash and the original path, separated by tabs. Entries whose item has left
/// the Trash are dropped when the file is read.
/// </summary>
public static class MacTrashOrigins
{
    /// <summary>The most entries kept (the oldest go first).</summary>
    public const int MaxEntries = 5_000;

    private static readonly Lock s_lock = new();

    /// <summary>The file (the program sets it into its settings folder); null: Application Support/NextCommander.</summary>
    public static string? FilePath { get; set; }

    private static string PathOfFile => FilePath ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NextCommander", "trash-origins.txt");

    /// <summary>One item moved into the Trash.</summary>
    public sealed record Entry(string Trashed, string Original, DateTime DeletedUtc);

    /// <summary>Records that <paramref name="original"/> is now <paramref name="trashed"/>.</summary>
    public static void Add(string trashed, string original)
    {
        lock (s_lock)
        {
            var entries = Read().Where(e => e.Trashed != trashed).ToList();
            entries.Add(new Entry(trashed, original, DateTime.UtcNow));
            Write(entries.Count > MaxEntries ? entries[^MaxEntries..] : entries);
        }
    }

    /// <summary>The entry of the item at <paramref name="trashed"/>, or null.</summary>
    public static Entry? Find(string trashed)
    {
        lock (s_lock)
        {
            return Read().LastOrDefault(e => e.Trashed == trashed);
        }
    }

    /// <summary>The entries whose item is still in the Trash.</summary>
    public static IReadOnlyList<Entry> All()
    {
        lock (s_lock)
        {
            var entries = Read();
            var present = entries.Where(e => Path.Exists(e.Trashed)).ToList();
            if (present.Count != entries.Count)
            {
                Write(present);
            }
            return present;
        }
    }

    /// <summary>Forgets the item at <paramref name="trashed"/> (put back or deleted).</summary>
    public static void Remove(string trashed)
    {
        lock (s_lock)
        {
            var entries = Read();
            var left = entries.Where(e => e.Trashed != trashed).ToList();
            if (left.Count != entries.Count)
            {
                Write(left);
            }
        }
    }

    private static List<Entry> Read()
    {
        var result = new List<Entry>();
        try
        {
            if (!File.Exists(PathOfFile))
            {
                return result;
            }
            foreach (var line in File.ReadAllLines(PathOfFile))
            {
                var parts = line.Split('\t');
                if (parts.Length == 3 && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
                    && ticks > 0 && ticks <= DateTime.MaxValue.Ticks && parts[1].Length > 0 && parts[2].Length > 0)
                {
                    result.Add(new Entry(parts[1], parts[2], new DateTime(ticks, DateTimeKind.Utc)));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // nothing known
        }
        return result;
    }

    private static void Write(IReadOnlyList<Entry> entries)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(PathOfFile)!);
            var temp = PathOfFile + ".tmp";
            File.WriteAllLines(temp, entries
                .Where(e => !e.Trashed.Contains('\t') && !e.Original.Contains('\t') && !e.Trashed.Contains('\n') && !e.Original.Contains('\n'))
                .Select(e => string.Create(CultureInfo.InvariantCulture, $"{e.DeletedUtc.Ticks}\t{e.Trashed}\t{e.Original}")));
            File.Move(temp, PathOfFile, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the item is in the Trash all the same; only Restore will not know its place
        }
    }
}
