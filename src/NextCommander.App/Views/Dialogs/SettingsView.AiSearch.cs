using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NextCommander.Core.Ai;

namespace NextCommander.App.Views.Dialogs;

/// <summary>
/// The search in plain words (user's request, 5 December 2026): when the words of the search box find nothing (or the
/// user asks), the AI is given the settings' pages, names and descriptions and points at up to three of them; the window
/// shows those as the results with the AI's note. Nothing is changed by it.
/// </summary>
public sealed partial class SettingsView
{
    /// <summary>Finds the settings for a request in words (set by the main window while the AI features are on; null: off).</summary>
    public static Func<string, IReadOnlyList<SettingEntry>, Task<SettingMatches?>>? AskAiForSettings { get; set; }

    /// <summary>The AI's results, for the search text they were asked for (shown while the box still holds it).</summary>
    private List<SettingItem>? _aiPicked;
    private string? _aiQuery;
    private string _aiReply = string.Empty;
    private bool _aiBusy;

    /// <summary>The AI's note on the results shown (tests).</summary>
    public string AiSearchReply => ShowsAiResults ? _aiReply : string.Empty;

    /// <summary>Whether the results shown are the AI's for the text in the search box.</summary>
    private bool ShowsAiResults => _aiPicked is not null && _aiQuery is not null && string.Equals(_aiQuery, _search.Text?.Trim(), StringComparison.Ordinal);

    /// <summary>Enter in the search box asks the AI when the words found nothing.</summary>
    private void HookAiSearch()
    {
        _search.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter && AskAiForSettings is not null && !string.IsNullOrWhiteSpace(_search.Text) && !ShowsAiResults && VisibleLabels.Count == 0)
            {
                e.Handled = true; // not OK
                await AskAiAsync();
            }
        };
    }

    /// <summary>Asks the AI for the settings of the text in the search box and shows them.</summary>
    public async Task AskAiAsync()
    {
        var query = _search.Text?.Trim();
        if (AskAiForSettings is not { } ask || string.IsNullOrEmpty(query) || _aiBusy)
        {
            return;
        }
        _aiBusy = true;
        ShowItems();
        try
        {
            var items = _items.ToList();
            var matches = await ask(query, [.. items.Select(i => new SettingEntry(i.Page, i.Group, i.Label, i.Description))]);
            if (matches is not null)
            {
                _aiQuery = query;
                _aiPicked = [.. matches.Indexes.Select(i => items[i])];
                _aiReply = matches.Reply;
            }
        }
        finally
        {
            _aiBusy = false;
            ShowItems();
        }
    }

    /// <summary>The line under the title while searching: Ask the AI, the AI's note or that it is being asked.</summary>
    private void AddAiSearchMeta()
    {
        if (AskAiForSettings is null)
        {
            return;
        }
        if (_aiBusy)
        {
            _meta.Children.Add(new TextBlock { Text = "· Asking the AI...", FontSize = 12.5, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center });
            return;
        }
        if (ShowsAiResults)
        {
            if (_aiReply.Length > 0)
            {
                _meta.Children.Add(new TextBlock
                {
                    Text = "· " + _aiReply, FontSize = 12.5, Opacity = 0.85, TextWrapping = TextWrapping.Wrap, MaxWidth = 560,
                    VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" }, // the AI writes it in the program's language
                });
            }
            return;
        }
        _meta.Children.Add(AskAiButton());
    }

    /// <summary>The button that asks the AI (under the title, and in the empty results).</summary>
    private Button AskAiButton()
    {
        var button = new Button
        {
            Content = "Ask the AI",
            Padding = new Thickness(10, 2),
            Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTip.SetTip(button, "Describe what you want to change in your own words; the AI points at the setting. Only the settings' names and descriptions are sent.");
        button.Click += async (_, _) => await AskAiAsync();
        return button;
    }
}
