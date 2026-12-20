using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using NextCommander.App.Services;
using NextCommander.App.Services.Design;

namespace NextCommander.App.Views.Dialogs;

/// <summary>What <see cref="UndoHistoryDialog"/> shows: the operations that can be undone, the newest first.</summary>
public sealed record UndoHistoryRequest(IReadOnlyList<UndoStep> Steps);

/// <summary>
/// The undo history (nc_UndoHistory, user's request 20 December 2026), in the Add to pool window's look: the operations
/// Ctrl+Z can undo, the newest first, with their time and number of files; the chosen one's plan and files below; "Undo to
/// here" undoes it and every newer one (↑ / ↓, Enter, Esc).
/// </summary>
public sealed class UndoHistoryDialog : Window
{
    /// <summary>How many paths the files list shows before "... and N more".</summary>
    private const int ShownFiles = 200;

    private readonly UndoHistoryRequest _request;
    private readonly StackPanel _list = new() { Spacing = 2 };
    private readonly StackPanel _details = new() { Spacing = 4 };
    private readonly TextBlock _summary = new() { Classes = { "nc-meta" }, TextWrapping = TextWrapping.Wrap };
    private readonly Button _ok;
    private readonly List<Border> _rows = [];
    private int _active;

    public UndoHistoryDialog(UndoHistoryRequest request)
    {
        _request = request;
        Title = "Undo history";
        Width = 640;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 720;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Nc.Apply(this);

        var header = new StackPanel { Margin = new Thickness(22, 16, 22, 4), Spacing = 3 };
        header.Children.Add(new TextBlock { Text = "Undo history", FontSize = 16, FontWeight = FontWeight.SemiBold });
        header.Children.Add(Nc.Text(request.Steps.Count == 1 ? "1 operation can be undone" : $"{request.Steps.Count} operations can be undone", "nc-meta"));

        var listScroll = new ScrollViewer
        {
            Content = _list,
            Padding = new Thickness(10, 8, 10, 8),
            MaxHeight = 300,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };

        var line = new Border { Height = 1, Margin = new Thickness(22, 0, 22, 0) };
        line[!Border.BackgroundProperty] = line.GetResourceObservable("NcLineBrush").ToBinding();
        var detailBox = new StackPanel { Margin = new Thickness(22, 10, 22, 12), Spacing = 8, Children = { _summary } };
        detailBox.Children.Add(new ScrollViewer
        {
            Content = _details,
            MaxHeight = 220,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        });
        var lower = new StackPanel { Children = { line, detailBox } };

        _ok = Nc.Button("Undo to here", "primary sm");
        _ok.Focusable = false;
        _ok.Click += (_, _) => Choose();
        var close = Nc.Button("Close", "sm");
        close.Focusable = false;
        close.Click += (_, _) => Close();
        var hints = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, VerticalAlignment = VerticalAlignment.Center };
        hints.Children.Add(Hint("navigate", Nc.Kbd("↑"), Nc.Kbd("↓")));
        hints.Children.Add(Hint("undo to here", Nc.Kbd("↵")));
        var footer = Nc.Footer([hints], close, _ok);
        footer.Padding = new Thickness(22, 12, 16, 12);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(lower, Dock.Bottom);
        root.Children.Add(header);
        root.Children.Add(footer);
        root.Children.Add(lower);
        root.Children.Add(listScroll);
        Content = root;

        for (var i = 0; i < request.Steps.Count; i++)
        {
            AddRow(request.Steps[i], i);
        }
        Mark();
        AddHandler(KeyDownEvent, OnKeys, RoutingStrategies.Tunnel);
    }

    /// <summary>The operation chosen to undo to (null: closed).</summary>
    public UndoStep? Result { get; private set; }

    /// <summary>The rows' titles (tests).</summary>
    internal IReadOnlyList<string> RowTitles => [.. _request.Steps.Select(s => s.Title)];

    /// <summary>The chosen row (tests).</summary>
    internal int Active => _active;

    /// <summary>The texts below the list for the chosen row (tests).</summary>
    internal IReadOnlyList<string> DetailTexts => [_summary.Text ?? string.Empty, .. _details.Children.OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];

    /// <summary>When an operation was done: the time today, else the date and time.</summary>
    internal static string TimeText(DateTime time, DateTime now) =>
        time.Date == now.Date ? time.ToString("t", CultureInfo.CurrentCulture) : time.ToString("g", CultureInfo.CurrentCulture);

    private void AddRow(UndoStep step, int index)
    {
        var title = new TextBlock { Text = Core.Localization.Localizer.T(step.Title), FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } };
        var meta = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        meta.Children.Add(Nc.Text(TimeText(step.Time, DateTime.Now), "nc-meta", translate: false));
        if (step.Files.Count > 0)
        {
            meta.Children.Add(Nc.Text(step.Files.Count == 1 ? "1 file" : $"{step.Files.Count} files", "nc-meta"));
        }
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        titleRow.Children.Add(title);
        if (index == 0)
        {
            titleRow.Children.Add(new Border { Classes = { "nc-tag" }, Child = new TextBlock { Text = "Ctrl+Z", Classes = { "noloc" } }, VerticalAlignment = VerticalAlignment.Center });
        }
        var body = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { titleRow, meta } };

        var tile = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(9),
            Child = Nc.Icon(Nc.Icons.Undo, 16, "NcAccentBrush", 1.6),
        };
        tile[!Border.BackgroundProperty] = tile.GetResourceObservable("NcAccentSoftBrush").ToBinding();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
        grid.Children.Add(tile);
        Grid.SetColumn(body, 1);
        grid.Children.Add(body);
        var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(-12, 2, 0, 2), HorizontalAlignment = HorizontalAlignment.Left };
        bar[!Border.BackgroundProperty] = bar.GetResourceObservable("NcAccentBrush").ToBinding();
        var row = new Border
        {
            Padding = new Thickness(12, 8),
            CornerRadius = new CornerRadius(11),
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.Hand),
            Child = new Panel { Children = { grid, bar } },
        };
        row.PointerPressed += (_, e) =>
        {
            _active = index;
            Mark();
            if (e.ClickCount == 2)
            {
                Choose();
            }
        };
        _rows.Add(row);
        _list.Children.Add(row);
    }

    private static StackPanel Hint(string text, params Control[] keys)
    {
        var hint = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        foreach (var key in keys)
        {
            hint.Children.Add(key);
        }
        hint.Children.Add(new TextBlock { Text = text, Classes = { "nc-hint" }, Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return hint;
    }

#pragma warning disable CA1863 // the pattern is the translation of the running language
    /// <summary>The chosen row soft in the accent with its bar; its plan and files below.</summary>
    private void Mark()
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            if (i == _active)
            {
                row[!Border.BackgroundProperty] = row.GetResourceObservable("NcAccentSoftBrush").ToBinding();
            }
            else
            {
                row.Background = Brushes.Transparent;
            }
            if (row.Child is Panel { Children: [_, Border bar] })
            {
                bar.Opacity = i == _active ? 1 : 0;
            }
        }
        _ok.IsEnabled = _rows.Count > 0;
        _details.Children.Clear();
        if (_rows.Count == 0)
        {
            _summary.Text = string.Empty;
            return;
        }
        _rows[_active].BringIntoView();
        var step = _request.Steps[_active];
        _summary.Text = _active == 0
            ? Core.Localization.Localizer.T("Only this operation is undone.")
            : string.Format(CultureInfo.CurrentCulture, Core.Localization.Localizer.T("{0} operations are undone, the newest first; the first one that fails stops it."), _active + 1);
        if (step.Plan.Count > 0)
        {
            _details.Children.Add(Section("This will be done:"));
            foreach (var plan in step.Plan)
            {
                _details.Children.Add(new TextBlock { Text = plan, TextWrapping = TextWrapping.Wrap, FontSize = 12, Classes = { "noloc" } });
            }
        }
        if (step.Files.Count > 0)
        {
            _details.Children.Add(Section("Files"));
            foreach (var file in step.Files.Take(ShownFiles))
            {
                var path = new TextBlock { Text = file, FontSize = 12, TextTrimming = TextTrimming.LeadingCharacterEllipsis, Classes = { "noloc" } };
                path[!TextBlock.FontFamilyProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("NcMonoFont");
                ToolTip.SetTip(path, file);
                _details.Children.Add(path);
            }
            if (step.Files.Count > ShownFiles)
            {
                _details.Children.Add(new TextBlock
                {
                    Text = string.Format(CultureInfo.CurrentCulture, Core.Localization.Localizer.T("... and {0} more"), step.Files.Count - ShownFiles),
                    FontSize = 12,
                    Classes = { "noloc" },
                });
            }
        }
    }

#pragma warning restore CA1863

    private static TextBlock Section(string text) => new() { Text = text, Classes = { "nc-hint" }, Margin = new Thickness(0, 4, 0, 0) };

    /// <summary>Enter: undo the chosen operation and every newer one.</summary>
    internal void Choose()
    {
        if (_rows.Count == 0)
        {
            return;
        }
        Result = _request.Steps[_active];
        Close();
    }

    private void Move(int by)
    {
        if (_rows.Count > 0)
        {
            _active = Math.Clamp(_active + by, 0, _rows.Count - 1);
            Mark();
        }
    }

    private void OnKeys(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                Move(1);
                break;
            case Key.Up:
                Move(-1);
                break;
            case Key.Home:
                Move(-_rows.Count);
                break;
            case Key.End:
                Move(_rows.Count);
                break;
            case Key.Enter:
                Choose();
                break;
            case Key.Escape:
                Close();
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
