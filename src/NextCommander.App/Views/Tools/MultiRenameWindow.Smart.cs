using System.Collections.Concurrent;
using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using NextCommander.App.Services;
using NextCommander.App.Services.Design;
using NextCommander.Columns;
using NextCommander.Core.Documents;
using NextCommander.Core.Rename;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Tools;

/// <summary>
/// The smart presets of the multi-rename tool (user's request, 20 December 2026): a drop-down beside the name mask that
/// fills every option at once (photos by the date taken, music from its tags, documents by their title, names cleaned
/// up), the field placeholders' values ([Artist], [Title], [Album], [Track], [DocTitle]) read in the background four
/// files at a time and kept per file, the numbering of same names and the tidying of spaces.
/// </summary>
public sealed partial class MultiRenameWindow
{
    /// <summary>The choices of "Same names", in <see cref="RenameDuplicates"/>' order.</summary>
    private static readonly string[] s_duplicateChoices = ["Mark them", "Add (2), (3) …", "Number each name _001"];

    private readonly ToggleButton _tidy = Nc.Chip("Tidy spaces");
    private readonly ComboBox _duplicates = new() { ItemsSource = s_duplicateChoices, SelectedIndex = 0, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, Classes = { "nc-select", "sm" } };
    private readonly TextBlock _fieldNote = new() { Classes = { "nc-hint" }, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly ConcurrentDictionary<(VfsPath Path, RenameField Field), string?> _fieldValues = new();
    private readonly Dictionary<MenuItem, string> _smartIcons = [];
    private Task? _readingTags;
    private Task? _readingTitles;
    private int _reading;

    /// <summary>The Smart presets menu (tests).</summary>
    public MenuFlyout? SmartPresetsMenu { get; private set; }

    /// <summary>Whether values of the files are still being read.</summary>
    public bool ReadingValues => Volatile.Read(ref _reading) > 0;

    /// <summary>Waits for every value the masks asked for (tests).</summary>
    internal Task ValuesRead => Task.WhenAll(_readingTags ?? Task.CompletedTask, _readingTitles ?? Task.CompletedTask, _readingDates ?? Task.CompletedTask);

    /// <summary>The note under the masks: values being read, or how many files have none (tests).</summary>
    public string? FieldNote => _fieldNote.IsVisible ? _fieldNote.Text : null;

    /// <summary>Wires the window's own controls of this part (from the constructor).</summary>
    private void InitSmart()
    {
        _tidy.IsCheckedChanged += (_, _) => Recompute();
        _duplicates.SelectionChanged += (_, _) => Recompute();
        AutomationProperties.SetName(_duplicates, "Same names");
    }

    /// <summary>The Smart presets drop-down of the name mask.</summary>
    private Button SmartPresetsButton()
    {
        var button = new Button { Content = new TextBlock { Text = "Smart presets ▾" }, Classes = { "nc-tail" } };
        AutomationProperties.SetName(button, "Smart presets");
        ToolTip.SetTip(button, "Fill every option for a common task");
        var flyout = new MenuFlyout();
        foreach (var preset in SmartRenamePresets.All)
        {
            var item = new MenuItem { Header = preset.Title };
            var options = preset.Create();
            ToolTip.SetTip(item, new TextBlock { Text = options.NameMask + "." + options.ExtensionMask, Classes = { "nc-mono", "noloc" } });
            item.Click += (_, _) => ApplySmartPreset(preset);
            _smartIcons[item] = preset.IconKey;
            flyout.Items.Add(item);
        }
        flyout.Opening += (_, _) => SetSmartIcons();
        flyout.Opened += (_, _) => SetSmartIcons();
        button.Flyout = flyout;
        SmartPresetsMenu = flyout;
        return button;
    }

    private void SetSmartIcons()
    {
        var show = _context.Settings.ShowMenuIcons;
        foreach (var (item, key) in _smartIcons)
        {
            item.Icon = show ? MenuIcons.Create(key) : null;
        }
    }

    /// <summary>Puts a smart preset into the window: every option from the preset, the values it needs read in the background.</summary>
    public void ApplySmartPreset(SmartRenamePreset preset)
    {
        Apply(preset.Create());
        _presets.SelectedItem = null;
    }

    /// <summary>The value of a field placeholder for an entry (null: none, or not read yet).</summary>
    private string? FieldValueOf(VfsEntry entry, RenameField field) =>
        _fieldValues.TryGetValue((entry.Path, field), out var value) ? value : null;

    /// <summary>Starts reading what the masks need and is not read yet (on every change of the options).</summary>
    private void ReadValuesFor(MultiRenameOptions options)
    {
        if (MultiRename.UsesExifDate(options.NameMask) || MultiRename.UsesExifDate(options.ExtensionMask))
        {
            _readingDates ??= ReadTakenDatesAsync();
        }
        var fields = MultiRename.FieldsUsed(options);
        if (_readingTags is null && fields.Any(f => f != RenameField.DocTitle))
        {
            _readingTags = ReadValuesAsync(async entry =>
            {
                var tags = await MediaTags.ReadAsync(entry, _context.Registry, CancellationToken.None);
                return
                [
                    (RenameField.Artist, tags?.Artist),
                    (RenameField.Title, tags?.Title),
                    (RenameField.Album, tags?.Album),
                    (RenameField.Track, tags is { Track: > 0 } t ? t.Track.ToString(CultureInfo.InvariantCulture) : null),
                ];
            });
        }
        if (_readingTitles is null && fields.Contains(RenameField.DocTitle))
        {
            _readingTitles = ReadValuesAsync(async entry =>
                [(RenameField.DocTitle, await DocumentTitle.ReadAsync(entry, _context.Registry, CancellationToken.None))]);
        }
    }

    /// <summary>Reads values of every file, four at a time off the UI thread; the preview is made again when all are read.</summary>
    private async Task ReadValuesAsync(Func<VfsEntry, Task<(RenameField Field, string? Value)[]>> read)
    {
        Interlocked.Increment(ref _reading);
        try
        {
            using var gate = new SemaphoreSlim(4);
            var reads = _entries.Select(async entry =>
            {
                await gate.WaitAsync();
                try
                {
                    foreach (var (field, value) in await Task.Run(() => read(entry)))
                    {
                        _fieldValues[(entry.Path, field)] = value;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
                {
                    // no values: the row says so
                }
                finally
                {
                    gate.Release();
                }
            });
            await Task.WhenAll(reads);
        }
        finally
        {
            Interlocked.Decrement(ref _reading);
        }
        Recompute();
    }

    /// <summary>The note under the masks and Rename held while values are read (from <see cref="Recompute"/>).</summary>
    private void ShowFieldState(MultiRenameOptions options)
    {
        var fields = MultiRename.FieldsUsed(options);
        if (fields.Count == 0)
        {
            _fieldNote.IsVisible = false;
            return;
        }
        if (ReadingValues)
        {
            _fieldNote.Text = "Reading the tags and titles of the files...";
            _run.IsEnabled = false;
        }
        else
        {
            var missing = Plan.Count(p => p.Issue == RenameIssue.NoValue);
            _fieldNote.Text = missing == 0 ? "Every file has the values of the placeholders."
                : $"{missing} files have no value for a placeholder: they are not renamed."; // translated by its {0} pattern
        }
        _fieldNote.IsVisible = true;
    }

    /// <summary>The values read follow the files the tool renamed.</summary>
    private void CarryValues(IReadOnlyDictionary<VfsPath, VfsPath> moved)
    {
        foreach (var ((path, field), value) in _fieldValues.ToList())
        {
            if (moved.TryGetValue(path, out var to))
            {
                _fieldValues.TryRemove((path, field), out _);
                _fieldValues[(to, field)] = value;
            }
        }
        if (_taken is { } taken)
        {
            foreach (var (from, to) in moved)
            {
                if (taken.Remove(from, out var time))
                {
                    taken[to] = time;
                }
            }
        }
    }
}
