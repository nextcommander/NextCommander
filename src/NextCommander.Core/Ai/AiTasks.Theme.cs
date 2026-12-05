using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NextCommander.Core.Ai;

/// <summary>A color theme the AI made from a description: its name, the look and the colors by key ("#RRGGBB").</summary>
public sealed record ThemeSuggestion(string Name, bool Dark, IReadOnlyDictionary<string, string> Colors, string Reply);

/// <summary>
/// A color theme from a description (user's request, 5 December 2026: "navy, high-contrast dark theme"): the theme keys
/// with what they color go with the description; the theme editor applies the answer, fixes what is hard to read and
/// shows it in its preview before anything is saved.
/// </summary>
public static partial class AiTasks
{
    private static readonly JsonElement s_themeSchema = JsonElement.Parse("""
        {
          "type": "object",
          "properties": {
            "name": { "type": "string" },
            "dark": { "type": "boolean" },
            "colors": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": { "key": { "type": "string" }, "color": { "type": "string" } },
                "required": ["key", "color"],
                "additionalProperties": false
              }
            },
            "reply": { "type": "string" }
          },
          "required": ["name", "dark", "colors", "reply"],
          "additionalProperties": false
        }
        """);

    /// <summary>A request for a theme; <paramref name="keys"/> are the theme keys and what they color.</summary>
    public static AiRequest DescribeTheme(string description, IReadOnlyList<(string Key, string Description)> keys, string languageName)
    {
        var system = $"""
            You design color themes for NextCommander, a dual-pane file manager. From the user's description make one
            theme: dark true for a dark look (light text on dark backgrounds), false for a light one; colors as "#RRGGBB"
            for the keys listed (only those keys; every background with its text, the accent, the file list, menus, tabs
            and the Lister at least; a key left out follows the look). Keep text readable: contrast at least 4.5:1 with its
            background (7:1 when the user asks for high contrast); selected and cursor rows must stand out from the list.
            name: a short theme name in {languageName}. reply: one short sentence in {languageName} about the theme.
            """;
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Description: {description.Trim()}");
        text.AppendLine("Keys (key: what it colors):");
        foreach (var (key, what) in keys)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{key}: {what}");
        }
        return new AiRequest(system, text.ToString().TrimEnd(), s_themeSchema, 4000);
    }

    /// <summary>The theme of an answer to <see cref="DescribeTheme"/>: unknown keys and colors that are not "#RRGGBB" / "#AARRGGBB" dropped.</summary>
    public static ThemeSuggestion ReadTheme(string answer, IReadOnlyCollection<string> keys)
    {
        var root = ParseAnswer(answer);
        if (!root.TryGetProperty("colors", out var colors) || colors.ValueKind != JsonValueKind.Array)
        {
            throw new AiException("The answer has no colors.");
        }
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in colors.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object))
        {
            var key = item.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String ? keys.FirstOrDefault(n => n.Equals(k.GetString()?.Trim(), StringComparison.OrdinalIgnoreCase)) : null;
            var color = item.TryGetProperty("color", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()?.Trim() : null;
            if (key is not null && color is not null && HexColor().IsMatch(color))
            {
                result[key] = color.ToUpperInvariant();
            }
        }
        if (result.Count == 0)
        {
            throw new AiException("The answer has no colors.");
        }
        string Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()?.Trim() ?? string.Empty : string.Empty;
        var dark = root.TryGetProperty("dark", out var d) && d.ValueKind == JsonValueKind.True;
        return new ThemeSuggestion(Text("name"), dark, result, Text("reply"));
    }

    [GeneratedRegex("^#([0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")]
    private static partial Regex HexColor();
}
