using System.Diagnostics;
using System.Globalization;
using System.Text;
using NextCommander.Platform.OpenWith;

namespace NextCommander.Platform.Linux;

/// <summary>
/// The desktop's "Open With" list from the freedesktop files, as GLib reads them: the file's MIME type (xdg-mime,
/// else file) and its parent types (mime/subclasses, text/* under text/plain), the apps of mimeapps.list (default,
/// added, removed associations; the desktop's own list first) and of mimeinfo.cache, their .desktop files (localized
/// Name, Icon, Exec; Hidden ones and other types left out). Opening runs the Exec line with its field codes filled.
/// </summary>
public sealed class DesktopApps(IReadOnlyList<string> dataDirs, IReadOnlyList<string> configDirs, string? desktop, Func<string, string?> mimeTypeOf)
{
    /// <summary>The folders of the current user and system (XDG Base Directory variables with their defaults).</summary>
    public static DesktopApps Current { get; } = new(DataDirs(), ConfigDirs(), Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP"), MimeTypeOfFile);

    /// <summary>The apps opening every one of <paramref name="paths"/>, the default first.</summary>
    public IReadOnlyList<OpenWithApp> AppsFor(IReadOnlyList<string> paths) =>
        OpenWithApp.Common(paths.Select(p => mimeTypeOf(p) is { } type ? AppsForType(type) : []).ToList(), StringComparer.Ordinal);

    /// <summary>The apps of a MIME type and its parent types, the default first; <see cref="OpenWithApp.Id"/> = the .desktop file's path.</summary>
    public IReadOnlyList<OpenWithApp> AppsForType(string mimeType)
    {
        var lists = MimeAppsLists();
        var types = WithParents(mimeType);
        var removed = new HashSet<string>(StringComparer.Ordinal);
        string? defaultId = null;
        var ids = new List<string>();
        foreach (var type in types)
        {
            foreach (var list in lists)
            {
                foreach (var id in Values(list, "Removed Associations", type))
                {
                    removed.Add(id);
                }
                defaultId ??= Values(list, "Default Applications", type).FirstOrDefault(id => !removed.Contains(id) && Find(id) is not null);
                ids.AddRange(Values(list, "Added Associations", type));
            }
            foreach (var dir in dataDirs)
            {
                ids.AddRange(Values(Path.Combine(dir, "applications", "mimeinfo.cache"), "MIME Cache", type));
            }
        }
        var result = new List<OpenWithApp>();
        foreach (var id in ids.Where(id => !removed.Contains(id)).Distinct(StringComparer.Ordinal))
        {
            if (Find(id) is { } file && Read(file) is { } entry && (!entry.NoDisplay || id == defaultId))
            {
                result.Add(new OpenWithApp(entry.Name, file, id == (defaultId ?? ids.FirstOrDefault()), entry.Icon));
            }
        }
        return result;
    }

    /// <summary>The program and arguments that open <paramref name="paths"/> with a .desktop file (several runs for %f / %u).</summary>
    public static IReadOnlyList<IReadOnlyList<string>> CommandsFor(string desktopFile, IReadOnlyList<string> paths)
    {
        var entry = Read(desktopFile) ?? throw new IOException($"Not an application: {desktopFile}");
        var words = SplitExec(entry.Exec);
        if (words.Count == 0)
        {
            throw new IOException($"No command in {desktopFile}");
        }
        var single = words.Any(w => w is "%f" or "%u");
        var list = words.Any(w => w is "%F" or "%U");
        // a command with no field code gets the files at its end (as GLib does)
        var runs = single && !list ? paths.Select(p => (IReadOnlyList<string>)[p]).ToList() : [paths];
        var result = new List<IReadOnlyList<string>>();
        foreach (var files in runs)
        {
            var command = new List<string>();
            foreach (var word in words)
            {
                switch (word)
                {
                    case "%f" or "%F":
                        command.AddRange(files);
                        break;
                    case "%u" or "%U":
                        command.AddRange(files.Select(f => new Uri(f).AbsoluteUri));
                        break;
                    case "%i":
                        if (!string.IsNullOrEmpty(entry.Icon))
                        {
                            command.Add("--icon");
                            command.Add(entry.Icon);
                        }
                        break;
                    case "%c":
                        command.Add(entry.Name);
                        break;
                    case "%k":
                        command.Add(desktopFile);
                        break;
                    case "%d" or "%D" or "%n" or "%N" or "%v" or "%m":
                        break; // deprecated codes
                    default:
                        command.Add(word.Replace("%%", "%", StringComparison.Ordinal));
                        break;
                }
            }
            if (!single && !list)
            {
                command.AddRange(files);
            }
            result.Add(command);
        }
        return result;
    }

    /// <summary>Runs <see cref="CommandsFor"/>.</summary>
    public static void Open(string desktopFile, IReadOnlyList<string> paths)
    {
        foreach (var command in CommandsFor(desktopFile, paths))
        {
            var psi = new ProcessStartInfo(command[0]) { UseShellExecute = false };
            if (paths.Count > 0 && Path.GetDirectoryName(paths[0]) is { Length: > 0 } folder)
            {
                psi.WorkingDirectory = folder;
            }
            foreach (var argument in command.Skip(1))
            {
                psi.ArgumentList.Add(argument);
            }
            Process.Start(psi)?.Dispose();
        }
    }

    /// <summary>The Exec line's words: quoted words with \" \` \$ \\ escapes (Desktop Entry Specification).</summary>
    public static IReadOnlyList<string> SplitExec(string exec)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var quoted = false;
        var inWord = false;
        for (var i = 0; i < exec.Length; i++)
        {
            var c = exec[i];
            if (quoted)
            {
                if (c == '\\' && i + 1 < exec.Length)
                {
                    word.Append(exec[++i]);
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    word.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
                inWord = true;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (inWord)
                {
                    words.Add(word.ToString());
                    word.Clear();
                    inWord = false;
                }
            }
            else
            {
                word.Append(c);
                inWord = true;
            }
        }
        if (inWord)
        {
            words.Add(word.ToString());
        }
        return words;
    }

    /// <summary>The type and its parents: mime/subclasses of the data folders, text/* under text/plain.</summary>
    private List<string> WithParents(string mimeType)
    {
        var parents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var dir in dataDirs)
        {
            var file = Path.Combine(dir, "mime", "subclasses");
            if (!File.Exists(file))
            {
                continue;
            }
            foreach (var line in ReadLines(file))
            {
                var parts = line.Split(' ', 2, StringSplitOptions.TrimEntries);
                if (parts.Length == 2)
                {
                    (parents.TryGetValue(parts[0], out var list) ? list : parents[parts[0]] = []).Add(parts[1]);
                }
            }
        }
        var result = new List<string>();
        var queue = new Queue<string>([mimeType]);
        while (queue.Count > 0 && result.Count < 16)
        {
            var type = queue.Dequeue();
            if (result.Contains(type))
            {
                continue;
            }
            result.Add(type);
            foreach (var parent in parents.GetValueOrDefault(type) ?? [])
            {
                queue.Enqueue(parent);
            }
            if (type.StartsWith("text/", StringComparison.Ordinal) && type != "text/plain")
            {
                queue.Enqueue("text/plain");
            }
        }
        return result;
    }

    /// <summary>The mimeapps.list files in the order they count: the desktop's own before the plain one, config before data.</summary>
    private List<string> MimeAppsLists()
    {
        var names = (desktop ?? string.Empty).Split(':', StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.ToLowerInvariant() + "-mimeapps.list").Append("mimeapps.list").ToList();
        var folders = configDirs.Concat(dataDirs.Select(d => Path.Combine(d, "applications")));
        return [.. folders.SelectMany(folder => names.Select(name => Path.Combine(folder, name))).Where(File.Exists)];
    }

    /// <summary>The .desktop file of an id: applications/<id>, or a subfolder for each '-' of it (kde-foo.desktop → kde/foo.desktop).</summary>
    private string? Find(string id)
    {
        foreach (var dir in dataDirs)
        {
            var folder = Path.Combine(dir, "applications");
            var direct = Path.Combine(folder, id);
            if (File.Exists(direct))
            {
                return direct;
            }
            var dash = id.IndexOf('-', StringComparison.Ordinal);
            if (dash > 0 && File.Exists(Path.Combine(folder, id[..dash], id[(dash + 1)..])))
            {
                return Path.Combine(folder, id[..dash], id[(dash + 1)..]);
            }
        }
        return null;
    }

    private sealed record DesktopEntry(string Name, string Exec, string? Icon, bool NoDisplay);

    /// <summary>A .desktop file's [Desktop Entry]: an application that is not Hidden, its Name in the user's language.</summary>
    private static DesktopEntry? Read(string file)
    {
        string? name = null, localName = null, exec = null, icon = null, type = null;
        bool hidden = false, noDisplay = false;
        var language = CultureInfo.CurrentUICulture;
        string[] wanted = [$"Name[{language.Name.Replace('-', '_')}]", $"Name[{language.TwoLetterISOLanguageName}]"];
        var inEntry = false;
        foreach (var line in ReadLines(file))
        {
            if (line.StartsWith('['))
            {
                inEntry = line == "[Desktop Entry]";
                continue;
            }
            if (!inEntry || line.IndexOf('=', StringComparison.Ordinal) is var equals && equals <= 0)
            {
                continue;
            }
            var key = line[..equals].Trim();
            var value = line[(equals + 1)..].Trim();
            switch (key)
            {
                case "Name": name = value; break;
                case "Exec": exec = value; break;
                case "Icon": icon = value; break;
                case "Type": type = value; break;
                case "Hidden": hidden = value == "true"; break;
                case "NoDisplay": noDisplay = value == "true"; break;
                default:
                    if (localName is null && wanted.Contains(key))
                    {
                        localName = value;
                    }
                    break;
            }
        }
        return type == "Application" && !hidden && exec is not null && (localName ?? name) is { } shown
            ? new DesktopEntry(shown, exec, string.IsNullOrEmpty(icon) ? null : icon, noDisplay)
            : null;
    }

    /// <summary>The ';'-separated ids of a key of a section (mimeapps.list, mimeinfo.cache).</summary>
    private static IEnumerable<string> Values(string file, string section, string key)
    {
        if (!File.Exists(file))
        {
            yield break;
        }
        var inSection = false;
        foreach (var line in ReadLines(file))
        {
            if (line.StartsWith('['))
            {
                inSection = line == "[" + section + "]";
                continue;
            }
            if (inSection && line.StartsWith(key + "=", StringComparison.Ordinal))
            {
                foreach (var id in line[(key.Length + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    yield return id;
                }
            }
        }
    }

    private static IEnumerable<string> ReadLines(string file)
    {
        try
        {
            return File.ReadAllLines(file).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#'));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    private static List<string> DataDirs()
    {
        var home = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } h ? h : Path.Combine(Home, ".local", "share");
        var system = Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } d ? d : "/usr/local/share:/usr/share";
        return [home, .. system.Split(':', StringSplitOptions.RemoveEmptyEntries)];
    }

    private static List<string> ConfigDirs()
    {
        var home = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } h ? h : Path.Combine(Home, ".config");
        var system = Environment.GetEnvironmentVariable("XDG_CONFIG_DIRS") is { Length: > 0 } d ? d : "/etc/xdg";
        return [home, .. system.Split(':', StringSplitOptions.RemoveEmptyEntries)];
    }

    /// <summary>The file's MIME type through xdg-mime (the desktop's own database), else file; folders inode/directory.</summary>
    private static string? MimeTypeOfFile(string path)
    {
        if (Directory.Exists(path))
        {
            return "inode/directory";
        }
        foreach (var (program, arguments) in new[] { ("xdg-mime", new[] { "query", "filetype", path }), ("file", new[] { "--mime-type", "-b", path }) })
        {
            try
            {
                var psi = new ProcessStartInfo(program) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var argument in arguments)
                {
                    psi.ArgumentList.Add(argument);
                }
                using var process = Process.Start(psi);
                if (process is null)
                {
                    continue;
                }
                var output = process.StandardOutput.ReadToEnd().Trim();
                process.WaitForExit(5000);
                if (process.ExitCode == 0 && output.Contains('/', StringComparison.Ordinal) && !output.Contains(' ', StringComparison.Ordinal))
                {
                    return output;
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // not installed: the next one
            }
        }
        return null;
    }
}
