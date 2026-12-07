using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace NextCommander.Columns;

/// <summary>The kinds of file the photo data is exported as.</summary>
public enum PhotoDataFormat
{
    /// <summary>Readable text: the summary, then every tag by group.</summary>
    Text,
    /// <summary>A table for a spreadsheet: File, Group, Name, Value.</summary>
    Csv,
    /// <summary>For programs: the file, its summary and its tags by group.</summary>
    Json,
}

/// <summary>
/// The photo data of one or more pictures as text to copy or a file to export (user's request, 7 December 2026): plain
/// text, CSV or JSON, with each picture's file name.
/// </summary>
public static class PhotoDetailsExport
{
    /// <summary>The format of a file name's extension (.csv, .json; anything else is text).</summary>
    public static PhotoDataFormat FormatOf(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".csv" => PhotoDataFormat.Csv,
        ".json" => PhotoDataFormat.Json,
        _ => PhotoDataFormat.Text,
    };

    public static string Write(IReadOnlyList<(string File, PhotoDetails Details)> pictures, PhotoDataFormat format) => format switch
    {
        PhotoDataFormat.Csv => Csv(pictures),
        PhotoDataFormat.Json => Json(pictures),
        _ => Text(pictures),
    };

    /// <summary>
    /// The summary lines (their labels through <paramref name="label"/>, the program's language) and every tag by group;
    /// with more than one picture each starts with its file name.
    /// </summary>
    public static string Text(IReadOnlyList<(string File, PhotoDetails Details)> pictures, Func<string, string>? label = null)
    {
        label ??= l => l;
        var text = new StringBuilder();
        foreach (var (file, details) in pictures)
        {
            if (text.Length > 0)
            {
                text.AppendLine();
            }
            if (pictures.Count > 1)
            {
                text.AppendLine(file);
                text.AppendLine(new string('=', Math.Min(60, Math.Max(3, file.Length))));
            }
            foreach (var fact in details.Summary)
            {
                text.Append(label(fact.Label)).Append(": ").AppendLine(fact.Value);
            }
            string? group = null;
            foreach (var tag in details.Tags)
            {
                if (tag.Group != group)
                {
                    group = tag.Group;
                    text.AppendLine().Append('[').Append(group).AppendLine("]");
                }
                text.Append(tag.Name).Append(": ").AppendLine(tag.Value);
            }
        }
        return text.ToString();
    }

    private static string Csv(IReadOnlyList<(string File, PhotoDetails Details)> pictures)
    {
        static string Cell(string value) =>
            value.IndexOfAny([',', '"', '\n', '\r', ';']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
        var text = new StringBuilder("File,Group,Name,Value\r\n");
        foreach (var (file, details) in pictures)
        {
            foreach (var tag in details.Tags)
            {
                text.Append(Cell(file)).Append(',').Append(Cell(tag.Group)).Append(',').Append(Cell(tag.Name)).Append(',').Append(Cell(tag.Value)).Append("\r\n");
            }
        }
        return text.ToString();
    }

    private static string Json(IReadOnlyList<(string File, PhotoDetails Details)> pictures)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            json.WriteStartArray();
            foreach (var (file, details) in pictures)
            {
                json.WriteStartObject();
                json.WriteString("file", file);
                json.WriteStartObject("summary");
                foreach (var fact in details.Summary)
                {
                    json.WriteString(fact.Label, fact.Value);
                }
                json.WriteEndObject();
                json.WriteStartObject("tags");
                foreach (var group in details.Tags.GroupBy(t => t.Group))
                {
                    json.WriteStartObject(group.Key);
                    foreach (var tag in group.DistinctBy(t => t.Name))
                    {
                        json.WriteString(tag.Name, tag.Value);
                    }
                    json.WriteEndObject();
                }
                json.WriteEndObject();
                json.WriteEndObject();
            }
            json.WriteEndArray();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
