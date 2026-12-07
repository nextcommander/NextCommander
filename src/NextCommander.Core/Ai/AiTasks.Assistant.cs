using System.Globalization;
using System.Text;
using System.Text.Json;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Ai;

/// <summary>What the assistant sees of the window: the two panels' folders, the selection and the active folder's names.</summary>
/// <param name="History">The conversation's last turns ("User: ..." / "Assistant: ..."), so "that file" can be resolved.</param>
public sealed record AssistantContext(string ActiveFolder, string OtherFolder, string ActiveSide, int SelectedCount,
    IReadOnlyList<VfsEntry> Entries, DateTime Now, IReadOnlyList<string>? History = null);

/// <summary>The assistant (user's request, 29 November 2026): a request in words becomes a plan the program carries out.</summary>
public static partial class AiTasks
{
    /// <summary>At most this many names of the active folder go with a request.</summary>
    public const int AssistantEntryCount = 300;

    private static readonly JsonElement s_assistantSchema = JsonElement.Parse("""
        {
          "type": "object",
          "properties": {
            "intent": { "type": "string", "enum": ["answer", "help", "select", "go", "sort", "view", "biggest", "space", "oldVersions",
              "compare", "newFolder", "delete", "move", "copy", "zip", "rename", "undo", "howTo", "organize", "unknown"] },
            "topic": { "type": "string" },
            "reply": { "type": "string" },
            "useSelection": { "type": "boolean" },
            "source": { "type": "string" },
            "destination": { "type": "string" },
            "groups": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "names": { "type": "array", "items": { "type": "string" } },
                  "pick": { "type": "string", "enum": ["none", "largest", "smallest", "newest", "oldest"] },
                  "pickCount": { "type": "integer" },
                  "dateField": { "type": "string", "enum": ["modified", "created"] },
                  "extensions": { "type": "array", "items": { "type": "string" } },
                  "kindName": { "type": "string" },
                  "nameContains": { "type": "string" },
                  "minSizeBytes": { "type": "integer" },
                  "maxSizeBytes": { "type": "integer" },
                  "olderThanDays": { "type": "integer" },
                  "newerThanDays": { "type": "integer" },
                  "beforeYear": { "type": "integer" },
                  "inYear": { "type": "integer" }
                },
                "required": ["names", "pick", "pickCount", "dateField", "extensions", "kindName", "nameContains", "minSizeBytes", "maxSizeBytes",
                  "olderThanDays", "newerThanDays", "beforeYear", "inYear"],
                "additionalProperties": false
              }
            },
            "sortBy": { "type": "string", "enum": ["none", "name", "extension", "size", "date"] },
            "view": { "type": "string", "enum": ["none", "brief", "full", "thumbnails"] },
            "name": { "type": "string" },
            "renameKind": { "type": "string", "enum": ["none", "replace", "datePrefix", "lower", "upper"] },
            "renameFind": { "type": "string" },
            "renameReplace": { "type": "string" }
          },
          "required": ["intent", "topic", "reply", "useSelection", "source", "destination", "groups", "sortBy", "view", "name", "renameKind", "renameFind", "renameReplace"],
          "additionalProperties": false
        }
        """);

    /// <summary>
    /// A request to the file manager's assistant. Only folder paths, file names, sizes and dates go (no contents); the
    /// answer is a plan (<see cref="ReadAssistantPlan"/>) that the program carries out after showing it.
    /// </summary>
    public static AiRequest Assistant(string request, AssistantContext context, string languageName)
    {
        var system = $"""
            You are the assistant of NextCommander, a dual-pane file manager. Turn the user's request (any language, often
            Turkish or English) into one plan as JSON following the schema; the program finds the files, shows them in the
            panel and asks the user before it changes anything. Intents:
            - select: mark files in a folder by conditions. biggest: the largest files. space: free disk space.
              oldVersions: older versions of the same program among installers / archives. compare: the two panels' folders.
            - go: open a folder (destination, or source when only one is named). sort: sortBy. view: brief / full / thumbnails.
            - newFolder (name), delete (to the Recycle Bin), move / copy (destination), zip (name of the archive, optional),
              rename (renameKind: replace renameFind → renameReplace, datePrefix "yyyy-MM-dd name", lower, upper).
            - undo: undo the assistant's last change. help: what you can do. answer: a question about the files you can
              answer from the list given (count, total size, newest ...) — put the answer in reply.
            - howTo: a question on using NextCommander itself ("how do I compare two folders", "where is the dark theme",
              "nasıl ...", "... nerede", "kısayolu ne") — topic: 3-8 English words to look for in its user guide (feature
              names, menu words, synonyms: "synchronize directories compare folders"); the program looks the answer up.
            - organize: put the files of a folder into subfolders ("organize my downloads", "İndirilenler klasörünü düzenle",
              "bu klasörü toparla"; source: the folder) — the program asks for the folders next; "only the pictures", "by
              year" and other wishes stay in the request.
            - unknown: anything else; say briefly in reply what you can do instead.
            Files: either useSelection true (the user means the selected files: "the selected", "these", "them", "seçili",
            "bunları"; also when a file operation names no files, nothing earlier in the conversation names them and some
            are selected) or groups of conditions: a file is taken when it meets every condition of any one group. One
            group for one description; one group per description joined by "and" / "or" / "ve" / "ile" when each has
            conditions of its own ("pdf files of the last 3 days and dmg files over 15 MB" = two groups: pdf + newer than 3
            days; dmg + larger than 15 MB) — never merge such conditions into one group. The conditions of a group: names (exact file names: a file the user or your earlier answer named — "that
            file", "the file", "dosyayı" after you named it — goes here, from the earlier turns); pick ("largest",
            "smallest", "newest", "oldest": only the pickCount (default 1) largest ... of the files that match the other
            conditions, for "the biggest file", "en büyük dosya", "the 3 newest pictures"); extensions (without
            the dot, lower case; kinds: installers exe msi, archives zip rar 7z gz tar iso, pictures jpg jpeg png gif webp heic,
            videos mp4 mkv mov avi webm, music mp3 flac wav m4a ogg, documents pdf doc docx txt md xlsx odt epub) with kindName
            the kind's English name ("Installers"); nameContains (a word of the names); sizes in bytes (1 MB = 1048576);
            ages in days (a month = 30, a year = 365); beforeYear / inYear; dateField: "created" when the user says created /
            made / oluşturulan / yaratılan, else "modified" (changed, downloaded, saved, or no word). Unused: "" / 0 / [] /
            "none" / false; groups [] when no condition. Never use useSelection with names or pick.
            source: "" for the active panel's folder, "other" for the other panel's, or a folder path (the folder the files
            are in: keep the earlier turn's folder when the user refers to a file from it); destination: "" when none,
            "other" for "the other panel", "same" for a copy in the same folder ("aynı dizinde kopyasını oluştur",
            "duplicate it"), or a path as the user wrote it (C:\x, D:\Archive). Known places:
            Downloads, Documents, Desktop, home — give them as the words "Downloads", "Documents", "Desktop", "home".
            topic: "" unless howTo.
            reply: one short sentence in {languageName} saying what you understood (not that it is done).
            """;
        var text = new StringBuilder();
        if (context.History is { Count: > 0 } history)
        {
            text.AppendLine("Earlier in this conversation:");
            foreach (var line in history)
            {
                text.AppendLine(line);
            }
            text.AppendLine();
        }
        text.AppendLine(CultureInfo.InvariantCulture, $"Request: {request.Trim()}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Today: {context.Now:yyyy-MM-dd}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Active panel ({context.ActiveSide}): {context.ActiveFolder}, {context.SelectedCount} selected");
        text.AppendLine(CultureInfo.InvariantCulture, $"Other panel: {context.OtherFolder}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Files of the active folder (name | size | last change){(context.Entries.Count > AssistantEntryCount ? $", the first {AssistantEntryCount} of {context.Entries.Count}" : string.Empty)}:");
        foreach (var e in context.Entries.Take(AssistantEntryCount))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{e.Name}{(e.IsDirectory ? "/" : string.Empty)} | {(e.IsDirectory ? "folder" : Human(e.Size))} | {e.LastWriteTime:yyyy-MM-dd}");
        }
        return new AiRequest(system, text.ToString().TrimEnd(), s_assistantSchema, 3000);
    }

    /// <summary>The plan of an answer to <see cref="Assistant"/>; throws <see cref="AiException"/> when it is not one.</summary>
    public static AssistantPlan ReadAssistantPlan(string answer)
    {
        var root = ParseAnswer(answer);
        string? Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s.Trim() : null;
        string? Choice(string name) => Text(name) is { } s && s != "none" ? s : null;
        var intent = Text("intent") is { } i && Enum.TryParse<AssistantIntent>(i, ignoreCase: true, out var parsed) ? parsed : AssistantIntent.Unknown;
        // the groups of conditions; an answer of the earlier form keeps one group's fields at the top
        var groups = root.TryGetProperty("groups", out var groupList) && groupList.ValueKind == JsonValueKind.Array
            ? [.. groupList.EnumerateArray().Where(g => g.ValueKind == JsonValueKind.Object).Select(ReadCriteria)]
            : new List<FileCriteria> { ReadCriteria(root) };
        var filter = new FileFilter(groups);
        var namesOrPick = filter.Groups.Any(g => g.Names.Count > 0 || g.Pick != FilePick.None);
        var source = Text("source");
        var destination = Text("destination");
        return new AssistantPlan
        {
            Intent = intent,
            Reply = Text("reply") ?? string.Empty,
            // names / pick say which files: the selection is not meant then (a model sometimes sets both)
            UseSelection = root.TryGetProperty("useSelection", out var sel) && sel.ValueKind == JsonValueKind.True && !namesOrPick,
            Source = source is null or "active" ? null : source,
            Destination = destination,
            Criteria = filter,
            SortBy = Choice("sortBy"),
            View = Choice("view"),
            Name = Text("name"),
            Rename = Choice("renameKind") is { } r && Enum.TryParse<AssistantRename>(r, ignoreCase: true, out var kind) ? kind : AssistantRename.None,
            RenameFind = root.TryGetProperty("renameFind", out var f) && f.ValueKind == JsonValueKind.String && f.GetString() is { Length: > 0 } find ? find : null,
            RenameReplace = root.TryGetProperty("renameReplace", out var rr) && rr.ValueKind == JsonValueKind.String ? rr.GetString() : null,
            Topic = Text("topic"),
        };
    }

    /// <summary>One group of conditions of an assistant's answer.</summary>
    private static FileCriteria ReadCriteria(JsonElement e)
    {
        string? Text(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s.Trim() : null;
        long? Number(string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n > 0 ? n : null;
        int? Small(string name) => Number(name) is { } n && n <= 100_000 ? (int)n : null;
        List<string> Strings(string name, Func<string, string> clean) => e.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? [.. list.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => clean(x.GetString() ?? string.Empty)).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)]
            : [];
        var extensions = Strings("extensions", x => x.Trim().TrimStart('.').ToLowerInvariant());
        var pick = Text("pick") is { } pk && pk != "none" && Enum.TryParse<FilePick>(pk, ignoreCase: true, out var kind) ? kind : FilePick.None;
        return new FileCriteria
        {
            Names = Strings("names", x => x.Trim()),
            Pick = pick,
            PickCount = pick == FilePick.None ? 1 : (int)Math.Min(Number("pickCount") ?? 1, 1000),
            DateField = string.Equals(Text("dateField"), "created", StringComparison.OrdinalIgnoreCase) ? FileDateField.Created : FileDateField.Modified,
            Extensions = extensions,
            KindName = extensions.Count > 0 ? Text("kindName") : null,
            NameContains = Text("nameContains"),
            MinSize = Number("minSizeBytes"),
            MaxSize = Number("maxSizeBytes"),
            OlderThanDays = Small("olderThanDays"),
            NewerThanDays = Small("newerThanDays"),
            BeforeYear = Small("beforeYear") is { } b and > 1900 ? b : null,
            InYear = Small("inYear") is { } y and > 1900 ? y : null,
        };
    }
}
