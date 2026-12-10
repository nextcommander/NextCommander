using System.IO.Compression;
using System.Text.Json;

namespace NextCommander.Core.Config;

/// <summary>
/// Export and import of the settings (Configuration > Export / Import settings): one zip with settings.json
/// (options, connections, Hotlist, shortcuts, button bars ...) and the user's own themes, icon packs and language
/// files, to set up a new installation the same way. Saved passwords go along only when asked for; they can be read
/// on another computer only when a master password protects them.
/// </summary>
public static class SettingsTransfer
{
    /// <summary>Describes the export (when, from which system); also marks a zip as a settings export.</summary>
    public const string ManifestName = "nextcommander-export.json";

    public const string SettingsFile = "settings.json";
    public const string SecretsFile = "secrets.json";
    public const string SecretsKeyFile = "secrets.key";

    /// <summary>Folders of the settings folder that go along: the user's own themes, icon packs and languages.</summary>
    public static readonly IReadOnlyList<string> Folders = ["themes", "iconpacks", "languages"];

    /// <summary>The most files an export may hold: a package from another computer or a sync folder is not trusted to be small.</summary>
    public const int MaxEntries = 5000;

    /// <summary>The most an export may unpack to, in bytes (settings.json, passwords and the user's own themes, icon packs, languages).</summary>
    public const long MaxUnpackedBytes = 512L << 20;

    /// <summary>The most settings.json may be (it is read into memory).</summary>
    public const long MaxSettingsBytes = 64L << 20;

    /// <summary>The most a package may be as a file (the sync folder's is downloaded first).</summary>
    public const long MaxPackageBytes = 512L << 20;

    /// <summary>What an export holds (shown before importing it).</summary>
    public sealed record Summary(DateTime? Exported, string? Machine, int Connections, int HotlistEntries, int UserFiles, bool HasPasswords);

    private sealed record Manifest(int Version, DateTime Exported, string Machine, string System);

    /// <summary>
    /// Writes the settings folder's settings (and with <paramref name="includePasswords"/> secrets.json; with
    /// <paramref name="includeMachineKey"/> also the key that only works on this computer, for a backup) into a zip.
    /// </summary>
    /// <param name="settingsJson">Written as settings.json instead of the folder's file (the settings sync: parts kept
    /// on this computer carry the sync folder's values).</param>
    public static void Export(string settingsDirectory, string zipPath, bool includePasswords, bool includeMachineKey = false, string? settingsJson = null)
    {
        var settings = Path.Combine(settingsDirectory, SettingsFile);
        if (!File.Exists(settings))
        {
            throw new FileNotFoundException("There are no settings to export yet.", settings);
        }
        var folder = Path.GetDirectoryName(Path.GetFullPath(zipPath))!;
        var sensitive = includePasswords || includeMachineKey; // the passwords or the key to them: for their owner only, from the first byte
        if (sensitive)
        {
            PrivateFiles.CreateDirectory(folder);
        }
        else
        {
            Directory.CreateDirectory(folder);
        }
        var temporary = zipPath + ".part";
        using (var zip = new ZipArchive(sensitive ? PrivateFiles.Create(temporary) : new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None), ZipArchiveMode.Create))
        {
            var manifest = new Manifest(1, DateTime.UtcNow, Environment.MachineName, Environment.OSVersion.ToString());
            using (var writer = new StreamWriter(zip.CreateEntry(ManifestName).Open()))
            {
                writer.Write(JsonSerializer.Serialize(manifest, SettingsStore.JsonOptions));
            }
            if (settingsJson is null)
            {
                zip.CreateEntryFromFile(settings, SettingsFile);
            }
            else
            {
                using var writer = new StreamWriter(zip.CreateEntry(SettingsFile).Open());
                writer.Write(settingsJson);
            }
            var files = new List<string>();
            if (includePasswords)
            {
                files.Add(SecretsFile);
            }
            if (includeMachineKey)
            {
                files.Add(SecretsKeyFile);
            }
            foreach (var name in files.Where(f => File.Exists(Path.Combine(settingsDirectory, f))))
            {
                zip.CreateEntryFromFile(Path.Combine(settingsDirectory, name), name);
            }
            foreach (var sub in Folders)
            {
                var source = Path.Combine(settingsDirectory, sub);
                if (!Directory.Exists(source))
                {
                    continue;
                }
                foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                {
                    zip.CreateEntryFromFile(file, sub + "/" + Path.GetRelativePath(source, file).Replace('\\', '/'));
                }
            }
        }
        File.Move(temporary, zipPath, overwrite: true);
        if (sensitive)
        {
            PrivateFiles.Restrict(zipPath);
        }
    }

    /// <summary>Reads what an export holds; <see cref="InvalidDataException"/> when the file is not a settings export.</summary>
    public static Summary Inspect(string zipPath)
    {
        using var zip = OpenExport(zipPath);
        var settings = ReadSettings(zip);
        Manifest? manifest = null;
        if (zip.GetEntry(ManifestName) is { } entry)
        {
            using var stream = entry.Open();
            try
            {
                manifest = JsonSerializer.Deserialize<Manifest>(stream, SettingsStore.JsonOptions);
            }
            catch (JsonException)
            {
                // a broken manifest only loses the date
            }
        }
        var userFiles = zip.Entries.Count(e => Folders.Any(f => e.FullName.StartsWith(f + "/", StringComparison.Ordinal)) && e.Name.Length > 0);
        return new Summary(manifest?.Exported, manifest?.Machine, settings.Connections.Count, settings.Hotlist.Count, userFiles,
            zip.GetEntry(SecretsFile) is not null);
    }

    /// <summary>
    /// Puts an export into the settings folder: the current settings are first kept in
    /// &lt;settings&gt;/backups/settings-&lt;time&gt;.zip (returned). Files of the user's folders with the same name are
    /// replaced, others stay. The running program has to start again to use them.
    /// </summary>
    public static string Import(string zipPath, string settingsDirectory)
    {
        using var zip = OpenExport(zipPath);
        ReadSettings(zip); // refuse anything that is not a settings export before touching the folder
        var root = Path.GetFullPath(settingsDirectory);
        var backup = Path.Combine(root, "backups", $"settings-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        if (File.Exists(Path.Combine(root, SettingsFile)))
        {
            Export(root, backup, includePasswords: true, includeMachineKey: true);
        }
        var budget = MaxUnpackedBytes;
        foreach (var entry in zip.Entries)
        {
            var name = entry.FullName.Replace('\\', '/');
            var allowed = name is SettingsFile or SecretsFile or SecretsKeyFile
                || (entry.Name.Length > 0 && Folders.Any(f => name.StartsWith(f + "/", StringComparison.Ordinal)));
            if (!allowed)
            {
                continue;
            }
            var target = Path.GetFullPath(Path.Combine(root, name));
            if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                continue; // "../" in a name: never outside the settings folder
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var input = entry.Open();
            using var output = name is SecretsFile or SecretsKeyFile
                ? PrivateFiles.Create(target)
                : new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None);
            budget -= CopyLimited(input, output, budget);
        }
        if (zip.GetEntry(SecretsFile) is not null && zip.GetEntry(SecretsKeyFile) is null)
        {
            // passwords of another computer come with their master password; this computer's key does not open them
            File.Delete(Path.Combine(root, SecretsKeyFile));
        }
        return backup;
    }

    private static ZipArchive OpenExport(string zipPath)
    {
        ZipArchive zip;
        try
        {
            zip = ZipFile.OpenRead(zipPath);
        }
        catch (InvalidDataException)
        {
            throw new InvalidDataException("The file is not a NextCommander settings export.");
        }
        try
        {
            CheckSize(zip);
        }
        catch
        {
            zip.Dispose();
            throw;
        }
        return zip;
    }

    private static void CheckSize(ZipArchive zip)
    {
        if (zip.Entries.Count > MaxEntries)
        {
            throw new InvalidDataException("The settings export holds too many files.");
        }
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            total += entry.Length;
            if (total > MaxUnpackedBytes || (entry.FullName == SettingsFile && entry.Length > MaxSettingsBytes))
            {
                throw new InvalidDataException("The settings export is too big.");
            }
        }
    }

    /// <summary>Copies at most <paramref name="limit"/> bytes (the size an entry says it has can be a lie); returns how many.</summary>
    private static long CopyLimited(Stream input, Stream output, long limit)
    {
        var buffer = new byte[81920];
        long copied = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            copied += read;
            if (copied > limit)
            {
                throw new InvalidDataException("The settings export is too big.");
            }
            output.Write(buffer, 0, read);
        }
        return copied;
    }

    private static AppSettings ReadSettings(ZipArchive zip)
    {
        if (zip.GetEntry(SettingsFile) is not { } entry)
        {
            throw new InvalidDataException("The file is not a NextCommander settings export.");
        }
        using var stream = entry.Open();
        var text = new MemoryStream();
        CopyLimited(stream, text, MaxSettingsBytes);
        text.Position = 0;
        try
        {
            return JsonSerializer.Deserialize<AppSettings>(text, SettingsStore.JsonOptions)
                ?? throw new InvalidDataException("The settings in the file are empty.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(string.Format(System.Globalization.CultureInfo.CurrentCulture, "The settings in the file cannot be read: {0}", ex.Message), ex);
        }
    }
}
