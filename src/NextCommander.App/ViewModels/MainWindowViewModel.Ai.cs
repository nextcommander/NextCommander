using NextCommander.Core.Ai;

namespace NextCommander.App.ViewModels;

/// <summary>
/// A command from a description on the command line (user's request, 29 November 2026): <c>nc_SuggestCommand</c> or
/// "? description" + Enter. The description, the shell, the system and the program's commands go to the AI (shown
/// first); the suggestion is put on the command line, editable, and runs only when the user presses Enter.
/// </summary>
public sealed partial class MainWindowViewModel
{
    /// <summary>The AI features are offered (the menu items that need them are shown).</summary>
    public bool AiOffered => Ai.Enabled;

    /// <summary>The settings window's search in plain words: the settings the AI points at (null: not sent, or no answer).</summary>
    /// <summary>A color theme from a description, for the theme editor (null: not sent or not understood; the error is shown).</summary>
    private async Task<ThemeSuggestion?> ThemeFromDescriptionAsync(string description, IReadOnlyList<(string Key, string Description)> keys)
    {
        var answer = await Ai.AskAsync(AiTasks.DescribeTheme(description, keys, AiTasks.LanguageName(Core.Localization.Localizer.CurrentLanguage)));
        if (answer is null)
        {
            return null;
        }
        try
        {
            return AiTasks.ReadTheme(answer.Text, [.. keys.Select(k => k.Key)]);
        }
        catch (AiException ex)
        {
            await _dialogs.ShowMessageAsync("AI", ex.Message);
            return null;
        }
    }

    private async Task<SettingMatches?> FindSettingsWithAiAsync(string request, IReadOnlyList<SettingEntry> settings)
    {
        if (await Ai.AskAsync(AiTasks.FindSettings(request, settings, AiTasks.LanguageName(Core.Localization.Localizer.CurrentLanguage))) is not { } answer)
        {
            return null;
        }
        try
        {
            return AiTasks.ReadSettingMatches(answer.Text, settings.Count);
        }
        catch (AiException ex)
        {
            await _dialogs.ShowMessageAsync("AI", ex.Message);
            return null;
        }
    }

    /// <summary>The shell that runs a command line (cmd.exe on Windows, sh elsewhere).</summary>
    private static string CommandLineShell => OperatingSystem.IsWindows() ? "cmd.exe" : "sh";

    /// <summary>Asks for a description (when none is given), gets a suggestion and puts it on the command line.</summary>
    public async Task SuggestCommandAsync(string? description)
    {
        if (!Ai.Enabled)
        {
            await _dialogs.ShowMessageAsync("AI", "The AI features are off: Configuration > Operation > AI.");
            return;
        }
        description = string.IsNullOrWhiteSpace(description)
            ? await _dialogs.PromptAsync("Suggest a command (AI)", "What should the command do?", string.Empty)
            : description;
        if (string.IsNullOrWhiteSpace(description))
        {
            return;
        }
        var programCommands = Commands.All.Where(c => c.Name.StartsWith("nc_", StringComparison.Ordinal) && c.Name != "nc_SuggestCommand")
            .Select(c => (c.Name, c.Description)).ToList();
        var request = AiTasks.SuggestCommand(description, CommandTarget.CommandLine, CommandLineShell, AiTasks.OperatingSystemName(), programCommands,
            AiTasks.LanguageName(Core.Localization.Localizer.CurrentLanguage));
        if (await Ai.AskAsync(request) is not { } answer)
        {
            return;
        }
        CommandSuggestion suggestion;
        try
        {
            suggestion = AiTasks.ReadCommandSuggestion(answer.Text, CommandTarget.CommandLine, Commands.Contains, OperatingSystem.IsWindows() ? " & " : " && ");
        }
        catch (AiException ex)
        {
            await _dialogs.ShowMessageAsync("AI", ex.Message);
            return;
        }
        if (await _dialogs.ChooseAiCommandAsync(suggestion.Command, suggestion.Explanation, answer, "Put on the command line") is { } chosen)
        {
            CommandLineText = chosen.ReplaceLineEndings(" ").Trim();
            CommandLineFocusRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>"? description" on the command line while the AI is on: a suggestion instead of running the line.</summary>
    private async Task<bool> SuggestFromCommandLineAsync(string text)
    {
        if (!Ai.Enabled || !text.StartsWith('?') || text.Trim().Length < 2)
        {
            return false;
        }
        CommandLineText = string.Empty;
        await SuggestCommandAsync(text[1..].Trim());
        return true;
    }
}
