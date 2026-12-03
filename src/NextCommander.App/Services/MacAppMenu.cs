using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using NextCommander.Core.Commands;
using NextCommander.Core.Localization;

namespace NextCommander.App.Services;

/// <summary>
/// The macOS application menu (the bold menu next to the Apple menu). Without a menu of its own Avalonia shows its
/// default one with "About Avalonia" (user's report, 3 December 2026). Avalonia builds this menu once, when the first
/// window appears, and only then adds the system's items (Services, Hide, Hide Others, Show All, Quit) to the menu the
/// application has: so the menu is given in <see cref="App.Initialize"/> (<see cref="Prepare"/>), and the program's
/// commands are connected once the main window's view model exists (<see cref="Connect"/>). The application's name
/// comes from <c>Name</c> in App.axaml. The program's items: About NextCommander, Internal terminal, Settings... (⌘,).
/// Avalonia's own items are in English ("Quit"): they are named again in the
/// program's language, as macOS names them ("Quit NextCommander").
/// </summary>
public static class MacAppMenu
{
    private static NativeMenu? s_menu;
    private static CommandRegistry? s_commands;
    private static NativeMenuItem? s_about;
    private static NativeMenuItem? s_terminal;
    private static NativeMenuItem? s_settings;
    private static NativeMenuItemSeparator? s_line;

    /// <summary>Avalonia's items by the text it gives them, with the program's text (a key in the language files).</summary>
    internal static readonly IReadOnlyDictionary<string, string> SystemItems = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Services"] = "Services",
        ["Hide NextCommander"] = "Hide NextCommander",
        ["Hide Others"] = "Hide Others",
        ["Show All"] = "Show All",
        ["Quit"] = "Quit NextCommander",
    };

    // the English text of each system item, kept once it has been named again
    private static readonly Dictionary<NativeMenuItem, string> s_original = [];

    /// <summary>Gives the application its menu on macOS (nothing elsewhere), before the first window.</summary>
    public static void Prepare(Application app)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        NativeMenu.SetMenu(app, Build());
    }

    /// <summary>The program's commands for About and Settings (the Lister, editor or search run alone have none).</summary>
    public static void Connect(CommandRegistry commands)
    {
        s_commands = commands;
        foreach (var item in new NativeMenuItem?[] { s_about, s_line, s_terminal, s_settings })
        {
            item?.IsVisible = true;
        }
    }

    /// <summary>The menu (tests look at it on every system).</summary>
    internal static NativeMenu Build()
    {
        s_original.Clear();
        s_commands = null;
        var menu = new NativeMenu();
        s_about = new NativeMenuItem { IsVisible = false, Command = new AsyncRelayCommand(() => Run("nc_About")) };
        s_line = new NativeMenuItemSeparator { IsVisible = false };
        // the internal terminal above the settings (user's request, 3 December 2026); its key is the user's (no gesture here)
        s_terminal = new NativeMenuItem { IsVisible = false, Command = new AsyncRelayCommand(() => Run("nc_ToggleTerminal")) };
        s_settings = new NativeMenuItem
        {
            IsVisible = false,
            Command = new AsyncRelayCommand(() => Run("nc_Config")),
            Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta),
        };
        menu.Items.Add(s_about);
        menu.Items.Add(s_line);
        menu.Items.Add(s_terminal);
        menu.Items.Add(s_settings);
        if (menu.Items is INotifyCollectionChanged changes)
        {
            changes.CollectionChanged += (_, _) => Localize(); // Avalonia's items come later
        }
        s_menu = menu;
        Localize();
        UiLocalization.LanguageChanged += (_, _) => Localize();
        return menu;
    }

    private static Task Run(string command) => s_commands?.ExecuteAsync(command) ?? Task.CompletedTask;

    private static void Localize()
    {
        if (s_menu is null)
        {
            return;
        }
        s_about?.Header = Localizer.T("About NextCommander");
        s_terminal?.Header = Localizer.T("Internal terminal");
        s_settings?.Header = Localizer.T("Settings...");
        foreach (var item in s_menu.Items.OfType<NativeMenuItem>())
        {
            if (item is NativeMenuItemSeparator || ReferenceEquals(item, s_about) || ReferenceEquals(item, s_terminal) || ReferenceEquals(item, s_settings))
            {
                continue;
            }
            if (!s_original.TryGetValue(item, out var english))
            {
                if (item.Header is not { } header || !SystemItems.ContainsKey(header))
                {
                    continue;
                }
                english = header;
                s_original[item] = english;
            }
            item.Header = Localizer.T(SystemItems[english]);
        }
    }
}
