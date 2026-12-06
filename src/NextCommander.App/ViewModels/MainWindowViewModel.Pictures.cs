using NextCommander.App.Services;
using NextCommander.App.Services.Pictures;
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
        var panel = ActivePanel;
        ShowPictureTool(new Views.Tools.PictureToolRequest(pictures, selected.Count - pictures.Count, _settings.PictureTool.Clone(), other, _registry)
        {
            Trash = _platform.IsAvailable ? _platform : null,
            Interaction = new UiJobInteraction(_dialogs),
            Save = options => _settings.PictureTool = options,
            JobDone = job => _ = AfterJobAsync(job, panel, pictures),
            Undo = () => ExecuteAsync("nc_Undo"),
            OpenFolder = folder => panel.NavigateAsync(folder),
        });
    }

    // ---------------------------------------------------------------- the picture tool in the other panel

    /// <summary>
    /// The picture tool shown in place of the other panel, like the folder sizes (user's request, 6 December 2026);
    /// null = not shown. The window puts the view there; its Maximize moves it to a page of its own.
    /// </summary>
    public Views.Tools.PictureToolRequest? PictureTool
    {
        get => _pictureTool;
        private set => SetProperty(ref _pictureTool, value);
    }

    private Views.Tools.PictureToolRequest? _pictureTool;

    /// <summary>The side the picture tool covers.</summary>
    public TabSideViewModel? PictureToolSide { get; private set; }

    /// <summary>The picture tool in place of the other panel (the Quick View and the folder sizes there close).</summary>
    public void ShowPictureTool(Views.Tools.PictureToolRequest request)
    {
        QuickViewSide = null;
        CloseDiskUsage();
        PictureToolSide = OtherSide;
        PictureTool = request;
    }

    /// <summary>Puts the panel back.</summary>
    public void ClosePictureTool()
    {
        PictureToolSide = null;
        PictureTool = null;
    }
}
