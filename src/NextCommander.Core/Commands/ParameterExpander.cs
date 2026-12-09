using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NextCommander.Core.Commands;

/// <summary>Everything a user command (button, uc_ command) may refer to.</summary>
public sealed record ParameterContext
{
    /// <summary>Source (active) panel directory, native form.</summary>
    public required string SourceDirectory { get; init; }

    public required string TargetDirectory { get; init; }

    public string? LeftDirectory { get; init; }

    public string? RightDirectory { get; init; }

    /// <summary>Name under the cursor in the source panel (null on "..").</summary>
    public string? CursorName { get; init; }

    public string? TargetCursorName { get; init; }

    /// <summary>Marked names in the source panel (empty = nothing marked).</summary>
    public IReadOnlyList<string> Selected { get; init; } = [];

    public IReadOnlyList<string> TargetSelected { get; init; } = [];

    public string? ClipboardText { get; init; }

    public DateTime Now { get; init; } = DateTime.Now;

    public char Separator { get; init; } = Path.DirectorySeparatorChar;
}

/// <summary>Who reads the expanded text; decides how a substituted file name, clipboard text or variable is quoted.</summary>
public enum ArgumentQuoting
{
    /// <summary>A program started directly (CommandLineToArgvW / .NET rules): quotes and trailing backslashes are escaped.</summary>
    Direct,

    /// <summary>A POSIX shell reads it (<c>sh -c</c>, elevated launches): every value is single-quoted.</summary>
    Posix,

    /// <summary>A .bat / .cmd file on Windows (cmd.exe parses the line): metacharacters are quoted, values cmd cannot quote are refused.</summary>
    CmdBatch,

    /// <summary>Internal command chains (split at commas): a value holding a comma is refused.</summary>
    Command,

    /// <summary>Plain text (a working folder): nothing is quoted.</summary>
    None,
}

/// <summary>
/// Expands the parameters of user commands:
/// <list type="bullet">
/// <item><c>%P %T</c> source/target path (with trailing separator), <c>%X %Y</c>-free</item>
/// <item><c>%N %M</c> name under cursor (source/target), <c>%O</c> name without extension, <c>%E</c> extension</item>
/// <item><c>%S %R</c> selected names (source/target), <c>%S1</c> first, <c>%S2-3</c> range</item>
/// <item><c>%L %F</c> list files with full paths / names, <c>%UL %UF</c> UTF-8, <c>%WL %WF</c> UTF-16</item>
/// <item><c>%B</c> source folder name, <c>%B+1</c> its parent's name</item>
/// <item><c>%C1 %C2</c> compare pair (first two selected, or cursor + target cursor)</item>
/// <item><c>%Q</c> no automatic quoting, <c>%Z</c> empty list instead of the cursor when nothing is marked</item>
/// <item><c>%$CLIPBOARD%</c>, <c>%$DATE%</c>, <c>%$DATE+1D%</c> (Y/M/D offsets), <c>%$TIME%</c>, <c>%|NAME|</c> environment variable</item>
/// <item><c>:~start,len</c> substring after a single-value parameter: <c>%N:~0,3</c></item>
/// <item>Leading <c>?</c>: ask the user (see <see cref="NeedsPrompt"/>)</item>
/// </list>
/// Substituted values (names, paths, clipboard, variables) are quoted for the reader of the result
/// (<see cref="ArgumentQuoting"/>) unless %Q is used; the text the user wrote in the template stays as it is.
/// </summary>
public static partial class ParameterExpander
{
    [GeneratedRegex(@"%\$(CLIPBOARD|DATE|TIME)(?:([+-]\d+)([YMDhms]))?%|%\|([^|]+)\||%(UL|UF|WL|WF|C1|C2|[PTNMOEBSRLFQZ])(\+\d+|\d+(?:-\d+)?)?(:~(-?\d+)(?:,(-?\d+))?)?",
        RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderRegex();

    /// <summary>A command whose parameters start with '?' must be confirmed/edited by the user first.</summary>
    public static bool NeedsPrompt(string? parameters, out string withoutMarker)
    {
        withoutMarker = parameters ?? string.Empty;
        if (withoutMarker.StartsWith('?'))
        {
            withoutMarker = withoutMarker[1..];
            return true;
        }
        return false;
    }

    /// <param name="writeListFile">Creates a list file (lines, encoding) and returns its path.</param>
    /// <param name="quoting">The reader of the result: substituted values are quoted so that each stays one argument there.</param>
    /// <exception cref="InvalidOperationException">A value cannot be passed safely to the target (see <see cref="ArgumentQuoting"/>).</exception>
    public static string Expand(string? template, ParameterContext context, Func<IReadOnlyList<string>, Encoding, string>? writeListFile = null,
        ArgumentQuoting quoting = ArgumentQuoting.Direct)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }
        var autoQuote = !template.Contains("%Q", StringComparison.Ordinal) && quoting != ArgumentQuoting.None;
        var emptyWhenNothingMarked = template.Contains("%Z", StringComparison.Ordinal);
        writeListFile ??= WriteTempListFile;
        var posix = autoQuote && quoting == ArgumentQuoting.Posix;

        var output = new StringBuilder();
        foreach (var (token, separator, wasQuoted) in Tokenize(template))
        {
            var matches = PlaceholderRegex().Matches(token);
            if (matches.Count == 0)
            {
                output.Append(wasQuoted ? "\"" + token + "\"" : token).Append(separator);
                continue;
            }
            var values = matches.Select(m => Evaluate(m, context, emptyWhenNothingMarked, writeListFile)).ToList(); // once: list files
            var multi = IsMultiValueToken(token);
            var quoted = wasQuoted && !(multi && autoQuote); // "%S": the names bring their own quotes
            var wrap = autoQuote && !quoted && !multi && !posix
                && NeedsWrap(Assemble(token, matches, values, (v, _) => string.Join(' ', v), null), quoting);
            var inQuotes = quoted || wrap;
            var text = Assemble(token, matches, values,
                (v, atEnd) => autoQuote ? Format(v, multi, quoting, inQuotes, atEnd) : string.Join(' ', v),
                posix && quoted ? literal => PosixQuote(literal, always: true) : null);
            output.Append(inQuotes && !posix ? "\"" + text + "\"" : text).Append(separator);
        }
        return output.ToString();
    }

    /// <summary>The token with its placeholders replaced by <paramref name="value"/>'s text (the literal parts through <paramref name="literal"/>).</summary>
    private static string Assemble(string token, MatchCollection matches, List<IReadOnlyList<string>> values,
        Func<IReadOnlyList<string>, bool, string> value, Func<string, string>? literal)
    {
        var sb = new StringBuilder();
        var last = 0;
        for (var i = 0; i < matches.Count; i++)
        {
            var m = matches[i];
            var before = token[last..m.Index];
            sb.Append(literal is null || before.Length == 0 ? before : literal(before));
            sb.Append(value(values[i], m.Index + m.Length == token.Length));
            last = m.Index + m.Length;
        }
        var rest = token[last..];
        return sb.Append(literal is null || rest.Length == 0 ? rest : literal(rest)).ToString();
    }

    private static bool IsMultiValueToken(string token) =>
        Regex.IsMatch(token, @"^%[SR](\d+-\d+)?$", RegexOptions.CultureInvariant);

    private static readonly System.Buffers.SearchValues<char> s_cmdMetacharacters = System.Buffers.SearchValues.Create("&|<>^()!,;=");

    private static readonly System.Buffers.SearchValues<char> s_batchForbidden = System.Buffers.SearchValues.Create("\"%\r\n\0");

    private static bool NeedsWrap(string text, ArgumentQuoting quoting) =>
        text.Contains(' ', StringComparison.Ordinal) || text.Contains('\t', StringComparison.Ordinal)
        || quoting == ArgumentQuoting.CmdBatch && text.AsSpan().IndexOfAny(s_cmdMetacharacters) >= 0;

    /// <summary>One value, or the names of a selection (each its own argument).</summary>
    private static string Format(IReadOnlyList<string> values, bool multi, ArgumentQuoting quoting, bool inQuotes, bool atEnd)
    {
        foreach (var v in values)
        {
            Check(v, quoting);
        }
        if (multi || values.Count != 1)
        {
            return string.Join(' ', values.Select(v => Word(v, quoting)));
        }
        var value = values[0];
        return quoting switch
        {
            ArgumentQuoting.Posix => value.Length == 0 ? string.Empty : PosixQuote(value),
            ArgumentQuoting.CmdBatch or ArgumentQuoting.None => value,
            _ => EscapeForArguments(value, inQuotes && atEnd),
        };
    }

    /// <summary>One file name or path as an argument for a program started directly (quotes and backslashes escaped).</summary>
    public static string QuoteArgument(string value) => Word(value, ArgumentQuoting.Direct);

    /// <summary>
    /// Replaces the %1 / %2 style markers of a hand-written argument template with values, in one pass (a value is
    /// never searched for markers): inside the template's own quotes a value is only escaped, elsewhere it is quoted.
    /// </summary>
    public static string FillArguments(string template, params (string Marker, string Value)[] values)
    {
        var sb = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < template.Length; i++)
        {
            var hit = values.FirstOrDefault(v => v.Marker.Length > 0 && string.CompareOrdinal(template, i, v.Marker, 0, v.Marker.Length) == 0);
            if (hit.Marker is { Length: > 0 })
            {
                var end = i + hit.Marker.Length;
                sb.Append(inQuotes ? EscapeForArguments(hit.Value, end < template.Length && template[end] == '"') : QuoteArgument(hit.Value));
                i = end - 1;
                continue;
            }
            if (template[i] == '"')
            {
                inQuotes = !inQuotes;
            }
            sb.Append(template[i]);
        }
        return sb.ToString();
    }

    /// <summary>A value that is an argument of its own (a name of a selection).</summary>
    private static string Word(string value, ArgumentQuoting quoting) => quoting switch
    {
        ArgumentQuoting.Posix => PosixQuote(value),
        ArgumentQuoting.None => value,
        ArgumentQuoting.CmdBatch => NeedsWrap(value, quoting) ? "\"" + value + "\"" : value,
        _ => NeedsWrap(value, quoting) || value.Contains('"', StringComparison.Ordinal)
            ? "\"" + EscapeForArguments(value, true) + "\""
            : value,
    };

    private static void Check(string value, ArgumentQuoting quoting)
    {
        if (quoting == ArgumentQuoting.Command && value.Contains(',', StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"\"{value}\" contains a comma, which would split the command.");
        }
        if (quoting == ArgumentQuoting.CmdBatch && value.AsSpan().IndexOfAny(s_batchForbidden) >= 0)
        {
            throw new InvalidOperationException($"\"{value}\" contains a quote, a % sign or a line break, which cannot be passed safely to a batch file.");
        }
    }

    /// <summary>CommandLineToArgvW rules: a quote gets a backslash (backslashes before it double); trailing ones double before a closing quote.</summary>
    private static string EscapeForArguments(string value, bool endsQuotedRun)
    {
        var sb = new StringBuilder(value.Length + 2);
        var backslashes = 0;
        foreach (var c in value)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }
            sb.Append('\\', c == '"' ? backslashes * 2 + 1 : backslashes).Append(c);
            backslashes = 0;
        }
        return sb.Append('\\', endsQuotedRun ? backslashes * 2 : backslashes).ToString();
    }

    /// <summary>POSIX single quotes (a quote inside is closed, escaped and opened again); plain safe text stays as it is.</summary>
    public static string PosixQuote(string value, bool always = false)
    {
        if (!always && value.Length > 0 && value.All(c => char.IsAsciiLetterOrDigit(c) || "_@%+=:,./-".Contains(c, StringComparison.Ordinal)))
        {
            return value;
        }
        return "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
    }

    private static IReadOnlyList<string> Evaluate(Match m, ParameterContext c, bool emptyWhenNothingMarked, Func<IReadOnlyList<string>, Encoding, string> writeListFile)
    {
        // %$CLIPBOARD% / %$DATE+1D%
        if (m.Groups[1].Success)
        {
            var kind = m.Groups[1].Value;
            if (kind == "CLIPBOARD")
            {
                return [c.ClipboardText ?? string.Empty];
            }
            var when = c.Now;
            if (m.Groups[2].Success)
            {
                var amount = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
                when = m.Groups[3].Value switch
                {
                    "Y" => when.AddYears(amount),
                    "M" => when.AddMonths(amount),
                    "D" => when.AddDays(amount),
                    "h" => when.AddHours(amount),
                    "m" => when.AddMinutes(amount),
                    _ => when.AddSeconds(amount),
                };
            }
            return [when.ToString(kind == "DATE" ? "yyyy-MM-dd" : "HH-mm-ss", CultureInfo.InvariantCulture)];
        }
        // %|ENV|
        if (m.Groups[4].Success)
        {
            return [Environment.GetEnvironmentVariable(m.Groups[4].Value) ?? string.Empty];
        }

        var code = m.Groups[5].Value;
        var arg = m.Groups[6].Success ? m.Groups[6].Value : null;
        string value;
        switch (code)
        {
            case "Q":
            case "Z":
                return [string.Empty];
            case "P":
                value = WithSeparator(c.SourceDirectory, c.Separator);
                break;
            case "T":
                value = WithSeparator(c.TargetDirectory, c.Separator);
                break;
            case "N":
                value = c.CursorName ?? string.Empty;
                break;
            case "M":
                value = c.TargetCursorName ?? string.Empty;
                break;
            case "O":
                value = c.CursorName is { } n ? Path.GetFileNameWithoutExtension(n) : string.Empty;
                break;
            case "E":
                value = c.CursorName is { } e ? Path.GetExtension(e).TrimStart('.') : string.Empty;
                break;
            case "B":
                value = FolderName(c.SourceDirectory, arg is { } up && up.StartsWith('+') ? int.Parse(up[1..], CultureInfo.InvariantCulture) : 0);
                break;
            case "C1":
            case "C2":
                value = ComparePair(c)[code == "C1" ? 0 : 1];
                break;
            case "S":
            case "R":
            {
                var names = Effective(code == "S" ? c.Selected : c.TargetSelected, code == "S" ? c.CursorName : c.TargetCursorName, emptyWhenNothingMarked);
                names = Slice(names, arg);
                return names;
            }
            default:
            {
                // List files: L/F (system default encoding = UTF-8 here), UL/UF UTF-8, WL/WF UTF-16.
                var names = Effective(c.Selected, c.CursorName, emptyWhenNothingMarked);
                var full = code.EndsWith('L');
                var lines = full ? names.Select(n => Join(c.SourceDirectory, n, c.Separator)).ToList() : names.ToList();
                var encoding = code.StartsWith('W') ? Encoding.Unicode : new UTF8Encoding(code.StartsWith('U'));
                return [writeListFile(lines, encoding)];
            }
        }

        if (m.Groups[7].Success)
        {
            value = Substring(value, int.Parse(m.Groups[8].Value, CultureInfo.InvariantCulture),
                m.Groups[9].Success ? int.Parse(m.Groups[9].Value, CultureInfo.InvariantCulture) : null);
        }
        return [value];
    }

    private static IReadOnlyList<string> Effective(IReadOnlyList<string> marked, string? cursor, bool emptyWhenNothingMarked) =>
        marked.Count > 0 ? marked : emptyWhenNothingMarked || cursor is null ? [] : [cursor];

    private static IReadOnlyList<string> Slice(IReadOnlyList<string> names, string? arg)
    {
        if (string.IsNullOrEmpty(arg) || arg.StartsWith('+'))
        {
            return names;
        }
        var dash = arg.IndexOf('-', StringComparison.Ordinal);
        var from = int.Parse(dash < 0 ? arg : arg[..dash], CultureInfo.InvariantCulture);
        var to = dash < 0 ? from : int.Parse(arg[(dash + 1)..], CultureInfo.InvariantCulture);
        return names.Skip(from - 1).Take(Math.Max(0, to - from + 1)).ToList();
    }

    private static string[] ComparePair(ParameterContext c)
    {
        if (c.Selected.Count >= 2)
        {
            return [Join(c.SourceDirectory, c.Selected[0], c.Separator), Join(c.SourceDirectory, c.Selected[1], c.Separator)];
        }
        var first = c.Selected.Count == 1 ? c.Selected[0] : c.CursorName ?? string.Empty;
        return [Join(c.SourceDirectory, first, c.Separator), Join(c.TargetDirectory, c.TargetCursorName ?? string.Empty, c.Separator)];
    }

    private static string FolderName(string directory, int levelsUp)
    {
        var d = directory.TrimEnd('/', '\\');
        for (var i = 0; i < levelsUp; i++)
        {
            d = Path.GetDirectoryName(d) ?? string.Empty;
        }
        var name = Path.GetFileName(d);
        return string.IsNullOrEmpty(name) ? d : name;
    }

    private static string Substring(string value, int start, int? length)
    {
        if (start < 0)
        {
            start = Math.Max(0, value.Length + start);
        }
        if (start >= value.Length)
        {
            return string.Empty;
        }
        var len = length is null ? value.Length - start : length.Value < 0 ? Math.Max(0, value.Length - start + length.Value) : Math.Min(length.Value, value.Length - start);
        return value.Substring(start, len);
    }

    private static string Join(string dir, string name, char separator) => WithSeparator(dir, separator) + name;

    private static string WithSeparator(string dir, char separator) =>
        dir.EndsWith('/') || dir.EndsWith('\\') ? dir : dir + separator;

    private static string WriteTempListFile(IReadOnlyList<string> lines, Encoding encoding)
    {
        var path = Path.Combine(Path.GetTempPath(), "fm-list-" + Guid.NewGuid().ToString("N")[..8] + ".lst");
        File.WriteAllLines(path, lines, encoding);
        return path;
    }

    /// <summary>Splits on spaces; a quoted run is one token (quotes removed, re-added on output).</summary>
    private static IEnumerable<(string Token, string Separator, bool Quoted)> Tokenize(string template)
    {
        var i = 0;
        while (i < template.Length)
        {
            var start = i;
            var quoted = template[i] == '"';
            string token;
            if (quoted)
            {
                var end = template.IndexOf('"', i + 1);
                if (end < 0)
                {
                    end = template.Length;
                }
                token = template[(i + 1)..end];
                i = Math.Min(template.Length, end + 1);
            }
            else
            {
                while (i < template.Length && template[i] != ' ')
                {
                    i++;
                }
                token = template[start..i];
            }
            var sepStart = i;
            while (i < template.Length && template[i] == ' ')
            {
                i++;
            }
            yield return (token, template[sepStart..i], quoted);
        }
    }
}
