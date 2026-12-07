using NextCommander.App.Services;
using NextCommander.App.Services.Pictures;
using NextCommander.Core.Commands;
using NextCommander.Core.Imaging;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Tools > Picture tool and Map of photos (user's requests, 6 December 2026), both shown in place of the other panel:
/// the selected pictures resized, converted or turned (undone with Ctrl+Z); the selected photos on a map.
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
        ShowPanelTool(new Views.Tools.PhotoMapRequest(photos, _registry, GoToFileAsync, Path.Combine(_store.Directory, "tiles")));
    }

    private async Task PictureToolAsync()
    {
        var selected = ActivePanel.GetSelectedEntries();
        var pictures = selected.Where(e => !e.IsDirectory && PictureProcessor.CanRead(e.Extension)).ToList();
        if (pictures.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Picture tool", "Select pictures first (JPEG, PNG, WebP, HEIC, RAW, GIF or BMP).");
            return;
        }
        var other = OtherPanel.CurrentPath is { } path && path != ActivePanel.CurrentPath ? path : null;
        var panel = ActivePanel;
        ShowPanelTool(new Views.Tools.PictureToolRequest(pictures, selected.Count - pictures.Count, _settings.PictureTool.Clone(), other, _registry)
        {
            Trash = _platform.IsAvailable ? _platform : null,
            Interaction = new UiJobInteraction(_dialogs),
            Save = options => _settings.PictureTool = options,
            JobDone = job => _ = AfterJobAsync(job, panel, pictures),
            Undo = () => ExecuteAsync("nc_Undo"),
            OpenFolder = folder => panel.NavigateAsync(folder),
        });
    }

    // ---------------------------------------------------------------- a tool in the other panel

    /// <summary>
    /// The tool shown in place of the other panel, like the folder sizes (user's requests, 6 December 2026): a
    /// <see cref="Views.Tools.PictureToolRequest"/> or a <see cref="Views.Tools.PhotoMapRequest"/>; null = none. The
    /// window puts its view there; its Maximize moves it to a page of its own.
    /// </summary>
    public object? PanelTool
    {
        get => _panelTool;
        private set => SetProperty(ref _panelTool, value);
    }

    private object? _panelTool;

    /// <summary>The side the tool covers.</summary>
    public TabSideViewModel? PanelToolSide { get; private set; }

    /// <summary>A tool in place of the other panel (the Quick View, the folder sizes and another tool there close).</summary>
    public void ShowPanelTool(object request)
    {
        QuickViewSide = null;
        CloseDiskUsage();
        PanelToolSide = OtherSide;
        PanelTool = request;
    }

    /// <summary>Puts the panel back.</summary>
    public void ClosePanelTool()
    {
        PanelToolSide = null;
        PanelTool = null;
    }
}
