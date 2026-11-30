using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using NextCommander.App.Services;
using NextCommander.Core.Ai;

namespace NextCommander.App.Views.Dialogs;

/// <summary>
/// Translations suggested by the AI (user's request, 29 November 2026): the next texts not translated yet (among those
/// shown) go with a few translated ones for the terms; the answers that keep every placeholder fill the empty boxes,
/// marked as suggestions, and the list shows them to be checked before Save. Shown only while the AI features are on.
/// </summary>
public sealed partial class LanguageEditorDialog
{
    /// <summary>The AI service (the main window's, <see cref="AiService.Shared"/>); null or off: no button.</summary>
    public static AiService? Ai
    {
        get => AiService.Shared;
        set => AiService.Shared = value;
    }

    private readonly HashSet<string> _suggested = new(StringComparer.Ordinal);
    private Button? _suggest;
    private readonly TextBlock _aiStatus = new() { Opacity = 0.75, FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "noloc" } };
    private readonly CheckBox _onlySuggested = new() { Content = "Only the suggestions", IsVisible = false };

    /// <summary>The keys filled in by the AI and not changed since (tests).</summary>
    public IReadOnlyCollection<string> Suggested => _suggested;

    /// <summary>The line under the filters about the last suggestions (tests).</summary>
    public string AiStatusText => _aiStatus.Text ?? string.Empty;

    private Control? AiControls()
    {
        if (Ai is not { Enabled: true })
        {
            return null;
        }
        _suggest = new Button { Content = "Suggest translations (AI)", VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_suggest, string.Format(CultureInfo.CurrentCulture, "The next {0} texts not translated yet (of those shown) are sent with a few translated ones; the suggestions fill the empty boxes.", AiTasks.TranslationBatch));
        _suggest.Click += async (_, _) => await SuggestAsync();
        _onlySuggested.IsCheckedChanged += (_, _) => Filter();
        var row = new WrapPanel { ItemSpacing = 12, LineSpacing = 6 };
        row.Children.AddRange([_suggest, _onlySuggested, _aiStatus]);
        return row;
    }

    /// <summary>Asks for the next texts not translated yet and fills in the boxes with the answers that can be used.</summary>
    public async Task SuggestAsync()
    {
        if (Ai is not { } ai || _suggest is null)
        {
            return;
        }
        var code = (_code.Text ?? string.Empty).Trim();
        if (code.Length == 0)
        {
            _error.Text = "Give the language code first (it, pt, pt-BR ...).";
            return;
        }
        var todo = Shown.Where(r => !r.IsTranslated).Take(AiTasks.TranslationBatch).Select(r => (r.Key, r.English)).ToList();
        if (todo.Count == 0)
        {
            _aiStatus.Text = Core.Localization.Localizer.T("Every text shown is translated.");
            return;
        }
        var examples = _rows.Where(r => r.IsTranslated && !_suggested.Contains(r.Key) && r.English.Length is > 3 and < 60)
            .Take(12).Select(r => (r.English, r.Translation)).ToList();
        var name = (_name.Text ?? string.Empty).Trim();
        var languageName = name.Length > 0 ? $"{AiTasks.LanguageName(code)} ({name})" : AiTasks.LanguageName(code);
        _suggest.IsEnabled = false;
        try
        {
            if (await ai.AskAsync(AiTasks.SuggestTranslations(languageName, code, todo, examples)) is not { } answer)
            {
                return;
            }
            IReadOnlyDictionary<string, string> translations;
            try
            {
                translations = AiTasks.ReadTranslations(answer.Text, todo);
            }
            catch (AiException ex)
            {
                _aiStatus.Text = ex.Message;
                return;
            }
            foreach (var row in _rows.Where(r => !r.IsTranslated && translations.ContainsKey(r.Key)))
            {
                row.Translation = translations[row.Key];
                _suggested.Add(row.Key);
            }
            _aiStatus.Text = Core.Localization.Localizer.T($"{translations.Count} of {todo.Count} texts suggested; check them before saving.")
                + "  " + answer.UsageText;
            _onlySuggested.IsVisible = _suggested.Count > 0;
            _onlySuggested.IsChecked = _suggested.Count > 0;
            Filter();
        }
        finally
        {
            _suggest.IsEnabled = true;
        }
    }
}
