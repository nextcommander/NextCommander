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
        if (!entry.Path.IsLocal)
        {
            return await DeleteRemoteFromGalleryAsync(entry);
        }
        if (TrashService is not { IsAvailable: true } trash)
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

    /// <summary>The largest file of a server the gallery keeps a copy of for Ctrl+Z when it deletes it.</summary>
    internal const long GalleryKeptCopyBytes = 2L * 1024 * 1024 * 1024;

    /// <summary>
    /// A file of a server deleted from the gallery (user's request, 20 December 2026): a server has no trash, so the user
    /// is asked first; a copy is kept in the program's temp folder, which Ctrl+Z writes back (with its time when the
    /// place keeps times). Archives and other read-only places say why not.
    /// </summary>
    private async Task<GalleryTrashResult> DeleteRemoteFromGalleryAsync(VfsEntry entry)
    {
        if (ReadOnlyPlaces.ReasonFor(_registry, entry.Path) is { } reason)
        {
            return new GalleryTrashResult(false, null, reason);
        }
        var keep = entry.Size <= GalleryKeptCopyBytes;
#pragma warning disable CA1863 // the pattern is the translation of the running language
        var question = string.Format(CultureInfo.CurrentCulture, keep
            ? L.T("“{0}” is not on this computer, and its place has no trash. Delete it? A copy is kept on this computer, so Ctrl+Z can put it back.")
            : L.T("“{0}” is not on this computer, and its place has no trash. Delete it for good?"), entry.Name);
#pragma warning restore CA1863
        if (!await _dialogs.ConfirmAsync("Gallery", question, "Delete", new Views.Dialogs.ConfirmOptions(Views.Dialogs.DialogTone.Bad)))
        {
            return new GalleryTrashResult(false, null, "The file was not deleted.");
        }
        var provider = _registry.Resolve(entry.Path);
        string? copy = null;
        try
        {
            if (keep)
            {
                var folder = Path.Combine(Core.Config.PrivateTemp.Folder("NextCommander-gallery-deleted"), Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                copy = Path.Combine(folder, EntryNames.Leaf(entry.Name));
                await using (var source = await provider.OpenReadAsync(entry.Path, CancellationToken.None))
                await using (var output = File.Create(copy))
                {
                    await source.CopyToAsync(output);
                }
            }
            await provider.DeleteAsync(entry.Path, recursive: false, CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException)
        {
            return new GalleryTrashResult(false, null, ex.Message);
        }
        if (copy is null)
        {
            return new GalleryTrashResult(true, null, null);
        }
        var kept = copy;
        var step = new UndoStep(string.Format(CultureInfo.CurrentCulture, "Delete “{0}”", entry.Name), async ct =>
        {
            try
            {
                var target = _registry.Resolve(entry.Path);
                await using (var source = File.OpenRead(kept))
                await using (var output = await target.OpenWriteAsync(entry.Path, overwrite: false, ct))
                {
                    await source.CopyToAsync(output, ct);
                }
                if (target.Capabilities.HasFlag(ProviderCapabilities.SetTimes))
                {
                    await target.SetTimesAsync(entry.Path, null, entry.LastWriteTime, ct);
                }
                return new UndoResult(1, []);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
            {
                return new UndoResult(0, [$"{entry.Path.ToDisplayString()}: {ex.Message}"]);
            }
        })
        {
            Files = [entry.Path.ToDisplayString()],
        };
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
