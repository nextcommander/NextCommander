using NextCommander.Core.Vfs;
using NextCommander.Platform.OpenWith;
using Serilog;

namespace NextCommander.App.ViewModels;

/// <summary>
/// "Open With" (user's request, 12 December 2026): the programs the system offers for the selected files (or the one
/// under the cursor), and opening them with one. Files of an archive or a server are asked about through an empty
/// stand-in of the same name and copied to the temp folder only when opened.
/// </summary>
public sealed partial class PanelViewModel
{
    /// <summary>Kinds of files (extensions) asked about at most; a bigger mixed selection is judged by its first kinds.</summary>
    internal const int MaxOpenWithKinds = 20;

    /// <summary>The system's apps for the selection, the default first; empty with nothing to open (".." or no file).</summary>
    public async Task<IReadOnlyList<OpenWithApp>> AppsToOpenAsync()
    {
        var entries = GetSelectedEntries();
        if (entries.Count == 0)
        {
            return [];
        }
        // one file of each kind tells the apps of all of them (the same extension, the same type)
        var samples = entries
            .GroupBy(e => (e.IsDirectory, e.IsDirectory ? System.IO.Path.GetExtension(e.Name) : e.Extension), (_, group) => group.First())
            .Take(MaxOpenWithKinds)
            .ToList();
        var paths = new List<string>();
        foreach (var entry in samples)
        {
            if (entry.Path.IsLocal)
            {
                paths.Add(entry.Path.Path);
            }
            else if (!entry.IsDirectory && StandIn(entry) is { } standIn)
            {
                paths.Add(standIn);
            }
        }
        if (paths.Count == 0)
        {
            return [];
        }
        try
        {
            // Windows asks the shell's COM objects on the UI thread (an STA); elsewhere a moment on the pool
            if (AppsOverride is { } apps)
            {
                return apps(paths);
            }
            return OperatingSystem.IsWindows() ? _platform.AppsToOpen(paths) : await Task.Run(() => _platform.AppsToOpen(paths));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                                       or System.Runtime.InteropServices.ExternalException or System.ComponentModel.Win32Exception)
        {
            Log.Warning(ex, "Could not list the apps to open {Paths} with", paths);
            return [];
        }
    }

    /// <summary>Opens the selection with <paramref name="app"/>: local paths as they are, other files through temp copies.</summary>
    public async Task OpenSelectionWithAsync(OpenWithApp app)
    {
        var opened = GetSelectedEntries().Where(e => !e.IsDirectory).Select(e => e.Path).ToList();
        var paths = await LocalPathsOfSelectionAsync();
        if (paths.Count > 0)
        {
            (OpenWithOverride ?? _platform.OpenWith)(app, paths);
            foreach (var path in Enumerable.Reverse(opened))
            {
                FileOpened?.Invoke(this, path);
            }
        }
    }

    /// <summary>Opens instead of the system (tests).</summary>
    internal static Action<OpenWithApp, IReadOnlyList<string>>? OpenWithOverride { get; set; }

    /// <summary>Lists the apps instead of the system (tests).</summary>
    internal static Func<IReadOnlyList<string>, IReadOnlyList<OpenWithApp>>? AppsOverride { get; set; }

    /// <summary>The selection's local paths, files of other places copied to the temp folder (their folders left out).</summary>
    public async Task<IReadOnlyList<string>> LocalPathsOfSelectionAsync()
    {
        var paths = new List<string>();
        foreach (var entry in GetSelectedEntries())
        {
            if (entry.Path.IsLocal)
            {
                paths.Add(entry.Path.Path);
            }
            else if (!entry.IsDirectory)
            {
                paths.Add(await ExtractToTempAsync(entry));
            }
        }
        return paths;
    }

    /// <summary>An empty file named like <paramref name="entry"/> in the temp folder, so the system can be asked about its kind.</summary>
    private static string? StandIn(VfsEntry entry)
    {
        try
        {
            var folder = System.IO.Path.Combine(NextCommander.Core.Config.PrivateTemp.Folder("NextCommander-openwith"), "kinds");
            Directory.CreateDirectory(folder);
            var path = System.IO.Path.Combine(folder, EntryNames.Leaf(entry.Name));
            if (!File.Exists(path))
            {
                File.WriteAllBytes(path, []);
            }
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Debug(ex, "No stand-in for {Name}", entry.Name);
            return null;
        }
    }
}
