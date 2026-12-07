using System.Globalization;
using System.Text;
using System.Text.Json;
using NextCommander.Core.Help;

namespace NextCommander.Core.Ai;

/// <summary>A command the answer may offer to run: its name, what it does and its key (if it has one).</summary>
public sealed record GuideCommand(string Name, string Description, string? Gesture);

/// <summary>A how-to answer: the text, the sections it came from (indexes into those sent) and a command to run.</summary>
public sealed record HowToAnswer(string Answer, IReadOnlyList<int> Sections, string? Command);

/// <summary>
/// The assistant's how-to answers from the user guides (user's request, 5 December 2026): the question goes with the few
/// guide sections that match its words (<see cref="GuideIndex.Search"/>) and the commands they mention; the answer keeps
/// to them and names its sources.
/// </summary>
public static partial class AiTasks
{
    /// <summary>At most this many commands are offered with a question.</summary>
    public const int GuideCommandCount = 40;

    private static readonly JsonElement s_howToSchema = JsonElement.Parse("""
        {
          "type": "object",
          "properties": {
            "answer": { "type": "string" },
            "sections": { "type": "array", "items": { "type": "integer" } },
            "command": { "type": "string" }
          },
          "required": ["answer", "sections", "command"],
          "additionalProperties": false
        }
        """);

    /// <summary>A how-to question with the guide sections found for it and the commands they mention.</summary>
    public static AiRequest HowTo(string question, IReadOnlyList<GuideSection> sections, IReadOnlyList<GuideCommand> commands, string languageName)
    {
        var system = $"""
            You answer questions on using NextCommander, a dual-pane file manager, from the parts of its user guide given
            (numbered). Keep to them: name the keys, menus and windows as they are written there; when they do not answer
            the question, say so in one sentence and do not guess. answer: in {languageName}, short (at most 6 sentences or a
            few steps), plain text without Markdown; keys and menu paths as in the guide (menu names may be translated in
            the program). sections: the numbers of the parts the answer comes from, best first (at most 2). command: the
            name of one command from the list that does what was asked (the user can run it with a button), else "".
            """;
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Question: {question.Trim()}");
        text.AppendLine();
        for (var i = 0; i < sections.Count; i++)
        {
            var s = sections[i];
            var body = s.Text.Length > GuideIndex.SectionLimit ? s.Text[..GuideIndex.SectionLimit] + "\n[... the rest of this part is left out]" : s.Text;
            text.AppendLine(CultureInfo.InvariantCulture, $"[{i + 1}] {s.Place}");
            text.AppendLine(body);
            text.AppendLine();
        }
        if (commands.Count > 0)
        {
            text.AppendLine("Commands:");
            foreach (var c in commands.Take(GuideCommandCount))
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"{c.Name}: {c.Description}{(c.Gesture is { Length: > 0 } g ? $" ({g})" : string.Empty)}");
            }
        }
        return new AiRequest(system, text.ToString().TrimEnd(), s_howToSchema, 1500);
    }

    /// <summary>The answer to <see cref="HowTo"/>: section numbers outside those sent dropped, a command not offered dropped.</summary>
    public static HowToAnswer ReadHowTo(string answer, int sectionCount, IReadOnlyCollection<string> commandNames)
    {
        var root = ParseAnswer(answer);
        var text = root.TryGetProperty("answer", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString()?.Trim() ?? string.Empty : string.Empty;
        var sections = root.TryGetProperty("sections", out var s) && s.ValueKind == JsonValueKind.Array
            ? s.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out _)).Select(x => x.GetInt32() - 1)
                .Where(i => i >= 0 && i < sectionCount).Distinct().Take(2).ToList()
            : [];
        var command = root.TryGetProperty("command", out var c) && c.ValueKind == JsonValueKind.String && c.GetString()?.Trim() is { Length: > 0 } name
            ? commandNames.FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase))
            : null;
        return new HowToAnswer(text, sections, command);
    }

    /// <summary>
    /// The commands the sections mention: by name (nc_...), by their key ("Alt+F7") or by their description ("Find files"
    /// in a section about it); at most <see cref="GuideCommandCount"/>.
    /// </summary>
    public static IReadOnlyList<GuideCommand> CommandsIn(IReadOnlyList<GuideSection> sections, IEnumerable<GuideCommand> commands)
    {
        var all = string.Join("\n", sections.Select(s => s.Title + "\n" + s.Text));
        bool Mentions(string phrase) => phrase.Length >= 3 && WholePhrase(all, phrase);
        return [.. commands
            .Where(c => c.Name.StartsWith("nc_", StringComparison.Ordinal))
            .Select(c => (Command: c, Rank: all.Contains(c.Name, StringComparison.OrdinalIgnoreCase) ? 0
                : c.Gesture is { Length: > 0 } g && Mentions(g) ? 1
                : c.Description.Split(' ').Length >= 2 && Mentions(c.Description.TrimEnd('.', '…').Replace("...", string.Empty, StringComparison.Ordinal).Trim()) ? 2
                : 9))
            .Where(x => x.Rank < 9)
            .OrderBy(x => x.Rank)
            .Select(x => x.Command)
            .DistinctBy(c => c.Name)
            .Take(GuideCommandCount)];
    }

    /// <summary>Whether <paramref name="phrase"/> stands in the text as a whole (not inside a longer word or key).</summary>
    private static bool WholePhrase(string text, string phrase)
    {
        for (var at = text.IndexOf(phrase, StringComparison.OrdinalIgnoreCase); at >= 0; at = text.IndexOf(phrase, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var before = at == 0 || !(char.IsLetterOrDigit(text[at - 1]) || text[at - 1] == '+');
            var end = at + phrase.Length;
            var after = end >= text.Length || !(char.IsLetterOrDigit(text[end]) || text[end] == '+');
            if (before && after)
            {
                return true;
            }
        }
        return false;
    }
}
