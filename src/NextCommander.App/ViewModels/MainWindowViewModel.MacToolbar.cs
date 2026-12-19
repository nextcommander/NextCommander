using NextCommander.Core.Commands;
using NextCommander.Core.Config;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Customize toolbar (user's request, 20 December 2026): the macOS look's toolbar items from a chosen list
/// (<see cref="MacToolbarLayout"/>) and whether they show their names; <c>nc_CustomizeToolbar</c> opens the window the
/// main window makes (<see cref="CustomizeToolbarRequested"/>), every change is applied at once.
/// </summary>
public partial class MainWindowViewModel
{
    /// <summary>The toolbar's items or their look changed: the main window makes the bar again.</summary>
    public event EventHandler? MacToolbarChanged;

    /// <summary>nc_CustomizeToolbar: the main window opens the customize window.</summary>
    public event EventHandler? CustomizeToolbarRequested;

    private void RegisterMacToolbarCommands(CommandRegistry c) =>
        c.Register("nc_CustomizeToolbar", "Customize the toolbar of the macOS look (its items and whether they show their names)", _ =>
        {
            CustomizeToolbar();
            return Task.CompletedTask;
        });

    /// <summary>Opens the customize window (only in the macOS look, where the toolbar is).</summary>
    public void CustomizeToolbar()
    {
        if (Services.MacLook.On)
        {
            CustomizeToolbarRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The toolbar's items and look kept and shown.</summary>
    public void SetMacToolbar(IEnumerable<string> items, bool iconAndText)
    {
        var list = items.ToList();
        var before = (MacToolbarLayout.Of(_settings), _settings.MacToolbarKeys);
        MacToolbarLayout.Set(_settings, list);
        _settings.MacToolbarKeys = iconAndText;
        if (before.Item1.SequenceEqual(MacToolbarLayout.Of(_settings)) && before.MacToolbarKeys == iconAndText)
        {
            return;
        }
        SaveSettings();
        MacToolbarChanged?.Invoke(this, EventArgs.Empty);
    }
}
