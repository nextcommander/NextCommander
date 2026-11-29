using Avalonia.Controls;
using NextCommander.App.Services;
using NextCommander.Core.Ai;

namespace NextCommander.App.Views;

/// <summary>
/// The terminal's AI menu (user's request, 29 November 2026): a command for the tab's shell from a description (typed
/// into the terminal without Enter, for the user to check and run) and the end of the output explained. Only the
/// description (no paths) or the output's last lines leave the computer, shown first. Shown while the AI features are on.
/// </summary>
public sealed partial class TerminalView
{
    private Button? _aiButton;

    /// <summary>The AI service and the dialogs it needs (set by the main window); null or off: no AI button.</summary>
    public AiService? Ai { get; set; }

    public IDialogService? AiDialogs { get; set; }

    private Button AiButton()
    {
        var button = HeaderButton("AI ▾", "A command from a description, or the last output explained (AI)", () => { });
        button.Tag = "ai";
        button.Click += (_, _) => ShowAiMenu(button);
        button.IsVisible = false;
        _aiButton = button;
        return button;
    }

    /// <summary>The AI button follows the settings (called when they change).</summary>
    public void RefreshAi()
    {
        if (_aiButton is not null)
        {
            _aiButton.IsVisible = Ai is { Enabled: true };
        }
    }

    private void ShowAiMenu(Control anchor)
    {
        var flyout = new MenuFlyout();
        var suggest = new MenuItem { Header = "Suggest a command...", Icon = MenuIcons.Create("terminal.ai.suggest"), IsEnabled = _active is not null };
        suggest.Click += (_, _) => _ = SuggestCommandAsync(null);
        var explain = new MenuItem { Header = "Explain the output", Icon = MenuIcons.Create("terminal.ai.explain"), IsEnabled = _active is not null };
        explain.Click += (_, _) => _ = ExplainOutputAsync();
        flyout.Items.Add(suggest);
        flyout.Items.Add(explain);
        flyout.ShowAt(anchor);
    }

    /// <summary>Asks for a command for the active tab's shell and types the one chosen into it (no Enter).</summary>
    public async Task SuggestCommandAsync(string? description)
    {
        if (Ai is not { Enabled: true } ai || AiDialogs is not { } dialogs || _active is not { } tab)
        {
            return;
        }
        description = string.IsNullOrWhiteSpace(description)
            ? await dialogs.PromptAsync("Suggest a command (AI)", "What should the command do?", string.Empty)
            : description;
        if (string.IsNullOrWhiteSpace(description))
        {
            return;
        }
        var request = AiTasks.SuggestCommand(description, CommandTarget.Terminal, tab.Shell.DisplayName, AiTasks.OperatingSystemName(), [],
            AiTasks.LanguageName(Core.Localization.Localizer.CurrentLanguage));
        if (await ai.AskAsync(request) is not { } answer)
        {
            return;
        }
        CommandSuggestion suggestion;
        try
        {
            suggestion = AiTasks.ReadCommandSuggestion(answer.Text, CommandTarget.Terminal, _ => false, "\n");
        }
        catch (AiException ex)
        {
            await dialogs.ShowMessageAsync("AI", ex.Message);
            return;
        }
        if (await dialogs.ChooseAiCommandAsync(suggestion.Command, suggestion.Explanation, answer, "Type into the terminal") is { } chosen)
        {
            tab.TypeText(chosen.TrimEnd('\r', '\n'));
            tab.Activate();
        }
    }

    /// <summary>Sends the end of the active tab's output and shows the explanation.</summary>
    public async Task ExplainOutputAsync()
    {
        if (Ai is not { Enabled: true } ai || AiDialogs is not { } dialogs || _active is not { } tab)
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(tab.OutputText))
        {
            await dialogs.ShowMessageAsync("AI", "The terminal has no output yet.");
            return;
        }
        var request = AiTasks.ExplainTerminalOutput(tab.Shell.DisplayName, AiTasks.OperatingSystemName(), tab.OutputText,
            AiTasks.LanguageName(Core.Localization.Localizer.CurrentLanguage));
        if (await ai.AskAsync(request) is { } answer)
        {
            await dialogs.ShowAiAnswerAsync("Explanation", answer);
        }
    }
}
