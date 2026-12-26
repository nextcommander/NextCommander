using Avalonia.Interactivity;

namespace NextCommander.App.Views;

/// <summary>The plugin's state of the folder after the path (Git's branch): a click runs its action.</summary>
public partial class FilePanelView
{
    private async void OnFolderStatusClick(object? sender, RoutedEventArgs e)
    {
        Activated?.Invoke(this, EventArgs.Empty);
        if (_vm is { } panel)
        {
            await panel.RunFolderStatusAsync();
        }
        FocusList();
    }
}
