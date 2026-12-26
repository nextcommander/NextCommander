using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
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
/// command. The shortcuts are shown as in Finder (16 December 2026; before, they were left out): a native item's gesture
/// is also a key equivalent macOS takes before the window, so a key the menu took is handed to the window's focused
/// control instead of running the item (<see cref="MacMenuKeys"/>), and keys that type text are not shown.
/// </summary>
public sealed class NativeMainMenu
{
    private readonly Menu _source;
    private readonly Func<bool> _showIcons;
    private readonly Func<bool> _chosenByKey;
    private readonly Func<KeyGesture, bool> _passOn;
    private readonly Dictionary<NativeMenuItem, MenuItem> _sources = [];
    private readonly Dictionary<string, Bitmap?> _icons = new(StringComparer.Ordinal);
    private Core.Config.IconPack? _iconPack;

    /// <param name="chosenByKey">Whether the item being run was chosen through its key (<see cref="MacMenuKeys.ChosenByKey"/>).</param>
    /// <param name="passOn">Hands a key the menu took to the window (<see cref="MacMenuKeys.PassOn"/>).</param>
    public NativeMainMenu(Menu source, Func<bool> showIcons, Func<bool>? chosenByKey = null, Func<KeyGesture, bool>? passOn = null)
    {
        _source = source;
        _showIcons = showIcons;
        _chosenByKey = chosenByKey ?? (() => false);
        _passOn = passOn ?? (gesture => MacMenuKeys.PassOn(gesture, TopLevel.GetTopLevel(_source)));
        Root = new NativeMenu();
        AddTops();
    }

    /// <summary>
    /// The menu bar's menu (set as the window's <see cref="NativeMenu.MenuProperty"/> once: Avalonia's macOS exporter
    /// refuses another menu for the same window later, "The menu being updated does not match", and the app crashed
    /// when the setting was switched while running).
    /// </summary>
    public NativeMenu Root { get; }

    /// <summary>
    /// Whether the menus are in the menu bar: off empties <see cref="Root"/> (the bar keeps the program's own menu),
    /// on fills it again. The same <see cref="Root"/> stays the window's menu either way.
    /// </summary>
    public bool Shown
    {
        get => Root.Items.Count > 0;
        set
        {
            if (value == Shown)
            {
                return;
            }
            Root.Items.Clear();
            _sources.Clear();
            if (value)
            {
                AddTops();
            }
        }
    }

    private void AddTops()
    {
        foreach (var top in _source.Items.OfType<MenuItem>())
        {
            var item = new NativeMenuItem { Header = HeaderOf(top), Menu = new NativeMenu() };
            _sources[item] = top;
            Wire(item.Menu, top);
            Fill(item.Menu, top, children: true, open: false);
            Root.Add(item);
        }
    }

    /// <summary>The window's item a native item stands for (tests).</summary>
    public MenuItem? SourceOf(NativeMenuItem item) => _sources.GetValueOrDefault(item);

    /// <summary>Runs the window's item of <paramref name="item"/>, as choosing it in the menu bar does.</summary>
    public void Activate(NativeMenuItem item)
    {
        if (!_sources.TryGetValue(item, out var source))
        {
            return;
        }
        // its key pressed: the window decides what the key does, as it did while the menu showed no keys
        if (item.Gesture is { } gesture && _chosenByKey() && _passOn(gesture))
        {
            return;
        }
        if (IsEnabled(source))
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

    private void Wire(NativeMenu menu, MenuItem source)
    {
        menu.NeedsUpdate += (_, _) => Refresh(menu, source);
        menu.Closed += (_, _) => Closed(menu);
    }

    /// <summary>
    /// A menu closed: its items with a key enabled again. macOS takes a disabled item's key and does nothing (measured
    /// 16 December 2026), and an item's state is only read when its menu opens: a Copy disabled while the cursor was on
    /// ".." would have taken F5 later, or Cmd+C from the command line. An enabled item's key goes on to the window.
    /// </summary>
    internal static void Closed(NativeMenu menu)
    {
        foreach (var item in menu.Items.OfType<NativeMenuItem>())
        {
            if (item.Gesture is not null)
            {
                item.IsEnabled = true;
            }
            if (item.Menu is { } submenu)
            {
                Closed(submenu);
            }
        }
    }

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
        Fill(menu, source, children: true, open: true);
    }

    /// <summary>The items of <paramref name="source"/> into <paramref name="menu"/>; a submenu's own items one level down when asked.</summary>
    /// <param name="open">The menu is being shown: the items as they are; else every item with a key enabled (<see cref="Closed"/>).</param>
    private void Fill(NativeMenu menu, MenuItem source, bool children, bool open)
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
                    menu.Items.Add(Mirror(item, icons, children, open));
                    break;
            }
        }
    }

    private NativeMenuItem Mirror(MenuItem source, bool icons, bool children, bool open)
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
                Fill(menu, source, children: false, open);
            }
            item.Menu = menu;
        }
        else
        {
            item.Gesture = MacMenuKeys.Shown(source.InputGesture);
            if (item.Gesture is not null && !open)
            {
                item.IsEnabled = true; // see Closed
            }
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
        if (source.Icon is Image { Source: Bitmap own })
        {
            return own; // a picture of the system's (a share service's)
        }
        if ((source.CommandParameter ?? source.Tag) is not string key || key.Length == 0)
        {
            return null;
        }
        if (_icons.TryGetValue(key, out var cached))
        {
            return cached;
        }
        var bitmap = MenuIcons.Create(key) is { } icon ? Draw(icon) : null;
        _icons[key] = bitmap;
        return bitmap;
    }

    /// <summary>Pixels of the drawn icon (4 per 16-pixel icon pixel: sharp at the menu bar's size on a Retina screen).</summary>
    private const int Pixels = 64;

    /// <summary>
    /// The icon drawn large, then cut to the square around what it draws: macOS shows a menu item's picture at a fixed
    /// height (Avalonia: 4/3 of the menu font), so the empty edges of the 16-pixel box only made the icons smaller.
    /// </summary>
    internal static Bitmap Draw(Control icon)
    {
        const double size = 16;
        icon.Measure(new Size(size, size));
        icon.Arrange(new Rect(0, 0, size, size));
        using var whole = new RenderTargetBitmap(new PixelSize(Pixels, Pixels), new Vector(96 * Pixels / size, 96 * Pixels / size));
        whole.Render(icon);
        var stride = Pixels * 4;
        var pixels = new byte[stride * Pixels];
        var buffer = System.Runtime.InteropServices.Marshal.AllocHGlobal(pixels.Length);
        try
        {
            whole.CopyPixels(new PixelRect(0, 0, Pixels, Pixels), buffer, pixels.Length, stride);
            System.Runtime.InteropServices.Marshal.Copy(buffer, pixels, 0, pixels.Length);
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FreeHGlobal(buffer);
        }

        // the drawn part (alpha), then a square around it with a little room, kept inside the picture
        int left = Pixels, top = Pixels, right = -1, bottom = -1;
        for (var y = 0; y < Pixels; y++)
        {
            for (var x = 0; x < Pixels; x++)
            {
                if (pixels[(y * Pixels + x) * 4 + 3] > 8)
                {
                    left = Math.Min(left, x);
                    right = Math.Max(right, x);
                    top = Math.Min(top, y);
                    bottom = Math.Max(bottom, y);
                }
            }
        }
        if (right < 0)
        {
            return Crop(pixels, 0, 0, Pixels, whole); // nothing drawn
        }
        var side = Math.Min(Pixels, Math.Max(right - left + 1, bottom - top + 1) + 2);
        var x0 = Math.Clamp((left + right + 1 - side) / 2, 0, Pixels - side);
        var y0 = Math.Clamp((top + bottom + 1 - side) / 2, 0, Pixels - side);
        return Crop(pixels, x0, y0, side, whole);
    }

    private static WriteableBitmap Crop(byte[] pixels, int x0, int y0, int side, Bitmap source)
    {
        var bitmap = new WriteableBitmap(new PixelSize(side, side), new Vector(96, 96),
            source.Format ?? Avalonia.Platform.PixelFormat.Bgra8888, source.AlphaFormat ?? Avalonia.Platform.AlphaFormat.Premul);
        using var frame = bitmap.Lock();
        for (var y = 0; y < side; y++)
        {
            System.Runtime.InteropServices.Marshal.Copy(pixels, ((y0 + y) * Pixels + x0) * 4, frame.Address + y * frame.RowBytes, side * 4);
        }
        return bitmap;
    }
}
