using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using NextCommander.Core.Localization;

namespace NextCommander.App.Services;

/// <summary>
/// The main window's menu in the macOS menu bar (user's request, 11 December 2026): a <see cref="NativeMenu"/> mirroring
/// the window's own <see cref="Menu"/>, which stays the one source (its items, commands, bindings, fillers). Each menu
/// is made again from its source when macOS is about to show it (<see cref="NativeMenu.NeedsUpdate"/>): the source's
/// <see cref="MenuItem.SubmenuOpenedEvent"/> is raised first, so the dynamic menus (workspaces, tags, macros, group by
/// ...) fill themselves and the icons are set as in the window. A chosen item raises the source's Click, which runs its
/// command. The shortcuts are left out: a native item's gesture becomes a key equivalent macOS takes before the window,
/// while the program's keys (<see cref="HotkeyMap"/>) keep working as everywhere else.
/// </summary>
public sealed class NativeMainMenu
{
    private readonly Menu _source;
    private readonly Func<bool> _showIcons;
    private readonly Dictionary<NativeMenuItem, MenuItem> _sources = [];
    private readonly Dictionary<string, Bitmap?> _icons = new(StringComparer.Ordinal);
    private Core.Config.IconPack? _iconPack;

    public NativeMainMenu(Menu source, Func<bool> showIcons)
    {
        _source = source;
        _showIcons = showIcons;
        Root = new NativeMenu();
        foreach (var top in source.Items.OfType<MenuItem>())
        {
            var item = new NativeMenuItem { Header = HeaderOf(top), Menu = new NativeMenu() };
            _sources[item] = top;
            Wire(item.Menu, top);
            Fill(item.Menu, top, children: true);
            Root.Add(item);
        }
    }

    /// <summary>The menu bar's menu (set as the window's <see cref="NativeMenu.MenuProperty"/>).</summary>
    public NativeMenu Root { get; }

    /// <summary>The window's item a native item stands for (tests).</summary>
    public MenuItem? SourceOf(NativeMenuItem item) => _sources.GetValueOrDefault(item);

    /// <summary>Runs the window's item of <paramref name="item"/>, as choosing it in the menu bar does.</summary>
    public void Activate(NativeMenuItem item)
    {
        if (_sources.TryGetValue(item, out var source) && IsEnabled(source))
        {
            source.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
    }

    /// <summary>Makes <paramref name="menu"/> again from its source (what macOS asks before showing it; tests).</summary>
    public void Update(NativeMenu menu)
    {
        if (_sources.FirstOrDefault(p => ReferenceEquals(p.Key.Menu, menu)) is { Key: not null, Value: { } source })
        {
            Refresh(menu, source);
        }
    }

    private void Wire(NativeMenu menu, MenuItem source) => menu.NeedsUpdate += (_, _) => Refresh(menu, source);

    /// <summary>The source's own filling first (dynamic items, icons), then this menu made from it.</summary>
    internal void Refresh(NativeMenu menu, MenuItem source)
    {
        source.RaiseEvent(new RoutedEventArgs(MenuItem.SubmenuOpenedEvent, source));
        foreach (var top in Root.Items.OfType<NativeMenuItem>())
        {
            if (_sources.TryGetValue(top, out var each))
            {
                top.Header = HeaderOf(each); // the language may have changed
            }
        }
        Fill(menu, source, children: true);
    }

    /// <summary>The items of <paramref name="source"/> into <paramref name="menu"/>; a submenu's own items one level down when asked.</summary>
    private void Fill(NativeMenu menu, MenuItem source, bool children)
    {
        foreach (var old in menu.Items.OfType<NativeMenuItem>())
        {
            Forget(old);
        }
        menu.Items.Clear();
        var icons = _showIcons();
        if (!ReferenceEquals(_iconPack, Icons.IconPacks.Current))
        {
            _iconPack = Icons.IconPacks.Current;
            _icons.Clear(); // the icon pack changed
        }
        var separator = false;
        foreach (var child in source.Items)
        {
            switch (child)
            {
                case Separator:
                    separator = menu.Items.Count > 0;
                    break;
                case MenuItem item when item.IsVisible:
                    if (separator)
                    {
                        menu.Items.Add(new NativeMenuItemSeparator());
                        separator = false;
                    }
                    menu.Items.Add(Mirror(item, icons, children));
                    break;
            }
        }
    }

    private NativeMenuItem Mirror(MenuItem source, bool icons, bool children)
    {
        var item = new NativeMenuItem
        {
            Header = HeaderOf(source),
            IsEnabled = IsEnabled(source),
            ToggleType = source.ToggleType,
            IsChecked = source.IsChecked,
            Icon = icons ? IconOf(source) : null,
        };
        if (ToolTip.GetTip(source) is string tip)
        {
            item.ToolTip = tip;
        }
        _sources[item] = source;
        if (HasSubmenu(source))
        {
            var menu = new NativeMenu();
            Wire(menu, source);
            if (children)
            {
                Fill(menu, source, children: false);
            }
            item.Menu = menu;
        }
        else
        {
            item.Click += (_, _) => Activate(item);
        }
        return item;
    }

    private void Forget(NativeMenuItem item)
    {
        _sources.Remove(item);
        foreach (var child in item.Menu?.Items.OfType<NativeMenuItem>() ?? [])
        {
            Forget(child);
        }
    }

    /// <summary>A submenu: items of its own, or one filled when it opens (an empty dynamic menu holds a placeholder until then).</summary>
    private static bool HasSubmenu(MenuItem source) => source.ItemCount > 0 || source.Items.Count > 0;

    private static bool IsEnabled(MenuItem source) =>
        source.IsEnabled && (source.Command is not { } command || command.CanExecute(source.CommandParameter));

    /// <summary>The header as the window shows it: translated (unless a name), without the access key marks.</summary>
    internal static string HeaderOf(MenuItem item)
    {
        var text = item.Header as string ?? item.Header?.ToString() ?? string.Empty;
        if (!item.Classes.Contains("noloc"))
        {
            text = Localizer.T(text);
        }
        return WithoutAccessKeys(text);
    }

    /// <summary>"_Files" → "Files", "视图(_V)" → "视图", "__" → "_".</summary>
    internal static string WithoutAccessKeys(string text)
    {
        var bracketed = System.Text.RegularExpressions.Regex.Replace(text, @"\s*\(_[^)]\)", string.Empty);
        var result = new System.Text.StringBuilder(bracketed.Length);
        for (var i = 0; i < bracketed.Length; i++)
        {
            if (bracketed[i] == '_')
            {
                if (i + 1 < bracketed.Length && bracketed[i + 1] == '_')
                {
                    result.Append('_');
                    i++;
                }
                continue;
            }
            result.Append(bracketed[i]);
        }
        return result.ToString();
    }

    /// <summary>The item's icon (by its command, or the Tag of a submenu header) drawn into a bitmap; cached per icon pack.</summary>
    private Bitmap? IconOf(MenuItem source)
    {
        if ((source.CommandParameter ?? source.Tag) is not string key || key.Length == 0)
        {
            return null;
        }
        if (_icons.TryGetValue(key, out var cached))
        {
            return cached;
        }
        Bitmap? bitmap = null;
        if (MenuIcons.Create(key) is { } icon)
        {
            const double size = 16;
            icon.Measure(new Size(size, size));
            icon.Arrange(new Rect(0, 0, size, size));
            var target = new RenderTargetBitmap(new PixelSize(32, 32), new Vector(192, 192));
            target.Render(icon);
            bitmap = target;
        }
        _icons[key] = bitmap;
        return bitmap;
    }
}
