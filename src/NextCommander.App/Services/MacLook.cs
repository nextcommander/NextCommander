using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using NextCommander.Core.Config;
using NextCommander.Core.Localization;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Services;

/// <summary>
/// The macOS look of the main window (user's request, 12 December 2026; docs/plans/macos-look-template.html): on while
/// the program runs on macOS with <see cref="AppSettings.MacLook"/> on. Finder's rows (24 px, stripes, a rounded accent
/// cursor), the columns Name / Date Modified / Size / Kind with Finder's texts, folders without brackets, the path bar
/// under each panel, no F-key row, the command line only while it is used. Headless tests (also on a Mac) keep the
/// classic look unless they set <see cref="Override"/>.
/// </summary>
public static class MacLook
{
    /// <summary>The row height of the list in the macOS look (Finder's list view).</summary>
    public const double RowHeight = 24;

    /// <summary>Tests: the look on (true) or off (false) whatever the system; null = by the system and the setting.</summary>
    public static bool? Override { get; set; }

    private static bool s_setting;

    /// <summary>The macOS look is in use.</summary>
    public static bool On => Override ?? (s_setting && OperatingSystem.IsMacOS()
        && Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime);

    /// <summary>The sidebar is shown: the macOS look with <see cref="AppSettings.MacSidebar"/> on.</summary>
    public static bool SidebarShown(AppSettings settings) => On && settings.MacSidebar;

    /// <summary>Raised when <see cref="On"/> may have changed (settings applied).</summary>
    public static event Action? Changed;

    /// <summary>Takes the setting (at start and after the settings window); raises <see cref="Changed"/> when it changed.</summary>
    public static void Apply(AppSettings settings)
    {
        var before = On;
        s_setting = settings.MacLook;
        if (before != On)
        {
            Changed?.Invoke();
        }
    }

    /// <summary>Tests: switches the look and tells the views.</summary>
    internal static void Set(bool? value)
    {
        var before = On;
        Override = value;
        if (before != On)
        {
            Changed?.Invoke();
        }
    }

    private static string T(string text) => Localizer.Current?.Translate(text) ?? text;

    /// <summary>Finder's date: "Today 14:02", "Yesterday 09:15", else "3 Dec 2026 at 18:40" in the culture's own order.</summary>
    public static string DateText(DateTime time, DateTime now, CultureInfo culture)
    {
        var clock = time.ToString(culture.DateTimeFormat.ShortTimePattern, culture);
        if (time.Date == now.Date)
        {
            return T("Today") + " " + clock;
        }
        if (time.Date == now.Date.AddDays(-1))
        {
            return T("Yesterday") + " " + clock;
        }
        return time.ToString(MediumDatePattern(culture), culture) + " " + clock;
    }

    /// <summary>The culture's long date without the day of the week, the month as a short name ("d MMM yyyy").</summary>
    internal static string MediumDatePattern(CultureInfo culture)
    {
        var pattern = culture.DateTimeFormat.LongDatePattern;
        // the day of the week and the separator after it go ("dddd, d MMMM yyyy" → "d MMMM yyyy")
        pattern = System.Text.RegularExpressions.Regex.Replace(pattern, @"\s*dddd,?\s*", " ").Trim();
        pattern = pattern.Replace("MMMM", "MMM", StringComparison.Ordinal);
        return pattern.Length == 0 ? "d MMM yyyy" : pattern;
    }

    /// <summary>Finder's kind of an entry: the system's description, else the program's own kind (translated).</summary>
    public static string KindText(VfsEntry entry) =>
        MacKinds.Of(entry) ?? T(ViewModels.PanelViewModel.KindTitle(entry));
}
