using System.Globalization;
using System.Text;
using System.Text.Json;

namespace NextCommander.Core.Ai;

/// <summary>A subfolder of an organizing plan and the files that go into it (indexes into the files sent).</summary>
public sealed record OrganizeGroup(string Folder, IReadOnlyList<int> Files);

/// <summary>An organizing plan: the subfolders with their files, and the AI's note.</summary>
public sealed record OrganizePlan(IReadOnlyList<OrganizeGroup> Groups, string Reply);

/// <summary>
/// Organizing a folder (user's request, 5 December 2026: "organize my downloads"): the files' names, sizes, dates and
/// kinds and the subfolders already there go; the AI puts the files into subfolders (by kind, or by what belongs
/// together: a project, invoices, a trip), the program shows the plan as a tree and moves the files when asked.
/// </summary>
public static partial class AiTasks
{
    /// <summary>At most this many files are planned at once.</summary>
    public const int OrganizeFileCount = 300;

    /// <summary>A subfolder name longer than this is refused.</summary>
    public const int OrganizeNameLength = 60;

    private static readonly JsonElement s_organizeSchema = JsonElement.Parse("""
        {
          "type": "object",
          "properties": {
            "folders": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": { "name": { "type": "string" }, "files": { "type": "array", "items": { "type": "integer" } } },
                "required": ["name", "files"],
                "additionalProperties": false
              }
            },
            "reply": { "type": "string" }
          },
          "required": ["folders", "reply"],
          "additionalProperties": false
        }
        """);

    private static readonly (string Kind, string[] Extensions)[] s_kinds =
    [
        ("installer", ["exe", "msi", "msix", "dmg", "pkg", "deb", "rpm", "appimage", "apk"]),
        ("archive", ["zip", "rar", "7z", "gz", "tgz", "tar", "xz", "bz2", "zst"]),
        ("disk image", ["iso", "img", "vhd", "vhdx", "vmdk"]),
        ("picture", ["jpg", "jpeg", "png", "gif", "webp", "heic", "bmp", "tif", "tiff", "svg", "raw", "cr2", "nef", "arw", "dng"]),
        ("video", ["mp4", "mkv", "mov", "avi", "webm", "m4v", "wmv"]),
        ("music", ["mp3", "flac", "wav", "m4a", "ogg", "aac", "opus"]),
        ("document", ["pdf", "doc", "docx", "odt", "rtf", "txt", "md", "epub", "pages"]),
        ("spreadsheet", ["xls", "xlsx", "ods", "csv", "tsv", "numbers"]),
        ("presentation", ["ppt", "pptx", "odp", "key"]),
        ("code", ["cs", "js", "ts", "py", "java", "c", "cpp", "h", "go", "rs", "rb", "php", "sh", "ps1", "json", "xml", "yaml", "yml", "html", "css", "sql"]),
        ("font", ["ttf", "otf", "woff", "woff2"]),
        ("torrent", ["torrent"]),
    ];

    /// <summary>The kind of a file by its extension ("installer", "picture" ...); "other" when unknown.</summary>
    public static string KindOf(string name)
    {
        var extension = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        return s_kinds.FirstOrDefault(k => k.Extensions.Contains(extension)).Kind ?? "other";
    }

    /// <summary>A request for subfolders for the files of a folder.</summary>
    public static AiRequest OrganizeFolder(string request, string folder, IReadOnlyList<VfsEntryInfo> files, IReadOnlyList<string> subfolders, string languageName)
    {
        var system = $"""
            You organize the files of a folder of a file manager into subfolders. Make a few clear folders (usually 3 to 10)
            named in {languageName} as a person would ("Installers", "Invoices", "Screenshots", "Trip to Rome 2026"): by
            kind, or by what belongs together when names or dates show it (a project, a trip, invoices, one program's
            versions). Use a subfolder already there when it fits (its exact name). Every file goes into at most one
            folder; leave a file out when it fits nowhere. Folder names: no slashes, no path, at most {OrganizeNameLength}
            characters. Follow the user's wishes in the request (only pictures, by year ...). folders: name and the file
            numbers. reply: one short sentence in {languageName} on how you grouped them.
            """;
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Request: {request.Trim()}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Folder: {folder}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Subfolders already there: {(subfolders.Count == 0 ? "none" : string.Join(", ", subfolders))}");
        text.AppendLine("Files (number. name | kind | size | last change):");
        for (var i = 0; i < files.Count && i < OrganizeFileCount; i++)
        {
            var f = files[i];
            text.AppendLine(CultureInfo.InvariantCulture, $"{i + 1}. {f.Name} | {KindOf(f.Name)} | {Human(f.Size)} | {f.LastWriteTime:yyyy-MM-dd}");
        }
        return new AiRequest(system, text.ToString().TrimEnd(), s_organizeSchema, Math.Min(8000, 600 + 12 * Math.Min(files.Count, OrganizeFileCount)));
    }

    /// <summary>
    /// The plan of an answer to <see cref="OrganizeFolder"/>: names checked (no path, no "." / "..", not too long; the
    /// same name twice is one folder, a subfolder already there keeps its spelling), every file in one folder at most,
    /// folders without files dropped.
    /// </summary>
    public static OrganizePlan ReadOrganizePlan(string answer, int fileCount, IReadOnlyList<string> subfolders)
    {
        var root = ParseAnswer(answer);
        if (!root.TryGetProperty("folders", out var folders) || folders.ValueKind != JsonValueKind.Array)
        {
            throw new AiException("The answer has no folders.");
        }
        var invalid = Path.GetInvalidFileNameChars().Concat(['/', '\\', ':', '*', '?', '"', '<', '>', '|']).ToHashSet();
        var groups = new List<(string Name, List<int> Files)>();
        var taken = new HashSet<int>();
        foreach (var item in folders.EnumerateArray().Where(f => f.ValueKind == JsonValueKind.Object))
        {
            var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()?.Trim().TrimEnd('.').Trim() : null;
            if (string.IsNullOrEmpty(name) || name is "." or ".." || name.Length > OrganizeNameLength || name.Any(invalid.Contains))
            {
                continue;
            }
            name = subfolders.FirstOrDefault(s => s.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? name;
            var group = groups.FirstOrDefault(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (group.Name is null)
            {
                group = (name, []);
                groups.Add(group);
            }
            if (item.TryGetProperty("files", out var ids) && ids.ValueKind == JsonValueKind.Array)
            {
                foreach (var id in ids.EnumerateArray())
                {
                    if (id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var number) && number >= 1 && number <= fileCount && taken.Add(number - 1))
                    {
                        group.Files.Add(number - 1);
                    }
                }
            }
        }
        var reply = root.TryGetProperty("reply", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()?.Trim() ?? string.Empty : string.Empty;
        return new OrganizePlan([.. groups.Where(g => g.Files.Count > 0).Select(g => new OrganizeGroup(g.Name, g.Files))], reply);
    }
}

/// <summary>What the organizing request needs of a file: its name, size and last change.</summary>
public sealed record VfsEntryInfo(string Name, long Size, DateTime LastWriteTime);
