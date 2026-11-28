using Avalonia;
using Avalonia.Controls;
using NextCommander.App.Services.Design;
using NextCommander.Core.Ai;
using NextCommander.Core.Search;

namespace NextCommander.App.Views.Search;

/// <summary>
/// A search described in words (user's request, 29 November 2026): the AI fills in the form ("PDFs over 100 MB changed in
/// the last 7 days"); the folders to search stay, and the program itself searches when the user starts it. Only the
/// description and today's date leave the computer. Shown only while the AI features are on.
/// </summary>
public sealed partial class FindFilesWindow
{
    private TextBox? _aiSearch;
    private Button? _aiFill;
    private TextBlock? _aiStatus;

    /// <summary>The search typed in words (tests).</summary>
    public TextBox? AiSearchBox => _aiSearch;

    /// <summary>What the last fill used, or why it did not happen (tests).</summary>
    public string AiStatusText => _aiStatus?.Text ?? string.Empty;

    private Control? AiRow()
    {
        if (_request.Context.Ai is not { Enabled: true })
        {
            return null;
        }
        _aiSearch = new TextBox
        {
            PlaceholderText = Core.Localization.Localizer.T("e.g. PDFs over 100 MB changed in the last 7 days"),
            AcceptsReturn = false, Classes = { "noloc" },
        };
        Avalonia.Automation.AutomationProperties.SetName(_aiSearch, "Search in words");
        _aiFill = Nc.Button("Fill in", "primary");
        _aiFill.Margin = new Thickness(8, 0, 0, 0);
        _aiFill.Click += async (_, _) => await FillFromDescriptionAsync();
        _aiSearch.KeyDown += async (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                e.Handled = true; // not the window's Enter (Search)
                await FillFromDescriptionAsync();
            }
        };
        _aiStatus = new TextBlock { FontSize = 12, Opacity = 0.75, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Classes = { "noloc" } };
        var line = new DockPanel();
        DockPanel.SetDock(_aiFill, Dock.Right);
        line.Children.AddRange([_aiFill, _aiSearch]);
        return Nc.Card("Describe the search (AI)", new StackPanel { Spacing = 6, Children = { line, _aiStatus } });
    }

    /// <summary>Asks the AI for the criteria of the search typed and puts them into the form; nothing is searched yet.</summary>
    public async Task FillFromDescriptionAsync()
    {
        if (_request.Context.Ai is not { } ai || _aiSearch is null || string.IsNullOrWhiteSpace(_aiSearch.Text) || _aiFill is null)
        {
            return;
        }
        _aiFill.IsEnabled = false;
        try
        {
            if (await ai.AskAsync(AiTasks.SearchRule(_aiSearch.Text, DateTime.Now)) is not { } answer)
            {
                return;
            }
            SearchOptions current;
            try
            {
                current = ReadOptions();
            }
            catch (FormatException)
            {
                current = new SearchOptions { SearchIn = _searchIn.Text ?? string.Empty }; // a bad size or date typed: replaced anyway
            }
            try
            {
                Apply(AiTasks.ReadSearchOptions(answer.Text, current));
                if (HasAdvanced(ReadOptions()))
                {
                    _advanced.IsOpen = true;
                }
                _aiStatus!.Text = Core.Localization.Localizer.T("Filled in; check the criteria, then start the search.") + "  " + answer.UsageText;
            }
            catch (AiException ex)
            {
                _aiStatus!.Text = ex.Message;
            }
        }
        finally
        {
            _aiFill.IsEnabled = true;
        }
    }

    /// <summary>Criteria of the folded part (sizes, dates, attributes, duplicates): shown open so the user sees them.</summary>
    private static bool HasAdvanced(SearchOptions o) =>
        o.MinSize is not null || o.MaxSize is not null || o.ModifiedAfter is not null || o.ModifiedBefore is not null
        || o.Hidden != TriState.Any || o.ReadOnly != TriState.Any || o.Duplicates != DuplicateMode.None;
}
