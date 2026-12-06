using NextCommander.App.Services;
using NextCommander.App.Services.Pictures;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Commands;
using NextCommander.Core.Imaging;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Tools > Picture tool (user's request, 6 December 2026): the selected pictures resized, converted or turned, into the
/// other panel, next to the originals or in their place; a job with the progress window, undone with Ctrl+Z.
/// </summary>
public partial class MainWindowViewModel
{
    private void RegisterPictureCommands(CommandRegistry c)
    {
        c.Register("nc_PictureTool", "Picture tool: resize, convert or turn the selected pictures", _ => PictureToolAsync());
        c.Register("nc_PhotoMap", "Map of photos: the selected photos with a GPS place on a map", _ => PhotoMapAsync());
    }

    /// <summary>
    /// Tools > Map of photos (user's request, 6 December 2026): the selected photos (only the selection) on an
    /// OpenStreetMap map, its tiles kept in <c>tiles</c> of the settings folder.
    /// </summary>
    private async Task PhotoMapAsync()
    {
        var photos = ActivePanel.GetSelectedEntries().Where(e => !e.IsDirectory && NextCommander.Columns.PhotoDates.Extensions.Contains(e.Extension)).ToList();
        if (photos.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Map of photos", "Select photos first (JPEG, HEIC, PNG, WebP, TIFF or camera RAW files).");
            return;
        }
        _dialogs.ShowPhotoMap(new Views.Tools.PhotoMapRequest(photos, _registry, GoToFileAsync, Path.Combine(_store.Directory, "tiles")));
    }

    private async Task PictureToolAsync()
    {
        var selected = ActivePanel.GetSelectedEntries();
        var pictures = selected.Where(e => !e.IsDirectory && PictureProcessor.CanRead(e.Extension)).ToList();
        if (pictures.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Picture tool", "Select pictures first (JPEG, PNG, WebP, GIF or BMP).");
            return;
        }
        var other = OtherPanel.CurrentPath is { } path && path != ActivePanel.CurrentPath ? path : null;
        var options = await _dialogs.ShowPictureToolAsync(new PictureToolRequest(pictures, selected.Count - pictures.Count, _settings.PictureTool.Clone(), other?.ToDisplayString()));
        if (options is null)
        {
            return;
        }
        _settings.PictureTool = options.Clone();
        if (options.Output == PictureOutput.Replace
            && !await _dialogs.ConfirmAsync("Picture tool", pictures.Count == 1
                ? $"Replace “{pictures[0].Name}” with the new picture? The original goes to the Recycle Bin when it is on this computer; Ctrl+Z brings it back."
                : $"Replace the {pictures.Count} originals with the new pictures? Originals on this computer go to the Recycle Bin; Ctrl+Z brings them back.", "Replace"))
        {
            return;
        }
        var job = new PictureJob(_registry, pictures, options, options.Output == PictureOutput.OtherPanel ? other : null, _platform.IsAvailable ? _platform : null)
        {
            Interaction = new UiJobInteraction(_dialogs),
        };
        await RunJobAsync(job, false, ActivePanel, pictures);
    }
}
