using NextCommander.App.Views.Tools;

namespace NextCommander.App.Views;

/// <summary>The gallery (nc_Gallery, user's request, 20 December 2026) in a window over the whole screen.</summary>
public partial class MainWindow
{
    /// <summary>The gallery's window while it is open (tests).</summary>
    internal GalleryWindow? Gallery { get; private set; }

    private void WireGallery() => _vm!.GalleryRequested += (_, request) => ShowGallery(request);

    private void ShowGallery(GalleryRequest request)
    {
        Gallery?.Close();
        var window = new GalleryWindow(request);
        Gallery = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(Gallery, window))
            {
                Gallery = null;
            }
            Activate();
            ActiveView.FocusList();
        };
        window.Show(this);
        window.View.Focus();
    }
}
