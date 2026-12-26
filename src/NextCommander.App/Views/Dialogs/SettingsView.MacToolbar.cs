using Avalonia.Controls;
using Avalonia.Layout;
using NextCommander.Core.Config;

namespace NextCommander.App.Views.Dialogs;

public sealed partial class SettingsView
{
    /// <summary>Opens the toolbar's customize window over the given window and gives its items and look when it closes (set by the main window).</summary>
    public static Func<Window, Task<(List<string> Items, bool IconAndText)>>? CustomizeMacToolbar { get; set; }

    /// <summary>
    /// Layout: the macOS look's toolbar (user's request, 20 December 2026): how many items and how they show, and
    /// Customize..., which changes the toolbar at once; the copy takes what it left.
    /// </summary>
    private static SettingItem MacToolbarItem(string page, string group) => new(page, group, "Toolbar",
        "In the macOS look: Customize... chooses its items and whether they show their names and keys under the icons (holding Shift shows the Shift commands). A right click on the toolbar does the same.",
        (s, changed) =>
        {
            var summary = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
            var look = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };
            var customize = new Button { Content = "Customize...", IsEnabled = CustomizeMacToolbar is not null, VerticalAlignment = VerticalAlignment.Center };
            void Show()
            {
                var count = MacToolbarLayout.Of(s).Count(i => i != MacToolbarLayout.Space);
                summary.Text = string.Format(System.Globalization.CultureInfo.CurrentCulture, "{0} items", count);
                look.Text = s.MacToolbarKeys ? "Icon and text" : "Icon only";
            }
            customize.Click += async (_, _) =>
            {
                if (CustomizeMacToolbar is { } open && TopLevel.GetTopLevel(customize) is Window owner)
                {
                    var (items, keys) = await open(owner);
                    MacToolbarLayout.Set(s, items);
                    s.MacToolbarKeys = keys;
                    changed();
                    Show();
                }
            };
            Show();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            row.Children.Add(summary);
            row.Children.Add(look);
            row.Children.Add(customize);
            return row;
        },
        (from, to) =>
        {
            to.MacToolbarItems = [.. from.MacToolbarItems];
            to.MacToolbarKeys = from.MacToolbarKeys;
        });
}
