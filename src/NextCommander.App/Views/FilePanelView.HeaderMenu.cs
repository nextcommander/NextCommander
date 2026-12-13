using Avalonia.Controls;
using NextCommander.App.ViewModels;
using NextCommander.Core.Config;

namespace NextCommander.App.Views;

/// <summary>
/// The full view header's right-click menu (user's request, 9 December 2026): the columns a folder can show by choice,
/// grouping by the column under the pointer, no groups. Everything goes through the commands.
/// </summary>
public partial class FilePanelView
{
    /// <summary>The header's menu for the column with this key (null: no column under the pointer).</summary>
    internal ContextMenu HeaderMenu(string? columnKey)
    {
        var menu = new ContextMenu();
        if (_vm is not { } vm)
        {
            return menu;
        }
        var setFields = vm.ActiveColumnSet?.Columns.Select(c => c.Field).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        foreach (var field in PanelViewModel.OptionalColumns)
        {
            var inSet = setFields.Contains(field);
            var item = new MenuItem
            {
                Header = vm.ColumnValues?.Columns.Find(field)?.DisplayName ?? field,
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = inSet || vm.ExtraColumns.Contains(field, StringComparer.OrdinalIgnoreCase),
                IsEnabled = !inSet, // the column set's own column stays while the set is shown
                Tag = "column." + field,
            };
            item.Click += (_, _) => Run("nc_ToggleColumn " + field);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        if (columnKey is not null && vm.GroupableColumns.Any(c => c.Key == columnKey))
        {
            var group = new MenuItem
            {
                Header = "Group by this column",
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = vm.Grouping == columnKey,
                Tag = "nc_GroupByColumn",
            };
            group.Click += (_, _) => Run(vm.Grouping == columnKey ? "nc_GroupByNone" : "nc_GroupByColumn " + columnKey);
            menu.Items.Add(group);
        }
        var none = new MenuItem { Header = "No groups", ToggleType = MenuItemToggleType.Radio, IsChecked = vm.Grouping is null, Tag = "nc_GroupByNone" };
        none.Click += (_, _) => Run("nc_GroupByNone");
        menu.Items.Add(none);
        void Icons()
        {
            if (vm.Settings.ShowMenuIcons)
            {
                Services.MenuIcons.Apply(menu.Items);
            }
        }
        menu.Opening += (_, _) => Icons();
        menu.Opened += (_, _) => Icons();
        return menu;
    }

    private void Run(string command)
    {
        Activated?.Invoke(this, EventArgs.Empty);
        CommandRequested?.Invoke(this, command);
    }

    /// <summary>A right click on the full view's header: its menu, for the column under the pointer.</summary>
    private void ShowHeaderMenu(Avalonia.Point at)
    {
        var column = Detail.ColumnAt(at);
        var key = column >= 0 && Detail.Columns is { } columns && column < columns.Count ? columns[column].Key : null;
        HeaderMenu(key).Open(Detail); // a column's key is its grouping key ("Size", "custom:tags.names")
    }
}
