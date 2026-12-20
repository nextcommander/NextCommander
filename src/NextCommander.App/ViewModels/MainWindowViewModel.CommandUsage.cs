using NextCommander.Core.Commands;
using L = NextCommander.Core.Localization.Localizer;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The commands the user runs (user's request, 20 December 2026): counted in <see cref="Core.Config.AppSettings.CommandUsage"/>
/// (only commands no other command started, <see cref="CommandUsage.Counts"/>), put first among the command palette's
/// recently used, and a command run often without a shortcut is offered one (the palette's Assign a key..., once per
/// session the <see cref="Notice"/> strip; Not now remembered in <see cref="Core.Config.AppSettings.DismissedKeyHints"/>).
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>Commands whose suggestion the strip showed in this session.</summary>
    private readonly HashSet<string> _keyHintsShown = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Tests: the time of a run instead of now.</summary>
    internal Func<DateTime>? CommandUsageClock { get; set; }

    private void RegisterCommandUsage(CommandRegistry c)
    {
        c.Register("nc_AssignShortcut", "Give a command a shortcut (parameter: the command; opens Commands and shortcuts waiting for the keys)",
            name => AssignShortcutAsync(name));
        c.Register("nc_DismissShortcutHint", "Do not suggest a shortcut for a command again (parameter: the command)", name =>
        {
            DismissShortcutHint(name);
            return Task.CompletedTask;
        });
        c.Executed += (_, command) => CountCommand(command.Name, command.Parameter);
    }

    /// <summary>Counts a command the user ran and offers it a shortcut when it is time.</summary>
    internal void CountCommand(string name, string? parameter)
    {
        if (Commands.TryGet(name, out var definition) && definition is not null)
        {
            name = definition.Name; // the registered spelling
        }
        else
        {
            return;
        }
        var use = CommandUsage.Record(_settings.CommandUsage, name, parameter, CommandUsageClock?.Invoke() ?? DateTime.Now);
        if (use is null)
        {
            return;
        }
        Services.CommandPaletteSource.Remember(_settings.CommandPaletteRecent, "cmd:" + name);
        if (Notice is null && !_keyHintsShown.Contains(name) && WantsShortcut(name))
        {
            _keyHintsShown.Add(name);
            Notice = new NoticeMessage(
                Format("You often run {0}. Give it a shortcut?", DescriptionOf(name)),
                L.T("Assign a key..."), "nc_AssignShortcut " + name)
            {
                SecondText = L.T("Not now"),
                SecondCommand = "nc_DismissShortcutHint " + name,
            };
        }
    }

    /// <summary>A command is run often, has no key and was not declined (the setting on): the palette and the strip offer a key.</summary>
    public bool WantsShortcut(string name) =>
        _settings.SuggestShortcuts
        && CommandUsage.WantsShortcut(_settings.CommandUsage.GetValueOrDefault(name), Hotkeys.GestureFor(name) is not null, _settings.DismissedKeyHints, name,
            _settings.ShortcutHintAfter);

    private string DescriptionOf(string name) =>
        Commands.TryGet(name, out var command) && command is { Description.Length: > 0 } ? L.T(command.Description) : name;

    /// <summary>Commands and shortcuts with the command chosen, waiting for its new keys.</summary>
    public Task AssignShortcutAsync(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return ShowCommandBrowserAsync();
        }
        name = name.Trim();
        return _dialogs.ShowCommandBrowserAsync(CommandBrowserRequestFor(name) with { RecordFor = name });
    }

    /// <summary>Not now: the command is not offered a shortcut again.</summary>
    public void DismissShortcutHint(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }
        name = name.Trim();
        if (!_settings.DismissedKeyHints.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            _settings.DismissedKeyHints.Add(name);
            SaveSettings();
        }
    }

    /// <summary>Forgets the commands run and the palette's recently used entries (the palette's Clear).</summary>
    public void ClearCommandUsage()
    {
        _settings.CommandUsage.Clear();
        _settings.CommandPaletteRecent.Clear();
        SaveSettings();
    }
}
