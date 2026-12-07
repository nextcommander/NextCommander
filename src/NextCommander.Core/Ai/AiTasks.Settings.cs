using System.Globalization;
using System.Text;
using System.Text.Json;

namespace NextCommander.Core.Ai;

/// <summary>A setting of the settings window as the AI sees it: where it is, its name and what it does (English).</summary>
public sealed record SettingEntry(string Page, string Group, string Label, string? Description);

/// <summary>The settings the AI found for a request in words, and its short note.</summary>
public sealed record SettingMatches(IReadOnlyList<int> Indexes, string Reply);

/// <summary>
/// The settings window's search in plain words (user's request, 5 December 2026: "deleted files not to the Recycle Bin"
/// finds the setting). Only the settings' names, pages and descriptions go with the request; nothing is changed.
/// </summary>
public static partial class AiTasks
{
    /// <summary>At most this many settings are pointed at.</summary>
    public const int SettingMatchCount = 3;

    private static readonly JsonElement s_settingsSchema = JsonElement.Parse("""
        {
          "type": "object",
          "properties": {
            "ids": { "type": "array", "items": { "type": "integer" } },
            "reply": { "type": "string" }
          },
          "required": ["ids", "reply"],
          "additionalProperties": false
        }
        """);

    /// <summary>A request for the settings that do what <paramref name="request"/> says (any language).</summary>
    public static AiRequest FindSettings(string request, IReadOnlyList<SettingEntry> settings, string languageName)
    {
        var system = $"""
            You help the user find a setting of NextCommander, a dual-pane file manager. The user describes what they want
            in their own words (any language). From the numbered list of settings (page › group › name: description),
            give in ids the numbers of the settings that do it, best first, at most {SettingMatchCount}; [] when none
            does. Only numbers from the list. reply: one short sentence in {languageName}: which setting to change and
            how ("turn on ...", "choose ... in ..."), or that there is no such setting.
            """;
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"Request: {request.Trim()}");
        text.AppendLine("Settings:");
        for (var i = 0; i < settings.Count; i++)
        {
            var s = settings[i];
            var description = string.IsNullOrWhiteSpace(s.Description) ? string.Empty : ": " + s.Description!.ReplaceLineEndings(" ").Trim();
            text.AppendLine(CultureInfo.InvariantCulture, $"{i + 1}. {s.Page.Replace("/", " › ", StringComparison.Ordinal)} › {s.Group} › {s.Label}{description}");
        }
        return new AiRequest(system, text.ToString().TrimEnd(), s_settingsSchema, 1000);
    }

    /// <summary>
    /// The settings of an answer to <see cref="FindSettings"/> as indexes into the list sent (0-based; numbers outside it
    /// and repeats dropped, at most <see cref="SettingMatchCount"/>).
    /// </summary>
    public static SettingMatches ReadSettingMatches(string answer, int settingCount)
    {
        var root = ParseAnswer(answer);
        var indexes = root.TryGetProperty("ids", out var ids) && ids.ValueKind == JsonValueKind.Array
            ? ids.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Number && x.TryGetInt32(out _)).Select(x => x.GetInt32() - 1)
                .Where(i => i >= 0 && i < settingCount).Distinct().Take(SettingMatchCount).ToList()
            : [];
        var reply = root.TryGetProperty("reply", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString()?.Trim() ?? string.Empty : string.Empty;
        return new SettingMatches(indexes, reply);
    }
}
