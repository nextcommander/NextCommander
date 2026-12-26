using System.Globalization;
using NextCommander.App.Services;
using NextCommander.App.Views.Tools;
using NextCommander.Columns;
using NextCommander.Core.Commands;
using NextCommander.Core.Vfs;
using L = NextCommander.Core.Localization.Localizer;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Edit music tags... (user's request, 20 December 2026): the tags of the selected songs (marked ones, else the cursor's)
/// in <see cref="MusicTagsWindow"/>, made by the main window (<see cref="MusicTagsRequested"/>). Saving runs a
/// <see cref="MusicTagJob"/> through the job queue; Ctrl+Z writes the old tags (and covers) back. Songs in an archive
/// are refused.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>nc_EditMusicTags: the main window opens the music tag editor for these songs.</summary>
    public event EventHandler<MusicTagsRequest>? MusicTagsRequested;

    private void RegisterMusicTagCommands(CommandRegistry c) =>
        c.Register("nc_EditMusicTags", "Edit the tags of the selected songs (MP3, FLAC, M4A, Ogg, Opus, WAV, AIFF, WMA ...)", _ => EditMusicTagsAsync());

    /// <summary>The selection holds songs whose tags can be written (the file list menu shows Edit music tags... then).</summary>
    public static bool MusicTagsAvailable(PanelViewModel panel) => panel.GetSelectedEntries().Any(IsSong);

    private static bool IsSong(VfsEntry entry) => !entry.IsDirectory && MusicTagWriter.CanWrite(entry.Name);

    public async Task EditMusicTagsAsync()
    {
        const string title = "Edit music tags";
        var songs = ActivePanel.GetSelectedEntries().Where(IsSong).ToList();
        if (songs.Count == 0)
        {
            await _dialogs.ShowMessageAsync(title, "Select songs whose tags can be changed (MP3, FLAC, M4A, Ogg, Opus, WAV, AIFF, WMA ...).");
            return;
        }
        if (MusicTagJob.ReasonFor(_registry, songs[0].Path) is { } reason)
        {
            await _dialogs.ShowMessageAsync(title, reason);
            return;
        }
        var panel = ActivePanel;
        MusicTagsRequested?.Invoke(this, new MusicTagsRequest(
            songs,
            (path, ct) => MusicTagWriter.ReadAsync(path, _registry, ct),
            edits => SaveMusicTagsAsync(edits, panel, songs)));
    }

    /// <summary>Writes the window's changes as one job of the queue (kept for Ctrl+Z), then reads the panel again.</summary>
    private async Task<MusicTagJob> SaveMusicTagsAsync(IReadOnlyList<MusicTagEdit> edits, PanelViewModel panel, IReadOnlyList<VfsEntry> songs)
    {
        var job = new MusicTagJob(_registry, edits) { Interaction = new UiJobInteraction(_dialogs) };
        await RunJobAsync(job, queue: false, panel, songs);
        await panel.RefreshAsync();
        return job;
    }

#pragma warning disable CA1863 // the pattern is the translation of the running language
    private static string MusicText(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, L.T(pattern), args);
#pragma warning restore CA1863

    /// <summary>Ctrl+Z of a tag change: the fields and pictures it wrote get their old values back.</summary>
    private UndoStep? MusicTagUndo(MusicTagJob job)
    {
        var done = job.Done;
        if (done.Count == 0)
        {
            return null;
        }
        var edits = job.UndoEdits();
        var plan = new List<string>
        {
            done.Count == 1 ? L.T("The old tags are written back into the song:") : MusicText("The old tags are written back into {0} songs:", done.Count),
        };
        plan.AddRange(done.Take(8).Select(d => "  • " + d.Path.Name));
        if (done.Count > 8)
        {
            plan.Add("  " + MusicText("... and {0} more", done.Count - 8));
        }
        var title = done.Count == 1 ? $"{job.Title}: “{done[0].Path.Name}”" : $"{job.Title}: {done.Count} items";
        return new UndoStep(title, async ct =>
        {
            var back = new MusicTagJob(_registry, edits, "Undo music tags");
            await _jobs.RunAsync(back);
            ct.ThrowIfCancellationRequested();
            return new UndoResult(back.Done.Count, [.. back.Errors.Select(e => $"{e.Item}: {e.Message}")]);
        })
        {
            Plan = plan,
            Files = [.. done.Select(d => d.Path.ToDisplayString())],
        };
    }
}
