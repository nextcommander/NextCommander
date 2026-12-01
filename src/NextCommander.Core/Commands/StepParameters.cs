using System.Globalization;

namespace NextCommander.Core.Commands;

/// <summary>
/// The answers of a dialog kept as a macro step's parameter (user's request, 1 December 2026: a replayed macro does what
/// was done while recording, without asking again): <c>key=value</c> pairs separated by spaces, each value escaped like
/// a URL so spaces, commas and any letter survive. <c>nc_Copy target=%3Cother%3E%2F policy=Overwrite verify=0</c>.
/// </summary>
public static class StepParameters
{
    /// <summary>A target text starting with this means the other panel's folder (the step works from any folder).</summary>
    public const string OtherPanel = "<other>";

    /// <summary>A target text starting with this means the active panel's folder.</summary>
    public const string ThisPanel = "<here>";

    /// <summary>The target the dialog suggests when the step runs (the suggestion was taken as it was while recording).</summary>
    public const string Auto = "<auto>";

    public static string Write(params (string Key, string? Value)[] values) =>
        string.Join(' ', values.Where(v => v.Value is not null).Select(v => v.Key + "=" + Uri.EscapeDataString(v.Value!)));

    /// <summary>The pairs of a parameter written by <see cref="Write"/>; null when it is not one (a plain parameter).</summary>
    public static IReadOnlyDictionary<string, string>? Read(string? parameter)
    {
        if (string.IsNullOrWhiteSpace(parameter))
        {
            return null;
        }
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in parameter.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = part.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
            {
                return null;
            }
            values[part[..equals]] = Uri.UnescapeDataString(part[(equals + 1)..]);
        }
        return values;
    }

    public static bool Bool(this IReadOnlyDictionary<string, string> values, string key, bool fallback) =>
        values.TryGetValue(key, out var v) ? v is "1" or "true" : fallback;

    public static T Enum<T>(this IReadOnlyDictionary<string, string> values, string key, T fallback)
        where T : struct, System.Enum =>
        values.TryGetValue(key, out var v) && System.Enum.TryParse<T>(v, ignoreCase: true, out var parsed) ? parsed : fallback;

    public static long Long(this IReadOnlyDictionary<string, string> values, string key, long fallback) =>
        values.TryGetValue(key, out var v) && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : fallback;

    public static string Flag(bool value) => value ? "1" : "0";

    /// <summary>
    /// A target text with the panels' folders made relative: one that starts with the other panel's folder gets
    /// <see cref="OtherPanel"/> in its place, one with the active panel's <see cref="ThisPanel"/>.
    /// </summary>
    public static string RelativeTarget(string target, string? otherFolder, string? thisFolder)
    {
        foreach (var (folder, token) in new[] { (otherFolder, OtherPanel), (thisFolder, ThisPanel) })
        {
            if (folder is { Length: > 0 } f)
            {
                var trimmed = f.TrimEnd('/', '\\');
                if (string.Equals(target.TrimEnd('/', '\\'), trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    return token + target[trimmed.Length..];
                }
                if (target.Length > trimmed.Length && target.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase) && target[trimmed.Length] is '/' or '\\')
                {
                    return token + target[trimmed.Length..];
                }
            }
        }
        return target;
    }

    /// <summary>The target text of a step with <see cref="OtherPanel"/> / <see cref="ThisPanel"/> made the panels' folders again.</summary>
    public static string AbsoluteTarget(string target, string otherFolder, string thisFolder)
    {
        if (target.StartsWith(OtherPanel, StringComparison.Ordinal))
        {
            return otherFolder.TrimEnd('/', '\\') + target[OtherPanel.Length..];
        }
        if (target.StartsWith(ThisPanel, StringComparison.Ordinal))
        {
            return thisFolder.TrimEnd('/', '\\') + target[ThisPanel.Length..];
        }
        return target;
    }
}
