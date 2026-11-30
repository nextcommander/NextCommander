using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NextCommander.Core.Rename;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Ai;

/// <summary>
/// The two first AI tasks (user's request, 28 November 2026): a rename rule described in words becomes the Multi-Rename
/// options, and a connection error is explained in plain words. Each builds the request (what leaves the computer is
/// only <see cref="AiRequest.User"/>, shown before it is sent) and reads the answer.
/// </summary>
public static partial class AiTasks
{
    /// <summary>The language the answer should be in ("Turkish", "English" ...), from the program's language.</summary>
    public static string LanguageName(string code) =>
        code switch
        {
            "tr" => "Turkish",
            "de" => "German",
            "es" => "Spanish",
            "fr" => "French",
            "zh" => "Simplified Chinese",
            _ => CultureInfo.GetCultureInfo(code) is { EnglishName: { Length: > 0 } name } && !name.StartsWith("Unknown", StringComparison.Ordinal) ? name : "English",
        };

    // ---------------------------------------------------------------- the rename rule

    /// <summary>At most this many of the selected names go with a rename rule (enough to show the pattern).</summary>
    public const int RenameSampleCount = 20;

    private const string RenameSystem = """
        You turn a rename rule that a user describes in words into the options of a file manager's multi-rename tool.
        Answer only with the options as JSON following the schema. The options:
        - nameMask: the new name without the extension. Placeholders in square brackets:
          [N] the old name; [N3] its 3rd character; [N2-5] characters 2 to 5; [N2,3] 3 characters from the 2nd;
          [N-3] the last 3 characters; [N2-] from the 2nd to the end; [N-3,2] 2 characters starting 3 from the end;
          [E] the old extension; [A] the old name with its extension;
          [C] a counter (start, step and digits below; [C:5] five digits; [C10+2:3] from 10, step 2, three digits);
          [P] the parent folder's name; [G] the grandparent folder's name; [S] the size in bytes;
          date and time of the file's last change: [Y] year with 4 digits, [y] 2 digits, [M] month, [D] day,
          [h] hour, [m] minute, [s] second; letters can be joined: [YMD] gives 20261128, [hms] gives 153012.
          Any other text is copied as it is; [[ and ]] give literal brackets.
        - extensionMask: the new extension without the dot, with the same placeholders; "[E]" keeps it, "" removes it.
        - search / replace: text replaced in the new name after the masks (empty search: no replacing).
          searchIsRegex: search is a .NET regular expression and replace may use $1, \U...\E (upper) and \L...\E (lower).
          With searchIsRegex false, "a|b" searches for a or b.
          searchCaseSensitive, replaceFirstOnly (only the first match), searchIncludesExtension (search in name.ext).
        - case: Unchanged, Lower, Upper, FirstUpper (first letter of the whole name) or Title (each word).
        - counterStart, counterStep, counterDigits: the counter of [C].
        Keep everything the user did not ask for at its neutral value: nameMask "[N]", extensionMask "[E]", empty search
        and replace, false switches, case Unchanged, counter 1 / 1 / 1. Use the example names to get the pattern right.
        """;

    private static readonly JsonElement s_renameSchema = JsonElement.Parse("""
        {
          "type": "object",
          "properties": {
            "nameMask": { "type": "string" },
            "extensionMask": { "type": "string" },
            "search": { "type": "string" },
            "replace": { "type": "string" },
            "searchIsRegex": { "type": "boolean" },
            "searchCaseSensitive": { "type": "boolean" },
            "replaceFirstOnly": { "type": "boolean" },
            "searchIncludesExtension": { "type": "boolean" },
            "case": { "type": "string", "enum": ["Unchanged", "Lower", "Upper", "FirstUpper", "Title"] },
            "counterStart": { "type": "integer" },
            "counterStep": { "type": "integer" },
            "counterDigits": { "type": "integer" }
          },
          "required": ["nameMask", "extensionMask", "search", "replace", "searchIsRegex", "searchCaseSensitive",
            "replaceFirstOnly", "searchIncludesExtension", "case", "counterStart", "counterStep", "counterDigits"],
          "additionalProperties": false
        }
        """);

    /// <summary>A rename rule: the description and the first selected names with their dates go out.</summary>
    public static AiRequest RenameRule(string description, IReadOnlyList<VfsEntry> entries)
    {
        var text = new StringBuilder();
        text.Append("Rule: ").AppendLine(description.Trim()).AppendLine();
        text.AppendLine(CultureInfo.InvariantCulture, $"Example files ({Math.Min(entries.Count, RenameSampleCount)} of {entries.Count}; name | last change):");
        foreach (var entry in entries.Take(RenameSampleCount))
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{entry.Name} | {entry.LastWriteTime:yyyy-MM-dd HH:mm:ss}");
        }
        return new AiRequest(RenameSystem, text.ToString().TrimEnd(), s_renameSchema, MaxTokens: 2000);
    }

    /// <summary>The options of an answer (the counter kept in range, an invalid regular expression refused).</summary>
    public static MultiRenameOptions ReadRenameOptions(string answer)
    {
        JsonElement root;
        try
        {
            root = JsonElement.Parse(answer);
        }
        catch (JsonException ex)
        {
            throw new AiException("The answer was not the expected options. Try describing the rule differently.", ex);
        }
        string Text(string name, string fallback) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? fallback : fallback;
        bool Flag(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        long Number(string name, long fallback) => root.TryGetProperty(name, out var v) && v.TryGetInt64(out var n) ? n : fallback;
        var options = new MultiRenameOptions
        {
            NameMask = Text("nameMask", "[N]"),
            ExtensionMask = Text("extensionMask", "[E]"),
            Search = Text("search", string.Empty) is { Length: > 0 } search ? search : null,
            Replace = Text("replace", string.Empty) is { Length: > 0 } replace ? replace : null,
            SearchIsRegex = Flag("searchIsRegex"),
            SearchCaseSensitive = Flag("searchCaseSensitive"),
            ReplaceFirstOnly = Flag("replaceFirstOnly"),
            SearchIncludesExtension = Flag("searchIncludesExtension"),
            Case = Enum.TryParse<CaseMode>(Text("case", "Unchanged"), out var mode) ? mode : CaseMode.Unchanged,
            CounterStart = Number("counterStart", 1),
            CounterStep = Number("counterStep", 1) is var step && step != 0 ? step : 1,
            CounterDigits = (int)Math.Clamp(Number("counterDigits", 1), 1, 12),
        };
        if (options.NameMask.Length == 0)
        {
            options.NameMask = "[N]";
        }
        if (options.SearchIsRegex && options.Search is { } pattern)
        {
            try
            {
                _ = new Regex(pattern);
            }
            catch (ArgumentException ex)
            {
                throw new AiException($"The answer had a regular expression that does not work: {pattern}", ex);
            }
        }
        return options;
    }

    // ---------------------------------------------------------------- explaining a connection error

    /// <summary>The end of the connection's log that goes with an explanation (the newest lines matter).</summary>
    public const int ExplainLogChars = 8000;

    /// <summary>
    /// A connection error: the type, the address (no password: <c>ConnectionLog.AddressOf</c>), the error with its
    /// causes and the end of the connection's log. The answer is plain text in <paramref name="languageName"/>.
    /// </summary>
    public static AiRequest ExplainConnectionError(string type, string address, string causes, string? log, string languageName)
    {
        var system = $"""
            You help a user of a file manager whose connection to a server failed. From the error, its causes and the
            connection's log, say in plain words what most probably went wrong and what to change (in the connection's
            settings, on the server, in the network or firewall), most likely cause first. Be short: a few sentences or
            a short list, no headings, no guessing beyond what the text shows; say so when the log does not tell.
            Answer in {languageName}.
            """;
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Connection type: {type}");
        text.AppendLine(CultureInfo.InvariantCulture, $"Address: {address}");
        text.AppendLine().AppendLine("Error and its causes:").AppendLine(causes.Trim());
        if (!string.IsNullOrWhiteSpace(log))
        {
            var tail = log.Length > ExplainLogChars ? log[^ExplainLogChars..] : log;
            var cut = tail.IndexOf('\n', StringComparison.Ordinal);
            if (log.Length > ExplainLogChars && cut >= 0)
            {
                tail = tail[(cut + 1)..]; // from a whole line on
            }
            text.AppendLine().AppendLine("The end of the connection's log:").AppendLine(tail.TrimEnd());
        }
        return new AiRequest(system, text.ToString().TrimEnd(), MaxTokens: 2000);
    }
}
