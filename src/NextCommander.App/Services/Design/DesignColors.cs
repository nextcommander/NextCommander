using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace NextCommander.App.Services.Design;

/// <summary>
/// The colors of the tool windows that are made from the color theme's accent: its soft tint (selection, pressed chips),
/// the focus ring of the fields and the text on accent buttons (dark on a light accent). Called whenever a theme is
/// applied (<see cref="ColorThemes.Apply"/>); the other Nc* colors follow the theme's palette by themselves
/// (Styles/DesignTokens.axaml).
/// </summary>
public static class DesignColors
{
    private static bool s_watching;

    public static void Update(Application app)
    {
        if (!s_watching)
        {
            s_watching = true;
            app.ActualThemeVariantChanged += (_, _) => Update(app);
        }
        var variant = app.ActualThemeVariant;
        var dark = variant == ThemeVariant.Dark;
        if (!app.TryGetResource("SystemAccentColor", variant, out var value) || value is not Color accent)
        {
            return;
        }
        var soft = Color.FromArgb(dark ? (byte)0x29 : (byte)0x1A, accent.R, accent.G, accent.B);
        app.Resources["NcAccentSoftBrush"] = new SolidColorBrush(soft);
        app.Resources["NcFocusRing"] = new BoxShadows(new BoxShadow { Spread = 3, Color = soft });
        app.Resources["NcOnAccentBrush"] = new SolidColorBrush(OnAccent(accent));

        // the main window (the user's template, 22 November 2026): from the theme's panel accent (Panel.ActiveAccent)
        var panelAccent = app.TryGetResource("FmActiveAccentBrush", variant, out var brush) && brush is ISolidColorBrush solid ? solid.Color : accent;
        Color Alpha(byte a) => Color.FromArgb(a, panelAccent.R, panelAccent.G, panelAccent.B);
        app.Resources["NcMwCursorBrush"] = new SolidColorBrush(Alpha(dark ? (byte)0x24 : (byte)0x1F));
        app.Resources["NcMwCursorLineBrush"] = new SolidColorBrush(Alpha(0x80));
        // the cursor of the inactive panel: the same color, faded
        app.Resources["NcMwCursorInactiveBrush"] = new SolidColorBrush(Alpha(dark ? (byte)0x14 : (byte)0x10));
        app.Resources["NcMwCursorInactiveLineBrush"] = new SolidColorBrush(Alpha(0x40));
        app.Resources["NcMwAccentSoftBrush"] = new SolidColorBrush(Alpha(dark ? (byte)0x21 : (byte)0x1A));
        foreach (var key in s_highContrastKeys)
        {
            app.Resources.Remove(key);
        }
        if (ColorThemes.Current is { HighContrast: true } theme)
        {
            ApplyHighContrast(app, theme, panelAccent);
        }
    }

    private static readonly string[] s_highContrastKeys =
    [
        "NcMwStrokeBrush", "NcMwStrongStrokeBrush", "NcMwCardBrush", "NcMwChipBrush", "NcMwHoverBrush", "NcMwPressBrush",
        "NcLineBrush", "NcLineStrongBrush", "NcMutedBrush", "NcFaintBrush",
        "NcGroup1Brush", "NcGroup2Brush", "NcGroup3Brush", "NcGroup4Brush",
    ];

    /// <summary>
    /// A high-contrast theme: the see-through lines, cards and cursor of the main window drawn in the theme's own solid
    /// colors (lines in the text color, the cursor as the theme's cursor bar with a line of the panel accent).
    /// </summary>
    private static void ApplyHighContrast(Application app, Core.Config.ColorTheme theme, Color panelAccent)
    {
        Color Of(string key, Color fallback) => ColorThemes.Parse(theme.Colors.GetValueOrDefault(key)) ?? fallback;
        var text = Of("Window.Text", theme.IsDark ? Colors.White : Colors.Black);
        var background = Of("Window.Background", theme.IsDark ? Colors.Black : Colors.White);
        var line = Of("Controls.Border", text);
        app.Resources["NcMwStrokeBrush"] = new SolidColorBrush(line);
        app.Resources["NcMwStrongStrokeBrush"] = new SolidColorBrush(text);
        app.Resources["NcLineBrush"] = new SolidColorBrush(line);
        app.Resources["NcLineStrongBrush"] = new SolidColorBrush(text);
        app.Resources["NcMwCardBrush"] = new SolidColorBrush(Of("FileList.Background", background));
        app.Resources["NcMwChipBrush"] = new SolidColorBrush(Of("Controls.Background", background));
        app.Resources["NcMwHoverBrush"] = new SolidColorBrush(Of("Lists.HoverBackground", background));
        app.Resources["NcMwPressBrush"] = new SolidColorBrush(Of("Lists.SelectedBackground", background));
        app.Resources["NcMutedBrush"] = new SolidColorBrush(Of("Controls.SecondaryText", text));
        app.Resources["NcFaintBrush"] = new SolidColorBrush(Of("Controls.SecondaryText", text));
        app.Resources["NcMwCursorBrush"] = new SolidColorBrush(Of("FileList.CursorBackground", panelAccent));
        app.Resources["NcMwCursorLineBrush"] = new SolidColorBrush(text);
        app.Resources["NcMwCursorInactiveBrush"] = new SolidColorBrush(Of("FileList.InactiveCursorBackground", background));
        app.Resources["NcMwCursorInactiveLineBrush"] = new SolidColorBrush(panelAccent);
        app.Resources["NcFocusRing"] = new BoxShadows(new BoxShadow { Spread = 2, Color = text });
        // the regex preview's groups: the theme's solid selection color (the groups are told apart by their underline
        // and the legend's numbers; see-through tints would lose the contrast)
        foreach (var key in new[] { "NcGroup1Brush", "NcGroup2Brush", "NcGroup3Brush", "NcGroup4Brush" })
        {
            app.Resources[key] = new SolidColorBrush(Of("Lists.SelectedBackground", background));
        }
    }

    /// <summary>White on a dark accent, near black on a light one (relative luminance).</summary>
    public static Color OnAccent(Color accent)
    {
        static double Channel(byte c)
        {
            var v = c / 255.0;
            return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        var luminance = 0.2126 * Channel(accent.R) + 0.7152 * Channel(accent.G) + 0.0722 * Channel(accent.B);
        return luminance > 0.45 ? Color.Parse("#1A1E27") : Colors.White;
    }
}
