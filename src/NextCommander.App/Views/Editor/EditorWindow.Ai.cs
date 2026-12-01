using NextCommander.Core.Ai;

namespace NextCommander.App.Views.Editor;

/// <summary>
/// The AI in the editor (user's request, 1 December 2026), in its AI menu while the AI features are on: the selection
/// (else the whole text) explained, or rewritten / fixed / translated and shown before it replaces anything. What
/// goes is shown first by the AI service, as everywhere.
/// </summary>
public sealed partial class EditorWindow
{
    /// <summary>The AI menu only while the AI features are on (Configuration > Operation > AI).</summary>
    private void UpdateAiMenu()
    {
        if (_aiMenu is not null)
        {
            _aiMenu.IsVisible = _context.Ai is { Enabled: true };
        }
    }

    private static string Language => AiTasks.LanguageName(Core.Localization.Localizer.CurrentLanguage);

    private string KindOfText => Editor.SyntaxHighlighting?.Name ?? "Plain text";

    /// <summary>The text the AI works on: the selection, or the whole text; and where it is.</summary>
    private (string Text, int Start, int Length, bool IsSelection) TextForAi() =>
        Editor.SelectionLength > 0
            ? (Editor.SelectedText, Editor.SelectionStart, Editor.SelectionLength, true)
            : (Editor.Text, 0, Editor.Document.TextLength, false);

    public async Task ExplainAsync()
    {
        if (_context.Ai is not { } ai)
        {
            return;
        }
        var (text, _, _, isSelection) = TextForAi();
        if (text.Trim().Length == 0)
        {
            return;
        }
        if (await ai.AskAsync(AiTasks.ExplainText(_entry.Name, KindOfText, text, isSelection, Language)) is { } answer)
        {
            await _context.Dialogs.ShowAiAnswerAsync("Explanation", answer);
        }
    }

    /// <summary>The text changed by the AI and, after the preview, put in its place (one undo step).</summary>
    public async Task<bool> EditWithAiAsync(EditorAiAction action, string? instruction)
    {
        if (_context.Ai is not { } ai || !CanEdit())
        {
            return false;
        }
        if (action == EditorAiAction.Rewrite && string.IsNullOrWhiteSpace(instruction))
        {
            instruction = await AskText("Rewrite with an instruction (AI)", "What should change? (\"shorter\", \"more formal\", \"add error handling\"...)", string.Empty);
            if (string.IsNullOrWhiteSpace(instruction))
            {
                return false;
            }
        }
        var (text, start, length, isSelection) = TextForAi();
        if (text.Trim().Length == 0)
        {
            return false;
        }
        var answer = await ai.AskAsync(AiTasks.EditText(_entry.Name, KindOfText, text, isSelection, action, instruction, Language));
        if (answer is null)
        {
            return false;
        }
        string edited;
        string note;
        try
        {
            (edited, note) = AiTasks.ReadEditedText(answer.Text, _newLine);
        }
        catch (AiException ex)
        {
            await ShowMessage(ex.Message);
            return false;
        }
        if (edited == text)
        {
            await ShowMessage(note.Length > 0 ? note : "The AI changed nothing.");
            return false;
        }
        if (!await PreviewAiEdit(text, edited, note + (note.Length > 0 ? "\n" : string.Empty) + answer.UsageText))
        {
            return false;
        }
        if (Editor.Document.TextLength < start + length || Editor.Document.GetText(start, length) != text)
        {
            await ShowMessage("The text was changed meanwhile; nothing was replaced.");
            return false;
        }
        Editor.Document.Replace(start, length, edited);
        Editor.Select(start, edited.Length);
        return true;
    }
}
