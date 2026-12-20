using NextCommander.Core.Commands;
using NextCommander.Core.Text;
using NextCommander.Core.Vfs;
using NextCommander.App.Services;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Folder notes (<see cref="Core.Config.AppSettings.ShowFolderNotes"/>): nc_ToggleFolderNotes shows / hides the strip
/// under every panel's list, nc_NewFolderNote makes notes.md in the active folder (any writable place) and opens it in the editor; the
/// strip's Edit and its links come here (<see cref="EditFolderNoteAsync"/>, <see cref="OpenFolderNoteLinkAsync"/>).
/// </summary>
public partial class MainWindowViewModel
{
    private void RegisterFolderNoteCommands(CommandRegistry c)
    {
        c.Register("nc_ToggleFolderNotes", "Show or hide the folder notes (README.md, notes.md ...) under the file lists", () =>
            SetShowFolderNotes(!_settings.ShowFolderNotes));
        c.Register("nc_NewFolderNote", "Make a note (notes.md) for the active folder and open it in the editor", _ => NewFolderNoteAsync());
    }

    /// <summary>The folder notes are shown (the menu's check).</summary>
    public bool ShowFolderNotes => _settings.ShowFolderNotes;

    private IEnumerable<PanelViewModel> FolderNoteTabs => LeftSide.Tabs.Concat(RightSide.Tabs);

    internal void SetShowFolderNotes(bool on)
    {
        _settings.ShowFolderNotes = on;
        ApplyFolderNotes();
    }

    /// <summary>After the settings: every panel reads its note again, or takes it away.</summary>
    private void ApplyFolderNotes()
    {
        foreach (var tab in FolderNoteTabs)
        {
            tab.ApplyFolderNotes();
        }
        OnPropertyChanged(nameof(ShowFolderNotes));
    }

    /// <summary>The strip's Edit: the note in the F4 editor (or the editor the settings name).</summary>
    public async Task EditFolderNoteAsync(PanelViewModel panel)
    {
        if (panel.FolderNote is { } note)
        {
            await EditEntryAsync(note.Entry);
        }
    }

    /// <summary>
    /// nc_NewFolderNote: the active folder's note opens in the editor; a folder without one gets notes.md (through its provider, any place but read-only ones) with
    /// the folder's name as its title first, and the notes are shown.
    /// </summary>
    public async Task NewFolderNoteAsync()
    {
        var panel = ActivePanel;
        if (panel.CurrentPath is not { } folder || panel.IsVirtual)
        {
            return;
        }
        if (FolderNotes.Find(panel.AllEntries) is { } existing)
        {
            if (!_settings.ShowFolderNotes)
            {
                SetShowFolderNotes(true);
            }
            await EditEntryAsync(existing);
            return;
        }
        if (ReadOnlyPlaces.ReasonFor(_registry, folder) is { } reason)
        {
            await _dialogs.ShowMessageAsync("New folder note", reason);
            return;
        }
        // any place the panel can write to: written through its provider (a server, a cloud drive, a phone)
        var path = folder.Combine(FolderNotes.NewNoteName);
        var provider = _registry.Resolve(path);
        try
        {
            var title = folder.IsLocal ? Path.GetFileName(Path.TrimEndingDirectorySeparator(folder.Path)) : folder.Name;
            var text = "# " + (string.IsNullOrEmpty(title) ? folder.ToDisplayString() : title) + "\n\n";
            await using var stream = await provider.OpenWriteAsync(path, overwrite: false, CancellationToken.None);
            await stream.WriteAsync(new System.Text.UTF8Encoding(false).GetBytes(text));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            await _dialogs.ShowMessageAsync("New folder note", ex.Message);
            return;
        }
        if (!_settings.ShowFolderNotes)
        {
            SetShowFolderNotes(true);
        }
        await panel.RefreshAsync();
        var made = await provider.GetEntryAsync(path, CancellationToken.None)
            ?? new VfsEntry { Name = FolderNotes.NewNoteName, Path = path, LastWriteTime = DateTime.Now };
        await EditEntryAsync(made);
    }

    /// <summary>
    /// A link of a folder note: web and mail links open in the browser / mail program, a relative link opens its folder
    /// in the panel or its file in the Lister; in-page anchors are left to the strip (false).
    /// </summary>
    public async Task<bool> OpenFolderNoteLinkAsync(PanelViewModel panel, string link)
    {
        if (string.IsNullOrWhiteSpace(link) || link.StartsWith('#'))
        {
            return false;
        }
        if (Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme.Length > 1)
        {
            if (uri.Scheme is "http" or "https" or "mailto")
            {
                _platform.OpenWithDefaultApp(uri.ToString());
            }
            return true;
        }
        if (panel.FolderNote is not { } note || ResolveNoteLink(note.Folder, link) is not { } target)
        {
            return true;
        }
        VfsEntry? entry;
        try
        {
            entry = await _registry.Resolve(target).GetEntryAsync(target, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            entry = null;
        }
        if (entry is null)
        {
            await _dialogs.ShowMessageAsync(note.Entry.Name, $"The link's target was not found: {target.ToDisplayString()}");
        }
        else if (entry.IsDirectory)
        {
            await panel.NavigateAsync(target);
        }
        else
        {
            _dialogs.ShowLister(new ListerRequest([entry], 0, Tools));
        }
        return true;
    }

    /// <summary>A relative link of a note against its folder ("docs/a.md", "../x", "a%20b.txt#part"); null when it leaves the place's root.</summary>
    internal static VfsPath? ResolveNoteLink(VfsPath folder, string link)
    {
        var end = link.IndexOfAny(['#', '?']);
        var path = Uri.UnescapeDataString(end >= 0 ? link[..end] : link).Replace('\\', '/');
        if (path.Length == 0 || path.StartsWith('/'))
        {
            return null;
        }
        var current = folder;
        foreach (var segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }
            if (segment == "..")
            {
                if (current.Parent is not { } parent)
                {
                    return null;
                }
                current = parent;
                continue;
            }
            current = current.Combine(segment);
        }
        return current;
    }
}
