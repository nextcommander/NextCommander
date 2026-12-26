namespace NextCommander.App.ViewModels;

/// <summary>
/// Send with AirDrop (user's request, 20 December 2026): the selected local files (nc_AirDrop: the file list's menu,
/// Files > Share) or files dropped onto the sidebar's AirDrop row go to the system's AirDrop window, as Finder's
/// Share > AirDrop. macOS only; files of other places are left out (copy them here first).
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>AirDrop exists on this system.</summary>
    public static bool AirDropAvailable => OperatingSystem.IsMacOS();

    /// <summary>Tests: what takes the files instead of the system's AirDrop window (whether it took them).</summary>
    public Func<IReadOnlyList<string>, bool>? AirDropOverride { get; set; }

    private Task AirDropSelectionAsync() => SendWithAirDropAsync(LocalSelection(ActivePanel));

    /// <summary>
    /// The sidebar's AirDrop row: the active panel's selected local files to AirDrop (user's report, 20 December 2026:
    /// Finder's AirDrop window opened instead); without a selection it says how to send.
    /// </summary>
    internal Task AirDropRowAsync()
    {
        var selected = ActivePanel.GetSelectedEntries();
        if (selected.Count == 0)
        {
            return _dialogs.ShowMessageAsync("Send with AirDrop", "Select the files to send with AirDrop, or drop them onto AirDrop in the sidebar.");
        }
        return SendWithAirDropAsync(LocalSelection(ActivePanel));
    }

    /// <summary>Hands the local files to AirDrop; says why when it cannot.</summary>
    public async Task SendWithAirDropAsync(IReadOnlyList<string> paths)
    {
        if (!AirDropAvailable && AirDropOverride is null)
        {
            return; // the menu items are hidden elsewhere
        }
        if (paths.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Send with AirDrop", "Only files and folders of this computer can be sent with AirDrop: copy them here first.");
            return;
        }
        var send = AirDropOverride ?? Platform.MacOS.MacShare.AirDrop;
        if (!send(paths))
        {
            await _dialogs.ShowMessageAsync("Send with AirDrop", "AirDrop could not take these files. Check that Wi-Fi and Bluetooth are on.");
        }
    }
}
