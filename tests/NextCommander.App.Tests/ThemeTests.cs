using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using NextCommander.App.Services;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>System colors, the dark theme file (VS Code colors) and the colored menu icons.</summary>
[Collection("Appearance")]
public sealed class ThemeTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        App.ApplyColorTheme(null);
        _fx.Dispose();
    }

    [AvaloniaFact]
    public async Task Every_menu_command_has_an_icon()
    {
        var (w, _) = await _fx.OpenAsync();
        Assert.Null(w.GetLogicalDescendants().OfType<MenuItem>().First(m => m.CommandParameter as string == "nc_Copy").Icon); // set when the menu opens
        w.EnsureAllMenuIcons();
        var items = w.GetLogicalDescendants().OfType<MenuItem>().Where(m => m.CommandParameter is string).ToList();
        Assert.True(items.Count > 100);
        Assert.All(items.Where(m => !MenuIcons.WithoutIcon.Contains((string)m.CommandParameter!)),
            m => Assert.True(m.Icon is Control, $"no icon: {m.CommandParameter}"));
        Assert.All(items.Where(m => MenuIcons.WithoutIcon.Contains((string)m.CommandParameter!)), m => Assert.Null(m.Icon));
        foreach (var command in MenuIcons.Commands)
        {
            Assert.NotNull(MenuIcons.Create(command)); // every glyph and badge resource resolves
        }
        Assert.NotNull(MenuIcons.Create("nc_PanelsSplitPercent 50"));
        Assert.Null(MenuIcons.Create("nc_NoSuchCommand"));
    }

    [AvaloniaFact]
    public void Dark_syntax_highlighting_uses_vs_code_palette()
    {
        var light = AvaloniaEdit.Highlighting.HighlightingManager.Instance.GetDefinition("C#");
        var dark = Views.Lister.ThemeAwareColors.DarkVersion(light);
        Assert.NotNull(dark);
        Assert.NotSame(light, dark);
        Assert.Equal("C#", dark!.Name);
        Assert.Equal(Color.Parse("#6A9955"), dark.GetNamedColor("Comment").Foreground.GetColor(null));
        Assert.NotEqual(Color.Parse("#6A9955"), light.GetNamedColor("Comment").Foreground.GetColor(null)); // shared light definition untouched
        Assert.Same(dark, Views.Lister.ThemeAwareColors.DarkVersion(light));
        Assert.Equal(Color.Parse("#569CD6"), Views.Lister.ThemeAwareColors.VsCodeColor("Keywords"));
        Assert.Equal(Color.Parse("#CE9178"), Views.Lister.ThemeAwareColors.VsCodeColor("String"));
    }

    [AvaloniaFact]
    public async Task Dark_theme_uses_vs_code_colors()
    {
        var (w, _) = await _fx.OpenAsync();
        App.ApplyColorTheme("dark");
        await SettleAsync();
        Color Resource(string key) =>
            w.TryFindResource(key, ThemeVariant.Dark, out var value) ? value switch
            {
                ISolidColorBrush b => b.Color,
                Color c => c,
                _ => default,
            } : default;
        Assert.Equal(Color.Parse("#1E1E1E"), Resource("SystemAltHighColor"));
        Assert.Equal(Color.Parse("#007ACC"), Resource("SystemAccentColor"));
        Assert.Equal(Color.Parse("#1E1E1E"), Resource("FmMenuBarBrush"));
        Assert.Equal(Color.Parse("#094771"), Resource("DataGridRowSelectedBackgroundBrush"));
        Assert.Equal(ThemeVariant.Dark, w.ActualThemeVariant);

        var dir = Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR");
        Assert.NotNull(w.CaptureRenderedFrame());
        if (string.IsNullOrEmpty(dir))
        {
            return;
        }
        Directory.CreateDirectory(dir);
        await _fx_NavigateBoth(w);
        w.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "theme-dark.png"));
        foreach (var (menu, file) in new[] { ("_Files", "menu-files"), ("_Mark", "menu-mark"), ("_Commands", "menu-commands"), ("Co_nnection", "menu-net"), ("_Show", "menu-show"), ("C_onfiguration", "menu-config") })
        {
            await CaptureMenuAsync(w, menu, Path.Combine(dir, file + "-dark.png"));
        }
        App.ApplyColorTheme(null);
        await SettleAsync();
        w.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "theme-light.png"));
        await CaptureMenuAsync(w, "_Files", Path.Combine(dir, "menu-files-light.png"));
    }

    private async Task _fx_NavigateBoth(Window w)
    {
        var vm = (ViewModels.MainWindowViewModel)w.DataContext!;
        await vm.Right.NavigateAsync(VfsPath.Local(_fx.L()));
        await SettleAsync();
    }

    private static async Task CaptureMenuAsync(Window w, string header, string file)
    {
        var item = w.GetLogicalDescendants().OfType<MenuItem>().First(m => m.Header as string == header);
        item.IsSubMenuOpen = true;
        await SettleAsync();
        var popup = item.GetLogicalDescendants().OfType<Popup>().FirstOrDefault()
            ?? item.GetVisualDescendantsSafe().OfType<Popup>().First();
        var root = TopLevel.GetTopLevel(popup.Child)!;
        root.CaptureRenderedFrame()!.SavePng(file);
        item.IsSubMenuOpen = false;
        await SettleAsync();
    }

    [AvaloniaFact]
    public async Task System_colors_by_default_and_dark_theme_file_toggle()
    {
        var (w, vm) = await _fx.OpenAsync();
        try
        {
            vm.Settings.ColorThemeFile = string.Empty;
            App.ApplyAppearance(vm.Settings);
            await SettleAsync();
            Assert.Equal(ThemeVariant.Light, w.ActualThemeVariant);
            Assert.Null(ColorThemes.Current);
            Assert.False(App.Current!.Resources.ContainsKey("FmMenuBarBrush")); // no theme colors at the root

            await vm.ExecuteAsync("nc_SwitchDarkNormal");
            await SettleAsync();
            Assert.Equal(ColorTheme.DarkThemeId, vm.Settings.ColorThemeFile);
            Assert.True(vm.IsDarkTheme);
            Assert.Equal(ThemeVariant.Dark, w.ActualThemeVariant);
            Assert.Equal(Color.Parse("#1E1E1E"), ((ISolidColorBrush)App.Current.Resources["FmMenuBarBrush"]!).Color);

            await vm.ExecuteAsync("nc_SwitchDarkmode");
            Assert.Equal(string.Empty, vm.Settings.ColorThemeFile);
            Assert.False(vm.IsDarkTheme);
            Assert.False(App.Current.Resources.ContainsKey("FmMenuBarBrush"));

            await vm.ExecuteAsync("nc_SetColorScheme dark");
            Assert.True(vm.IsDarkTheme);
            await vm.ExecuteAsync("nc_SetColorScheme yok-boyle-bir-tema"); // unknown: unchanged
            Assert.True(vm.IsDarkTheme);
            await vm.ExecuteAsync("nc_SetColorScheme");
            Assert.False(vm.IsDarkTheme);
        }
        finally
        {
            vm.Settings.ColorThemeFile = string.Empty;
            App.ApplyAppearance(vm.Settings);
        }
    }

    [AvaloniaFact]
    public async Task Follow_the_system_is_the_default_and_takes_the_systems_mode()
    {
        var (w, vm) = await _fx.OpenAsync();
        Assert.Equal(ColorTheme.SystemThemeId, new AppSettings().ColorThemeFile);
        try
        {
            ColorThemes.SystemIsDarkOverride = true; // the operating system in dark mode
            await vm.ExecuteAsync("nc_SetColorScheme system");
            await SettleAsync();
            Assert.Equal(ColorTheme.SystemThemeId, vm.Settings.ColorThemeFile);
            Assert.True(ColorThemes.FollowsSystem);
            Assert.True(vm.IsDarkTheme);
            Assert.Equal(ThemeVariant.Dark, w.ActualThemeVariant);
            Assert.Equal(ColorTheme.DarkThemeId, ColorThemes.Current?.Id);

            ColorThemes.SystemIsDarkOverride = false; // light mode: the system colors
            App.ApplyAppearance(vm.Settings);
            await SettleAsync();
            Assert.False(vm.IsDarkTheme);
            Assert.Null(ColorThemes.Current);
            Assert.Equal(ThemeVariant.Light, w.ActualThemeVariant);
        }
        finally
        {
            ColorThemes.SystemIsDarkOverride = null;
            vm.Settings.ColorThemeFile = string.Empty;
            App.ApplyAppearance(vm.Settings);
        }
    }

    [AvaloniaFact]
    public async Task The_high_contrast_themes_are_readable_and_follow_the_system()
    {
        static double Luminance(Color c)
        {
            static double Channel(byte v) => v / 255.0 <= 0.03928 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
            return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        }
        static double Ratio(Color a, Color b)
        {
            var (x, y) = (Luminance(a), Luminance(b));
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }
        // text on its background: 7:1 (WCAG AAA) for text, 4.5:1 for disabled and hidden things
        (string Text, string Background, double Minimum)[] pairs =
        [
            ("Window.Text", "Window.Background", 7), ("Controls.SecondaryText", "Window.Background", 7),
            ("Controls.DisabledText", "Controls.Background", 4.5), ("Menu.Text", "Menu.Background", 7),
            ("Menu.HoverText", "Menu.HoverBackground", 7), ("Menu.GestureText", "Menu.Background", 7),
            ("FileList.Text", "FileList.Background", 7), ("FileList.MarkedText", "FileList.Background", 7),
            ("FileList.HiddenText", "FileList.Background", 4.5), ("FileList.CursorText", "FileList.CursorBackground", 7),
            ("FileList.Text", "FileList.InactiveCursorBackground", 7), ("FileList.HeaderText", "FileList.HeaderBackground", 7),
            ("Lister.Text", "Lister.Background", 7), ("Window.Text", "Lists.SelectedBackground", 7),
            ("FileList.FolderIcon", "FileList.Background", 4.5), ("Panel.ActiveAccent", "FileList.Background", 4.5),
        ];
        foreach (var id in new[] { ColorTheme.HighContrastThemeId, ColorTheme.HighContrastDarkThemeId })
        {
            var theme = ColorThemes.Find(id);
            Assert.NotNull(theme);
            Assert.True(theme.HighContrast);
            Assert.All(ColorThemes.Keys, k => Assert.True(theme.Colors.ContainsKey(k.Key), $"{id}: {k.Key} left out"));
            foreach (var (text, background, minimum) in pairs)
            {
                var ratio = Ratio(ColorThemes.Parse(theme.Colors[text])!.Value, ColorThemes.Parse(theme.Colors[background])!.Value);
                Assert.True(ratio >= minimum, $"{id}: {text} on {background} is {ratio:0.0}:1");
            }
        }

        var (w, vm) = await _fx.OpenAsync();
        try
        {
            // the system asks for more contrast: "follow the system" takes the high-contrast theme of its mode
            ColorThemes.SystemHighContrastOverride = true;
            ColorThemes.SystemIsDarkOverride = true;
            await vm.ExecuteAsync("nc_SetColorScheme system");
            await SettleAsync();
            Assert.Equal(ColorTheme.HighContrastDarkThemeId, ColorThemes.Current?.Id);
            Assert.Equal(ThemeVariant.Dark, w.ActualThemeVariant);
            // the main window's see-through lines and cursor are solid now
            Assert.Equal(Colors.White, ((ISolidColorBrush)Application.Current!.Resources["NcMwStrongStrokeBrush"]!).Color);
            Assert.Equal(Color.Parse("#1AEBFF"), ((ISolidColorBrush)Application.Current.Resources["NcMwCursorBrush"]!).Color);
            Assert.Contains("highcontrast", w.Classes); // the cursor's text in the cursor text color
            var cursorCell = w.GetVisualDescendants().OfType<DataGridRow>().Where(r => r.IsSelected && r.IsEffectivelyVisible)
                .SelectMany(r => r.GetVisualDescendants().OfType<TextBlock>()).First(t => t.Classes.Contains("cell") && !string.IsNullOrEmpty(t.Text));
            Assert.Equal(Colors.Black, ((ISolidColorBrush)cursorCell.Foreground!).Color);

            ColorThemes.SystemIsDarkOverride = false;
            App.ApplyAppearance(vm.Settings);
            await SettleAsync();
            Assert.Equal(ColorTheme.HighContrastThemeId, ColorThemes.Current?.Id);

            // no more contrast asked: the usual colors again, the solid ones taken back
            ColorThemes.SystemHighContrastOverride = false;
            App.ApplyAppearance(vm.Settings);
            await SettleAsync();
            Assert.Null(ColorThemes.Current);
            Assert.False(Application.Current.Resources.ContainsKey("NcMwStrongStrokeBrush"));
            Assert.DoesNotContain("highcontrast", w.Classes);
            if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
                foreach (var id in new[] { ColorTheme.HighContrastThemeId, ColorTheme.HighContrastDarkThemeId })
                {
                    await vm.ExecuteAsync("nc_SetColorScheme " + id);
                    await SettleAsync();
                    w.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, $"theme-{id}.png"));
                }
            }
        }
        finally
        {
            ColorThemes.SystemHighContrastOverride = null;
            ColorThemes.SystemIsDarkOverride = null;
            vm.Settings.ColorThemeFile = string.Empty;
            App.ApplyAppearance(vm.Settings);
        }
    }
}

internal static class VisualExtensions
{
    public static IEnumerable<Visual> GetVisualDescendantsSafe(this Visual v) => Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(v);
}
