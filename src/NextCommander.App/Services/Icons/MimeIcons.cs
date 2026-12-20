namespace NextCommander.App.Services.Icons;

/// <summary>
/// Linux: the icon names of a file by its type (user's request, 20 December 2026: large icons in the thumbnail view),
/// from shared-mime-info's files in the XDG data folders, read once: <c>mime/globs2</c> (weighted name patterns: the
/// whole name and "*.ext" ones; the case-sensitive flag), <c>mime/icons</c> and <c>mime/generic-icons</c>. A name's
/// type is the pattern of the highest weight, then the longest; its icon names are the type's own icon, the type with
/// "/" as "-", its generic icon, "&lt;major&gt;-x-generic" and the general ones, for the icon theme to look up in order.
/// </summary>
public sealed class MimeIcons
{
    private readonly Dictionary<string, List<Glob>> _bySuffix = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<Glob>> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _icons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _generic = new(StringComparer.Ordinal);

    private sealed record Glob(int Weight, string Type, string Text, bool CaseSensitive);

    private static readonly Lazy<MimeIcons> s_default = new(() => new MimeIcons(DataDirectories()));

    /// <summary>The system's (read on first use).</summary>
    public static MimeIcons Default => s_default.Value;

    /// <summary>Reads the shared-mime-info files of <paramref name="dataDirectories"/>; the first folder wins for a type's icons.</summary>
    public MimeIcons(IEnumerable<string> dataDirectories)
    {
        foreach (var dir in dataDirectories.Reverse()) // the most important last: its lines win
        {
            ReadGlobs(Path.Combine(dir, "mime", "globs2"));
            ReadPairs(Path.Combine(dir, "mime", "icons"), _icons);
            ReadPairs(Path.Combine(dir, "mime", "generic-icons"), _generic);
        }
    }

    /// <summary>The XDG data folders, the user's first.</summary>
    public static IReadOnlyList<string> DataDirectories()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var list = new List<string>
        {
            Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } x ? x : Path.Combine(home, ".local", "share"),
        };
        var dirs = Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } d ? d : "/usr/local/share:/usr/share";
        list.AddRange(dirs.Split(':', StringSplitOptions.RemoveEmptyEntries));
        return list;
    }

    /// <summary>The type of a file name (null when no pattern matches).</summary>
    public string? TypeOf(string name)
    {
        Glob? best = null;
        void Consider(Glob glob, bool caseMatches)
        {
            if ((!glob.CaseSensitive || caseMatches) && (best is null || glob.Weight > best.Weight || (glob.Weight == best.Weight && glob.Text.Length > best.Text.Length)))
            {
                best = glob;
            }
        }
        if (_byName.TryGetValue(name, out var named))
        {
            foreach (var glob in named)
            {
                Consider(glob, glob.Text == name);
            }
        }
        for (var dot = name.IndexOf('.', StringComparison.Ordinal); dot >= 0; dot = name.IndexOf('.', dot + 1))
        {
            var suffix = name[dot..];
            if (_bySuffix.TryGetValue(suffix, out var globs))
            {
                foreach (var glob in globs)
                {
                    Consider(glob, name.EndsWith(glob.Text, StringComparison.Ordinal));
                }
            }
        }
        return best?.Type;
    }

    /// <summary>The icon names to look up for a file name (or a folder), the most specific first.</summary>
    public IReadOnlyList<string> IconNames(string name, bool isDirectory)
    {
        if (isDirectory)
        {
            return ["folder"];
        }
        var names = new List<string>();
        if (TypeOf(name) is { } type)
        {
            if (_icons.TryGetValue(type, out var own))
            {
                names.Add(own);
            }
            names.Add(type.Replace('/', '-'));
            if (_generic.TryGetValue(type, out var generic))
            {
                names.Add(generic);
            }
            var major = type.Split('/')[0];
            names.Add(major + "-x-generic");
        }
        names.Add("text-x-generic");
        names.Add("application-x-generic");
        names.Add("unknown");
        return [.. names.Distinct(StringComparer.Ordinal)];
    }

    private void ReadGlobs(string file)
    {
        foreach (var line in Lines(file))
        {
            // weight:type:pattern[:flags[:...]]
            var parts = line.Split(':');
            if (parts.Length < 3 || !int.TryParse(parts[0], out var weight))
            {
                continue;
            }
            var (type, pattern) = (parts[1], parts[2]);
            var caseSensitive = parts.Length > 3 && parts[3].Split(',').Contains("cs", StringComparer.Ordinal);
            if (pattern.StartsWith("*.", StringComparison.Ordinal) && pattern.IndexOfAny(['*', '?', '['], 1) < 0)
            {
                Add(_bySuffix, pattern[1..], new Glob(weight, type, pattern[1..], caseSensitive));
            }
            else if (pattern.IndexOfAny(['*', '?', '[']) < 0)
            {
                Add(_byName, pattern, new Glob(weight, type, pattern, caseSensitive));
            }
        }
    }

    private static void Add(Dictionary<string, List<Glob>> map, string key, Glob glob)
    {
        if (!map.TryGetValue(key, out var list))
        {
            map[key] = list = [];
        }
        list.RemoveAll(g => g.Type == glob.Type && g.Text == glob.Text); // a later folder's line replaces it
        list.Add(glob);
    }

    private static void ReadPairs(string file, Dictionary<string, string> map)
    {
        foreach (var line in Lines(file))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon > 0 && colon < line.Length - 1)
            {
                map[line[..colon]] = line[(colon + 1)..];
            }
        }
    }

    private static IEnumerable<string> Lines(string file)
    {
        string[] lines;
        try
        {
            lines = File.Exists(file) ? File.ReadAllLines(file) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            lines = [];
        }
        return lines.Where(l => l.Length > 0 && l[0] != '#');
    }
}
