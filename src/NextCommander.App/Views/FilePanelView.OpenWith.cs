using Avalonia.Controls;
using Avalonia.Interactivity;
using NextCommander.App.ViewModels;
using NextCommander.Core.Localization;
using NextCommander.Platform.OpenWith;

namespace NextCommander.App.Views;

/// <summary>
/// The file list menu's "Open with" submenu (user's request, 12 December 2026), as Finder's: the default app first
/// with "(default)", a line, the other apps with their own icons, a line, Other... Filled each time it opens, as the
/// selection decides the apps.
/// </summary>
public partial class FilePanelView
{
    private const string OpenWithTag = "nc_OpenWith";

    private int _openWithFill;

    private MenuItem OpenWithMenu()
    {
        var item = new MenuItem { Header = "Open with", Tag = OpenWithTag };
        item.Items.Add(new MenuItem { Header = "…", IsEnabled = false }); // a submenu needs an item to show its arrow
        item.SubmenuOpened += async (_, e) =>
        {
            if (ReferenceEquals(e.Source, item))
            {
                await FillOpenWithAsync(item);
            }
        };
        return item;
    }

    /// <summary>The apps of the selection, then Other...; a fill that a newer one overtook is dropped.</summary>
    private async Task FillOpenWithAsync(MenuItem menu)
    {
        if (_vm is null)
        {
            return;
        }
        var fill = ++_openWithFill;
        var apps = await _vm.AppsToOpenAsync();
        if (fill != _openWithFill)
        {
            return;
        }
        var icons = _vm.Settings.ShowMenuIcons;
        menu.Items.Clear();
        foreach (var app in apps)
        {
            menu.Items.Add(AppItem(app, icons));
            if (app.IsDefault && apps.Count > 1)
            {
                menu.Items.Add(new Separator());
            }
        }
        if (apps.Count > 0)
        {
            menu.Items.Add(new Separator());
        }
        var other = new MenuItem { Header = "Other...", Tag = "nc_OpenWithOther", Icon = icons ? Services.MenuIcons.Create("nc_OpenWithOther") : null };
        other.Click += OnMenuItemClick;
        menu.Items.Add(other);
    }

    private MenuItem AppItem(OpenWithApp app, bool icons)
    {
        // the app's name is the system's, never translated (noloc)
        var name = new TextBlock { Text = app.Name + (app.Detail is { } folder ? " — " + folder : string.Empty) };
        name.Classes.Add("noloc");
        Control header = name;
        if (app.IsDefault)
        {
            header = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Children = { name, new TextBlock { Text = " (" + Localizer.T("default") + ")" } },
            };
        }
        var item = new MenuItem { Header = header, Tag = "nc_OpenWithApp \"" + app.Id + "\"" };
        if (icons && Services.Icons.AppIcons.Of(app) is { } bitmap)
        {
            item.Icon = new Image { Source = bitmap, Width = 16, Height = 16 };
        }
        item.Click += (_, _) =>
        {
            Activated?.Invoke(this, EventArgs.Empty);
            _ = _vm?.OpenSelectionWithAsync(app);
        };
        return item;
    }

    /// <summary>The app names of the submenu as shown (tests).</summary>
    internal async Task<IReadOnlyList<string>> OpenWithTextsAsync()
    {
        var menu = OpenWithMenu();
        await FillOpenWithAsync(menu);
        return [.. menu.Items.OfType<MenuItem>().Select(i => i.Header switch
        {
            TextBlock text => text.Text ?? string.Empty,
            StackPanel panel => string.Concat(panel.Children.OfType<TextBlock>().Select(t => t.Text)),
            var other => other?.ToString() ?? string.Empty,
        })];
    }
}
