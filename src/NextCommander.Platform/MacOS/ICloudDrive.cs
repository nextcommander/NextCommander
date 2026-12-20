using System.Text;
using System.Xml.Linq;

namespace NextCommander.Platform.MacOS;

/// <summary>
/// iCloud Drive as Finder shows it (user's request, 20 December 2026): its own folder
/// "~/Library/Mobile Documents/com~apple~CloudDocs" is the top ("iCloud Drive", no way up into the Library), and the
/// applications' iCloud folders ("Mobile Documents/&lt;container&gt;/Documents") are listed in it under the applications'
/// names (Pages, Numbers, Shortcuts ...), as if they were its folders.
/// </summary>
public static class ICloudDrive
{
    /// <summary>The name Finder gives the top.</summary>
    public const string Name = "iCloud Drive";

    private const string CloudDocs = "com~apple~CloudDocs";

    /// <summary>Tests: the folder standing for "~/Library/Mobile Documents".</summary>
    public static string? MobileDocumentsOverride { get; set; }

    /// <summary>Tests: the applications to name and draw the containers by.</summary>
    public static IReadOnlyList<string>? ApplicationsOverride { get; set; }

    /// <summary>Containers Finder shows under another name than the application's last id part, by container.</summary>
    private static readonly Dictionary<string, string> s_known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["com~apple~Pages"] = "Pages",
        ["com~apple~Numbers"] = "Numbers",
        ["com~apple~Keynote"] = "Keynote",
        ["com~apple~TextEdit"] = "TextEdit",
        ["com~apple~Preview"] = "Preview",
        ["com~apple~QuickTimePlayerX"] = "QuickTime Player",
        ["com~apple~ScriptEditor2"] = "Script Editor",
        ["iCloud~com~apple~Playgrounds"] = "Swift Playgrounds",
        ["iCloud~com~apple~iBooks"] = "Books",
        ["iCloud~is~workflow~my~workflows"] = "Shortcuts",
        ["com~apple~shortcuts"] = "Shortcuts",
    };

    /// <summary>An application's iCloud folder: what is listed (<paramref name="Documents"/>), its name and its application.</summary>
    public sealed record AppFolder(string Container, string Documents, string Name, string? AppPath);

    /// <summary>"~/Library/Mobile Documents", null outside macOS.</summary>
    public static string? MobileDocuments => MobileDocumentsOverride
        ?? (OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Mobile Documents")
            : null);

    /// <summary>iCloud Drive's own folder, null outside macOS.</summary>
    public static string? Root => MobileDocuments is { } m ? Path.Combine(m, CloudDocs) : null;

    /// <summary>Whether <paramref name="path"/> is iCloud Drive's top.</summary>
    public static bool IsRoot(string path) => Root is { } root && Same(Trim(path), root);

    /// <summary>The applications' iCloud folders that hold a Documents folder, by name.</summary>
    public static IReadOnlyList<AppFolder> AppFolders()
    {
        if (MobileDocuments is not { } mobile || !Directory.Exists(mobile))
        {
            return [];
        }
        List<string> containers;
        try
        {
            containers = [.. Directory.EnumerateDirectories(mobile)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
        var apps = Applications();
        var result = new List<AppFolder>();
        foreach (var container in containers)
        {
            var id = Path.GetFileName(container);
            var documents = Path.Combine(container, "Documents");
            if (id.Equals(CloudDocs, StringComparison.OrdinalIgnoreCase) || id.StartsWith('.') || !Directory.Exists(documents))
            {
                continue;
            }
            result.Add(Describe(id, documents, apps));
        }
        return [.. result.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The application folder <paramref name="path"/> is (its Documents folder) or is inside, else null.</summary>
    public static AppFolder? AppFolderOf(string path)
    {
        if (MobileDocuments is not { } mobile)
        {
            return null;
        }
        var trimmed = Trim(path);
        var prefix = mobile + Path.DirectorySeparatorChar;
        if (!trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var parts = trimmed[prefix.Length..].Split(Path.DirectorySeparatorChar);
        if (parts.Length < 2 || !parts[1].Equals("Documents", StringComparison.Ordinal)
            || parts[0].Equals(CloudDocs, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return Describe(parts[0], Path.Combine(mobile, parts[0], "Documents"), Applications());
    }

    /// <summary>
    /// The folders from iCloud Drive's top down to <paramref name="path"/> with the names Finder gives them
    /// ("iCloud Drive", "Pages", "Drafts"); null when the path is not in iCloud Drive.
    /// </summary>
    public static IReadOnlyList<(string Name, string Path)>? Chain(string path)
    {
        if (Root is not { } root)
        {
            return null;
        }
        var trimmed = Trim(path);
        string start;
        var chain = new List<(string, string)> { (Name, root) };
        if (Same(trimmed, root) || trimmed.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            start = root;
        }
        else if (AppFolderOf(trimmed) is { } app)
        {
            start = app.Documents;
            chain.Add((app.Name, app.Documents));
        }
        else
        {
            return null;
        }
        var rest = trimmed.Length > start.Length ? trimmed[(start.Length + 1)..] : string.Empty;
        var at = start;
        foreach (var part in rest.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            at = Path.Combine(at, part);
            chain.Add((part, at));
        }
        return chain;
    }

    /// <summary>The name Finder shows for the folder <paramref name="path"/> when it is iCloud Drive's top or an application's folder.</summary>
    public static string? NameOf(string path) =>
        IsRoot(path) ? Name : AppFolderOf(path) is { } app && Same(Trim(path), app.Documents) ? app.Name : null;

    /// <summary>
    /// The folder above <paramref name="path"/> as Finder goes up: an application's folder to iCloud Drive's top (the
    /// name to put the cursor on in <paramref name="focusName"/>); null when the usual parent is right (or at the top).
    /// </summary>
    public static string? UpOf(string path, out string? focusName)
    {
        focusName = null;
        if (AppFolderOf(path) is { } app && Same(Trim(path), app.Documents) && Root is { } root)
        {
            focusName = app.Name;
            return root;
        }
        return null;
    }

    private static AppFolder Describe(string container, string documents, IReadOnlyList<string> apps)
    {
        if (!s_known.ContainsKey(container) && DeclaredName(container, apps) is { } declared)
        {
            return new AppFolder(container, documents, declared.Name, declared.App);
        }
        var name = s_known.TryGetValue(container, out var known) ? known : LastPart(container);
        var app = apps.FirstOrDefault(a => Path.GetFileNameWithoutExtension(a).Equals(name, StringComparison.OrdinalIgnoreCase));
        if (app is not null && !s_known.ContainsKey(container))
        {
            name = Path.GetFileNameWithoutExtension(app); // the application's own spelling: "obsidian" → "Obsidian"
        }
        return new AppFolder(container, documents, name, app);
    }

    /// <summary>What the installed apps declare, by container (null: none does), kept while the app list is the same.</summary>
    private static readonly Dictionary<string, (string Name, string App)?> s_declared = new(StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyList<string>? s_declaredFor;

    /// <summary>
    /// The name an installed app gives its container, as Finder shows it: NSUbiquitousContainers → the container's id
    /// ("iCloud~md~obsidian" is "iCloud.md.obsidian") → NSUbiquitousContainerName in the app's Info.plist (20 December
    /// 2026). Only the apps whose Info.plist holds the id are parsed.
    /// </summary>
    private static (string Name, string App)? DeclaredName(string container, IReadOnlyList<string> apps)
    {
        lock (s_declared)
        {
            if (!ReferenceEquals(s_declaredFor, apps))
            {
                s_declared.Clear();
                s_declaredFor = apps;
            }
            if (s_declared.TryGetValue(container, out var kept))
            {
                return kept;
            }
            var id = container.Replace('~', '.');
            var needle = Encoding.UTF8.GetBytes(id);
            (string Name, string App)? found = null;
            foreach (var app in apps)
            {
                var plist = Path.Combine(app, "Contents", "Info.plist");
                try
                {
                    if (!File.Exists(plist) || new FileInfo(plist).Length > 1024 * 1024)
                    {
                        continue;
                    }
                    var bytes = File.ReadAllBytes(plist);
                    if (bytes.AsSpan().IndexOf(needle) >= 0 && ContainerName(bytes, plist, id) is { Length: > 0 } name)
                    {
                        found = (name, app);
                        break;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
            s_declared[container] = found;
            return found;
        }
    }

    /// <summary>NSUbiquitousContainers[id].NSUbiquitousContainerName of an Info.plist (XML read here, binary through plutil).</summary>
    internal static string? ContainerName(byte[] bytes, string plist, string id)
    {
        try
        {
            if (bytes.AsSpan().StartsWith("bplist"u8))
            {
                return OperatingSystem.IsMacOS() ? ContainerNameFromJson(PlistAsJson(plist), id) : null;
            }
            var root = XDocument.Parse(Encoding.UTF8.GetString(bytes)).Root?.Element("dict");
            var containers = ValueOf(root, "NSUbiquitousContainers");
            var value = ValueOf(ValueOf(containers, id), "NSUbiquitousContainerName");
            return value?.Name.LocalName == "string" ? value.Value.Trim() : null;
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or System.Text.Json.JsonException or IOException or InvalidOperationException
            or System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    /// <summary>The element after &lt;key&gt;name&lt;/key&gt; in a plist dict.</summary>
    private static XElement? ValueOf(XElement? dict, string name) =>
        dict?.Elements().SkipWhile(e => !(e.Name.LocalName == "key" && e.Value == name)).Skip(1).FirstOrDefault();

    private static string? ContainerNameFromJson(string? json, string id)
    {
        if (json is null)
        {
            return null;
        }
        using var document = System.Text.Json.JsonDocument.Parse(json);
        return document.RootElement.TryGetProperty("NSUbiquitousContainers", out var containers)
            && containers.TryGetProperty(id, out var container)
            && container.TryGetProperty("NSUbiquitousContainerName", out var name) && name.ValueKind == System.Text.Json.JsonValueKind.String
                ? name.GetString()?.Trim()
                : null;
    }

    private static string? PlistAsJson(string plist)
    {
        using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/plutil", ["-convert", "json", "-o", "-", plist])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        });
        if (process is null)
        {
            return null;
        }
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit(5000);
        return process.ExitCode == 0 ? output : null;
    }

    /// <summary>"iCloud~md~obsidian" → "obsidian", "com~apple~Pages" → "Pages".</summary>
    private static string LastPart(string container)
    {
        var parts = container.Split('~', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 0 ? container : parts[^1];
    }

    private static IReadOnlyList<string>? s_apps;
    private static DateTime s_appsRead;

    /// <summary>The installed applications (read again after a minute).</summary>
    private static IReadOnlyList<string> Applications()
    {
        if (ApplicationsOverride is { } fixedList)
        {
            return fixedList;
        }
        if (s_apps is null || DateTime.UtcNow - s_appsRead > TimeSpan.FromMinutes(1))
        {
            s_apps = OperatingSystem.IsMacOS() ? MacApplications.List(MacApplications.Folders) : [];
            s_appsRead = DateTime.UtcNow;
        }
        return s_apps;
    }

    private static string Trim(string path) => path.Length > 1 ? path.TrimEnd('/', '\\') : path;

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
