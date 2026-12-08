using NextCommander.App.Services;
using NextCommander.Core.Ai;
using NextCommander.Core.Help;
using NextCommander.Core.Localization;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The assistant's how-to answers (user's request, 5 December 2026): "how do I compare two folders" is looked up in the
/// built-in user guides (<see cref="Guides"/>); the sections found and the commands they mention go with the question,
/// the answer comes with its sources (shown in the Lister) and a button that runs the command it names.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private async Task AnswerHowToAsync(string request, AssistantPlan plan, string? usage)
    {
        var sections = Guides.English.Search($"{plan.Topic} {request}");
        if (sections.Count == 0)
        {
            Say(T("The user guide says nothing about that. Try other words, or the command palette (Ctrl+Shift+P)."), usage);
            return;
        }
        var commands = AiTasks.CommandsIn(sections, Commands.All.Select(c => new GuideCommand(c.Name, c.Description, ShownGestureOf(c.Name))));
        var thinking = Assistant.Add(new AssistantMessage { Thinking = true, Text = "Looking it up in the user guide..." });
        AiAnswer? answer;
        try
        {
            answer = await Ai.AskAsync(AiTasks.HowTo(request, sections, commands, AiTasks.LanguageName(Localizer.CurrentLanguage)));
        }
        finally
        {
            Assistant.Remove(thinking);
        }
        if (answer is null)
        {
            Say("Nothing was sent.", usage);
            return;
        }
        HowToAnswer howTo;
        try
        {
            howTo = AiTasks.ReadHowTo(answer.Text, sections.Count, [.. commands.Select(c => c.Name)]);
        }
        catch (AiException ex)
        {
            Say(ex.Message, answer.UsageText);
            return;
        }
        var actions = new List<AssistantAction>();
        if (howTo.Command is { } command && commands.FirstOrDefault(c => c.Name == command) is { } offered)
        {
            var label = T(offered.Description).TrimEnd('.', '…').Replace("...", string.Empty, StringComparison.Ordinal).Trim();
            actions.Add(new AssistantAction(offered.Gesture is { Length: > 0 } key ? $"{label} ({key})" : label, () => ExecuteAsync(command), Primary: true));
        }
        foreach (var index in howTo.Sections)
        {
            var section = Guides.In(sections[index], Localizer.CurrentLanguage);
            actions.Add(new AssistantAction(T($"Guide: {section.Title}"), () => ShowGuideSectionAsync(section)));
        }
        Say(howTo.Answer.Length > 0 ? howTo.Answer : plan.Reply, CombinedUsage(usage, answer.UsageText), actions);
    }

    /// <summary>The key of a command as shown ("Alt+F7"), or null.</summary>
    private string? ShownGestureOf(string command) =>
        Hotkeys.GestureFor(command) is { Length: > 0 } gesture ? HotkeyMap.ShownGesture(gesture) : null;

    /// <summary>A guide's section in the Lister (its Markdown preview).</summary>
    private Task ShowGuideSectionAsync(GuideSection section) =>
        PluginDialogs.ShowTextAsync($"{section.GuideTitle} - {section.Title}.md", $"# {section.Title}\n\n{section.Text}\n");

    private static string? CombinedUsage(string? first, string? second) =>
        string.Join(" · ", new[] { first, second }.Where(u => !string.IsNullOrEmpty(u)));
}
