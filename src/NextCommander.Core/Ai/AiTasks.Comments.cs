using System.Globalization;
using System.Text;
using System.Text.Json;

namespace NextCommander.Core.Ai;

/// <summary>
/// A file whose comment (descript.ion) is asked for: its name, size, date, the comment it has, and the start of its text
/// when it is a text file.
/// </summary>
public sealed record CommentFile(string Name, long Size, DateTime LastWriteTime, bool IsDirectory, string? Existing, string? TextStart);

/// <summary>
/// Comments for files suggested by the AI (user's request, 5 December 2026): the names, sizes and dates of the selected
/// files, the first few KB of the text files, and a picture when only one picture is asked for. The user sees the
/// suggestions in a list, changes them and saves the ones kept.
/// </summary>
public static partial class AiTasks
{
    /// <summary>At most this many files in one request.</summary>
    public const int CommentFileCount = 40;

    /// <summary>The start of a text file sent (characters).</summary>
    public const int CommentTextLength = 1500;

    /// <summary>A comment longer than this is cut (descript.ion keeps one line per file).</summary>
    public const int CommentLength = 200;

    private static readonly JsonElement s_commentsSchema = JsonElement.Parse("""
        {
          "type": "object",
          "properties": {
            "comments": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": { "id": { "type": "integer" }, "comment": { "type": "string" } },
                "required": ["id", "comment"],
                "additionalProperties": false
              }
            }
          },
          "required": ["comments"],
          "additionalProperties": false
        }
        """);

    /// <summary>A request for a comment for each file; <paramref name="picture"/> is the one picture asked about (PNG).</summary>
    public static AiRequest SuggestComments(IReadOnlyList<CommentFile> files, string languageName, byte[]? picture = null, string? pictureMediaType = null)
    {
        var system = $"""
            You write short comments for files in a file manager (they are kept in descript.ion and shown next to the
            names). For each numbered file write one line in {languageName}, at most 12 words, saying what the file is or
            holds: from its name, kind, size, date, the start of its text and the picture when given. No file name, no
            size, no quotes, no full stop at the end; plain words a person would write ("Invoice from Acme for October",
            "Installer of 7-Zip 26.02 for 64-bit Windows"). A file that already has a comment: improve it only when it says
            less; keep its meaning. When nothing can be told, write what kind of file it is. comments: one entry per file
            with its id.
            """;
        var text = new StringBuilder();
        text.AppendLine("Files (id. name | size | last change):");
        for (var i = 0; i < files.Count && i < CommentFileCount; i++)
        {
            var f = files[i];
            text.AppendLine(CultureInfo.InvariantCulture,
                $"{i + 1}. {f.Name}{(f.IsDirectory ? "/" : string.Empty)} | {(f.IsDirectory ? "folder" : Human(f.Size))} | {f.LastWriteTime:yyyy-MM-dd}");
            if (!string.IsNullOrWhiteSpace(f.Existing))
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"   comment now: {f.Existing.ReplaceLineEndings(" ")}");
            }
            if (!string.IsNullOrWhiteSpace(f.TextStart))
            {
                var start = f.TextStart.Length > CommentTextLength ? f.TextStart[..CommentTextLength] : f.TextStart;
                text.AppendLine("   text begins:");
                foreach (var line in start.ReplaceLineEndings("\n").Split('\n').Where(l => l.Trim().Length > 0).Take(40))
                {
                    text.AppendLine("   | " + line.TrimEnd());
                }
            }
        }
        if (picture is not null)
        {
            text.AppendLine("The picture is the file's contents.");
        }
        return new AiRequest(system, text.ToString().TrimEnd(), s_commentsSchema, Math.Min(4000, 300 + 60 * files.Count))
        {
            Image = picture,
            ImageMediaType = pictureMediaType ?? "image/png",
        };
    }

    /// <summary>The comments of an answer to <see cref="SuggestComments"/> by index (0-based); empty ones and unknown ids dropped.</summary>
    public static IReadOnlyDictionary<int, string> ReadComments(string answer, int fileCount)
    {
        var root = ParseAnswer(answer);
        var result = new Dictionary<int, string>();
        if (!root.TryGetProperty("comments", out var comments) || comments.ValueKind != JsonValueKind.Array)
        {
            throw new AiException("The answer has no comments.");
        }
        foreach (var item in comments.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object))
        {
            if (item.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var number)
                && number >= 1 && number <= fileCount
                && item.TryGetProperty("comment", out var c) && c.ValueKind == JsonValueKind.String
                && c.GetString()?.ReplaceLineEndings(" ").Trim().Trim('"', '“', '”').TrimEnd('.').Trim() is { Length: > 0 } comment)
            {
                result.TryAdd(number - 1, comment.Length > CommentLength ? comment[..CommentLength].TrimEnd() : comment);
            }
        }
        return result;
    }
}
