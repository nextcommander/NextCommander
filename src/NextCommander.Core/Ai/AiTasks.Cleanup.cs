using System.Globalization;
using System.Text;
using System.Text.Json;
using NextCommander.Core.Compare;

namespace NextCommander.Core.Ai;

/// <summary>A folder offered to <see cref="AiTasks.FindCleanupFolders"/>: its path as shown, its size and files, its last change.</summary>
public sealed record CleanupFolder(string Path, long Size, long Files, DateTime Modified);

/// <summary>A folder the AI takes for build output, a cache and the like: why, in the program's language.</summary>
public sealed record CleanupFinding(string Path, string Kind, string Reason);

/// <summary>
/// Tidying up (user's request, 29 November 2026): folders that are probably build output or caches (Folder sizes,
/// Duplicate files), and the risks of a synchronize plan in plain words. The AI only points out; deleting stays the user's.
/// </summary>
public static partial class AiTasks
{
    /// <summary>At most this many folders go in one request (the largest).</summary>
    public const int CleanupFolderCount = 200;

    /// <summary>The kinds of folders the AI may name.</summary>
    public static readonly string[] CleanupKinds = ["Build", "Cache", "Temp", "Logs", "Packages", "Trash"];

    private static readonly JsonElement s_cleanupSchema = JsonElement.Parse("""
        {
          "type": "object",
          "properties": {
            "findings": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "path": { "type": "string" },
                  "kind": { "type": "string", "enum": ["Build", "Cache", "Temp", "Logs", "Packages", "Trash"] },
                  "reason": { "type": "string" }
                },
                "required": ["path", "kind", "reason"],
                "additionalProperties": false
              }
            }
          },
          "required": ["findings"],
          "additionalProperties": false
        }
        """);

    /// <summary>
    /// Which of <paramref name="folders"/> are probably build output, caches, temporary files, logs, downloaded packages
    /// or a trash: things that can be made again or are not needed. The reasons in <paramref name="languageName"/>.
    /// </summary>
    public static AiRequest FindCleanupFolders(IReadOnlyList<CleanupFolder> folders, string languageName)
    {
        var system = $"""
            You help a user of a file manager free disk space. From a list of folders (path, size, number of files, last
            change) name those that are almost certainly build output, caches, temporary files, logs, downloaded packages
            or dependencies, or a trash: things a program makes again or that are not needed, such as bin and obj of a
            .NET project, node_modules, target, build, dist, __pycache__, .gradle, .cache, Temp, browser caches,
            DerivedData, .nuget/packages. Kinds: Build, Cache, Temp, Logs, Packages, Trash.
            Never name a folder that may hold the user's own work or data (documents, pictures, source code, mail,
            settings, databases, backups, a project's root, a whole user or system folder). When unsure, leave it out.
            Name the folder itself, not its parent nor its subfolders; use the paths exactly as given. The reason: one
            short phrase in {languageName} (what made the folder and whether it comes back, e.g. "build output of a .NET
            project; rebuilt when the project is built"). Answer only with JSON following the schema; an empty list when
            there is nothing.
            """;
        var text = new StringBuilder("Folders (path | size | files | last change):\n");
        foreach (var f in folders.Take(CleanupFolderCount))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{f.Path} | {Human(f.Size)} | {f.Files:N0} | {f.Modified:yyyy-MM-dd}");
        }
        return new AiRequest(system, text.ToString().TrimEnd(), s_cleanupSchema, 6000);
    }

    /// <summary>
    /// The findings of an answer to <see cref="FindCleanupFolders"/>: only folders that were asked, each once, none inside
    /// another one found (the outer one is enough).
    /// </summary>
    public static IReadOnlyList<CleanupFinding> ReadCleanupFindings(string answer, IReadOnlyList<CleanupFolder> folders)
    {
        var root = ParseAnswer(answer);
        if (!root.TryGetProperty("findings", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            throw new AiException("The answer was not the expected options. Try describing it differently.");
        }
        var asked = folders.Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        var found = new List<CleanupFinding>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object
                && item.TryGetProperty("path", out var p) && p.GetString() is { } path && asked.Contains(path)
                && item.TryGetProperty("kind", out var k) && k.GetString() is { } kind && CleanupKinds.Contains(kind)
                && found.All(f => f.Path != path))
            {
                found.Add(new CleanupFinding(path, kind, item.TryGetProperty("reason", out var r) ? r.GetString() ?? string.Empty : string.Empty));
            }
        }
        static bool Inside(string path, string folder) =>
            path.Length > folder.Length && path.StartsWith(folder, StringComparison.Ordinal) && path[folder.Length] is '/' or '\\';
        return [.. found.Where(f => !found.Any(o => Inside(f.Path, o.Path)))];
    }

    private static string Human(long bytes) =>
        bytes switch
        {
            >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0", CultureInfo.InvariantCulture) + " GB",
            >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.0", CultureInfo.InvariantCulture) + " MB",
            >= 1L << 10 => (bytes / (double)(1L << 10)).ToString("0.0", CultureInfo.InvariantCulture) + " KB",
            _ => bytes.ToString(CultureInfo.InvariantCulture) + " B",
        };

    // ---------------------------------------------------------------- the risks of a synchronize plan

    /// <summary>At most this many examples of each kind of risk go with the summary.</summary>
    public const int SyncRiskExamples = 25;

    /// <summary>
    /// The facts of a synchronize plan that can lose data, counted here (exact) with examples: deleted files (for good
    /// or to the Recycle Bin), files overwritten by an older or a much smaller one, files that differ at the same time,
    /// a file against a folder. Only relative paths, sizes and dates leave the computer. The AI sums them up in plain
    /// words in <paramref name="languageName"/>; null when nothing in the plan can lose data.
    /// </summary>
    public static AiRequest? SyncRisks(IReadOnlyList<SyncItem> work, bool toTrash, string languageName)
    {
        static string Side(VfsEntrySummary s) => $"{Human(s.Size)}, {s.Modified:yyyy-MM-dd HH:mm}";
        var groups = new List<(string Title, List<string> Lines, long Bytes)>();
        void Group(string title, IEnumerable<SyncItem> items, Func<SyncItem, string> line, Func<SyncItem, long> bytes)
        {
            var list = items.ToList();
            if (list.Count > 0)
            {
                groups.Add(($"{title}: {list.Count:N0}", [.. list.Take(SyncRiskExamples).Select(line)], list.Sum(bytes)));
            }
        }
        var files = work.Where(i => !i.IsDirectory).ToList();
        var deletes = files.Where(i => i.Action is SyncAction.DeleteLeft or SyncAction.DeleteRight).ToList();
        Group(toTrash ? "Files deleted (to the Recycle Bin / trash)" : "Files deleted for good (not to the Recycle Bin)", deletes,
            i => $"{(i.Action == SyncAction.DeleteLeft ? "left" : "right")}: {i.RelativePath} ({Side(Summary(i.Action == SyncAction.DeleteLeft ? i.Left : i.Right))})",
            i => (i.Action == SyncAction.DeleteLeft ? i.Left : i.Right)?.Size ?? 0);
        Group("Folders deleted with everything in them", work.Where(i => i.IsDirectory && i.Action is SyncAction.DeleteLeft or SyncAction.DeleteRight),
            i => $"{(i.Action == SyncAction.DeleteLeft ? "left" : "right")}: {i.RelativePath}/", _ => 0);

        static (VfsEntrySummary From, VfsEntrySummary To) Pair(SyncItem i) =>
            i.Action == SyncAction.CopyToRight ? (Summary(i.Left), Summary(i.Right)) : (Summary(i.Right), Summary(i.Left));
        var overwrites = files.Where(i => i.Action is SyncAction.CopyToRight or SyncAction.CopyToLeft && i.Left is not null && i.Right is not null).ToList();
        string Overwrite(SyncItem i)
        {
            var (from, to) = Pair(i);
            return $"{(i.Action == SyncAction.CopyToRight ? "left → right" : "right → left")}: {i.RelativePath} (copied: {Side(from)}; replaced: {Side(to)})";
        }
        Group("Files replaced by an older one", overwrites.Where(i => Pair(i) is var (from, to) && from.Modified < to.Modified), Overwrite, i => Pair(i).To.Size);
        Group("Files replaced by one less than half their size", overwrites.Where(i => Pair(i) is var (from, to) && from.Modified >= to.Modified && from.Size * 2 < to.Size),
            Overwrite, i => Pair(i).To.Size);
        Group("Files with the same time but other contents, one replaced", overwrites.Where(i => i.Status == SyncStatus.Different), Overwrite, i => Pair(i).To.Size);
        Group("A file on one side, a folder of the same name on the other", work.Where(i => i.Status == SyncStatus.TypeMismatch && i.Action != SyncAction.None),
            i => i.RelativePath, _ => 0);
        if (groups.Count == 0)
        {
            return null;
        }

        var system = $"""
            You check a folder synchronization plan of a file manager for the user before it runs. You get the facts that
            can lose data, counted exactly, with examples (relative paths; left and right are the two folders). Sum up the
            risks in plain words in {languageName}: the most serious first (data lost for good, newer files replaced by
            older ones), with the numbers given and a few telling examples, and what to look at or change before
            starting (e.g. turn on the Recycle Bin, check the direction, exclude a folder). Be short: a few sentences or a
            short list, no headings. Do not invent numbers or files; the counts are complete, the examples are not.
            """;
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Operations in the plan: {work.Count:N0} (copies to the right: {work.Count(i => i.Action == SyncAction.CopyToRight):N0}, copies to the left: {work.Count(i => i.Action == SyncAction.CopyToLeft):N0}, deletions: {work.Count(i => i.Action is SyncAction.DeleteLeft or SyncAction.DeleteRight):N0})");
        text.AppendLine(toTrash ? "Deleted files go to the Recycle Bin / trash." : "Deleted files are deleted for good.");
        foreach (var (title, lines, bytes) in groups)
        {
            text.AppendLine().AppendLine(bytes > 0 ? $"{title} ({Human(bytes)})" : title);
            foreach (var line in lines)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"- {line}");
            }
        }
        return new AiRequest(system, text.ToString().TrimEnd(), MaxTokens: 2000);
    }

    private readonly record struct VfsEntrySummary(long Size, DateTime Modified);

    private static VfsEntrySummary Summary(Vfs.VfsEntry? entry) => entry is null ? default : new(entry.Size, entry.LastWriteTime);
}
