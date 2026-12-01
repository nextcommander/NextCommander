using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NextCommander.Core.Text;

namespace NextCommander.App.Views.Editor;

/// <summary>The editor's menu bar, toolbar and status bar.</summary>
public sealed partial class EditorWindow
{
    /// <summary>The icon of an editor menu item (a key of <see cref="Services.MenuIcons"/>); plain choice lists stay without.</summary>
    private static readonly Dictionary<string, string> s_menuIcons = new(StringComparer.Ordinal)
    {
        ["Save"] = "editor.save",
        ["Save as..."] = "editor.saveas",
        ["Reload from disk"] = "editor.reload",
        ["Compare with saved"] = "editor.comparesaved",
        ["Read only"] = "editor.readonly",
        ["Close"] = "editor.close",
        ["Undo"] = "editor.undo",
        ["Redo"] = "editor.redo",
        ["Cut"] = "editor.cut",
        ["Copy"] = "editor.copy",
        ["Paste"] = "editor.paste",
        ["Select all"] = "editor.selectall",
        ["Find"] = "editor.find",
        ["Replace"] = "editor.replace",
        ["Find next"] = "editor.findnext",
        ["Find previous"] = "lister.findprevious",
        ["Go to line..."] = "editor.gotoline",
        ["Duplicate line"] = "editor.duplicateline",
        ["Delete line"] = "editor.deleteline",
        ["Move line up"] = "editor.lineup",
        ["Move line down"] = "editor.linedown",
        ["Toggle comment"] = "editor.comment",
        ["Indent"] = "editor.indent",
        ["Outdent"] = "editor.outdent",
        ["Insert date and time"] = "editor.datetime",
        ["Text"] = "editor.text",
        ["UPPER CASE"] = "editor.upper",
        ["lower case"] = "editor.lower",
        ["Title Case"] = "editor.title",
        ["iNVERT cASE"] = "editor.invert",
        ["Sort lines ascending"] = "editor.sortasc",
        ["Sort lines descending"] = "editor.sortdesc",
        ["Remove duplicate lines"] = "editor.unique",
        ["Reverse lines"] = "editor.reverse",
        ["Trim trailing spaces"] = "editor.trim",
        ["Join lines"] = "editor.join",
        ["Tabs to spaces"] = "editor.tabstospaces",
        ["Spaces to tabs"] = "editor.spacestotabs",
        ["Word wrap"] = "editor.wordwrap",
        ["Line numbers"] = "editor.linenumbers",
        ["Show spaces and line ends"] = "editor.whitespace",
        ["Folding"] = "editor.folding",
        ["Change markers"] = "editor.changes",
        ["Language..."] = "editor.language",
        ["Column ruler..."] = "editor.ruler",
        ["Font..."] = "editor.font",
        ["Increase font size"] = "editor.fontbigger",
        ["Decrease font size"] = "editor.fontsmaller",
        ["Format JSON"] = "editor.jsonformat",
        ["Compact JSON"] = "editor.jsoncompact",
        ["Format XML"] = "editor.xmlformat",
        ["Base64 encode"] = "editor.base64encode",
        ["Base64 decode"] = "editor.base64decode",
        ["URL encode"] = "editor.urlencode",
        ["URL decode"] = "editor.urldecode",
        ["Next change"] = "editor.nextchange",
        ["Previous change"] = "editor.previouschange",
        ["Statistics"] = "editor.statistics",
        ["Write BOM / no BOM"] = "editor.bom",
        ["Reload the file from disk with this encoding..."] = "editor.reinterpret",
        ["Explain (AI)"] = "editor.ai.explain",
        ["Rewrite with an instruction (AI)..."] = "editor.ai.rewrite",
        ["Fix mistakes (AI)"] = "editor.ai.fix",
        ["Translate (AI)"] = "lister.ai.translate",
    };

    private readonly List<(MenuItem Item, Func<bool> IsOn)> _toggles = [];
    private MenuItem? _aiMenu;

    private MenuItem Item(string header, Action action, string? gesture = null)
    {
        var item = new MenuItem { Header = header };
        if (_context.Settings.ShowMenuIcons && s_menuIcons.TryGetValue(header, out var icon))
        {
            item.Icon = Services.MenuIcons.Create(icon); // Configuration > Icons > icons in the menus
        }
        if (gesture is not null)
        {
            item.InputGesture = KeyGesture.Parse(gesture);
        }
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>An on / off item: checked by <paramref name="isOn"/> each time its menu opens (a pressed icon, or a check mark).</summary>
    private MenuItem Toggle(string header, Func<bool> isOn, Action toggle, string? gesture = null)
    {
        var item = Item(header, () =>
        {
            toggle();
            RefreshToggles();
        }, gesture);
        item.ToggleType = MenuItemToggleType.CheckBox;
        item.Classes.Set("pressedcheck", Services.MenuIcons.PressedChecks && item.Icon is not null);
        _toggles.Add((item, isOn));
        return item;
    }

    private void RefreshToggles()
    {
        foreach (var (item, isOn) in _toggles)
        {
            item.IsChecked = isOn();
        }
        UpdateToolbar();
    }

    private Menu BuildMenu()
    {
        var file = new MenuItem { Header = "_Files" };
        file.Items.Add(Item("Save", () => _ = SaveAsync(), "Ctrl+S"));
        file.Items.Add(Item("Save as...", () => _ = SaveAsAsync(), "Ctrl+Shift+S"));
        file.Items.Add(Item("Reload from disk", () => _ = LoadAsync()));
        file.Items.Add(Item("Compare with saved", CompareWithSaved));
        file.Items.Add(new Separator());
        file.Items.Add(Toggle("Read only", () => Editor.IsReadOnly, ToggleReadOnly));
        file.Items.Add(new Separator());
        file.Items.Add(Item("Close", Close, "Escape"));

        var edit = new MenuItem { Header = "_Edit" };
        edit.Items.Add(Item("Undo", () => Editor.Undo(), "Ctrl+Z"));
        edit.Items.Add(Item("Redo", () => Editor.Redo(), "Ctrl+Y"));
        edit.Items.Add(new Separator());
        edit.Items.Add(Item("Cut", () => Editor.Cut(), "Ctrl+X"));
        edit.Items.Add(Item("Copy", () => Editor.Copy(), "Ctrl+C"));
        edit.Items.Add(Item("Paste", () => Editor.Paste(), "Ctrl+V"));
        edit.Items.Add(Item("Select all", () => Editor.SelectAll(), "Ctrl+A"));
        edit.Items.Add(new Separator());
        edit.Items.Add(Item("Find", () => _search.Open(), "Ctrl+F"));
        edit.Items.Add(Item("Replace", () =>
        {
            _search.IsReplaceMode = true;
            _search.Open();
        }, "Ctrl+H"));
        edit.Items.Add(Item("Find next", () => _search.FindNext(), "F3"));
        edit.Items.Add(Item("Find previous", () => _search.FindPrevious(), "Shift+F3"));
        edit.Items.Add(Item("Go to line...", () => _ = GoToLineAsync(), "Ctrl+G"));
        edit.Items.Add(new Separator());
        edit.Items.Add(Item("Duplicate line", DuplicateLines, "Ctrl+D"));
        edit.Items.Add(Item("Delete line", DeleteLines, "Ctrl+Shift+K"));
        edit.Items.Add(Item("Move line up", () => MoveLines(-1), "Alt+Up"));
        edit.Items.Add(Item("Move line down", () => MoveLines(1), "Alt+Down"));
        edit.Items.Add(Item("Toggle comment", ToggleComment, "Ctrl+Divide"));
        edit.Items.Add(Item("Indent", () => IndentLines(outdent: false), "Tab"));
        edit.Items.Add(Item("Outdent", () => IndentLines(outdent: true), "Shift+Tab"));
        edit.Items.Add(Item("Insert date and time", InsertDateTime, "F5"));
        edit.Items.Add(BuildTextMenu());

        var view = new MenuItem { Header = "_View" };
        view.Items.Add(Toggle("Word wrap", () => Editor.WordWrap, () => SetWordWrap(!Editor.WordWrap)));
        view.Items.Add(Toggle("Line numbers", () => Editor.ShowLineNumbers, () => SetLineNumbers(!Editor.ShowLineNumbers)));
        view.Items.Add(Toggle("Show spaces and line ends", () => _context.Settings.EditorShowWhitespace, () => SetShowWhitespace(!_context.Settings.EditorShowWhitespace)));
        view.Items.Add(Toggle("Folding", () => _context.Settings.EditorFolding, () => SetFolding(!_context.Settings.EditorFolding)));
        view.Items.Add(Toggle("Change markers", () => _context.Settings.EditorChangeMarkers, () => SetChangeMarkers(!_context.Settings.EditorChangeMarkers)));
        view.Items.Add(new Separator());
        view.Items.Add(Item("Language...", () => _ = ChooseLanguageAsync()));
        view.Items.Add(Item("Column ruler...", () => _ = ChooseRulerAsync()));
        view.Items.Add(new Separator());
        view.Items.Add(Item("Font...", () => _ = ChooseFontAsync()));
        view.Items.Add(Item("Increase font size", () => Zoom(1), "Ctrl+Add"));
        view.Items.Add(Item("Decrease font size", () => Zoom(-1), "Ctrl+Subtract"));

        var tools = new MenuItem { Header = "_Tools" };
        tools.Items.Add(Item("Format JSON", () => _ = TransformAsync(t => TextTransforms.FormatJson(t, _context.Settings.GetEditorTabSize()))));
        tools.Items.Add(Item("Compact JSON", () => _ = TransformAsync(TextTransforms.MinifyJson)));
        tools.Items.Add(Item("Format XML", () => _ = TransformAsync(t => TextTransforms.FormatXml(t, _context.Settings.GetEditorTabSize()))));
        tools.Items.Add(new Separator());
        tools.Items.Add(Item("Base64 encode", () => _ = TransformAsync(t => TextTransforms.Base64Encode(t, _encoding))));
        tools.Items.Add(Item("Base64 decode", () => _ = TransformAsync(t => TextTransforms.Base64Decode(t, _encoding))));
        tools.Items.Add(Item("URL encode", () => _ = TransformAsync(TextTransforms.UrlEncode)));
        tools.Items.Add(Item("URL decode", () => _ = TransformAsync(TextTransforms.UrlDecode)));
        tools.Items.Add(new Separator());
        tools.Items.Add(Item("Next change", () => GoToChange(next: true), "Alt+F5"));
        tools.Items.Add(Item("Previous change", () => GoToChange(next: false), "Shift+Alt+F5"));
        tools.Items.Add(new Separator());
        tools.Items.Add(Item("Statistics", () => _ = ShowStatisticsAsync()));

        var encoding = new MenuItem { Header = "_Encoding" };
        foreach (var choice in EncodingDetector.Choices)
        {
            encoding.Items.Add(Item(choice.Name, () => SetEncoding(choice.Encoding)));
        }
        encoding.Items.Add(new Separator());
        encoding.Items.Add(Item("Write BOM / no BOM", () => SetEncoding(_encoding, !_bom)));
        encoding.Items.Add(Item("Reload the file from disk with this encoding...", () => _ = ReinterpretAsync()));
        encoding.Items.Add(new Separator());
        foreach (var item in LineEndingItems())
        {
            encoding.Items.Add(item);
        }

        _aiMenu = new MenuItem { Header = "_AI", IsVisible = false };
        _aiMenu.Items.Add(Item("Explain (AI)", () => _ = ExplainAsync()));
        _aiMenu.Items.Add(Item("Rewrite with an instruction (AI)...", () => _ = EditWithAiAsync(Core.Ai.EditorAiAction.Rewrite, null)));
        _aiMenu.Items.Add(Item("Fix mistakes (AI)", () => _ = EditWithAiAsync(Core.Ai.EditorAiAction.Fix, null)));
        _aiMenu.Items.Add(Item("Translate (AI)", () => _ = EditWithAiAsync(Core.Ai.EditorAiAction.Translate, null)));

        var menu = new Menu();
        foreach (var top in new[] { file, edit, view, tools, encoding, _aiMenu })
        {
            top.SubmenuOpened += (_, _) => RefreshToggles();
            menu.Items.Add(top);
        }
        UpdateAiMenu();
        return menu;
    }

    private MenuItem BuildTextMenu()
    {
        var text = Item("Text", () => { });
        text.Items.Add(Item("UPPER CASE", () => ChangeCase(TextCase.Upper)));
        text.Items.Add(Item("lower case", () => ChangeCase(TextCase.Lower)));
        text.Items.Add(Item("Title Case", () => ChangeCase(TextCase.Title)));
        text.Items.Add(Item("iNVERT cASE", () => ChangeCase(TextCase.Invert)));
        text.Items.Add(new Separator());
        text.Items.Add(Item("Sort lines ascending", () => TransformLines(l => LineOperations.Sort(l))));
        text.Items.Add(Item("Sort lines descending", () => TransformLines(l => LineOperations.Sort(l, descending: true))));
        text.Items.Add(Item("Remove duplicate lines", () => TransformLines(l => LineOperations.Unique(l))));
        text.Items.Add(Item("Reverse lines", () => TransformLines(LineOperations.Reverse)));
        text.Items.Add(new Separator());
        text.Items.Add(Item("Trim trailing spaces", () => TransformLines(LineOperations.TrimTrailing)));
        text.Items.Add(Item("Join lines", () => TransformLines(l => [LineOperations.Join(l)])));
        text.Items.Add(Item("Tabs to spaces", () => TransformLines(l => [.. l.Select(x => LineOperations.TabsToSpaces(x, _context.Settings.GetEditorTabSize()))])));
        text.Items.Add(Item("Spaces to tabs", () => TransformLines(l => [.. l.Select(x => LineOperations.SpacesToTabs(x, _context.Settings.GetEditorTabSize()))])));
        return text;
    }

    /// <summary>The three line endings (the menu's and the status bar's): not checkable choices, so plain.</summary>
    private IEnumerable<MenuItem> LineEndingItems() =>
    [
        Item("Line ending: Windows (CRLF)", () => SetNewLine("\r\n")),
        Item("Line ending: Unix (LF)", () => SetNewLine("\n")),
        Item("Line ending: old Mac (CR)", () => SetNewLine("\r")),
    ];

    // ---------------------------------------------------------------- toolbar

    private readonly List<(ToggleButton Button, Func<bool> IsOn)> _toolbarToggles = [];

    private Border BuildToolbar()
    {
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(4, 2) };
        Button Tool(string key, string tip, Action action)
        {
            var button = new Button
            {
                Content = Services.MenuIcons.Create(key),
                Padding = new Thickness(5, 3),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Focusable = false,
            };
            ToolTip.SetTip(button, tip);
            button.Click += (_, _) =>
            {
                action();
                Editor.TextArea.Focus();
            };
            bar.Children.Add(button);
            return button;
        }
        void ToggleTool(string key, string tip, Func<bool> isOn, Action toggle)
        {
            var button = new ToggleButton
            {
                Content = Services.MenuIcons.Create(key),
                Padding = new Thickness(5, 3),
                BorderThickness = new Thickness(0),
                Focusable = false,
            };
            ToolTip.SetTip(button, tip);
            button.Click += (_, _) =>
            {
                toggle();
                RefreshToggles();
                Editor.TextArea.Focus();
            };
            _toolbarToggles.Add((button, isOn));
            bar.Children.Add(button);
        }
        void Gap() => bar.Children.Add(new Border { Width = 1, Margin = new Thickness(4, 3), Background = Brushes.Gray, Opacity = 0.4 });
        Tool("editor.save", "Save", () => _ = SaveAsync());
        Tool("editor.saveas", "Save as...", () => _ = SaveAsAsync());
        Gap();
        Tool("editor.undo", "Undo", () => Editor.Undo());
        Tool("editor.redo", "Redo", () => Editor.Redo());
        Gap();
        Tool("editor.find", "Find", () => _search.Open());
        Tool("editor.replace", "Replace", () =>
        {
            _search.IsReplaceMode = true;
            _search.Open();
        });
        Tool("editor.gotoline", "Go to line...", () => _ = GoToLineAsync());
        Gap();
        ToggleTool("editor.wordwrap", "Word wrap", () => Editor.WordWrap, () => SetWordWrap(!Editor.WordWrap));
        ToggleTool("editor.whitespace", "Show spaces and line ends", () => _context.Settings.EditorShowWhitespace, () => SetShowWhitespace(!_context.Settings.EditorShowWhitespace));
        ToggleTool("editor.readonly", "Read only", () => Editor.IsReadOnly, ToggleReadOnly);
        Gap();
        Tool("editor.comparesaved", "Compare with saved", CompareWithSaved);
        Tool("editor.previouschange", "Previous change", () => GoToChange(next: false));
        Tool("editor.nextchange", "Next change", () => GoToChange(next: true));
        UpdateToolbar();
        return new Border { Child = bar, BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = new SolidColorBrush(Colors.Gray, 0.25) };
    }

    private static readonly IBrush s_toggleOn = new SolidColorBrush(Color.FromArgb(0x40, 0x3B, 0x82, 0xF6));

    /// <summary>The toolbar's on / off buttons: a light accent fill while on, none while off (Fluent's own fill looks pressed either way).</summary>
    private void UpdateToolbar()
    {
        foreach (var (button, isOn) in _toolbarToggles)
        {
            var on = isOn();
            button.IsChecked = on;
            button.Background = on ? s_toggleOn : Brushes.Transparent;
        }
    }

    // ---------------------------------------------------------------- status bar

    private readonly Button _position = StatusSegment();
    private readonly TextBlock _selection = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) };
    private readonly Button _language = StatusSegment();
    private readonly Button _encodingSegment = StatusSegment(noloc: true);
    private readonly Button _lineEnding = StatusSegment(noloc: true);
    private readonly TextBlock _readOnlyMark = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0), FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _path = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0), TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } };

    private static Button StatusSegment(bool noloc = false)
    {
        var button = new Button
        {
            Padding = new Thickness(6, 1),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = 12,
            Focusable = false,
            Cursor = new Cursor(StandardCursorType.Hand),
        };
        if (noloc)
        {
            button.Classes.Add("noloc");
        }
        return button;
    }

    private Border BuildStatusBar()
    {
        _position.Click += (_, _) => _ = GoToLineAsync();
        ToolTip.SetTip(_position, "Go to line...");
        _language.Click += (_, _) => _ = ChooseLanguageAsync();
        ToolTip.SetTip(_language, "Language...");
        var encodings = new ContextMenu();
        foreach (var choice in EncodingDetector.Choices)
        {
            encodings.Items.Add(Item(choice.Name, () => SetEncoding(choice.Encoding)));
        }
        _encodingSegment.Click += (_, _) => encodings.Open(_encodingSegment);
        ToolTip.SetTip(_encodingSegment, "Encoding");
        var endings = new ContextMenu();
        foreach (var item in LineEndingItems())
        {
            endings.Items.Add(item);
        }
        _lineEnding.Click += (_, _) => endings.Open(_lineEnding);
        ToolTip.SetTip(_lineEnding, "Line ending");
        _selection.FontSize = _readOnlyMark.FontSize = _path.FontSize = 12;

        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(_position);
        left.Children.Add(_selection);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(_readOnlyMark);
        right.Children.Add(_language);
        right.Children.Add(_encodingSegment);
        right.Children.Add(_lineEnding);
        var row = new DockPanel { Margin = new Thickness(2, 1) };
        DockPanel.SetDock(left, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        row.Children.Add(left);
        row.Children.Add(right);
        row.Children.Add(_path);
        var bar = new Border { Child = row };
        bar[!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("FmStatusBrush");
        return bar;
    }

    /// <summary>The status segments: position, selection, read only, language, encoding, line ending, path.</summary>
    private void UpdateStatus()
    {
        var caret = Editor.TextArea.Caret;
        _position.Content = string.Format(CultureInfo.CurrentCulture, "Ln {0}, Col {1}", caret.Line, caret.Column);
        var selected = Editor.SelectionLength;
        if (selected > 0 && Editor.Document is { } doc)
        {
            var lines = doc.GetLineByOffset(Editor.SelectionStart + selected).LineNumber - doc.GetLineByOffset(Editor.SelectionStart).LineNumber + 1;
            _selection.Text = string.Format(CultureInfo.CurrentCulture, "{0} selected ({1} lines)", selected, lines);
        }
        else
        {
            _selection.Text = string.Empty;
        }
        _readOnlyMark.Text = Editor.IsReadOnly ? "Read only" : string.Empty;
        _language.Content = Editor.SyntaxHighlighting?.Name ?? "Plain text";
        _encodingSegment.Content = _encoding.WebName.ToUpperInvariant() + (_bom ? " BOM" : string.Empty);
        _lineEnding.Content = _newLine switch
        {
            "\r\n" => "CRLF",
            "\n" => "LF",
            _ => "CR",
        };
        _path.Text = _entry.Path.ToDisplayString() + (Editor.IsModified ? "  ●" : string.Empty);
    }
}
