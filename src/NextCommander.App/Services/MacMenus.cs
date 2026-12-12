using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;

namespace NextCommander.App.Services;

/// <summary>
/// The macOS look's menus (user's request, 12 December 2026): right-click menus and drop-down menus see-through with the
/// system's blur behind them and rounded as macOS draws its menus. A style added to the application while the look is on.
/// </summary>
public static class MacMenus
{
    private static Styles? s_styles;
    private static bool s_hooked;
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TopLevel, object> s_blurred = [];

    /// <summary>
    /// The popup's own window see-through with the system's blur (a style does not reach it; user's report, 12 December
    /// 2026: the menus were opaque).
    /// </summary>
    private static void SeeThrough(Control menu)
    {
        if (s_styles is not null && TopLevel.GetTopLevel(menu) is { } top && top is not Window)
        {
            top.Background = Brushes.Transparent;
            if (s_blurred.TryGetValue(top, out _))
            {
                return;
            }
            s_blurred.Add(top, new object());
            MacMenuBlur.Apply(top, 9);
        }
    }

    /// <summary>The styles are in the application (tests).</summary>
    internal static bool Applied => s_styles is not null;

    /// <summary>Adds the styles while the macOS look is on, takes them away when it is off.</summary>
    public static void Update(bool on)
    {
        if (Application.Current is not { } app)
        {
            return;
        }
        if (on && s_styles is null)
        {
            s_styles = Make();
            app.Styles.Add(s_styles);
            if (!s_hooked)
            {
                s_hooked = true;
                Control.LoadedEvent.AddClassHandler<ContextMenu>((menu, _) => SeeThrough(menu));
                Control.LoadedEvent.AddClassHandler<MenuFlyoutPresenter>((menu, _) => SeeThrough(menu));
                Control.LoadedEvent.AddClassHandler<MenuItem>((item, _) => SeeThrough(item)); // a submenu's window
            }
        }
        else if (!on && s_styles is not null)
        {
            app.Styles.Remove(s_styles);
            s_styles = null;
        }
    }

    private static Styles Make()
    {
        var styles = new Styles();
        var light = new ResourceDictionary
        {
            ["NcMacMenuBrush"] = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
            ["MenuFlyoutPresenterBackground"] = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), // submenus
            ["NcMacMenuLineBrush"] = new SolidColorBrush(Color.FromArgb(0x24, 0, 0, 0)),
        };
        var dark = new ResourceDictionary
        {
            ["NcMacMenuBrush"] = new SolidColorBrush(Color.FromArgb(0x26, 0x00, 0x00, 0x00)),
            ["MenuFlyoutPresenterBackground"] = new SolidColorBrush(Color.FromArgb(0x26, 0x00, 0x00, 0x00)), // submenus
            ["NcMacMenuLineBrush"] = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
        };
        styles.Resources.ThemeDictionaries[ThemeVariant.Light] = light;
        styles.Resources.ThemeDictionaries[ThemeVariant.Dark] = dark;

        foreach (var type in new[] { typeof(ContextMenu), typeof(MenuFlyoutPresenter) })
        {
            styles.Add(new Style(x => x.OfType(type))
            {
                Setters =
                {
                    new Setter(TemplatedControl.BackgroundProperty, new DynamicResourceExtension("NcMacMenuBrush")),
                    new Setter(TemplatedControl.BorderBrushProperty, new DynamicResourceExtension("NcMacMenuLineBrush")),
                    new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0.5)),
                    new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(9)),
                    new Setter(TemplatedControl.PaddingProperty, new Thickness(5)),
                },
            });
        }
        // the items: rounded hover, as macOS highlights a menu's line
        styles.Add(new Style(x => x.OfType<MenuItem>())
        {
            Setters = { new Setter(TemplatedControl.CornerRadiusProperty, new CornerRadius(5)) },
        });
        return styles;
    }
}
