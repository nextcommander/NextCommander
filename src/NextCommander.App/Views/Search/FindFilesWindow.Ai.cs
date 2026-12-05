using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using NextCommander.App.Services.Design;
using NextCommander.Core.Ai;
using NextCommander.Core.Search;
using NextCommander.Core.Vfs;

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
        var meaning = MeaningButton();
        var line = new DockPanel();
        DockPanel.SetDock(meaning, Dock.Right);
        DockPanel.SetDock(_aiFill, Dock.Right);
        line.Children.AddRange([meaning, _aiFill, _aiSearch]);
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

    /// <summary>How many files a search by meaning reads at most, and how many it shows.</summary>
    private const int MeaningFileLimit = 1000, MeaningResults = 30;

    private Button? _aiMeaning;

    /// <summary>The "By meaning" button (tests).</summary>
    public Button? AiMeaningButton => _aiMeaning;

    private Button MeaningButton()
    {
        _aiMeaning = Nc.Button("By meaning");
        _aiMeaning.Margin = new Thickness(8, 0, 0, 0);
        ToolTip.SetTip(_aiMeaning, Core.Localization.Localizer.T("Finds the files whose text is closest in meaning to the words typed, among the files the form finds"));
        _aiMeaning.Click += async (_, _) => await SearchByMeaningAsync();
        return _aiMeaning;
    }

    /// <summary>
    /// The search by meaning (user's request, 5 December 2026): the form's criteria choose the files (text files and
    /// documents, at most <see cref="MeaningFileLimit"/>), their text is turned into vectors by the embedding service
    /// (kept in the index, so only new or changed files are read again), and the closest come first.
    /// </summary>
    public async Task SearchByMeaningAsync()
    {
        if (_request.Context.Ai is not { } ai || _aiSearch is null || string.IsNullOrWhiteSpace(_aiSearch.Text) || _aiMeaning is null)
        {
            return;
        }
        var question = _aiSearch.Text.Trim();
        Stop();
        SearchOptions options;
        try
        {
            options = ReadOptions();
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            _status.Text = ex.Message;
            return;
        }
        var cts = new CancellationTokenSource();
        _cts = cts;
        _aiMeaning.IsEnabled = false;
        _start.IsEnabled = false;
        _stop.IsEnabled = true;
        _start.IsVisible = false;
        _stop.IsVisible = true;
        _progress.IsVisible = true;
        Results.Clear();
        var registry = _request.Context.Registry;
        try
        {
            if (IndexedFilter(options) is { } include
                && await ai.SearchIndexedAsync(question, include, MeaningResults, cts.Token) is { } indexed)
            {
                foreach (var hit in indexed)
                {
                    Results.Add(new SearchResultItem(hit.Entry, string.Format(CultureInfo.CurrentCulture, "{0:P0} · {1}: {2}", hit.Score, hit.Line, hit.Preview)));
                }
                _status.Text = string.Format(CultureInfo.CurrentCulture, "By meaning from the background index: {0:N0} files shown, the closest first", Results.Count)
                    + (ai.SemanticStatus.Length > 0 ? " — " + ai.SemanticStatus : string.Empty);
                if (Results.Count > 0)
                {
                    _results.SelectedIndex = 0;
                }
                return;
            }
            _status.Text = "Collecting the files...";
            var files = new List<VfsEntry>();
            var searcher = new FileSearcher(registry, options);
            using (var enough = CancellationTokenSource.CreateLinkedTokenSource(cts.Token))
            {
                try
                {
                    await Task.Run(() => searcher.RunAsync(entry =>
                    {
                        if (entry.IsDirectory || !SemanticIndex.CanRead(entry.Name))
                        {
                            return;
                        }
                        lock (files)
                        {
                            if (files.Count < MeaningFileLimit)
                            {
                                files.Add(entry);
                            }
                            else
                            {
                                enough.Cancel();
                            }
                        }
                    }, enough.Token), enough.Token);
                }
                catch (OperationCanceledException) when (!cts.IsCancellationRequested)
                {
                    // the limit was reached
                }
            }
            if (files.Count == 0)
            {
                _status.Text = "No text files or documents match the criteria.";
                return;
            }
            var progress = new Progress<(int Done, int Total)>(p =>
                _status.Text = string.Format(CultureInfo.CurrentCulture, "Reading by meaning... {0:N0} of {1:N0} files", p.Done, p.Total));
            var hits = await ai.SearchByMeaningAsync(files, question,
                (entry, token) => SemanticIndex.ReadTextAsync(registry.Resolve(entry.Path), entry, token), progress, cts.Token);
            if (hits is null)
            {
                _status.Text = "Not searched.";
                return;
            }
            foreach (var hit in hits.Take(MeaningResults))
            {
                Results.Add(new SearchResultItem(hit.Entry, string.Format(CultureInfo.CurrentCulture, "{0:P0} · {1}: {2}", hit.Score, hit.Line, hit.Preview)));
            }
            _status.Text = string.Format(CultureInfo.CurrentCulture, "By meaning: {0:N0} of {1:N0} files shown, the closest first", Results.Count, files.Count);
            if (Results.Count > 0)
            {
                _results.SelectedIndex = 0;
            }
        }
        catch (OperationCanceledException)
        {
            _status.Text = "Stopped";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_cts, cts))
            {
                _cts = null;
            }
            cts.Dispose();
            _aiMeaning.IsEnabled = true;
            _start.IsEnabled = true;
            _stop.IsEnabled = false;
            _start.IsVisible = true;
            _stop.IsVisible = false;
            _progress.IsVisible = false;
            ShowCount();
        }
    }

    /// <summary>
    /// The files of the background index the form asks for: null when the index is off, a folder searched is outside its
    /// folders, or the name pattern is not a plain one (the files are then read as without the index).
    /// </summary>
    private Func<VfsPath, bool>? IndexedFilter(SearchOptions options)
    {
        var settings = _request.Context.Settings;
        if (!settings.AiSemanticBackground)
        {
            return null;
        }
        var roots = SemanticIndexer.Roots(settings.AiSemanticFolders);
        var folders = options.SearchIn.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        if (folders.Count == 0 || !folders.All(f => Path.IsPathFullyQualified(f) && SemanticIndexer.IsUnder(Path.TrimEndingDirectorySeparator(Path.GetFullPath(f)), roots)))
        {
            return null;
        }
        folders = [.. folders.Select(f => Path.TrimEndingDirectorySeparator(Path.GetFullPath(f)))];
        if (FileIndexes.SimplePatterns(options.NameMask, options.NameIsRegex) is not { } patterns)
        {
            return null;
        }
        var names = patterns.Select(LocalFileIndex.NameMatcher).ToList();
        return path => path.IsLocal && SemanticIndexer.IsUnder(path.Path, folders) && (names.Count == 0 || names.Any(m => m(path.Name)));
    }

    /// <summary>Criteria of the folded part (sizes, dates, attributes, duplicates): shown open so the user sees them.</summary>
    private static bool HasAdvanced(SearchOptions o) =>
        o.MinSize is not null || o.MaxSize is not null || o.ModifiedAfter is not null || o.ModifiedBefore is not null
        || o.Hidden != TriState.Any || o.ReadOnly != TriState.Any || o.Duplicates != DuplicateMode.None;
}
