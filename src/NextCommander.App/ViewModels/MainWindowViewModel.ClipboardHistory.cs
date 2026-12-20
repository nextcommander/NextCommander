using System.Globalization;
using Avalonia.Input.Platform;
using NextCommander.App.Services;
using NextCommander.Core.Commands;
using NextCommander.Core.Config;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Edit > Clipboard history (Ctrl+Shift+V; user's request, 19 December 2026): the file lists copied or cut and the
/// names / paths the program put on the clipboard, the latest first, <see cref="AppSettings.ClipboardHistoryLength"/>
/// of them. Choosing files pastes them into the active panel (cut ones are moved); choosing a text puts it on the
/// clipboard again.
/// </summary>
public partial class MainWindowViewModel
{
    private void RegisterClipboardHistoryCommands(CommandRegistry c)
    {
        c.Register("nc_ClipboardHistory", "Show the clipboard history: paste files copied earlier or copy a text again", _ => ShowClipboardHistoryAsync());
        c.Register("nc_ClearClipboardHistory", "Clear the clipboard history", _ =>
        {
            _settings.ClipboardHistory.Clear();
            return Task.CompletedTask;
        });
    }

    /// <summary>The clipboard history, the latest first.</summary>
    public IReadOnlyList<ClipboardHistoryEntry> ClipboardHistoryEntries =>
        [.. _settings.ClipboardHistory.Take(Math.Max(0, _settings.ClipboardHistoryLength))];

    private void RecordClipboardFiles(IEnumerable<string> paths, bool cut)
    {
        ClipboardHistory.Add(_settings.ClipboardHistory, ClipboardHistoryEntry.ForFiles(paths, cut, DateTime.UtcNow), _settings.ClipboardHistoryLength);
        _clipboardWatcher?.OwnChange();
    }

    private void RecordClipboardText(string text)
    {
        ClipboardHistory.Add(_settings.ClipboardHistory, ClipboardHistoryEntry.ForText(text, DateTime.UtcNow), _settings.ClipboardHistoryLength);
        _clipboardWatcher?.OwnChange();
    }

    private ClipboardWatcher? _clipboardWatcher;

    /// <summary>The clipboard watcher while it runs (tests look once with <see cref="ClipboardWatcher.CheckAsync"/>).</summary>
    internal ClipboardWatcher? ClipboardWatcher => _clipboardWatcher;

    /// <summary>
    /// Starts watching what other programs copy (user's request, 20 December 2026; the window calls it once the
    /// clipboard is set). <paramref name="counter"/>: the change number (tests); the timer runs only in the real program.
    /// </summary>
    public void StartClipboardWatch(Func<long?>? counter = null, bool timer = true)
    {
        _clipboardWatcher?.Dispose();
        _clipboardWatcher = new ClipboardWatcher(() => Clipboard, () => _settings.ClipboardWatchOthers && _settings.ClipboardHistoryLength > 0,
            entry => ClipboardHistory.Add(_settings.ClipboardHistory, entry, _settings.ClipboardHistoryLength), counter);
        if (timer)
        {
            _clipboardWatcher.Start();
        }
    }

    /// <summary>nc_ClipboardHistory: the list; Enter pastes files / copies a text, the actions copy without pasting or clear the list.</summary>
    public async Task ShowClipboardHistoryAsync()
    {
        var entries = ClipboardHistoryEntries;
        if (entries.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Clipboard history", "Nothing was copied yet. Files copied or cut (Ctrl+C / Ctrl+X) and names or paths copied to the clipboard are listed here.");
            return;
        }
        var items = entries.Select(e => new QuickListItem(TitleOf(e), DetailOf(e), e)).ToList();
        var choice = await _dialogs.ShowQuickListAsync("Clipboard history", items, ["Copy to the clipboard", "Clear history"]);
        if (choice is null)
        {
            return;
        }
        if (choice.Action == 1)
        {
            if (await _dialogs.ConfirmAsync("Clipboard history", "Clear the clipboard history?", "Clear"))
            {
                _settings.ClipboardHistory.Clear();
            }
            return;
        }
        if (choice.Item.Value is not ClipboardHistoryEntry entry)
        {
            return;
        }
        if (entry.Kind == ClipboardEntryKind.Text)
        {
            if (Clipboard is not null)
            {
                await Clipboard.SetTextAsync(entry.Text);
            }
            RecordClipboardText(entry.Text);
            return;
        }
        var existing = entry.Items.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (existing.Count == 0)
        {
            await _dialogs.ShowMessageAsync("Clipboard history", "These files are no longer there.");
            return;
        }
        if (choice.Action == 0)
        {
            var found = new List<Core.Vfs.VfsEntry>();
            foreach (var path in existing)
            {
                if (await ActivePanel.GetEntryAsync(Core.Vfs.VfsPath.Local(path)) is { } item)
                {
                    found.Add(item);
                }
            }
            await FileClipboard.SetAsync(found, entry.Cut);
            RecordClipboardFiles(existing, entry.Cut);
            return;
        }
        await PastePathsAsync(existing, entry.Cut);
    }

    /// <summary>The row of an entry: a text's first line, or the files' count and first names.</summary>
    internal static string TitleOf(ClipboardHistoryEntry entry)
    {
        if (entry.Kind == ClipboardEntryKind.Text)
        {
            var line = entry.Text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? string.Empty;
            return line.Length > 120 ? line[..120] + "…" : line;
        }
        var names = string.Join(", ", entry.Items.Take(3).Select(p => Path.GetFileName(p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))));
        var more = entry.Items.Count > 3 ? ", …" : string.Empty;
        return entry.Items.Count == 1 ? names : $"{entry.Items.Count} items: {names}{more}";
    }

    /// <summary>The detail of an entry: copied or cut, the folder, the time.</summary>
    internal static string DetailOf(ClipboardHistoryEntry entry)
    {
        var time = entry.Time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        if (entry.Kind == ClipboardEntryKind.Text)
        {
            var lines = entry.Text.Split('\n').Length;
            return lines > 1 ? $"Text, {lines} lines · {time}" : $"Text · {time}";
        }
        var folder = Path.GetDirectoryName(entry.Items[0].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) ?? string.Empty;
        return entry.Cut ? $"Cut from {folder} · {time}" : $"Copied from {folder} · {time}";
    }
}
