using Avalonia.Controls;
using NextCommander.App.ViewModels;

namespace NextCommander.App.Services;

/// <summary>
/// The Share submenu of Files and of the file list menu (macOS, user's request, 19 December 2026), as Finder's: the
/// system's services for the selected local files with their own pictures and names, a line, More... (the system's
/// share menu, nc_Share). Filled each time it opens, as the selection decides the services.
/// </summary>
internal static class ShareMenu
{
    /// <param name="activated">Called before a choice runs (the file list makes its panel the active one).</param>
    public static void Fill(ItemCollection items, MainWindowViewModel main, PanelViewModel panel, Action? activated = null)
    {
        var icons = main.Settings.ShowMenuIcons;
        items.Clear();
        foreach (var target in main.ShareTargetsFor(panel))
        {
            var item = new MenuItem { Header = target.Title };
            item.Classes.Add("noloc"); // the system's own names, in its language
            if (icons && target.Icon is { } bitmap)
            {
                item.Icon = new Image { Source = bitmap, Width = 16, Height = 16 };
            }
            item.Click += (_, _) =>
            {
                activated?.Invoke();
                _ = main.ShareWithAsync(target);
            };
            items.Add(item);
        }
        if (items.Count > 0)
        {
            items.Add(new Separator());
        }
        var more = new MenuItem { Header = "More...", Icon = icons ? MenuIcons.Create("nc_Share") : null };
        more.Click += (_, _) =>
        {
            activated?.Invoke();
            _ = main.ExecuteAsync("nc_Share");
        };
        items.Add(more);
    }
}
