using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Search;
using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Text;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Editor;

public enum SaveChoice
{
    Save,
    Discard,
    Cancel,
}

/// <summary>
/// Built-in F4 editor on top of AvaloniaEdit. Works on any provider (saves back through the VFS), keeps the encoding,
/// byte order mark and line endings of the file, and warns about unsaved changes and changes made by other programs.
/// Richer since 1 December 2026 (user's request): line and text commands (<c>.Text.cs</c>), the view's options, folding,
/// brackets, toolbar and status segments (<c>.View.cs</c>), save as / read-only / backups (<c>.Files.cs</c>), change
/// markers against the saved text (<c>.Changes.cs</c>), content tools (<c>.Tools.cs</c>) and the AI (<c>.Ai.cs</c>).
/// </summary>
public sealed partial class EditorWindow : Window
{
    /// <summary>
    /// The most the editor reads (also after "Open in the editor" for a large file): the read stops there, so a file of
    /// unknown size (0 inside an archive) cannot fill the memory.
    /// </summary>
    internal const long MaxBytes = 512L * 1024 * 1024;

    private readonly ToolContext _context;
    private readonly SearchPanel _search;
    private VfsEntry _entry;
    private Encoding _encoding = EncodingDetector.Utf8NoBom;
    private bool _bom;
    private string _newLine = Environment.NewLine;
    private bool _closingConfirmed;
    private bool _checkingExternal;

    public EditorWindow(VfsEntry entry, ToolContext context)
    {
        _entry = entry;
        _context = context;
        EncodingDetector.EnsureCodePages();
        Width = 1000;
        Height = 720;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var settings = context.Settings;
        Editor = new TextEditor
        {
            ShowLineNumbers = settings.EditorLineNumbers,
            WordWrap = settings.EditorWordWrap,
            FontFamily = new FontFamily(settings.GetEditorFont()),
            FontSize = settings.GetEditorFontSize(),
            Padding = new Thickness(4, 2),
        };
        Editor.Options.HighlightCurrentLine = true;
        Editor.TextChanged += (_, _) =>
        {
            UpdateTitleAndStatus();
            ScheduleRefresh();
        };
        Editor.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextEditor.IsModifiedProperty || e.Property == TextEditor.IsReadOnlyProperty)
            {
                UpdateTitleAndStatus();
            }
        };
        Editor.TextArea.Caret.PositionChanged += (_, _) => UpdateTitleAndStatus();
        Editor.TextArea.SelectionChanged += (_, _) => UpdateTitleAndStatus();
        _search = SearchPanel.Install(Editor);
        Lister.ThemeAwareColors.Attach(Editor);
        // the theme file's Lister colors are the editor's too (Configuration > Color: "Lister and the editor")
        Editor[!TextEditor.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("FmListerTextBrush");
        Editor[!TextEditor.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("FmListerBackgroundBrush");
        InstallView();
        InstallChangeMarkers();

        var root = new DockPanel();
        var menu = BuildMenu();
        var toolbar = BuildToolbar();
        var statusBar = BuildStatusBar();
        DockPanel.SetDock(menu, Dock.Top);
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        root.Children.Add(menu);
        root.Children.Add(toolbar);
        root.Children.Add(statusBar);
        root.Children.Add(Editor);
        Content = root;

        Opened += async (_, _) =>
        {
            await LoadAsync();
            Editor.TextArea.Focus();
        };
        Activated += async (_, _) =>
        {
            UpdateAiMenu();
            await CheckExternalChangeAsync();
        };
        // Esc closes the editor wherever the focus is (the text area would keep it otherwise); an open search panel first.
        // The editor's own shortcuts are taken here too, before the text area handles the keys.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
            {
                if (_search.IsOpened)
                {
                    _search.Close();
                }
                else
                {
                    Close(); // asks about unsaved changes
                }
                e.Handled = true;
                return;
            }
            e.Handled = HandleShortcut(e);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        AskSaveOnClose = async () =>
        {
            var dialog = new ChoiceDialog<SaveChoice>("Unsaved changes", $"{_entry.Name} has changed. Save it?",
                [("Save", SaveChoice.Save), ("Don't save", SaveChoice.Discard), ("Cancel", SaveChoice.Cancel)], cancelValue: SaveChoice.Cancel);
            await dialog.ShowDialog(this);
            return dialog.Result;
        };
        ShowMessage = async message =>
        {
            var dialog = new ChoiceDialog<bool>("Edit", message, [("OK", true)], cancelValue: false);
            await dialog.ShowDialog(this);
        };
        AskText = async (title, message, initial) =>
        {
            var dialog = new InputDialog(title, message, initial, false);
            await dialog.ShowDialog(this);
            return dialog.Result;
        };
        Confirm = async (title, message, yes, no) =>
        {
            var dialog = new ChoiceDialog<bool>(title, message, [(yes, true), (no, false)], cancelValue: false);
            await dialog.ShowDialog(this);
            return dialog.Result;
        };
        PreviewAiEdit = async (before, after, note) =>
        {
            var dialog = new AiEditPreviewDialog(before, after, note);
            await dialog.ShowDialog(this);
            return dialog.Replace;
        };
    }

    public TextEditor Editor { get; }

    public VfsEntry Entry => _entry;

    public Encoding SaveEncoding => _encoding;

    public bool WritesBom => _bom;

    public string NewLine => _newLine;

    public bool IsModified => Editor.IsModified;

    /// <summary>Asked when closing with unsaved changes (replaceable in tests).</summary>
    public Func<Task<SaveChoice>> AskSaveOnClose { get; set; }

    /// <summary>Message sink (replaceable in tests).</summary>
    public Func<string, Task> ShowMessage { get; set; }

    /// <summary>A line of text asked for (title, message, initial text) → the text or null (replaceable in tests).</summary>
    public Func<string, string, string, Task<string?>> AskText { get; set; }

    /// <summary>A yes / no question (title, message, yes text, no text) → yes (replaceable in tests).</summary>
    public Func<string, string, string, string, Task<bool>> Confirm { get; set; }

    /// <summary>The AI's proposal shown before it replaces the text (before, after, note) → replace (replaceable in tests).</summary>
    public Func<string, string, string, Task<bool>> PreviewAiEdit { get; set; }

    public Task? Loading { get; private set; }

    public Task LoadAsync()
    {
        Loading = LoadCoreAsync();
        return Loading;
    }

    private async Task LoadCoreAsync()
    {
        try
        {
            var provider = _context.Registry.Resolve(_entry.Path);
            if (!await ConfirmLargeFileAsync())
            {
                _closingConfirmed = true;
                Close();
                return;
            }
            byte[] data;
            await using (var stream = await provider.OpenReadAsync(_entry.Path, CancellationToken.None))
            {
                data = await LimitedRead.ReadAllAsync(stream, MaxBytes, _entry.Name);
            }
            _encoding = EncodingDetector.Detect(data, out var bomLength, complete: true);
            _bom = bomLength > 0;
            if (_encoding.CodePage == 65001)
            {
                _encoding = EncodingDetector.Utf8NoBom;
            }
            var text = _encoding.GetString(data, bomLength, data.Length - bomLength);
            _newLine = EncodingDetector.DetectNewLine(text);
            Editor.Document = new TextDocument(text);
            Editor.SyntaxHighlighting = HighlightingManager.Instance.GetDefinitionByExtension("." + _entry.Extension);
            Editor.IsModified = false;
            Editor.Document.UndoStack.ClearAll();
            if (await provider.GetEntryAsync(_entry.Path, CancellationToken.None) is { } fresh)
            {
                _entry = fresh;
            }
            UpdateReadOnly(provider);
            MarkSaved(text);
            RefreshFoldings();
            UpdateTitleAndStatus();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await ShowMessage("Could not read file:\n" + ex.Message);
            _closingConfirmed = true;
            Close();
        }
    }

    /// <summary>Writes the text back with the current encoding, BOM and line endings.</summary>
    public async Task<bool> SaveAsync()
    {
        if (_readOnlyFile)
        {
            return await Confirm("Read only", $"{_entry.Name} is read only. Save it under another name?", "Save as...", "Cancel")
                && await SaveAsAsync();
        }
        return await WriteToAsync(_entry.Path);
    }

    /// <summary>The text encoded as the file wants it; null (said) when a character does not fit the encoding.</summary>
    private async Task<byte[]?> EncodeAsync()
    {
        try
        {
            var strict = Encoding.GetEncoding(_encoding.CodePage, EncoderFallback.ExceptionFallback, DecoderFallback.ReplacementFallback);
            var body = strict.GetBytes(Editor.Text);
            var preamble = _bom ? Preamble(_encoding) : [];
            return [.. preamble, .. body];
        }
        catch (EncoderFallbackException ex)
        {
            await ShowMessage($"The text contains characters that cannot be represented in {_encoding.WebName} encoding (position {ex.Index}).\nSelect UTF-8 from the Encoding menu.");
            return null;
        }
    }

    /// <summary>Writes the text to <paramref name="target"/> (a backup of the old file first when asked) and edits that file from now on.</summary>
    private async Task<bool> WriteToAsync(VfsPath target)
    {
        if (await EncodeAsync() is not { } bytes)
        {
            return false;
        }
        try
        {
            var provider = _context.Registry.Resolve(target);
            if (_context.Settings.EditorBackupOnSave)
            {
                await BackupAsync(provider, target);
            }
            await using (var stream = await provider.OpenWriteAsync(target, overwrite: true, CancellationToken.None))
            {
                await stream.WriteAsync(bytes);
            }
            var renamed = target != _entry.Path;
            _entry = await provider.GetEntryAsync(target, CancellationToken.None) ?? _entry with { Path = target, Name = target.Name };
            if (renamed)
            {
                Editor.SyntaxHighlighting = HighlightingManager.Instance.GetDefinitionByExtension("." + _entry.Extension) ?? Editor.SyntaxHighlighting;
                UpdateReadOnly(provider);
            }
            Editor.IsModified = false;
            MarkSaved(Editor.Text);
            UpdateTitleAndStatus();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await ShowMessage("Could not save:\n" + ex.Message);
            return false;
        }
    }

    private static byte[] Preamble(Encoding encoding) => encoding.CodePage switch
    {
        65001 => [0xEF, 0xBB, 0xBF],
        1200 => [0xFF, 0xFE],
        1201 => [0xFE, 0xFF],
        _ => [],
    };

    public void SetEncoding(Encoding encoding, bool? bom = null)
    {
        _encoding = encoding;
        _bom = bom ?? (encoding.CodePage is 1200 or 1201 || (_bom && encoding.CodePage == 65001));
        Editor.IsModified = true;
        UpdateTitleAndStatus();
    }

    /// <summary>Converts all line endings of the document.</summary>
    public void SetNewLine(string newLine)
    {
        _newLine = newLine;
        var doc = Editor.Document;
        var converted = doc.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Replace("\n", newLine, StringComparison.Ordinal);
        if (converted != doc.Text)
        {
            doc.Text = converted;
        }
        Editor.IsModified = true;
        UpdateTitleAndStatus();
    }

    private async Task CheckExternalChangeAsync()
    {
        if (_checkingExternal || Loading is null || !Loading.IsCompleted)
        {
            return;
        }
        _checkingExternal = true;
        try
        {
            var fresh = await _context.Registry.Resolve(_entry.Path).GetEntryAsync(_entry.Path, CancellationToken.None);
            if (fresh is null || (fresh.LastWriteTime == _entry.LastWriteTime && fresh.Size == _entry.Size))
            {
                return;
            }
            _entry = fresh;
            if (!Editor.IsModified)
            {
                await LoadAsync();
                return;
            }
            var dialog = new ChoiceDialog<bool>("File changed", $"{_entry.Name} was changed by another program.\nLoad the version on disk? (Your changes will be lost)",
                [("Reload", true), ("Keep mine", false)], cancelValue: false, defaultIndex: 1);
            await dialog.ShowDialog(this);
            if (dialog.Result)
            {
                await LoadAsync();
            }
        }
        finally
        {
            _checkingExternal = false;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_closingConfirmed || !Editor.IsModified)
        {
            return;
        }
        e.Cancel = true;
        Dispatcher.UIThread.Post(async () =>
        {
            var choice = await AskSaveOnClose();
            if (choice == SaveChoice.Cancel || (choice == SaveChoice.Save && !await SaveAsync()))
            {
                return;
            }
            _closingConfirmed = true;
            Close();
        });
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
        {
            return;
        }
        var ctrl = e.KeyModifiers == KeyModifiers.Control;
        switch (e.Key)
        {
            case Key.S when ctrl:
            case Key.F2 when e.KeyModifiers == KeyModifiers.None:
                _ = SaveAsync();
                e.Handled = true;
                break;
            case Key.H when ctrl:
                _search.IsReplaceMode = true;
                _search.Open();
                e.Handled = true;
                break;
            case Key.G when ctrl:
                _ = GoToLineAsync();
                e.Handled = true;
                break;
            case Key.F3 when e.KeyModifiers == KeyModifiers.None:
                _search.FindNext();
                e.Handled = true;
                break;
            case Key.F3 when e.KeyModifiers == KeyModifiers.Shift:
                _search.FindPrevious();
                e.Handled = true;
                break;
        }
    }

    /// <summary>The editor's own keys that the text area would otherwise take or ignore; true when one ran.</summary>
    private bool HandleShortcut(KeyEventArgs e)
    {
        var mods = e.KeyModifiers;
        var ctrl = mods == KeyModifiers.Control;
        var alt = mods == KeyModifiers.Alt;
        switch (e.Key)
        {
            case Key.S when mods == (KeyModifiers.Control | KeyModifiers.Shift):
                _ = SaveAsAsync();
                return true;
            case Key.D when ctrl:
                DuplicateLines();
                return true;
            case Key.K when mods == (KeyModifiers.Control | KeyModifiers.Shift):
                DeleteLines();
                return true;
            case Key.Up when alt:
                MoveLines(-1);
                return true;
            case Key.Down when alt:
                MoveLines(1);
                return true;
            case Key.Divide when ctrl:
            case Key.Oem2 when ctrl:
                ToggleComment();
                return true;
            case Key.F5 when mods == KeyModifiers.None:
                InsertDateTime();
                return true;
            case Key.F5 when alt:
                GoToChange(next: true);
                return true;
            case Key.F5 when mods == (KeyModifiers.Alt | KeyModifiers.Shift):
                GoToChange(next: false);
                return true;
            default:
                if (ctrl && e.KeySymbol == "/")
                {
                    ToggleComment(); // "/" on a keyboard where it is not the Oem2 key
                    return true;
                }
                return false;
        }
    }

    private async Task GoToLineAsync()
    {
        var answer = await AskText("Go to line", $"Line (1-{Editor.Document.LineCount}):", Editor.TextArea.Caret.Line.ToString(CultureInfo.CurrentCulture));
        if (int.TryParse(answer, NumberStyles.Integer, CultureInfo.CurrentCulture, out var line))
        {
            GoToLine(line);
        }
        Editor.TextArea.Focus();
    }

    /// <summary>The caret to the start of a line (clamped), scrolled into view.</summary>
    public void GoToLine(int line)
    {
        line = Math.Clamp(line, 1, Editor.Document.LineCount);
        Editor.TextArea.ClearSelection();
        Editor.TextArea.Caret.Line = line;
        Editor.TextArea.Caret.Column = 1;
        Editor.ScrollToLine(line);
    }

    /// <summary>Uses a font in the editor and keeps it in the settings.</summary>
    public void ApplyFont(string family, double size)
    {
        Editor.FontFamily = new FontFamily(family);
        Editor.FontSize = size;
        _context.Settings.EditorFont = family;
        _context.Settings.EditorFontSize = size;
    }

    /// <summary>View > Font...: the editor's font and size, kept for the next files (Configuration > Font > Editor font).</summary>
    private async Task ChooseFontAsync()
    {
        var dialog = new FontDialog(_context.Settings.GetEditorFont(), Editor.FontSize);
        await dialog.ShowDialog(this);
        if (dialog.Result is { } chosen)
        {
            ApplyFont(chosen.Family, chosen.Size);
        }
    }

    /// <summary>Re-decodes the file with a chosen encoding (wrongly detected legacy text).</summary>
    private async Task ReinterpretAsync()
    {
        var items = EncodingDetector.Choices.Select(c => new QuickListItem(c.Name, null, c)).ToList();
        var dialog = new QuickListDialog("Encoding", items, null);
        await dialog.ShowDialog(this);
        if (dialog.Result?.Item.Value is not EncodingChoice choice)
        {
            return;
        }
        await using var stream = await _context.Registry.Resolve(_entry.Path).OpenReadAsync(_entry.Path, CancellationToken.None);
        var data = await LimitedRead.ReadAllAsync(stream, MaxBytes, _entry.Name);
        var bom = EncodingDetector.BomLength(data, choice.Encoding);
        Editor.Document.Text = choice.Encoding.GetString(data, bom, data.Length - bom);
        _encoding = choice.Encoding;
        _bom = bom > 0;
        Editor.IsModified = false;
        MarkSaved(Editor.Text);
        UpdateTitleAndStatus();
    }

    private void UpdateTitleAndStatus()
    {
        Title = (Editor.IsModified ? "● " : string.Empty) + _entry.Name + " — Edit";
        UpdateStatus();
    }
}
