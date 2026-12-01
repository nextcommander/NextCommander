using System.Globalization;
using System.Text;

namespace NextCommander.Core.Text;

/// <summary>Letter case changes of the editor's Text menu.</summary>
public enum TextCase
{
    Upper,
    Lower,
    Title,
    Invert,
}

/// <summary>
/// How a language writes comments: a line comment ("//", "#") and / or a block ("/*" "*/", "&lt;!--" "--&gt;").
/// </summary>
public sealed record CommentSyntax(string? Line, string? BlockStart = null, string? BlockEnd = null)
{
    private static readonly Dictionary<string, CommentSyntax> s_byExtension = Build();

    /// <summary>The comments of a file type by its extension (without the dot); null when unknown (plain text).</summary>
    public static CommentSyntax? For(string? extension) =>
        extension is not null && s_byExtension.TryGetValue(extension.TrimStart('.'), out var syntax) ? syntax : null;

    private static Dictionary<string, CommentSyntax> Build()
    {
        var map = new Dictionary<string, CommentSyntax>(StringComparer.OrdinalIgnoreCase);
        void Add(CommentSyntax syntax, params string[] extensions)
        {
            foreach (var extension in extensions)
            {
                map[extension] = syntax;
            }
        }
        Add(new("//", "/*", "*/"), "c", "h", "cpp", "cc", "cxx", "hpp", "hh", "cs", "java", "js", "mjs", "cjs", "ts", "tsx",
            "jsx", "go", "rs", "swift", "kt", "kts", "scala", "dart", "php", "groovy", "gradle", "jsonc", "json5", "fs", "fsx", "m");
        Add(new("#"), "py", "pyw", "rb", "sh", "bash", "zsh", "fish", "pl", "pm", "r", "ps1", "psm1", "psd1", "yaml", "yml",
            "toml", "conf", "cfg", "properties", "dockerfile", "makefile", "mk", "cmake", "tf", "nix", "gitignore", "env");
        Add(new("--"), "sql", "lua", "hs", "elm", "ada");
        Add(new(";"), "ini", "asm", "s", "lisp", "clj", "el", "scm", "reg", "inf");
        Add(new("REM"), "bat", "cmd");
        Add(new("'"), "vb", "vbs", "bas");
        Add(new("%"), "tex", "sty", "erl", "mat");
        Add(new(null, "<!--", "-->"), "html", "htm", "xhtml", "xml", "xaml", "axaml", "svg", "csproj", "props", "targets",
            "config", "resx", "xsd", "xsl", "xslt", "md", "markdown", "vue");
        Add(new(null, "/*", "*/"), "css", "scss", "less");
        return map;
    }
}

/// <summary>
/// The line and text commands of the F4 editor (user's request, 1 December 2026), free of the UI so they are tested
/// alone: each takes the lines (or the text) it works on and gives the new ones.
/// </summary>
public static class LineOperations
{
    /// <summary>Sorted like people read numbers ("file2" before "file10"), case-insensitive unless asked.</summary>
    public static IReadOnlyList<string> Sort(IReadOnlyList<string> lines, bool descending = false, bool caseSensitive = false)
    {
        var options = CompareOptions.NumericOrdering | (caseSensitive ? CompareOptions.None : CompareOptions.IgnoreCase);
        var compare = CultureInfo.CurrentCulture.CompareInfo;
        var sorted = lines.ToList();
        sorted.Sort((a, b) => descending ? compare.Compare(b, a, options) : compare.Compare(a, b, options));
        return sorted;
    }

    /// <summary>Each line once, the first of equal ones kept in its place.</summary>
    public static IReadOnlyList<string> Unique(IReadOnlyList<string> lines, bool caseSensitive = true)
    {
        var seen = new HashSet<string>(caseSensitive ? StringComparer.Ordinal : StringComparer.CurrentCultureIgnoreCase);
        return [.. lines.Where(seen.Add)];
    }

    public static IReadOnlyList<string> Reverse(IReadOnlyList<string> lines) => [.. lines.Reverse()];

    /// <summary>Spaces and tabs at the ends of the lines removed.</summary>
    public static IReadOnlyList<string> TrimTrailing(IReadOnlyList<string> lines) => [.. lines.Select(l => l.TrimEnd(' ', '\t'))];

    /// <summary>The lines as one, each trimmed, joined by one space (empty lines dropped).</summary>
    public static string Join(IReadOnlyList<string> lines) =>
        string.Join(' ', lines.Select(l => l.Trim()).Where(l => l.Length > 0));

    /// <summary>The letter case changed in the program's culture (Turkish i / I kept right).</summary>
    public static string ChangeCase(string text, TextCase textCase, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        switch (textCase)
        {
            case TextCase.Upper:
                return text.ToUpper(culture);
            case TextCase.Lower:
                return text.ToLower(culture);
            case TextCase.Invert:
                var inverted = new StringBuilder(text.Length);
                foreach (var c in text)
                {
                    inverted.Append(char.IsUpper(c) ? char.ToLower(c, culture) : char.IsLower(c) ? char.ToUpper(c, culture) : c);
                }
                return inverted.ToString();
            default:
                // every word's first letter upper, the rest lower
                var title = new StringBuilder(text.Length);
                var start = true;
                foreach (var c in text)
                {
                    if (char.IsLetterOrDigit(c) || c is '\'' or '’')
                    {
                        title.Append(start ? char.ToUpper(c, culture) : char.ToLower(c, culture));
                        start = false;
                    }
                    else
                    {
                        title.Append(c);
                        start = true;
                    }
                }
                return title.ToString();
        }
    }

    /// <summary>One indentation unit (a tab, or <paramref name="tabSize"/> spaces) in front of every non-empty line.</summary>
    public static IReadOnlyList<string> Indent(IReadOnlyList<string> lines, bool useSpaces, int tabSize)
    {
        var unit = useSpaces ? new string(' ', Math.Max(1, tabSize)) : "\t";
        return [.. lines.Select(l => l.Length == 0 ? l : unit + l)];
    }

    /// <summary>One indentation unit taken from the start of every line (a tab, or up to <paramref name="tabSize"/> spaces).</summary>
    public static IReadOnlyList<string> Outdent(IReadOnlyList<string> lines, int tabSize)
    {
        tabSize = Math.Max(1, tabSize);
        return [.. lines.Select(l =>
        {
            if (l.StartsWith('\t'))
            {
                return l[1..];
            }
            var spaces = 0;
            while (spaces < tabSize && spaces < l.Length && l[spaces] == ' ')
            {
                spaces++;
            }
            return l[spaces..];
        })];
    }

    /// <summary>Tabs made spaces up to the next tab stop.</summary>
    public static string TabsToSpaces(string line, int tabSize)
    {
        if (!line.Contains('\t', StringComparison.Ordinal))
        {
            return line;
        }
        tabSize = Math.Max(1, tabSize);
        var result = new StringBuilder(line.Length + 8);
        foreach (var c in line)
        {
            if (c == '\t')
            {
                result.Append(' ', tabSize - (result.Length % tabSize));
            }
            else
            {
                result.Append(c);
            }
        }
        return result.ToString();
    }

    /// <summary>The leading spaces made tabs (whole tab stops; the rest stays spaces); the text after them untouched.</summary>
    public static string SpacesToTabs(string line, int tabSize)
    {
        tabSize = Math.Max(1, tabSize);
        var indent = 0;
        var width = 0;
        while (indent < line.Length && line[indent] is ' ' or '\t')
        {
            width = line[indent] == '\t' ? width + tabSize - (width % tabSize) : width + 1;
            indent++;
        }
        return new string('\t', width / tabSize) + new string(' ', width % tabSize) + line[indent..];
    }

    /// <summary>
    /// Comments the lines out, or back in when every non-blank one is already commented. A line comment goes at the
    /// smallest indentation of the lines; a language with only a block comment wraps each line.
    /// </summary>
    public static IReadOnlyList<string> ToggleComment(IReadOnlyList<string> lines, CommentSyntax syntax)
    {
        var blank = lines.Select(l => l.Trim().Length == 0).ToArray();
        if (blank.All(b => b))
        {
            return lines;
        }
        if (syntax.Line is { } prefix)
        {
            var commented = lines.Where((_, i) => !blank[i]).All(l => l.TrimStart().StartsWith(prefix, StringComparison.Ordinal));
            if (commented)
            {
                return [.. lines.Select((l, i) =>
                {
                    if (blank[i])
                    {
                        return l;
                    }
                    var at = l.IndexOf(prefix, StringComparison.Ordinal);
                    var end = at + prefix.Length;
                    return l[..at] + l[(end < l.Length && l[end] == ' ' ? end + 1 : end)..];
                })];
            }
            var indent = lines.Where((_, i) => !blank[i]).Min(l => l.Length - l.TrimStart().Length);
            return [.. lines.Select((l, i) => blank[i] ? l : l[..indent] + prefix + " " + l[indent..])];
        }
        if (syntax.BlockStart is not { } open || syntax.BlockEnd is not { } close)
        {
            return lines;
        }
        bool Wrapped(string l)
        {
            var t = l.Trim();
            return t.StartsWith(open, StringComparison.Ordinal) && t.EndsWith(close, StringComparison.Ordinal) && t.Length >= open.Length + close.Length;
        }
        if (lines.Where((_, i) => !blank[i]).All(Wrapped))
        {
            return [.. lines.Select((l, i) =>
            {
                if (blank[i])
                {
                    return l;
                }
                var indent = l[..(l.Length - l.TrimStart().Length)];
                var inner = l.Trim()[open.Length..^close.Length];
                return indent + inner.Trim();
            })];
        }
        return [.. lines.Select((l, i) =>
        {
            if (blank[i])
            {
                return l;
            }
            var indent = l[..(l.Length - l.TrimStart().Length)];
            return indent + open + " " + l.TrimStart() + " " + close;
        })];
    }
}
