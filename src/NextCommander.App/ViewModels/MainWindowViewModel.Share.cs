using Avalonia.Media.Imaging;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Share (macOS, user's request, 19 December 2026): the selected local files to the system's share services, as
/// Finder's Share submenu: AirDrop, Messages, Mail, Notes and the sharing extensions installed (<see cref="ShareTargetsOf"/>,
/// <see cref="Services.ShareMenu"/>); its More... and nc_Share show the system's share menu at the panel
/// (<see cref="ShowSharePicker"/>). Windows (19 December 2026): Share opens Windows' own share window (the shell's
/// "Windows.ModernShare" verb: nearby sharing, Mail, apps). Files of other places are left out (copy them here first).
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>Shows the system's share menu for the paths at the active panel (set by the main window); whether it was shown.</summary>
    public Func<IReadOnlyList<string>, bool>? ShowSharePicker { get; set; }

    /// <summary>Why <see cref="ShowSharePicker"/> last failed, told with the message (the window sets it).</summary>
    public string? ShareProblem { get; set; }

    /// <summary>The system's services that can share the paths (set by the main window).</summary>
    public Func<IReadOnlyList<string>, IReadOnlyList<ShareTarget>>? ShareTargetsOf { get; set; }

    /// <summary>The share menu exists on this system: macOS' services, Windows' share window (Windows.ModernShare).</summary>
    public static bool ShareAvailable => OperatingSystem.IsMacOS() || OperatingSystem.IsWindows();

    /// <summary>Share is a submenu of the system's services (macOS); on Windows it opens the share window at once.</summary>
    public static bool ShareHasServices => OperatingSystem.IsMacOS();

    /// <summary>The selected files of the panel that are on this computer.</summary>
    public static IReadOnlyList<string> LocalSelection(PanelViewModel panel) =>
        [.. panel.GetSelectedEntries().Where(e => e.Path.IsLocal).Select(e => e.Path.Path)];

    /// <summary>The services for the panel's selected local files; none without such files.</summary>
    public IReadOnlyList<ShareTarget> ShareTargetsFor(PanelViewModel panel) =>
        LocalSelection(panel) is { Count: > 0 } paths && ShareTargetsOf is { } targets ? targets(paths) : [];

    /// <summary>Hands the files to the service; says so when it did not take them.</summary>
    public async Task ShareWithAsync(ShareTarget target)
    {
        if (!target.Share())
        {
            await _dialogs.ShowMessageAsync("Share files", string.Format(System.Globalization.CultureInfo.CurrentCulture, "{0} could not share these files.", target.Title));
        }
    }

    private async Task ShareAsync()
    {
        if (!ShareAvailable)
        {
            return; // the menu items are hidden elsewhere
        }
        var paths = LocalSelection(ActivePanel);
        if (paths.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Share files", "Only files and folders of this computer can be shared this way: copy them here first.");
            return;
        }
        if (ShowSharePicker?.Invoke(paths) != true)
        {
            await _dialogs.ShowMessageAsync("Share files", ShareProblem is { Length: > 0 } problem
                ? $"The system's share menu could not be shown: {problem}."
                : "The system's share menu could not be shown.");
        }
    }
}

/// <summary>A share service of the system for some files: its name, its picture and the call that hands them over.</summary>
public sealed record ShareTarget(string Title, Bitmap? Icon, Func<bool> Share);
