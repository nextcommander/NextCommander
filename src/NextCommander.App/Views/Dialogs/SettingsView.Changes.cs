using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NextCommander.Core.Config;

namespace NextCommander.App.Views.Dialogs;

/// <summary>
/// Resetting and reviewing changes (user's request, 20 December 2026): a reset button on every row that differs from
/// the default, Reset page asked inline first, and the Changed settings view (a row above the pages): every setting
/// that differs from the default with its value and default, and the changes applied lately
/// (<see cref="AppSettings.RecentSettingChanges"/>) with Undo this change. Everything goes into the working copy:
/// Apply / OK / Cancel stay as they are.
/// </summary>
public sealed partial class SettingsView
{
    /// <summary>The class of a row's reset button.</summary>
    public const string ResetButtonClass = "settingreset";

    /// <summary>Whether the Changed settings view is shown (instead of a page).</summary>
    private bool _showChanges;

    /// <summary>The navigation row of the Changed settings view.</summary>
    private Border? _changesNav;

    /// <summary>The settings that differ from the default (found page by page at the start, then kept as they change).</summary>
    private readonly HashSet<SettingItem> _changedItems = [];

    private TextBlock? _changesCount;

    /// <summary>Whether the Changed settings view is shown (tests).</summary>
    public bool IsShowingChanges => _showChanges && string.IsNullOrEmpty(_search.Text);

    /// <summary>Every setting that differs from the default: its page, name, value now and default (tests).</summary>
    public IReadOnlyList<(string Page, string Label, string Current, string Default)> ChangedSettings =>
        [.. _items.Where(IsChanged).Select(i =>
        {
            var (now, by) = ValuesOf(i);
            return (i.Page, i.Label, now, by);
        })];

    /// <summary>The changes applied lately, the latest first.</summary>
    public IReadOnlyList<SettingChangeRecord> RecentChanges => _settings.RecentSettingChanges;

    /// <summary>Shows the Changed settings view.</summary>
    public void ShowChanges()
    {
        _showChanges = true;
        if (!string.IsNullOrEmpty(_search.Text))
        {
            _search.Text = string.Empty; // shows the view
            return;
        }
        ShowItems();
    }

    /// <summary>The setting named <paramref name="label"/> back to its default (in the working copy).</summary>
    public void ResetSetting(string label)
    {
        if (_items.FirstOrDefault(i => i.Label == label) is { } item)
        {
            ResetItem(item);
        }
    }

    /// <summary>Puts the value a recent change replaced back into the working copy.</summary>
    public void UndoRecentChange(SettingChangeRecord record)
    {
        if (ItemOf(record) is not { } item)
        {
            return;
        }
        item.Copy(SettingValues.Restore(record.OldJson), _work);
        Touched(item);
    }

    private SettingItem? ItemOf(SettingChangeRecord record) =>
        _items.FirstOrDefault(i => i.Page == record.Page && i.Label == record.Label);

    private void ResetItem(SettingItem item)
    {
        item.Copy(new AppSettings(), _work);
        Touched(item);
    }

    /// <summary>After a reset or an undo: counted as a change, the page's dot, the view made again where it was scrolled to.</summary>
    private void Touched(SettingItem item)
    {
        _unapplied.Add(item);
        MarkDirty();
        NoteChanged(item);
        if (_items.Any(i => i.Page == item.Page && IsChanged(i)))
        {
            _changedPages.Add(item.Page);
        }
        else
        {
            _changedPages.Remove(item.Page);
        }
        var offset = _scroll.Offset;
        ShowItems();
        Dispatcher.UIThread.Post(() => _scroll.Offset = offset, DispatcherPriority.Background);
    }

    /// <summary>The value texts of a setting: now (in the working copy) and by default.</summary>
    private (string Now, string Default) ValuesOf(SettingItem item)
    {
        var probe = new AppSettings();
        item.Copy(_work, probe);
        var (byDefault, now) = SettingValues.DescribeChange(SettingValues.Differences(SettingValues.Defaults(), SettingValues.ToJson(probe)));
        return (now, byDefault);
    }

    /// <summary>Apply / OK: what each setting held before and holds now, first in <see cref="AppSettings.RecentSettingChanges"/>.</summary>
    private void RecordChanges()
    {
        var now = DateTimeOffset.Now;
        foreach (var item in _items.Where(_unapplied.Contains))
        {
            var before = new AppSettings();
            var after = new AppSettings();
            item.Copy(_settings, before);
            item.Copy(_work, after);
            var beforeJson = SettingValues.ToJson(before);
            var differences = SettingValues.Differences(beforeJson, SettingValues.ToJson(after));
            if (differences.Count == 0)
            {
                continue;
            }
            var (oldText, newText) = SettingValues.DescribeChange(differences);
            SettingValues.AddRecent(_settings.RecentSettingChanges, new SettingChangeRecord
            {
                Page = item.Page,
                Label = item.Label,
                OldText = oldText,
                NewText = newText,
                OldJson = SettingValues.ChangedFromDefault(beforeJson),
                Time = now,
            });
        }
    }

    /// <summary>The small button after a setting's name that sets it back to the default; shown while its dot is.</summary>
    private Button ResetButton(SettingItem item, Control mark)
    {
        var button = SmallButton("MiRefresh", "Reset to default");
        button.Classes.Add(ResetButtonClass);
        button.Bind(IsVisibleProperty, mark.GetObservable(IsVisibleProperty));
        button.Click += (_, e) =>
        {
            ResetItem(item);
            e.Handled = true;
        };
        return button;
    }

    private static Button SmallButton(string glyph, string tip)
    {
        var button = new Button
        {
            Content = DialogLook.Glyph(glyph, 12),
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Cursor = new Cursor(StandardCursorType.Hand),
            Opacity = 0.75,
        };
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, tip);
        return button;
    }

    /// <summary>Reset page: asked in the line under the title first.</summary>
    private void AskResetPage()
    {
        _meta.Children.Clear();
        var question = new TextBlock { Text = "Set every setting of this page back to its default?", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        var yes = new Button { Content = "Reset page", Classes = { "danger" }, Padding = new Thickness(10, 2), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        var no = new Button { Content = "Cancel", Padding = new Thickness(10, 2), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        yes.Click += (_, _) => ResetPage();
        no.Click += (_, _) => UpdateMeta(false, VisibleLabels.Count);
        _meta.Children.AddRange([question, yes, no]);
        no.Focus();
    }

    // ---------------------------------------------------------------- the view

    /// <summary>The row above the pages that opens the Changed settings view.</summary>
    private Border ChangesNavRow()
    {
        var text = new TextBlock { Text = "Changed settings", FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(12, 0, 8, 0) };
        _changesCount = new TextBlock { FontSize = 12, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) };
        _changesCount.Classes.Add("noloc"); // a number
        Grid.SetColumn(_changesCount, 2);
        grid.Children.Add(_changesCount);
        UpdateChangesCount();
        var icon = DialogLook.Glyph("MiHistory", 16);
        icon.Margin = new Thickness(0, 0, 12, 0);
        grid.Children.Add(icon);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        var row = new Border { Child = grid, Height = 36, CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 10, 0, 0), Cursor = new Cursor(StandardCursorType.Hand) };
        ToolTip.SetTip(row, "The settings that differ from the default and the ones changed lately");
        row.PointerEntered += (_, _) =>
        {
            if (!IsShowingChanges)
            {
                row.Background = HoverBrush;
            }
        };
        row.PointerExited += (_, _) => UpdateChangesNav();
        row.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(row).Properties.IsLeftButtonPressed)
            {
                ShowChanges();
                e.Handled = true;
            }
        };
        _changesNav = row;
        return row;
    }

    /// <summary>Whether <paramref name="item"/> differs from the default now (one item measured: the count stays right as it is edited).</summary>
    private void NoteChanged(SettingItem item)
    {
        if (IsChanged(item))
        {
            _changedItems.Add(item);
        }
        else
        {
            _changedItems.Remove(item);
        }
        UpdateChangesCount();
    }

    /// <summary>The count beside Changed settings (tests read it).</summary>
    internal int ChangedCount => _changedItems.Count;

    private void UpdateChangesCount()
    {
        if (_changesCount is { } count)
        {
            count.Text = _changedItems.Count == 0 ? string.Empty : _changedItems.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
        }
    }

    private void UpdateChangesNav()
    {
        if (_changesNav is { } row)
        {
            row.Background = IsShowingChanges ? SelectedBrush : Brushes.Transparent;
        }
    }

    /// <summary>The Changed settings view: the settings that differ from the default, then the changes applied lately.</summary>
    private void ShowChangesView()
    {
        _title.Text = "Changed settings";
        _breadcrumb.Text = "Configuration";
        _rows.Children.Clear();
        _changedMarks.Clear();
        var changed = _items.Where(IsChanged).ToList();

        Control changedCard;
        if (changed.Count == 0)
        {
            changedCard = CardBorder(new TextBlock { Text = "Every setting is at its default.", Opacity = 0.7, Margin = new Thickness(16, 14) });
        }
        else
        {
            var stack = new StackPanel();
            foreach (var item in changed)
            {
                stack.Children.Add(ChangedRow(item, stack.Children.Count == 0));
            }
            changedCard = CardBorder(stack);
        }
        _rows.Children.Add(Section("Changed from the default", changedCard));

        var recent = _settings.RecentSettingChanges;
        Control recentCard;
        if (recent.Count == 0)
        {
            recentCard = CardBorder(new TextBlock { Text = "Nothing was changed with Apply or OK yet.", Opacity = 0.7, Margin = new Thickness(16, 14) });
        }
        else
        {
            var stack = new StackPanel();
            foreach (var record in recent)
            {
                stack.Children.Add(RecentRow(record, stack.Children.Count == 0));
            }
            recentCard = CardBorder(stack);
        }
        _rows.Children.Add(Section("Recently changed", recentCard));

        _meta.Children.Clear();
        _meta.Children.Add(new TextBlock
        {
            Text = changed.Count == 0 ? "All settings are at their defaults" : changed.Count == 1 ? "1 setting changed from the default" : string.Format(CultureInfo.CurrentCulture, "{0} settings changed from the default", changed.Count),
            FontSize = 12.5,
            Opacity = 0.75,
            VerticalAlignment = VerticalAlignment.Center,
        });
        VisibleLabels = changed.Select(i => i.Label).ToList();
        UpdateNav();
        _scroll.Offset = default;
    }

    /// <summary>The place of a setting: its page's names joined, translated here.</summary>
    private static string PagePath(string page) => string.Join(" › ", page.Split('/').Select(Core.Localization.Localizer.T));

    private Border ListRow(Control content, bool first) => new()
    {
        Child = content,
        Padding = new Thickness(16, 10),
        MinHeight = 52,
        BorderThickness = new Thickness(0, first ? 0 : 1, 0, 0),
        BorderBrush = StrokeBrush,
    };

    /// <summary>A line "Now: X · Default: Y" (each part its own text, so the window's texts are translated).</summary>
    private static StackPanel ValueLine(string firstName, string first, string secondName, string second)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 2, 0, 0) };
        TextBlock Part(string text, double opacity) => new() { Text = text, FontSize = 12, Opacity = opacity, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260 };
        line.Children.AddRange([Part(firstName, 0.55), Part(first, 0.9), new TextBlock { Text = "·", FontSize = 12, Opacity = 0.4, Classes = { "noloc" } }, Part(secondName, 0.55), Part(second, 0.9)]);
        return line;
    }

    private Border ChangedRow(SettingItem item, bool first)
    {
        var (now, byDefault) = ValuesOf(item);
        var place = new TextBlock { Text = PagePath(item.Page), FontSize = 11.5, Opacity = 0.55, Classes = { "noloc" } };
        var name = new TextBlock { Text = item.Label, FontSize = 14, TextWrapping = TextWrapping.Wrap };
        var label = new StackPanel { Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent };
        label.Children.AddRange([place, name, ValueLine("Now:", now, "Default:", byDefault)]);
        ToolTip.SetTip(label, "Open this page");
        label.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(label).Properties.IsLeftButtonPressed)
            {
                GoTo(item);
                e.Handled = true;
            }
        };
        var reset = SmallButton("MiRefresh", "Reset to default");
        reset.Classes.Add(ResetButtonClass);
        reset.Click += (_, _) => ResetItem(item);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(label);
        Grid.SetColumn(reset, 1);
        grid.Children.Add(reset);
        return ListRow(grid, first);
    }

    private Border RecentRow(SettingChangeRecord record, bool first)
    {
        var item = ItemOf(record);
        var place = new TextBlock
        {
            Text = PagePath(record.Page) + " · " + record.Time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
            FontSize = 11.5,
            Opacity = 0.55,
            Classes = { "noloc" },
        };
        var name = new TextBlock { Text = record.Label, FontSize = 14, TextWrapping = TextWrapping.Wrap };
        var label = new StackPanel();
        label.Children.AddRange([place, name, ValueLine("Before:", record.OldText, "After:", record.NewText)]);
        if (item is not null)
        {
            label.Cursor = new Cursor(StandardCursorType.Hand);
            label.Background = Brushes.Transparent;
            ToolTip.SetTip(label, "Open this page");
            label.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(label).Properties.IsLeftButtonPressed)
                {
                    GoTo(item);
                    e.Handled = true;
                }
            };
        }
        var undo = new Button { Content = "Undo this change", IsEnabled = item is not null, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5 };
        ToolTip.SetTip(undo, "Puts the value before this change back (Apply / OK writes it)");
        undo.Click += (_, _) => UndoRecentChange(record);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(label);
        undo.Margin = new Thickness(16, 0, 0, 0);
        Grid.SetColumn(undo, 1);
        grid.Children.Add(undo);
        return ListRow(grid, first);
    }

    /// <summary>Opens the page of <paramref name="item"/> and scrolls to its group.</summary>
    private void GoTo(SettingItem item)
    {
        SelectPage(item.Page);
        Dispatcher.UIThread.Post(() => ScrollToGroup(item.Group), DispatcherPriority.Background);
    }
}
