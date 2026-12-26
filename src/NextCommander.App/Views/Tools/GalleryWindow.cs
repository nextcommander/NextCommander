using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace NextCommander.App.Views.Tools;

/// <summary>The gallery (nc_Gallery) in a window of its own over the whole screen; its keys go to <see cref="GalleryView"/>.</summary>
public sealed class GalleryWindow : Window
{
    public GalleryWindow(GalleryRequest request)
    {
        Title = "Gallery";
        View = new GalleryView(request);
        Content = View;
        WindowState = WindowState.FullScreen;
        Width = 1200;
        Height = 800;
        View.CloseRequested += (_, _) => Close();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Closing += (_, _) => View.Close();
        Closed += (_, _) => View.Dispose();
    }

    public GalleryView View { get; }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (!e.Handled && View.HandleKey(e.Key, e.KeyModifiers))
        {
            e.Handled = true;
        }
    }
}
