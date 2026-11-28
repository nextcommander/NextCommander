using NextCommander.Core.Ai;

namespace NextCommander.App.Views.Tools;

/// <summary>
/// The differences explained in plain words (user's request, 29 November 2026): the differences as a patch (the left
/// file the old one) and the two names go to the AI, shown first; the answer in the program's language. In the More menu
/// while the AI features are on.
/// </summary>
public sealed partial class CompareWindow
{
    /// <summary>Asks the AI what the differences mean and shows the answer.</summary>
    public async Task ExplainDifferencesAsync()
    {
        if (_context.Ai is not { } ai || IsBinary)
        {
            return;
        }
        var patch = PatchText();
        if (patch.Length == 0)
        {
            return;
        }
        var request = AiTasks.ExplainDifferences(_l.Entry.Path.ToDisplayString(), _r.Entry.Path.ToDisplayString(), patch,
            AiTasks.LanguageName(Core.Localization.Localizer.CurrentLanguage));
        if (await ai.AskAsync(request) is { } answer)
        {
            await _context.Dialogs.ShowAiAnswerAsync("Explanation", answer);
        }
    }
}
