namespace NextCommander.App.ViewModels;

/// <summary>
/// nc_Share (macOS, user's request, 19 December 2026): the system's share menu for the selected local files, as Finder's
/// Share: AirDrop, Messages, Mail, Notes and the sharing extensions installed. The main window shows it at the panel
/// (<see cref="ShowSharePicker"/>); files of other places are left out (copy them here first).
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>Shows the system's share menu for the paths at the active panel (set by the main window); whether it was shown.</summary>
    public Func<IReadOnlyList<string>, bool>? ShowSharePicker { get; set; }

    /// <summary>The share menu exists on this system (macOS).</summary>
    public static bool ShareAvailable => OperatingSystem.IsMacOS();

    private async Task ShareAsync()
    {
        if (!ShareAvailable)
        {
            return; // the menu items are hidden elsewhere
        }
        var paths = ActivePanel.GetSelectedEntries().Where(e => e.Path.IsLocal).Select(e => e.Path.Path).ToList();
        if (paths.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Share files", "Only files and folders of this computer can be shared this way: copy them here first.");
            return;
        }
        if (ShowSharePicker?.Invoke(paths) != true)
        {
            await _dialogs.ShowMessageAsync("Share files", "The system's share menu could not be shown.");
        }
    }
}
