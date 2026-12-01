using System.Globalization;
using System.Text.Json;

namespace NextCommander.Core.Ai;

/// <summary>What the editor asks the AI to do with a text.</summary>
public enum EditorAiAction
{
    /// <summary>Rewritten as the user's instruction says.</summary>
    Rewrite,

    /// <summary>Mistakes fixed (spelling and grammar in prose, bugs and syntax in code), nothing else changed.</summary>
    Fix,

    /// <summary>Translated into the program's language.</summary>
    Translate,
}

/// <summary>
/// The F4 editor (user's request, 1 December 2026): the selected text (else the file's) explained, or changed by the AI
/// and shown before it replaces anything. The file's name and the text leave the computer, shown first.
/// </summary>
public static partial class AiTasks
{
    /// <summary>At most this much text goes with an editor request (the answer is about as long).</summary>
    public const int EditorTextChars = 20000;

    private static readonly JsonElement s_editedTextSchema = JsonElement.Parse("""
        {
          "type": "object",
          "properties": {
            "text": { "type": "string" },
            "note": { "type": "string" }
          },
          "required": ["text", "note"],
          "additionalProperties": false
        }
        """);

    /// <summary>The text with its file and kind, cut at a whole line to <see cref="EditorTextChars"/>.</summary>
    private static string EditorText(string name, string language, string text, bool isSelection)
    {
        var head = $"File: {name}\nKind of text: {language}\n" + (isSelection ? "The part the user selected:\n" : "The whole file:\n");
        if (text.Length <= EditorTextChars)
        {
            return head + "\n" + text;
        }
        var cut = text.LastIndexOf('\n', EditorTextChars);
        var part = text[..(cut > EditorTextChars / 2 ? cut : EditorTextChars)];
        return head + string.Create(CultureInfo.InvariantCulture, $"(only the first {part.Length:N0} of {text.Length:N0} characters)\n\n") + part;
    }

    /// <summary>The text explained in <paramref name="languageName"/>: what it is or does, and anything worth noticing.</summary>
    public static AiRequest ExplainText(string name, string language, string text, bool isSelection, string languageName) =>
        new($"""
            You explain a text a user selected in a text editor. For code or configuration: what it does, step by step
            where that helps, and problems you see (bugs, risks). For prose: what it says and anything unclear. Be short
            and concrete; quote the parts you talk about. Answer in {languageName}.
            """,
            EditorText(name, language, text, isSelection), MaxTokens: 2500);

    /// <summary>
    /// The text changed by <paramref name="action"/> (<paramref name="instruction"/> for a rewrite); the answer is JSON
    /// with the new text and a short note (<see cref="ReadEditedText"/>).
    /// </summary>
    public static AiRequest EditText(string name, string language, string text, bool isSelection, EditorAiAction action,
        string? instruction, string languageName)
    {
        var task = action switch
        {
            EditorAiAction.Fix => """
                Fix the mistakes in it: spelling, grammar and punctuation in prose; bugs and syntax errors in code or
                configuration. Change nothing else: keep the wording, style, names, formatting and comments.
                """,
            EditorAiAction.Translate => $"""
                Translate it into {languageName}. Keep its structure: line breaks, indentation, lists, markup, code, names
                and numbers stay as they are; in code translate only comments and texts meant for people.
                """,
            _ => $"""
                Change it as the user asks: "{instruction?.Trim()}". Change only what that needs.
                """,
        };
        var system = $"""
            You edit a text in a text editor. {task}
            Keep the text's line breaks and indentation style (tabs or spaces) and do not wrap it in a code fence. Answer
            only with JSON following the schema: "text" is the complete new text that replaces the one sent (not a
            diff, nothing left out), "note" one short sentence in {languageName} about what you changed ("" when nothing).
            """;
        return new AiRequest(system, EditorText(name, language, text, isSelection), s_editedTextSchema, 16000);
    }

    /// <summary>The new text and the note of an answer to <see cref="EditText"/>; line ends made <paramref name="newLine"/>.</summary>
    public static (string Text, string Note) ReadEditedText(string answer, string newLine)
    {
        var root = ParseAnswer(answer);
        string Field(string field) => root.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? string.Empty : string.Empty;
        var text = Field("text");
        if (text.Length == 0)
        {
            throw new AiException("The answer had no text.");
        }
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        if (newLine != "\n")
        {
            text = text.Replace("\n", newLine, StringComparison.Ordinal);
        }
        return (text, Field("note").Trim());
    }
}
