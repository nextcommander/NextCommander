using Avalonia.Controls;
using NextCommander.Core.Tools;

namespace NextCommander.App.Views.Lister;

/// <summary>
/// Search the web for the selected text from the right-click menu (user's request, 1 December 2026): Google, Bing,
/// Yandex (<see cref="WebSearch"/>); the address opens in the system's browser. Shown only while text is selected.
/// </summary>
public sealed partial class ListerView
{
    private MenuItem? _webSearch;

    /// <summary>The menu's "Search the web" with one item per engine (shown when the menu opens, by the selection).</summary>
    private MenuItem WebSearchMenu()
    {
        _webSearch = new MenuItem { Header = "Search the web", IsVisible = false };
        foreach (var engine in WebSearch.Engines)
        {
            var item = new MenuItem { Header = engine.Name };
            item.Classes.Add("noloc");
            item.Click += (_, _) => SearchWeb(engine);
            _webSearch.Items.Add(item);
        }
        return _webSearch;
    }

    /// <summary>Shown only while a selection has words to search.</summary>
    private void UpdateWebSearchMenu()
    {
        if (_webSearch is not null)
        {
            _webSearch.IsVisible = WebSearch.Query(SelectedTextForSearch()) is not null;
        }
    }

    /// <summary>The selected text of what is shown: the text view, a PDF page, the binary / hex view; null without a selection.</summary>
    public string? SelectedTextForSearch()
    {
        if (UsesEditor)
        {
            return _editor.SelectionLength > 0 ? _editor.SelectedText : null;
        }
        if (PdfView is { } pdf)
        {
            return pdf.SelectedText is { Length: > 0 } text ? text : null;
        }
        return _host.Content == _bytes ? _bytes.SelectedText(WebSearch.MaxQueryLength * 4) : null;
    }

    /// <summary>Opens the engine's search for the selected text in the system's browser.</summary>
    public void SearchWeb(WebSearchEngine engine)
    {
        if (WebSearch.UrlFor(engine, SelectedTextForSearch()) is { } url)
        {
            _context.Platform.OpenWithDefaultApp(url);
        }
    }
}
