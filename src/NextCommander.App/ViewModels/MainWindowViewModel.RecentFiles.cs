using NextCommander.Core.Commands;
using NextCommander.Core.Vfs;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Files > Recent files (user's request, 12 December 2026): the files opened last (Enter, a double click, Open with),
/// the latest first, <see cref="Core.Config.AppSettings.RecentFilesLength"/> of them, opened again from the menu as
/// Enter opens them; Clear at the top of the list.
/// </summary>
public partial class MainWindowViewModel
{
    private void RegisterRecentFileCommands(CommandRegistry c)
    {
        c.Register("nc_OpenRecentFile", "Open a recently opened file again (parameter: its number in Files > Recent files, 1 the latest, or its path)", OpenRecentFileAsync);
        c.Register("nc_ShowRecentFiles", "Show the recently opened files in the active panel", _ => ShowRecentFilesAsync());
        c.Register("nc_ClearRecentFiles", "Clear the list of recently opened files", _ =>
        {
            ClearRecentFiles();
            return Task.CompletedTask;
        });
    }

    /// <summary>The recent files, the latest first.</summary>
    public IReadOnlyList<VfsPath> RecentFiles =>
        [.. _settings.RecentFiles.Take(Math.Max(0, _settings.RecentFilesLength)).Select(TryParsePath).OfType<VfsPath>()];

    private static VfsPath? TryParsePath(string text)
    {
        try
        {
            return VfsPath.Parse(text);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            return null;
        }
    }

    /// <summary>A file was opened: first in the list, an earlier place of it dropped, the list cut to its length.</summary>
    internal void RecordRecentFile(VfsPath path)
    {
        var limit = Math.Max(0, _settings.RecentFilesLength);
        var text = path.ToString();
        var comparison = path.IsLocal && !OperatingSystem.IsLinux() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        _settings.RecentFiles.RemoveAll(p => string.Equals(p, text, comparison));
        if (limit == 0)
        {
            return;
        }
        _settings.RecentFiles.Insert(0, text);
        if (_settings.RecentFiles.Count > limit)
        {
            _settings.RecentFiles.RemoveRange(limit, _settings.RecentFiles.Count - limit);
        }
    }

    internal void ClearRecentFiles() => _settings.RecentFiles.Clear();

    /// <summary>The title of the active panel's list of recent files (the sidebar marks its Recent row by it).</summary>
    public const string RecentFilesTitle = "Recent";

    /// <summary>
    /// nc_ShowRecentFiles (the sidebar's Recent, as Finder's Recents; user's request, 12 December 2026): the recent local
    /// files that are still there as a list in the active panel, under their common folder; Backspace / ".." returns.
    /// </summary>
    public Task ShowRecentFilesAsync()
    {
        var paths = RecentFiles.Where(p => p.IsLocal).ToList();
        var home = VfsPath.Local(_platform.HomeDirectory);
        return ActivePanel.ShowVirtualListAsync(RecentFilesTitle, CommonParentOf(paths) ?? home, async ct =>
        {
            var entries = new List<VfsEntry>();
            foreach (var path in paths)
            {
                try
                {
                    if (await _registry.Resolve(path).GetEntryAsync(path, ct) is { IsDirectory: false } entry)
                    {
                        entries.Add(entry);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
            return entries;
        });
    }

    /// <summary>The folder holding every path (null: none).</summary>
    private static VfsPath? CommonParentOf(IReadOnlyList<VfsPath> paths)
    {
        var common = paths.Count > 0 ? paths[0].Parent : null;
        foreach (var path in paths.Skip(1))
        {
            while (common is not null && path.GetRelativeTo(common) is null)
            {
                common = common.Parent;
            }
        }
        return common;
    }

    /// <summary>A recent file (by its number, 1 the latest, or its path) opened as Enter opens it; one that is gone leaves the list.</summary>
    private async Task OpenRecentFileAsync(string? parameter)
    {
        var recent = RecentFiles;
        VfsPath? path = null;
        if (int.TryParse(parameter, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number))
        {
            path = number >= 1 && number <= recent.Count ? recent[number - 1] : null;
        }
        else if (!string.IsNullOrWhiteSpace(parameter))
        {
            path = TryParsePath(parameter.Trim().Trim('"'));
        }
        if (path is null)
        {
            return;
        }
        VfsEntry? entry;
        try
        {
            entry = await _registry.Resolve(path).GetEntryAsync(path, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            await _dialogs.ShowMessageAsync("Recent files", ex.Message);
            return;
        }
        if (entry is null || entry.IsDirectory)
        {
            _settings.RecentFiles.Remove(path.ToString());
            await _dialogs.ShowMessageAsync("Recent files", $"{path.Name} is no longer there.");
            return;
        }
        await ActivePanel.OpenFileAsync(entry, here: false);
    }
}
