using System.Globalization;
using System.Text;
using System.Text.Json;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Ai;

/// <summary>What the assistant sees of the window: the two panels' folders, the selection and the active folder's names.</summary>
public sealed record AssistantContext(string ActiveFolder, string OtherFolder, string ActiveSide, int SelectedCount,
    IReadOnlyList<VfsEntry> Entries, DateTime Now);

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
              "compare", "newFolder", "delete", "move", "copy", "zip", "rename", "undo", "unknown"] },
            "reply": { "type": "string" },
            "useSelection": { "type": "boolean" },
            "source": { "type": "string" },
            "destination": { "type": "string" },
            "extensions": { "type": "array", "items": { "type": "string" } },
            "kindName": { "type": "string" },
            "nameContains": { "type": "string" },
            "minSizeBytes": { "type": "integer" },
            "maxSizeBytes": { "type": "integer" },
            "olderThanDays": { "type": "integer" },
            "newerThanDays": { "type": "integer" },
            "beforeYear": { "type": "integer" },
            "inYear": { "type": "integer" },
            "sortBy": { "type": "string", "enum": ["none", "name", "extension", "size", "date"] },
            "view": { "type": "string", "enum": ["none", "brief", "full", "thumbnails"] },
            "name": { "type": "string" },
            "renameKind": { "type": "string", "enum": ["none", "replace", "datePrefix", "lower", "upper"] },
            "renameFind": { "type": "string" },
            "renameReplace": { "type": "string" }
          },
          "required": ["intent", "reply", "useSelection", "source", "destination", "extensions", "kindName", "nameContains", "minSizeBytes",
            "maxSizeBytes", "olderThanDays", "newerThanDays", "beforeYear", "inYear", "sortBy", "view", "name", "renameKind", "renameFind", "renameReplace"],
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
            - unknown: anything else; say briefly in reply what you can do instead.
            Files: either useSelection true (the user means the selected files: "the selected", "these", "them", "seçili",
            "bunları"; also when a file operation names no files and some are selected) or conditions: extensions (without
            the dot, lower case; kinds: installers exe msi, archives zip rar 7z gz tar iso, pictures jpg jpeg png gif webp heic,
            videos mp4 mkv mov avi webm, music mp3 flac wav m4a ogg, documents pdf doc docx txt md xlsx odt epub) with kindName
            the kind's English name ("Installers"); nameContains (a word of the names); sizes in bytes (1 MB = 1048576);
            ages in days (a month = 30, a year = 365); beforeYear / inYear. Unused: "" / 0 / [] / "none" / false.
            source: "" for the active panel's folder, "other" for the other panel's, or a folder path; destination: ""
            when none, "other" for "the other panel", or a path as the user wrote it (C:\x, D:\Archive). Known places:
            Downloads, Documents, Desktop, home — give them as the words "Downloads", "Documents", "Desktop", "home".
            reply: one short sentence in {languageName} saying what you understood (not that it is done).
            """;
        var text = new StringBuilder();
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
        long? Number(string name) => root.TryGetProperty(name, out var v) && v.TryGetInt64(out var n) && n > 0 ? n : null;
        int? Small(string name) => Number(name) is { } n && n <= 100_000 ? (int)n : null;
        string? Choice(string name) => Text(name) is { } s && s != "none" ? s : null;
        var intent = Text("intent") is { } i && Enum.TryParse<AssistantIntent>(i, ignoreCase: true, out var parsed) ? parsed : AssistantIntent.Unknown;
        var extensions = root.TryGetProperty("extensions", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(x => x.GetString()?.Trim().TrimStart('.').ToLowerInvariant()).Where(x => !string.IsNullOrEmpty(x)).Distinct().Select(x => x!).ToList()
            : [];
        var source = Text("source");
        var destination = Text("destination");
        return new AssistantPlan
        {
            Intent = intent,
            Reply = Text("reply") ?? string.Empty,
            UseSelection = root.TryGetProperty("useSelection", out var sel) && sel.ValueKind == JsonValueKind.True,
            Source = source is null or "active" ? null : source,
            Destination = destination,
            Criteria = new FileCriteria
            {
                Extensions = extensions,
                KindName = extensions.Count > 0 ? Text("kindName") : null,
                NameContains = Text("nameContains"),
                MinSize = Number("minSizeBytes"),
                MaxSize = Number("maxSizeBytes"),
                OlderThanDays = Small("olderThanDays"),
                NewerThanDays = Small("newerThanDays"),
                BeforeYear = Small("beforeYear") is { } b and > 1900 ? b : null,
                InYear = Small("inYear") is { } y and > 1900 ? y : null,
            },
            SortBy = Choice("sortBy"),
            View = Choice("view"),
            Name = Text("name"),
            Rename = Choice("renameKind") is { } r && Enum.TryParse<AssistantRename>(r, ignoreCase: true, out var kind) ? kind : AssistantRename.None,
            RenameFind = root.TryGetProperty("renameFind", out var f) && f.ValueKind == JsonValueKind.String && f.GetString() is { Length: > 0 } find ? find : null,
            RenameReplace = root.TryGetProperty("renameReplace", out var rr) && rr.ValueKind == JsonValueKind.String ? rr.GetString() : null,
        };
    }
}
