using System.Globalization;
using Avalonia.Input;
using AvaloniaEdit.Folding;
using AvaloniaEdit.Highlighting;
using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Text;

namespace NextCommander.App.Views.Editor;

/// <summary>The view's options (kept in the settings), folding, matching brackets, the language and the zoom.</summary>
public sealed partial class EditorWindow
{
    /// <summary>File types folded by their XML elements; the others with a line comment "//" or braces by { }.</summary>
    private static readonly HashSet<string> s_xmlFolding = new(StringComparer.OrdinalIgnoreCase)
    {
        "xml", "xaml", "axaml", "csproj", "vbproj", "fsproj", "props", "targets", "config", "resx", "xsd", "xsl", "xslt",
        "svg", "nuspec", "manifest", "plist", "xhtml",
    };

    private static readonly HashSet<string> s_braceFolding = new(StringComparer.OrdinalIgnoreCase)
    {
        "json", "jsonc", "json5", "css", "scss", "less",
    };

    private FoldingManager? _folding;

    private void InstallView()
    {
        ApplyEditorOptions();
        Editor.TextArea.TextView.BackgroundRenderers.Add(new BracketHighlighter(Editor.TextArea));
        // Ctrl + wheel: the font size, like Ctrl+plus / minus
        Editor.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (e.KeyModifiers == KeyModifiers.Control && e.Delta.Y != 0)
            {
                Zoom(e.Delta.Y > 0 ? 1 : -1);
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }

    /// <summary>The settings' tab size, spaces, whitespace marks and ruler applied to the editor.</summary>
    private void ApplyEditorOptions()
    {
        var settings = _context.Settings;
        var options = Editor.Options;
        options.IndentationSize = settings.GetEditorTabSize();
        options.ConvertTabsToSpaces = settings.EditorUseSpaces;
        options.ShowSpaces = options.ShowTabs = options.ShowEndOfLine = settings.EditorShowWhitespace;
        options.ShowColumnRulers = settings.EditorRulerColumn > 0;
        options.ColumnRulerPositions = settings.EditorRulerColumn > 0 ? [settings.EditorRulerColumn] : [80];
    }

    public void SetWordWrap(bool on)
    {
        Editor.WordWrap = on;
        _context.Settings.EditorWordWrap = on;
        RefreshToggles();
    }

    public void SetLineNumbers(bool on)
    {
        Editor.ShowLineNumbers = on;
        _context.Settings.EditorLineNumbers = on;
    }

    public void SetShowWhitespace(bool on)
    {
        _context.Settings.EditorShowWhitespace = on;
        ApplyEditorOptions();
        RefreshToggles();
    }

    public void SetFolding(bool on)
    {
        _context.Settings.EditorFolding = on;
        RefreshFoldings();
    }

    /// <summary>The folds of the text by its kind (XML elements or braces); none when folding is off or for plain text.</summary>
    private void RefreshFoldings()
    {
        var kind = FoldingKind();
        ApplyFoldings(kind, kind is null ? null
            : kind == "xml" ? [.. new XmlFoldingStrategy().CreateNewFoldings(Editor.Document!, out _)]
            : [.. BraceFolding.Find(Editor.Document!)]);
    }

    /// <summary>"xml", "brace" or null (folding off, plain text).</summary>
    private string? FoldingKind()
    {
        var extension = _entry.Extension;
        return !_context.Settings.EditorFolding || Editor.Document is null ? null
            : s_xmlFolding.Contains(extension) ? "xml"
            : s_braceFolding.Contains(extension) || CommentSyntax.For(extension)?.Line == "//" ? "brace"
            : null;
    }

    /// <summary>Puts folds found for the text in (null kind: folding taken away).</summary>
    private void ApplyFoldings(string? kind, List<NewFolding>? folds)
    {
        if (kind is null || folds is null)
        {
            if (_folding is not null)
            {
                FoldingManager.Uninstall(_folding);
                _folding = null;
            }
            return;
        }
        _folding ??= FoldingManager.Install(Editor.TextArea);
        _folding.UpdateFoldings(folds, -1);
    }

    /// <summary>The number of folds now (tests).</summary>
    public int FoldingCount => _folding?.AllFoldings.Count() ?? 0;

    /// <summary>Highlighting by a definition's name ("C#", "XML"); null or unknown: plain text.</summary>
    public void SetLanguage(string? name)
    {
        Editor.SyntaxHighlighting = name is null ? null : HighlightingManager.Instance.GetDefinition(name);
        UpdateStatus();
    }

    private async Task ChooseLanguageAsync()
    {
        var items = new List<QuickListItem> { new("Plain text", null, string.Empty) };
        items.AddRange(HighlightingManager.Instance.HighlightingDefinitions
            .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(d => new QuickListItem(d.Name, null, d.Name)));
        var dialog = new QuickListDialog("Language", items, null);
        await dialog.ShowDialog(this);
        if (dialog.Result?.Item.Value is string name)
        {
            SetLanguage(name.Length == 0 ? null : name);
        }
        Editor.TextArea.Focus();
    }

    private async Task ChooseRulerAsync()
    {
        var answer = await AskText("Column ruler", "A vertical line at column (0 = none):",
            _context.Settings.EditorRulerColumn.ToString(CultureInfo.CurrentCulture));
        if (int.TryParse(answer, NumberStyles.Integer, CultureInfo.CurrentCulture, out var column))
        {
            _context.Settings.EditorRulerColumn = Math.Clamp(column, 0, 500);
            ApplyEditorOptions();
        }
        Editor.TextArea.Focus();
    }

    /// <summary>One point bigger or smaller (6-48), kept for the next files.</summary>
    public void Zoom(int direction)
    {
        var size = Math.Clamp(Editor.FontSize + direction, 6, 48);
        Editor.FontSize = size;
        _context.Settings.EditorFontSize = size;
    }
}
