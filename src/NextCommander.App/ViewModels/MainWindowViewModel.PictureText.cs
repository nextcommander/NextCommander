using NextCommander.Core.Search;

namespace NextCommander.App.ViewModels;

/// <summary>
/// nc_PictureText (user's request, 19 December 2026): the text in the selected local pictures and PDFs, read offline
/// (<see cref="Services.PictureTextReader"/>), shown in a Lister window to read, select, copy or search.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>The selection (or the item under the cursor) holds a local picture or PDF whose text can be read.</summary>
    public static bool PictureTextAvailable(PanelViewModel panel) =>
        PictureText.Available && panel.GetSelectedEntries().Any(e => !e.IsDirectory && e.Path.IsLocal && PictureText.Supports(e.Extension));

    public async Task ShowPictureTextAsync()
    {
        if (!PictureText.Available)
        {
            await _dialogs.ShowMessageAsync("Text in the picture", "This system has no text recognition NextCommander can use (macOS' own, or the tesseract program).");
            return;
        }
        var paths = ActivePanel.GetSelectedEntries()
            .Where(e => !e.IsDirectory && e.Path.IsLocal && PictureText.Supports(e.Extension))
            .Select(e => e.Path.Path)
            .ToList();
        if (paths.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Text in the picture", "Select pictures or PDFs of this computer.");
            return;
        }
        await Services.PictureTextReader.ShowAsync(paths, Tools);
    }
}
