using System.Globalization;
using NextCommander.App.Services;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Commands;
using NextCommander.Core.Vfs;
using L = NextCommander.Core.Localization.Localizer;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The gallery (nc_Gallery, F11; user's request, 20 December 2026): the pictures, videos and PDFs of the active panel
/// (or of its marked items when more than one is marked) in a window over the whole screen, starting at the cursor's
/// item, for sorting photos by keys (<see cref="GalleryView"/>). Deleting goes to the trash with an undo step that
/// Ctrl+Z brings back in the gallery as in the main window; tags are the Mark > Tags ones, M marks the item in the panel.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>The window should show the gallery.</summary>
    public event EventHandler<GalleryRequest>? GalleryRequested;

    private void RegisterGalleryCommands(CommandRegistry c) =>
        c.Register("nc_Gallery", "Gallery: the pictures, videos and PDF files of the folder (or the selection) one by one over the whole screen, sorted with keys", _ => OpenGalleryAsync());

    /// <summary>Whether the panel has anything the gallery shows (the file list menu's item).</summary>
    public static bool GalleryAvailable(PanelViewModel panel) =>
        panel.Items.Any(i => i is { IsParent: false, Entry: { } entry } && GalleryView.KindOf(entry) is not null);

    private async Task OpenGalleryAsync()
    {
        var panel = ActivePanel;
        var marked = panel.Items.Where(i => i.IsMarked && i.Entry is not null).Select(i => i.Entry!).ToList();
        var source = marked.Count > 1 ? marked : [.. panel.Items.Where(i => i is { IsParent: false, Entry: not null }).Select(i => i.Entry!)];
        var items = source.Where(e => GalleryView.KindOf(e) is not null).ToList();
        if (items.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Gallery", "There are no pictures, videos or PDF files here.");
            return;
        }
        var cursor = panel.CursorItem?.Entry?.Path;
        var start = Math.Max(0, items.FindIndex(e => e.Path == cursor));
        // the pictures measured in earlier runs (sharpness, likeness), read once
        var folder = _store.Directory;
        await Task.Run(() => Services.Pictures.PictureQualityReader.UseFolder(folder));
        GalleryRequested?.Invoke(this, new GalleryRequest(items, start, _registry)
        {
            Thumbnails = panel.Thumbnails,
            TagList = [.. _settings.Tags],
            Tags = Tags,
            IsMarked = entry => ItemOf(panel, entry)?.IsMarked == true,
            ToggleMark = entry =>
            {
                if (ItemOf(panel, entry) is { } item)
                {
                    panel.ToggleMark(item);
                }
            },
            Trash = TrashFromGalleryAsync,
#pragma warning disable CA1863 // the pattern is the translation of the running language
            AskPassword = (name, wrong) => _dialogs.PromptPasswordAsync("Gallery", wrong
                ? string.Format(CultureInfo.CurrentCulture, L.T("The password of {0} is not right. Enter it again:"), name)
                : string.Format(CultureInfo.CurrentCulture, L.T("{0} is protected by a password. Its password:"), name)),
#pragma warning restore CA1863
            Undo = async step =>
            {
                if (ReferenceEquals(Undo.Next, step))
                {
                    Undo.Pop(); // undone here: not again by Ctrl+Z in the main window
                }
                return await UndoHistory.RunStepAsync(step, CancellationToken.None);
            },
            CombineUndo = CombineGalleryUndo,
            Closed = (last, changed) => _ = GalleryClosedAsync(panel, last, changed),
        });
    }

    /// <summary>
    /// The steps of files the gallery moved to the trash together ("Keep the best of this group") as one step of the
    /// main window's history too: taken off its top (where <see cref="TrashFromGalleryAsync"/> put them) and pushed as one.
    /// </summary>
    private UndoStep CombineGalleryUndo(IReadOnlyList<UndoStep> steps)
    {
        var combined = FileUndo.ForTrashedFiles(steps);
        for (var i = steps.Count - 1; i >= 0 && ReferenceEquals(Undo.Next, steps[i]); i--)
        {
            Undo.Pop();
        }
        Undo.Push(combined);
        return combined;
    }

    private static FileItemViewModel? ItemOf(PanelViewModel panel, VfsEntry entry) =>
        panel.Items.FirstOrDefault(i => i.Entry is { } e && e.Path == entry.Path);

    /// <summary>One item to the trash; its undo step goes onto the main window's history too.</summary>
    private async Task<GalleryTrashResult> TrashFromGalleryAsync(VfsEntry entry)
    {
        if (!entry.Path.IsLocal || TrashService is not { IsAvailable: true } trash)
        {
            return new GalleryTrashResult(false, null, "Only files of this computer go to the trash from the gallery.");
        }
        var since = DateTime.Now;
        string? placedAt = null;
        try
        {
            if (trash is ITrashPlacement placement)
            {
                placedAt = await placement.MoveToTrashReturningPathAsync(entry.Path.Path, CancellationToken.None);
            }
            else
            {
                await trash.MoveToTrashAsync(entry.Path.Path, CancellationToken.None);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new GalleryTrashResult(false, null, ex.Message);
        }
        var store = TrashOverride is null ? _platform.TrashStore : TrashOverride as Platform.Trash.ITrashStore;
        var step = FileUndo.ForTrashedFile(entry.Path, placedAt, store, since);
        Undo.Push(step);
        return new GalleryTrashResult(true, step, null);
    }

    /// <summary>The panel is read again when files changed, and its cursor goes to the item the gallery showed last.</summary>
    private async Task GalleryClosedAsync(PanelViewModel panel, VfsEntry? last, bool changed)
    {
        _ = Task.Run(Services.Pictures.PictureQualityReader.Save);
        if (changed)
        {
            await panel.RefreshAsync();
        }
        if (last is not null && ItemOf(panel, last) is { } item)
        {
            panel.CursorItem = item;
        }
    }
}
