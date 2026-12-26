using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Rename;

/// <summary>The values read from the files' contents that the field placeholders show.</summary>
public enum RenameField
{
    /// <summary>[Artist]: the performers of a song (its tags).</summary>
    Artist,
    /// <summary>[Title]: the title of a song (its tags).</summary>
    Title,
    /// <summary>[Album]: the album of a song (its tags).</summary>
    Album,
    /// <summary>[Track] / [Track:2]: the track number of a song (its tags).</summary>
    Track,
    /// <summary>[DocTitle]: the title of a document (its properties, else its first heading or line).</summary>
    DocTitle,
}

/// <summary>What the multi-rename tool does when several files would get the same name.</summary>
public enum RenameDuplicates
{
    /// <summary>The rows are marked "same name twice" and left out.</summary>
    Mark,
    /// <summary>The second gets " (2)", the third " (3)" … before the extension.</summary>
    Number,
    /// <summary>Every file gets "_001", "_002" … of its name (the counter's start, step and digits), as "2026-12-20_001".</summary>
    CounterPerName,
}

/// <summary>The field placeholders and the numbering of same names (smart presets; user's request, 20 December 2026).</summary>
public static partial class MultiRename
{
    /// <summary>The format of [ExifDate] without one.</summary>
    public const string DefaultExifDateFormat = "yyyy-MM-dd HH.mm.ss";

    /// <summary>The longest text a field placeholder puts into a name.</summary>
    public const int MaxFieldLength = 120;

    /// <summary>What one name's expansion found besides the text.</summary>
    private sealed class Expansion
    {
        /// <summary>A field placeholder had no value.</summary>
        public bool Missing;

        /// <summary>The length of ".ext" at the end of the new name (0: none).</summary>
        public int ExtensionLength;
    }

    /// <summary>Whether <paramref name="mask"/> uses <paramref name="field"/>'s placeholder.</summary>
    public static bool Uses(string? mask, RenameField field) =>
        mask is not null && mask.Contains("[" + field, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether <paramref name="mask"/> uses [ExifDate].</summary>
    public static bool UsesExifDate(string? mask) =>
        mask is not null && mask.Contains("[ExifDate", StringComparison.OrdinalIgnoreCase);

    /// <summary>The fields the masks of <paramref name="options"/> use.</summary>
    public static IReadOnlyList<RenameField> FieldsUsed(MultiRenameOptions options) =>
        [.. Enum.GetValues<RenameField>().Where(f => Uses(options.NameMask, f) || Uses(options.ExtensionMask, f))];

    /// <summary>The text of a named placeholder, or null when <paramref name="token"/> is none of them.</summary>
    private static string? FieldPlaceholder(string token, VfsEntry entry, MultiRenameOptions options, Expansion expansion)
    {
        var colon = token.IndexOf(':', StringComparison.Ordinal);
        var name = colon < 0 ? token : token[..colon];
        var argument = colon < 0 ? string.Empty : token[(colon + 1)..];
        if (name.Equals("ExifDate", StringComparison.OrdinalIgnoreCase))
        {
            // the date taken, else the last change: a photo without EXIF still gets a usable name
            var time = options.TakenDate?.Invoke(entry) ?? entry.LastWriteTime;
            try
            {
                return CleanValue(time.ToString(argument.Length == 0 ? DefaultExifDateFormat : argument, CultureInfo.InvariantCulture));
            }
            catch (FormatException)
            {
                return "[" + token + "]";
            }
        }
        if (!Enum.TryParse<RenameField>(name, ignoreCase: true, out var field) || !Enum.IsDefined(field) || name.All(char.IsDigit))
        {
            return null;
        }
        var value = options.FieldValue?.Invoke(entry, field);
        if (field == RenameField.Track)
        {
            value = TrackNumber(value) is { } number
                ? number.ToString(CultureInfo.InvariantCulture).PadLeft(int.TryParse(argument, CultureInfo.InvariantCulture, out var digits) ? Math.Clamp(digits, 1, 6) : 1, '0')
                : null;
        }
        else
        {
            value = CleanValue(value);
        }
        if (string.IsNullOrEmpty(value))
        {
            expansion.Missing = true;
            return string.Empty;
        }
        return value;
    }

    /// <summary>The number of a track tag ("3", "03", "3/12"); null when there is none.</summary>
    private static int? TrackNumber(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }
        var digits = new string([.. value.Trim().TakeWhile(char.IsAsciiDigit)]);
        return int.TryParse(digits, CultureInfo.InvariantCulture, out var number) && number > 0 ? number : null;
    }

    /// <summary>
    /// A text from a file's contents made fit for a name: no control characters, a colon as " -", the other characters
    /// not allowed in names (and the folder separators) as spaces, runs of spaces as one, no spaces or dots at the ends,
    /// at most <paramref name="maxLength"/> characters (cut at a word when one ends in the second half). Null or empty
    /// stays empty.
    /// </summary>
    public static string CleanValue(string? text, int maxLength = MaxFieldLength)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            sb.Append(c switch
            {
                ':' => " -",
                '<' or '>' or '"' or '/' or '\\' or '|' or '?' or '*' => " ",
                _ when char.IsControl(c) || char.IsWhiteSpace(c) => " ",
                _ => c.ToString(),
            });
        }
        var clean = Spaces().Replace(sb.ToString(), " ").Trim(' ', '.');
        if (clean.Length > maxLength)
        {
            var cut = clean[..maxLength];
            var space = cut.LastIndexOf(' ');
            clean = (space > maxLength / 2 ? cut[..space] : cut).Trim(' ', '.', '-', ',', ';');
        }
        return clean;
    }

    /// <summary>Underscores and dots as spaces, runs of spaces as one, none at the ends.</summary>
    public static string Tidy(string text) => Spaces().Replace(text.Replace('_', ' ').Replace('.', ' '), " ").Trim();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>
    /// Gives same names a number (<see cref="RenameDuplicates.Number"/>: " (2)" from the second on;
    /// <see cref="RenameDuplicates.CounterPerName"/>: "_001" on every one), skipping names other files of the folder have.
    /// Rows without a value keep their names (they are not renamed).
    /// </summary>
    private static void NumberSameNames(IReadOnlyList<VfsEntry> entries, List<string> names, List<int> extensions, bool[] missing,
        MultiRenameOptions options, ISet<string>? existingNames, StringComparer comparer)
    {
        var renamedAway = new HashSet<string>(entries.Select(e => Key(e, e.Name)), comparer);
        bool Taken(string key, HashSet<string> used) =>
            used.Contains(key) || (existingNames is not null && !renamedAway.Contains(key) && existingNames.Contains(key));
        var used = new HashSet<string>(comparer);
        var nextNumber = new Dictionary<string, long>(comparer);
        for (var i = 0; i < entries.Count; i++)
        {
            if (missing[i])
            {
                continue;
            }
            var name = names[i];
            var stem = name[..(name.Length - extensions[i])];
            var ext = name[(name.Length - extensions[i])..];
            var baseKey = Key(entries[i], name);
            if (options.Duplicates == RenameDuplicates.CounterPerName)
            {
                var step = options.CounterStep == 0 ? 1 : options.CounterStep;
                var number = nextNumber.TryGetValue(baseKey, out var next) ? next : options.CounterStart;
                string candidate;
                var tries = 0;
                do
                {
                    candidate = stem + "_" + number.ToString(CultureInfo.InvariantCulture).PadLeft(Math.Max(1, options.CounterDigits), '0') + ext;
                    number += step;
                }
                while (Taken(Key(entries[i], candidate), used) && ++tries < 100_000);
                nextNumber[baseKey] = number;
                names[i] = candidate;
            }
            else if (Taken(baseKey, used))
            {
                var number = nextNumber.TryGetValue(baseKey, out var next) ? next : 2;
                string candidate;
                do
                {
                    candidate = stem + " (" + number.ToString(CultureInfo.InvariantCulture) + ")" + ext;
                    number++;
                }
                while (Taken(Key(entries[i], candidate), used) && number < 100_000);
                nextNumber[baseKey] = number;
                names[i] = candidate;
            }
            used.Add(Key(entries[i], names[i]));
        }
    }
}
