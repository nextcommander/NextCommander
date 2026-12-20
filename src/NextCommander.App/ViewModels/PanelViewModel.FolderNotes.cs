using NextCommander.Core.Text;
using NextCommander.Core.Vfs;
using Serilog;

namespace NextCommander.App.ViewModels;

/// <summary>A folder's note as read: its folder, its entry, the text (at most <see cref="FolderNotes.MaxBytes"/>).</summary>
public sealed record FolderNote(VfsPath Folder, VfsEntry Entry, string Text, bool IsMarkdown, bool Truncated);

/// <summary>
/// Folder notes (<see cref="Core.Config.AppSettings.ShowFolderNotes"/>): the folder's README.md / README / readme.txt /
/// notes.md (<see cref="FolderNotes.Find"/>) is read in the background after the listing, through the folder's provider
/// (local and remote alike), and shown under the file list by the view. Leaving the folder cancels the reading; a
/// watched change of the note's size or time reads it again.
/// </summary>
public partial class PanelViewModel
{
    private CancellationTokenSource? _folderNoteCts;

    /// <summary>The entry being read or shown (an unchanged entry is not read again).</summary>
    private VfsEntry? _folderNoteEntry;

    private FolderNote? _folderNote;

    /// <summary>The note of the shown folder; null while there is none (or the setting is off).</summary>
    public FolderNote? FolderNote
    {
        get => _folderNote;
        private set
        {
            if (SetProperty(ref _folderNote, value))
            {
                OnPropertyChanged(nameof(ShowFolderNote));
            }
        }
    }

    /// <summary>The strip under the list is shown: the setting is on and the folder has a note.</summary>
    public bool ShowFolderNote => _settings.ShowFolderNotes && _folderNote is not null;

    /// <summary>The running reading of the note (tests wait for it).</summary>
    public Task FolderNoteTask { get; private set; } = Task.CompletedTask;

    /// <summary>After the setting changed: reads the note, or takes it away.</summary>
    public void ApplyFolderNotes()
    {
        _folderNoteEntry = null;
        StartFolderNote();
        OnPropertyChanged(nameof(ShowFolderNote));
    }

    private void StopFolderNote()
    {
        _folderNoteCts?.Cancel();
        _folderNoteCts?.Dispose();
        _folderNoteCts = null;
    }

    /// <summary>After a listing: the folder's note is read when it is new or changed.</summary>
    private void StartFolderNote()
    {
        var folder = CurrentPath;
        var entry = _settings.ShowFolderNotes && !IsVirtual && folder is not null && _readError is null ? FolderNotes.Find(_entries) : null;
        if (entry is null || folder is null)
        {
            StopFolderNote();
            _folderNoteEntry = null;
            FolderNote = null;
            return;
        }
        if (entry == _folderNoteEntry)
        {
            return;
        }
        StopFolderNote();
        _folderNoteEntry = entry;
        if (_folderNote is { } shown && shown.Folder != folder)
        {
            FolderNote = null; // not the note of another folder while this one is read
        }
        var cts = new CancellationTokenSource();
        _folderNoteCts = cts;
        FolderNoteTask = ReadFolderNoteAsync(folder, entry, cts.Token);
    }

    private async Task ReadFolderNoteAsync(VfsPath folder, VfsEntry entry, CancellationToken token)
    {
        try
        {
            var provider = _registry.Resolve(entry.Path);
            var (text, truncated) = await Task.Run(async () =>
            {
                await using var stream = await provider.OpenReadAsync(entry.Path, token).ConfigureAwait(false);
                return await FolderNotes.ReadAsync(stream, token).ConfigureAwait(false);
            }, token);
            if (!token.IsCancellationRequested && CurrentPath == folder)
            {
                FolderNote = new FolderNote(folder, entry, text, FolderNotes.IsMarkdown(entry.Name), truncated);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            // a note that cannot be read is simply not shown
            Log.Information(ex, "The folder note {Path} could not be read", entry.Path);
            if (!token.IsCancellationRequested)
            {
                FolderNote = null;
            }
        }
    }
}
