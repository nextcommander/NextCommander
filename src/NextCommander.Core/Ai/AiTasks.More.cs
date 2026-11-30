using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using NextCommander.Core.Search;

namespace NextCommander.Core.Ai;

/// <summary>
/// Three more AI tasks (user's request, 29 November 2026): a search described in words fills in Find files, translations
/// suggested for the language editor, and the differences of two versions explained in plain words.
/// </summary>
public static partial class AiTasks
{
    // ---------------------------------------------------------------- a search in words

    private const string SearchSystem = """
        You turn a file search that a user describes in words into the search options of a file manager's
        "Find files" tool. Answer only with the options as JSON following the schema. The options:
        - nameMask: file name patterns separated by spaces, with * and ?; folders to leave out after a | ending in a
          path separator, e.g. "*.pdf *.docx | node_modules\ bin\". "*" for any name. With nameIsRegex true it is one
          .NET regular expression matched against the name instead.
        - kind: Files, Directories or Both.
        - containingText: text the files must contain ("" for no content search); caseSensitive, wholeWords,
          contentIsRegex (a .NET regular expression); notContaining: list the files that do NOT contain the text.
        - minSizeBytes / maxSizeBytes: sizes in bytes, 0 for no limit (1 KB = 1024 bytes, 1 MB = 1048576 bytes).
        - modifiedAfter / modifiedBefore: dates of the last change as "yyyy-MM-dd" or "yyyy-MM-dd HH:mm", "" for no
          limit; work relative dates out from today's date given with the request ("last 7 days" = after today minus
          7 days).
        - maxDepth: -1 for all subfolders, 0 for only the folder itself, n for n levels.
        - hidden / readOnly: Any, Yes (must be) or No (must not be).
        - duplicates: None, or Content / NameAndSize / Name to list only duplicate files.
        Keep everything the user did not ask for at its neutral value: nameMask "*", nameIsRegex false, kind Both, empty
        containingText, false switches, sizes 0, empty dates, maxDepth -1, Any, None. Common kinds: documents (*.pdf
        *.doc *.docx *.odt *.rtf *.txt), pictures (*.jpg *.jpeg *.png *.gif *.webp *.heic *.bmp *.tif *.tiff), music
        (*.mp3 *.flac *.m4a *.ogg *.wav), videos (*.mp4 *.mkv *.mov *.avi *.webm), archives (*.zip *.7z *.rar *.tar
        *.gz *.xz).
        """;

    private static readonly JsonElement s_searchSchema = JsonElement.Parse("""
        {
          "type": "object",
          "properties": {
            "nameMask": { "type": "string" },
            "nameIsRegex": { "type": "boolean" },
            "kind": { "type": "string", "enum": ["Files", "Directories", "Both"] },
            "containingText": { "type": "string" },
            "caseSensitive": { "type": "boolean" },
            "wholeWords": { "type": "boolean" },
            "contentIsRegex": { "type": "boolean" },
            "notContaining": { "type": "boolean" },
            "minSizeBytes": { "type": "integer" },
            "maxSizeBytes": { "type": "integer" },
            "modifiedAfter": { "type": "string" },
            "modifiedBefore": { "type": "string" },
            "maxDepth": { "type": "integer" },
            "hidden": { "type": "string", "enum": ["Any", "Yes", "No"] },
            "readOnly": { "type": "string", "enum": ["Any", "Yes", "No"] },
            "duplicates": { "type": "string", "enum": ["None", "Content", "NameAndSize", "Name"] }
          },
          "required": ["nameMask", "nameIsRegex", "kind", "containingText", "caseSensitive", "wholeWords", "contentIsRegex",
            "notContaining", "minSizeBytes", "maxSizeBytes", "modifiedAfter", "modifiedBefore", "maxDepth", "hidden",
            "readOnly", "duplicates"],
          "additionalProperties": false
        }
        """);

    /// <summary>A search described in words; only the description and today's date leave the computer (no folder names).</summary>
    public static AiRequest SearchRule(string description, DateTime now) =>
        new(SearchSystem,
            $"Search: {description.Trim()}\nToday: {now.ToString("yyyy-MM-dd (dddd)", CultureInfo.InvariantCulture)}",
            s_searchSchema, 2000);

    /// <summary>
    /// The options of an answer to <see cref="SearchRule"/>, on top of <paramref name="current"/> (the folders to search
    /// and the switches the description says nothing of, such as the file index, stay); throws <see cref="AiException"/>.
    /// </summary>
    public static SearchOptions ReadSearchOptions(string answer, SearchOptions current)
    {
        var root = ParseAnswer(answer);
        string Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
        bool Flag(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        long Number(string name, long fallback) => root.TryGetProperty(name, out var v) && v.TryGetInt64(out var n) ? n : fallback;
        T Choice<T>(string name, T fallback) where T : struct, Enum => Enum.TryParse<T>(Text(name), out var value) ? value : fallback;
        DateTime? Date(string name)
        {
            var text = Text(name).Trim();
            if (text.Length == 0)
            {
                return null;
            }
            return DateTime.TryParseExact(text, ["yyyy-MM-dd", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss"], CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces, out var date)
                ? date
                : throw new AiException($"The answer had a date that could not be read: {text}");
        }

        var options = current.Clone();
        options.NameMask = Text("nameMask") is { Length: > 0 } mask ? mask.Trim() : "*";
        options.NameIsRegex = Flag("nameIsRegex");
        options.Kind = Choice("kind", SearchItemKind.Both);
        options.ContainingText = Text("containingText") is { Length: > 0 } text ? text : null;
        options.CaseSensitive = Flag("caseSensitive");
        options.WholeWords = Flag("wholeWords");
        options.ContentIsRegex = Flag("contentIsRegex");
        options.NotContaining = Flag("notContaining") && options.ContainingText is not null;
        options.MinSize = Number("minSizeBytes", 0) is > 0 and var min ? min : null;
        options.MaxSize = Number("maxSizeBytes", 0) is > 0 and var max ? max : null;
        options.ModifiedAfter = Date("modifiedAfter");
        options.ModifiedBefore = Date("modifiedBefore");
        options.MaxDepth = (int)Math.Max(-1, Number("maxDepth", -1));
        options.Hidden = Choice("hidden", TriState.Any);
        options.ReadOnly = Choice("readOnly", TriState.Any);
        options.Duplicates = Choice("duplicates", DuplicateMode.None);
        CheckRegex(options.NameIsRegex ? options.NameMask : null);
        CheckRegex(options.ContentIsRegex ? options.ContainingText : null);
        return options;
    }

    private static JsonElement ParseAnswer(string answer)
    {
        try
        {
            var root = JsonElement.Parse(answer);
            return root.ValueKind == JsonValueKind.Object ? root : throw new JsonException();
        }
        catch (JsonException ex)
        {
            throw new AiException("The answer was not the expected options. Try describing it differently.", ex);
        }
    }

    private static void CheckRegex(string? pattern)
    {
        if (pattern is null)
        {
            return;
        }
        try
        {
            _ = new Regex(pattern);
        }
        catch (ArgumentException ex)
        {
            throw new AiException($"The answer had a regular expression that does not work: {pattern}", ex);
        }
    }

    // ---------------------------------------------------------------- translations

    /// <summary>At most this many texts go in one request (the answer has to fit; the next ones with the next press).</summary>
    public const int TranslationBatch = 40;

    private static readonly JsonSerializerOptions s_texts = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true };

    private static readonly JsonElement s_translationSchema = JsonElement.Parse("""
        {
          "type": "object",
          "properties": {
            "translations": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": { "key": { "type": "string" }, "text": { "type": "string" } },
                "required": ["key", "text"],
                "additionalProperties": false
              }
            }
          },
          "required": ["translations"],
          "additionalProperties": false
        }
        """);

    /// <summary>
    /// Translations of the user interface texts of a file manager into <paramref name="languageName"/>
    /// (<paramref name="code"/>); <paramref name="examples"/>: a few texts already translated, for the terms and the tone.
    /// </summary>
    public static AiRequest SuggestTranslations(string languageName, string code, IReadOnlyList<(string Key, string English)> texts,
        IReadOnlyList<(string English, string Translation)> examples)
    {
        var system = $"""
            You translate the user interface texts of NextCommander, a dual-pane file manager, from English into
            {languageName} (language code {code}). Answer only with JSON following the schema: every key given, with its
            translation. Rules:
            - Keep {"{0}"}, {"{1}"} ... exactly (they stand for names and numbers), also format holes like {"{0:N0}"}.
            - Keep key names (Ctrl, Shift, Alt, Enter, F3 ...), file extensions, command names (nc_...) and product names.
            - Menu texts have an access key: an underscore before a letter (_File). Put one underscore before a fitting
              letter of the translation; for languages without Latin letters add it at the end as "(_F)" with the
              English letter.
            - Keep "..." at the end of commands that open a window, line breaks (\n) and the punctuation's role.
            - Use the usual terms of file managers and of the operating system in {languageName}; be short like the
              English. The key tells where a text appears (Menu., Settings., a window's name).
            """;
        var text = new StringBuilder();
        if (examples.Count > 0)
        {
            text.AppendLine("Already translated (follow these terms):");
            foreach (var (english, translation) in examples)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"{english} → {translation}");
            }
            text.AppendLine();
        }
        text.AppendLine("To translate:");
        text.Append(JsonSerializer.Serialize(texts.Select(t => new Dictionary<string, string> { ["key"] = t.Key, ["text"] = t.English }), s_texts));
        return new AiRequest(system, text.ToString(), s_translationSchema, 8000);
    }

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}")]
    private static partial Regex Hole();

    /// <summary>
    /// The translations of an answer to <see cref="SuggestTranslations"/>, only for the keys asked and only those that keep
    /// every placeholder (and a menu text's access key); the others are left out.
    /// </summary>
    public static IReadOnlyDictionary<string, string> ReadTranslations(string answer, IReadOnlyList<(string Key, string English)> texts)
    {
        var root = ParseAnswer(answer);
        var asked = texts.ToDictionary(t => t.Key, t => t.English, StringComparer.Ordinal);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!root.TryGetProperty("translations", out var list) || list.ValueKind != JsonValueKind.Array)
        {
            throw new AiException("The answer was not the expected options. Try describing it differently.");
        }
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("key", out var k) || k.GetString() is not { } key
                || !item.TryGetProperty("text", out var t) || t.GetString() is not { } translation
                || !asked.TryGetValue(key, out var english) || string.IsNullOrWhiteSpace(translation))
            {
                continue;
            }
            var keepsHoles = Hole().Matches(english).All(h => translation.Contains(h.Value, StringComparison.Ordinal));
            var keepsAccessKey = !key.StartsWith("Menu.", StringComparison.Ordinal) || !english.Contains('_', StringComparison.Ordinal)
                || translation.Contains('_', StringComparison.Ordinal);
            if (keepsHoles && keepsAccessKey)
            {
                result[key] = translation;
            }
        }
        return result;
    }

    // ---------------------------------------------------------------- the differences of two versions

    /// <summary>At most this much of the differences (a unified diff) goes with an explanation.</summary>
    public const int ExplainDiffChars = 12000;

    /// <summary>
    /// The differences of two versions of a file (<paramref name="patch"/>: a unified diff, the left file the old one)
    /// explained in plain words in <paramref name="languageName"/>.
    /// </summary>
    public static AiRequest ExplainDifferences(string leftName, string rightName, string patch, string languageName)
    {
        var system = $"""
            You explain to a user of a file manager what changed between two versions of a file, from a unified diff
            (lines starting with - are only in the left / old version, + only in the right / new one). Say in plain words
            what the changes mean (what was added, removed, changed and why it matters), the most important first,
            grouped where they belong together. Be short: a few sentences or a short list; no line-by-line retelling and
            no guessing beyond what the diff shows. Answer in {languageName}.
            """;
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Left (old): {leftName}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Right (new): {rightName}");
        text.AppendLine().AppendLine("Differences:");
        if (patch.Length > ExplainDiffChars)
        {
            var cut = patch.LastIndexOf('\n', ExplainDiffChars);
            text.AppendLine(patch[..(cut > 0 ? cut : ExplainDiffChars)]);
            text.AppendLine(CultureInfo.InvariantCulture, $"(the rest of the differences is left out: {patch.Length - ExplainDiffChars:N0} more characters)");
        }
        else
        {
            text.AppendLine(patch.TrimEnd());
        }
        return new AiRequest(system, text.ToString().TrimEnd(), MaxTokens: 2000);
    }
}
