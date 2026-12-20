using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NextCommander.Core.Config;

/// <summary>
/// One change of a setting applied with Apply / OK in the configuration (Recently changed): which setting, its value
/// before and after as text, and the value before as JSON so the change can be undone.
/// </summary>
public sealed class SettingChangeRecord
{
    /// <summary>The page of the setting ("Operation/Copy and delete").</summary>
    public string Page { get; set; } = string.Empty;

    /// <summary>The setting's name as written in the code (English).</summary>
    public string Label { get; set; } = string.Empty;

    public string OldText { get; set; } = string.Empty;

    public string NewText { get; set; } = string.Empty;

    /// <summary>
    /// The properties the setting had before, where they differed from the default (a JSON object of the settings'
    /// properties; <see cref="SettingValues.Restore"/> lays it over a fresh settings object).
    /// </summary>
    public string OldJson { get; set; } = "{}";

    public DateTimeOffset Time { get; set; }
}

/// <summary>Comparing and describing the values one setting writes into the settings (the configuration's Changed settings).</summary>
public static class SettingValues
{
    /// <summary>How many changes <see cref="AppSettings.RecentSettingChanges"/> keeps.</summary>
    public const int MaxRecent = 30;

    private static readonly string s_defaultJson = JsonSerializer.Serialize(new AppSettings(), SettingsStore.JsonOptions);

    /// <summary>The settings as a JSON object.</summary>
    public static JsonObject ToJson(AppSettings settings) =>
        JsonSerializer.SerializeToNode(settings, SettingsStore.JsonOptions)!.AsObject();

    /// <summary>A fresh settings object (the defaults of this platform) as a JSON object.</summary>
    public static JsonObject Defaults() => JsonNode.Parse(s_defaultJson)!.AsObject();

    /// <summary>The places ("Proxy.Port", "VerifyCopy") where two settings objects differ: objects compared member by member, lists whole.</summary>
    public static IReadOnlyList<(string Path, JsonNode? Before, JsonNode? After)> Differences(JsonNode? before, JsonNode? after, string path = "")
    {
        var found = new List<(string, JsonNode?, JsonNode?)>();
        Collect(before, after, path, found);
        return found;
    }

    private static void Collect(JsonNode? before, JsonNode? after, string path, List<(string, JsonNode?, JsonNode?)> found)
    {
        if (JsonNode.DeepEquals(before, after))
        {
            return;
        }
        if (before is JsonObject a && after is JsonObject b)
        {
            foreach (var name in a.Select(p => p.Key).Union(b.Select(p => p.Key)).ToList())
            {
                Collect(a[name], b[name], path.Length == 0 ? name : path + "." + name, found);
            }
            return;
        }
        found.Add((path, before, after));
    }

    /// <summary>The top-level properties of <paramref name="settings"/> that differ from the default (what undoing a change needs).</summary>
    public static string ChangedFromDefault(JsonObject settings)
    {
        var defaults = Defaults();
        var result = new JsonObject();
        foreach (var (name, value) in settings)
        {
            if (!JsonNode.DeepEquals(value, defaults[name]))
            {
                result[name] = value?.DeepClone();
            }
        }
        return result.ToJsonString();
    }

    /// <summary>A fresh settings object with the properties of <paramref name="changedJson"/> (made by <see cref="ChangedFromDefault"/>) laid over it.</summary>
    public static AppSettings Restore(string changedJson)
    {
        var defaults = Defaults();
        if (JsonNode.Parse(string.IsNullOrWhiteSpace(changedJson) ? "{}" : changedJson) is JsonObject changed)
        {
            foreach (var (name, value) in changed)
            {
                defaults[name] = value?.DeepClone();
            }
        }
        return defaults.Deserialize<AppSettings>(SettingsStore.JsonOptions)!;
    }

    /// <summary>A short text of a value: On / Off, a number, a text, the number of entries of a list.</summary>
    public static string Describe(JsonNode? value)
    {
        switch (value)
        {
            case null:
                return "(none)";
            case JsonArray array:
                return array.Count == 0 ? "(empty)" : array.Count == 1 ? "1 entry" : string.Format(CultureInfo.CurrentCulture, "{0} entries", array.Count);
            case JsonObject:
                return Shorten(value.ToJsonString());
        }
        return value.GetValueKind() switch
        {
            JsonValueKind.True => "On",
            JsonValueKind.False => "Off",
            JsonValueKind.String => value.GetValue<string>() is { Length: > 0 } text ? Shorten(text) : "(empty)",
            JsonValueKind.Null => "(none)",
            _ => Shorten(value.ToJsonString()),
        };
    }

    /// <summary>
    /// The value texts of one setting before and after (or at its default and now): a single place by its value, more
    /// places as "Name: value; ..." (three at most).
    /// </summary>
    public static (string Before, string After) DescribeChange(IReadOnlyList<(string Path, JsonNode? Before, JsonNode? After)> differences)
    {
        if (differences.Count == 0)
        {
            return (string.Empty, string.Empty);
        }
        if (differences.Count == 1)
        {
            return (Describe(differences[0].Before), Describe(differences[0].After));
        }
        string Join(Func<(string Path, JsonNode? Before, JsonNode? After), JsonNode?> pick) =>
            string.Join("; ", differences.Take(3).Select(d => $"{d.Path[(d.Path.LastIndexOf('.') + 1)..]}: {Describe(pick(d))}"))
            + (differences.Count > 3 ? "; …" : string.Empty);
        return (Join(d => d.Before), Join(d => d.After));
    }

    /// <summary>Puts <paramref name="record"/> first in <paramref name="list"/> and keeps <see cref="MaxRecent"/> entries.</summary>
    public static void AddRecent(List<SettingChangeRecord> list, SettingChangeRecord record)
    {
        list.Insert(0, record);
        if (list.Count > MaxRecent)
        {
            list.RemoveRange(MaxRecent, list.Count - MaxRecent);
        }
    }

    private static string Shorten(string text) => text.Length <= 60 ? text : text[..57] + "…";
}
