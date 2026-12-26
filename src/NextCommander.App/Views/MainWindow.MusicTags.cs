using NextCommander.App.Views.Tools;

namespace NextCommander.App.Views;

/// <summary>The music tag editor (nc_EditMusicTags): a window over the main window for the songs the view model hands over.</summary>
public partial class MainWindow
{
    /// <summary>The music tag editor was opened (tests; it is not shown when set).</summary>
    internal static Action<MusicTagsWindow>? MusicTagsOpened { get; set; }

    private void WireMusicTags() => _vm!.MusicTagsRequested += async (_, request) => await ShowMusicTagsAsync(request);

    private async Task ShowMusicTagsAsync(MusicTagsRequest request)
    {
        var window = new MusicTagsWindow(request);
        if (MusicTagsOpened is { } opened)
        {
            opened(window);
            return;
        }
        await window.ShowDialog(this);
    }
}
