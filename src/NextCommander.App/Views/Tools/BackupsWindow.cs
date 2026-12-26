using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using NextCommander.App.ViewModels;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Backup;
using NextCommander.Core.Formatting;
using L = NextCommander.Core.Localization.Localizer;

namespace NextCommander.App.Views.Tools;

/// <summary>What the backups window works with (set by the main window from <see cref="MainWindowViewModel"/>).</summary>
/// <param name="Jobs">The jobs, in their order.</param>
/// <param name="NextRun">A job's next scheduled run (now when due), null for a manual one.</param>
/// <param name="IsRunning">Whether a job runs (or waits for the one running).</param>
/// <param name="Run">Runs a job now (returns when it ends).</param>
/// <param name="Save">Adds a job (original null) or replaces one with its edited copy.</param>
/// <param name="Delete">Deletes a job (asked in the window already).</param>
/// <param name="PickFolder">The folder tree (owner, current text, title) → a path, null when cancelled.</param>
public sealed record BackupsRequest(
    Func<IReadOnlyList<BackupJobDefinition>> Jobs,
    Func<BackupJobDefinition, DateTime?> NextRun,
    Func<BackupJobDefinition, bool> IsRunning,
    Func<BackupJobDefinition, Task> Run,
    Action<BackupJobDefinition?, BackupJobDefinition> Save,
    Action<BackupJobDefinition> Delete,
    Func<Window, string?, string, Task<string?>>? PickFolder);

/// <summary>
/// Tools > Backups... (nc_Backups): the backup jobs on the left with their state (running, the last result, the next
/// run), the selected one on the right (its places, mode, schedule, versions, the history of its last runs) with
/// Run now, Edit..., Delete (asked in the window) and History; New... makes a job through <see cref="BackupJobDialog"/>.
/// </summary>
public sealed class BackupsWindow : Window
{
    private readonly BackupsRequest _request;
    private readonly StackPanel _list = new() { Margin = new Thickness(8), Spacing = 2 };
    private readonly ScrollViewer _detailScroll = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly List<Border> _rows = [];
    private IReadOnlyList<BackupJobDefinition> _jobs = [];
    private int _selected;
    private bool _confirming;
    private bool _showHistory;

    public BackupsWindow(BackupsRequest request)
    {
        _request = request;
        Title = "Backups";
        Width = 860;
        Height = 580;
        MinWidth = 560;
        MinHeight = 380;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var header = DialogLook.Header("MiDrive", "Backups", "Folders mirrored or backed up to another place, on a schedule or by hand.");
        var listBorder = new Border { Child = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _list }, BorderThickness = new Thickness(0, 0, 1, 0) };
        listBorder[!Border.BorderBrushProperty] = new DynamicResourceExtension("SystemControlForegroundBaseLowBrush");
        var detail = new Border { Child = _detailScroll };
        detail[!Border.BackgroundProperty] = new DynamicResourceExtension("FmPanelHeaderBrush");
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,1.3*") };
        Grid.SetColumn(detail, 1);
        body.Children.AddRange([listBorder, detail]);

        var close = new Button { Content = "Close", IsCancel = true, Classes = { "dialog" } };
        close.Click += (_, _) => Close();
        var add = new Button { Content = "New...", Classes = { "dialog" } };
        add.Click += async (_, _) => await NewAsync();
        var footer = DialogLook.Footer("The jobs with a schedule run while the program is open; a missed time runs after the next start.", add, close);

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.AddRange([header, footer, body]);
        Content = root;
        AddHandler(KeyDownEvent, OnKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Refresh();
    }

    /// <summary>The jobs' names as listed (tests).</summary>
    public IReadOnlyList<string> Shown => [.. _jobs.Select(j => j.Name)];

    /// <summary>The selected job (tests).</summary>
    public BackupJobDefinition? Selected => _selected < _jobs.Count ? _jobs[_selected] : null;

    /// <summary>The edit form was opened (tests fill it and close it).</summary>
    internal static Func<BackupJobDialog, BackupJobDefinition?>? EditOverride { get; set; }

    /// <summary>Shows the jobs again (after a change or a run).</summary>
    public void Refresh()
    {
        var selected = Selected;
        _jobs = [.. _request.Jobs()];
        _selected = selected is not null && _jobs.Contains(selected) ? IndexOf(selected) : Math.Clamp(_selected, 0, Math.Max(0, _jobs.Count - 1));
        Render();
    }

    private int IndexOf(BackupJobDefinition job)
    {
        for (var i = 0; i < _jobs.Count; i++)
        {
            if (ReferenceEquals(_jobs[i], job))
            {
                return i;
            }
        }
        return 0;
    }

    public void Select(int index)
    {
        _selected = Math.Clamp(index, 0, Math.Max(0, _jobs.Count - 1));
        _confirming = false;
        Render();
    }

    // ---------------------------------------------------------------- drawing

    private static string F(string pattern, params object[] values) =>
#pragma warning disable CA1863 // one translated pattern per call
        string.Format(CultureInfo.CurrentCulture, L.T(pattern), values);
#pragma warning restore CA1863

    private static string When(DateTime time)
    {
        var day = time.Date == DateTime.Today ? L.T("Today") : time.Date == DateTime.Today.AddDays(-1) ? L.T("Yesterday")
            : time.Date == DateTime.Today.AddDays(1) ? L.T("Tomorrow") : time.ToString("d", CultureInfo.CurrentCulture);
        return day + " " + time.ToString("t", CultureInfo.CurrentCulture);
    }

    private string StateLine(BackupJobDefinition job)
    {
        if (_request.IsRunning(job))
        {
            return L.T("Running…");
        }
        return job.Last is { } last ? When(last.Started) + ClosedMark(last) + " · " + Outcome(last.Outcome) : L.T("Not run yet");
    }

    /// <summary>" (while closed)" after the time of a run the system task made while the program was closed.</summary>
    private static string ClosedMark(BackupRunRecord run) => run.WhileClosed ? " (" + L.T("while closed") + ")" : string.Empty;

    private static string Outcome(BackupOutcome outcome) => outcome switch
    {
        BackupOutcome.Succeeded => L.T("Done"),
        BackupOutcome.NothingToDo => L.T("Up to date"),
        BackupOutcome.CompletedWithErrors => L.T("Done with errors"),
        BackupOutcome.Failed => L.T("Failed"),
        _ => L.T("Stopped"),
    };

    private string ScheduleText(BackupJobDefinition job) => job.Schedule switch
    {
        BackupSchedule.Hourly => L.T("Every hour"),
        BackupSchedule.Daily => F("Every day at {0}", job.At),
        BackupSchedule.Weekly => F("Every {0} at {1}", L.T(job.Day.ToString()), job.At),
        _ => L.T("By hand only"),
    };

    private void Render()
    {
        _list.Children.Clear();
        _rows.Clear();
        for (var i = 0; i < _jobs.Count; i++)
        {
            var row = LineView(_jobs[i], i);
            _rows.Add(row);
            _list.Children.Add(row);
        }
        if (_jobs.Count == 0)
        {
            var empty = new StackPanel { Spacing = 4, Margin = new Thickness(12, 40, 12, 0), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.AddRange([
                new TextBlock { Text = "No backup jobs yet", FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center },
                new TextBlock { Text = "New... makes one.", Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center },
            ]);
            _list.Children.Add(empty);
        }
        _detailScroll.Content = Selected is { } job ? Detail(job) : null;
    }

    private Border LineView(BackupJobDefinition job, int index)
    {
        var texts = new StackPanel { Spacing = 1 };
        var problem = job.Last?.IsProblem == true && !_request.IsRunning(job);
        var state = new TextBlock { Text = StateLine(job), FontSize = 12, Opacity = problem ? 1 : 0.6, TextTrimming = TextTrimming.CharacterEllipsis };
        if (problem)
        {
            state.Foreground = new SolidColorBrush(Color.Parse("#E5484D"));
        }
        texts.Children.AddRange([
            new TextBlock { Text = job.Name, FontSize = 14, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } },
            state,
            new TextBlock { Text = ScheduleText(job), FontSize = 11.5, Opacity = 0.5, TextTrimming = TextTrimming.CharacterEllipsis },
        ]);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
        var icon = DialogLook.Glyph("MiDrive", 20, accent: true);
        Grid.SetColumn(texts, 1);
        grid.Children.AddRange([icon, texts]);
        var view = new Border
        {
            Child = grid, Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Transparent, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand),
        };
        if (index == _selected)
        {
            view[!Border.BorderBrushProperty] = new DynamicResourceExtension("SystemControlHighlightAccentBrush");
            view[!Border.BackgroundProperty] = new DynamicResourceExtension("SystemControlHighlightListLowBrush");
        }
        view.PointerPressed += (_, e) =>
        {
            if (e.ClickCount >= 2)
            {
                _ = EditAsync();
            }
            else
            {
                Select(index);
            }
        };
        return view;
    }

    private static TextBlock Label(string text) => new() { Text = text, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Opacity = 0.55 };

    private static Control Value(string label, string value, bool noloc = false)
    {
        var block = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap };
        if (noloc)
        {
            block.Classes.Add("noloc");
        }
        var field = new StackPanel { Spacing = 3 };
        field.Children.AddRange([Label(label), block]);
        return field;
    }

    private StackPanel Detail(BackupJobDefinition job)
    {
        var panel = new StackPanel { Spacing = 14, Margin = new Thickness(20, 18) };
        panel.Children.Add(new TextBlock { Text = job.Name, FontSize = 18, FontWeight = FontWeight.SemiBold, Classes = { "noloc" } });

        var running = _request.IsRunning(job);
        var run = new Button { Content = running ? "Running…" : "Run now", IsEnabled = !running, Classes = { "dialog" } };
        run.Click += async (_, _) => await RunAsync(job);
        var edit = new Button { Content = "Edit...", Classes = { "dialog" } };
        edit.Click += async (_, _) => await EditAsync();
        var delete = new Button { Content = "Delete", Classes = { "dialog" }, IsEnabled = !running };
        delete.Click += (_, _) => AskDelete();
        var history = new Button { Content = _showHistory ? "Hide history" : "History", Classes = { "dialog" }, IsEnabled = job.History.Count > 0 };
        history.Click += (_, _) =>
        {
            _showHistory = !_showHistory;
            Render();
        };
        var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        actions.Children.AddRange([run, edit, history, delete]);
        panel.Children.Add(actions);

        if (_confirming)
        {
            panel.Children.Add(Confirmation(job));
        }

        panel.Children.Add(Value("SOURCE", job.Source, noloc: true));
        panel.Children.Add(Value("TARGET", job.Target, noloc: true));
        panel.Children.Add(Value("MODE", job.Mode == BackupMode.Mirror
            ? L.T("Mirror: make the target like the source (deletes too)")
            : L.T("Backup: copy new and changed files, never delete")));
        var next = _request.NextRun(job);
        panel.Children.Add(Value("SCHEDULE", ScheduleText(job) + (next is { } at ? " · " + F("next: {0}", When(at)) : string.Empty)
            + (job.RunWhileClosed && job.Schedule != BackupSchedule.Manual ? " · " + L.T("also while NextCommander is closed") : string.Empty)));
        panel.Children.Add(Value("VERSIONS", job.KeepVersionsDays > 0
            ? F("Replaced and deleted files are kept {0} days in {1}.", job.KeepVersionsDays, BackupJobDefinition.VersionsFolder)
            : L.T("Replaced and deleted files are not kept.")));
        if (job.Exclude.Length > 0)
        {
            panel.Children.Add(Value("EXCLUDED", job.Exclude, noloc: true));
        }
        if (job.ByContent)
        {
            panel.Children.Add(Value("COMPARE", L.T("By size, time and contents")));
        }
        panel.Children.Add(Value("LAST RUN", job.Last is { } last
            ? When(last.Started) + ClosedMark(last) + " · " + Outcome(last.Outcome) + Environment.NewLine + MainWindowViewModel.BackupSummary(last)
            : L.T("Not run yet")));

        if (_showHistory && job.History.Count > 0)
        {
            var list = new StackPanel { Spacing = 4 };
            list.Children.Add(Label("HISTORY"));
            foreach (var record in job.History)
            {
                var line = new TextBlock
                {
                    Text = When(record.Started) + (record.WhileClosed ? ClosedMark(record) : record.Scheduled ? " (" + L.T("scheduled") + ")" : string.Empty) + " · " + Outcome(record.Outcome)
                        + " · " + MainWindowViewModel.BackupSummary(record)
                        + (record.Duration > TimeSpan.Zero ? " · " + record.Duration.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture) : string.Empty),
                    FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = record.IsProblem ? 1 : 0.8,
                };
                if (record.IsProblem)
                {
                    line.Foreground = new SolidColorBrush(Color.Parse("#E5484D"));
                }
                list.Children.Add(line);
            }
            panel.Children.Add(list);
        }
        return panel;
    }

    private Border Confirmation(BackupJobDefinition job)
    {
        var bad = new SolidColorBrush(Color.Parse("#E5484D"));
        var question = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Text = F("Delete the backup job {0}? The target and its versions stay.", job.Name) };
        var keep = new Button { Content = "Keep", Classes = { "dialog" } };
        keep.Click += (_, _) =>
        {
            _confirming = false;
            Render();
        };
        var really = new Button { Content = "Delete", Background = bad, Foreground = Brushes.White, Classes = { "dialog" } };
        really.Click += (_, _) => ConfirmDelete();
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
        Grid.SetColumn(keep, 1);
        Grid.SetColumn(really, 2);
        row.Children.AddRange([question, keep, really]);
        return new Border { Child = row, Padding = new Thickness(12, 10), CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), BorderBrush = bad, Background = new SolidColorBrush(bad.Color, 0.14) };
    }

    // ---------------------------------------------------------------- actions

    /// <summary>Runs the selected job now; the list shows it running, then its result.</summary>
    public async Task RunAsync(BackupJobDefinition job)
    {
        var running = _request.Run(job);
        Refresh();
        await running;
        Refresh();
    }

    private async Task<BackupJobDefinition?> ShowFormAsync(BackupJobDefinition? original)
    {
        var dialog = new BackupJobDialog(original, _request.PickFolder);
        if (EditOverride is { } fake)
        {
            return fake(dialog);
        }
        return await dialog.ShowDialog<BackupJobDefinition?>(this);
    }

    /// <summary>New...: the form for a new job.</summary>
    public async Task NewAsync()
    {
        if (await ShowFormAsync(null) is { } made)
        {
            _request.Save(null, made);
            Refresh();
            _selected = IndexOf(made);
            Render();
        }
    }

    /// <summary>Edit...: the form for the selected job.</summary>
    public async Task EditAsync()
    {
        if (Selected is { } job && await ShowFormAsync(job) is { } edited)
        {
            _request.Save(job, edited);
            Refresh();
            _selected = IndexOf(edited);
            Render();
        }
    }

    /// <summary>Delete: the question in the window (Keep / Delete).</summary>
    public void AskDelete()
    {
        if (Selected is not null)
        {
            _confirming = true;
            Render();
        }
    }

    /// <summary>The answer Delete: the job goes.</summary>
    public void ConfirmDelete()
    {
        if (Selected is { } job)
        {
            _request.Delete(job);
            _confirming = false;
            Refresh();
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox)
        {
            return;
        }
        switch (e.Key)
        {
            case Key.Escape when _confirming:
                _confirming = false;
                Render();
                e.Handled = true;
                break;
            case Key.Down or Key.Up when _jobs.Count > 0:
                Select((_selected + (e.Key == Key.Down ? 1 : -1) + _jobs.Count) % _jobs.Count);
                e.Handled = true;
                break;
            case Key.Delete when _jobs.Count > 0:
                AskDelete();
                e.Handled = true;
                break;
            case Key.Enter when e.Source is not Button && Selected is not null:
                _ = EditAsync();
                e.Handled = true;
                break;
            case Key.F5 when Selected is { } job && !_request.IsRunning(job):
                _ = RunAsync(job);
                e.Handled = true;
                break;
        }
    }
}
