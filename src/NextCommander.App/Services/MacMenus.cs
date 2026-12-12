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
            ["NcMacMenuBrush"] = new SolidColorBrush(Color.FromArgb(0xC8, 0xF4, 0xF4, 0xF4)),
            ["NcMacMenuLineBrush"] = new SolidColorBrush(Color.FromArgb(0x24, 0, 0, 0)),
        };
        var dark = new ResourceDictionary
        {
            ["NcMacMenuBrush"] = new SolidColorBrush(Color.FromArgb(0xC0, 0x2A, 0x2A, 0x2A)),
            ["NcMacMenuLineBrush"] = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
        };
        styles.Resources.ThemeDictionaries[ThemeVariant.Light] = light;
        styles.Resources.ThemeDictionaries[ThemeVariant.Dark] = dark;

        // the popup's window: see-through with the system's blur
        styles.Add(new Style(x => x.OfType<PopupRoot>())
        {
            Setters =
            {
                new Setter(TopLevel.TransparencyLevelHintProperty, new[] { WindowTransparencyLevel.AcrylicBlur, WindowTransparencyLevel.Blur, WindowTransparencyLevel.None }),
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
            },
        });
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
