using Avalonia.Threading;
using AvaloniaEdit.Editing;
using NextCommander.Core.Compare;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Editor;

/// <summary>
/// What changed since the last save: marks in the margin (<see cref="ChangeMargin"/>), next / previous change, and the
/// whole text against the saved file in the compare window.
/// </summary>
public sealed partial class EditorWindow
{
    /// <summary>Texts longer than this many lines get no change marks (the diff would slow typing down).</summary>
    private const int MaxMarkedLines = 200_000;

    private readonly ChangeMargin _changeMargin = new();
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private string[] _savedLines = [];

    private void InstallChangeMarkers()
    {
        // right of the line numbers, left of the folds
        var margins = Editor.TextArea.LeftMargins;
        var numbers = margins.OfType<LineNumberMargin>().FirstOrDefault();
        margins.Insert(numbers is null ? 0 : margins.IndexOf(numbers) + 1, _changeMargin);
        _changeMargin.IsVisible = _context.Settings.EditorChangeMarkers;
        _refresh.Tick += (_, _) =>
        {
            _refresh.Stop();
            _ = RefreshInBackgroundAsync();
        };
    }

    /// <summary>The text as saved (loaded or just written): the changes count from here.</summary>
    private void MarkSaved(string text)
    {
        _savedLines = SplitLines(text);
        RefreshChanges();
    }

    private void ScheduleRefresh()
    {
        _textGeneration++;
        _refresh.Stop();
        _refresh.Start();
    }

    /// <summary>Counts the text's changes: a result computed for an older text is not shown (another one comes).</summary>
    private int _textGeneration;

    private bool _refreshing;

    /// <summary>
    /// The change marks and the folds after a pause in typing, computed on a worker from a copy of the text (the
    /// whole text diffed and scanned on the UI thread after every pause; memory audit, 4 December 2026).
    /// </summary>
    private async Task RefreshInBackgroundAsync()
    {
        if (_refreshing || Editor.Document is not { } document)
        {
            ScheduleAgainIfBusy();
            return;
        }
        _refreshing = true;
        try
        {
            var generation = _textGeneration;
            var text = document.CreateSnapshot().Text;
            var saved = _savedLines;
            var marks = _context.Settings.EditorChangeMarkers && document.LineCount <= MaxMarkedLines;
            var foldKind = FoldingKind();
            var (changes, folds) = await Task.Run(() =>
            {
                var lines = marks ? LineChanges.Of(saved, SplitLines(text)) : LineChanges.None;
                List<AvaloniaEdit.Folding.NewFolding>? found = null;
                if (foldKind is not null)
                {
                    var copy = new AvaloniaEdit.Document.TextDocument(text); // its own, on this thread
                    found = foldKind == "xml" ? [.. new AvaloniaEdit.Folding.XmlFoldingStrategy().CreateNewFoldings(copy, out _)] : [.. BraceFolding.Find(copy)];
                }
                return (lines, found);
            });
            if (generation != _textGeneration || !ReferenceEquals(Editor.Document, document))
            {
                return; // typed meanwhile: the next pause computes it
            }
            _changeMargin.Changes = changes;
            ApplyFoldings(foldKind, folds);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void ScheduleAgainIfBusy()
    {
        if (_refreshing)
        {
            _refresh.Start();
        }
    }

    private static string[] SplitLines(string text) => text.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);

    /// <summary>The marks computed again now (also from tests, without waiting for the pause after typing).</summary>
    public void RefreshChanges()
    {
        if (!_context.Settings.EditorChangeMarkers || Editor.Document is null || Editor.Document.LineCount > MaxMarkedLines)
        {
            _changeMargin.Changes = LineChanges.None;
            return;
        }
        _changeMargin.Changes = LineChanges.Of(_savedLines, SplitLines(Editor.Text));
    }

    /// <summary>The changes against the saved text as marked now.</summary>
    public LineChanges Changes => _changeMargin.Changes;

    public void SetChangeMarkers(bool on)
    {
        _context.Settings.EditorChangeMarkers = on;
        _changeMargin.IsVisible = on;
        RefreshChanges();
    }

    /// <summary>The caret to the next (or previous) change, round at the ends.</summary>
    public void GoToChange(bool next)
    {
        RefreshChanges();
        var line = Editor.TextArea.Caret.Line;
        if ((next ? Changes.Next(line) : Changes.Previous(line)) is { } target)
        {
            GoToLine(target);
        }
    }

    /// <summary>The saved file (left) against the text being edited (right, a temporary copy) in the compare window.</summary>
    public void CompareWithSaved() => _ = CompareWithSavedAsync();

    private async Task CompareWithSavedAsync()
    {
        if (await EncodeAsync() is not { } bytes)
        {
            return;
        }
        var folder = Path.Combine(NextCommander.Core.Config.PrivateTemp.Root, "NextCommander-edit-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, NextCommander.Core.Vfs.EntryNames.Leaf(_entry.Name));
        await File.WriteAllBytesAsync(file, bytes);
        var info = new FileInfo(file);
        var edited = new VfsEntry { Name = _entry.Name, Path = VfsPath.Local(file), Size = info.Length, LastWriteTime = info.LastWriteTime };
        _context.Dialogs.ShowCompare(_entry, edited, _context);
    }
}
