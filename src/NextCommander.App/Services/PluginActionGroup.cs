using Avalonia.Controls;
using NextCommander.Core.Plugins;

namespace NextCommander.App.Services;

/// <summary>The actions of one plugin (or of the entry under the cursor), shown together in the menus.</summary>
public sealed record PluginActionGroup(string Name, IReadOnlyList<PluginAction> Actions)
{
    /// <summary>A group of more actions than this goes into a submenu of its name (Git's dozen; user's request, 12 December 2026).</summary>
    public const int InlineLimit = 3;

    /// <summary>
    /// The menu items of the groups: a small group's actions directly, a bigger one as a submenu named after it;
    /// <paramref name="itemOf"/> makes an action's item (its click and icon).
    /// </summary>
    public static List<MenuItem> MenuItems(IReadOnlyList<PluginActionGroup> groups, Func<PluginAction, MenuItem> itemOf)
    {
        var result = new List<MenuItem>();
        foreach (var group in groups)
        {
            if (group.Actions.Count <= InlineLimit)
            {
                result.AddRange(group.Actions.Select(itemOf));
                continue;
            }
            var name = new TextBlock { Text = group.Name };
            name.Classes.Add("noloc"); // a plugin's or a file's name
            var submenu = new MenuItem { Header = name, Tag = group, Icon = MenuIcons.Create("nc_Plugins") };
            foreach (var action in group.Actions)
            {
                submenu.Items.Add(itemOf(action));
            }
            result.Add(submenu);
        }
        return result;
    }
}
