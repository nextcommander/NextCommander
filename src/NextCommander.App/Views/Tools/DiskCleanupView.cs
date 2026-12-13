using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Threading;
using NextCommander.App.Services.Design;
using NextCommander.Core.Cleanup;
using NextCommander.Core.Formatting;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using L = NextCommander.Core.Localization.Localizer;

namespace NextCommander.App.Views.Tools;

/// <summary>What the disk cleanup needs from the main window.</summary>
public sealed record DiskCleanupRequest(ProviderRegistry Registry, CleanupEnvironment Environment, CleanupOptions Options, Func<VfsEntry, Task> GoToFile)
{
    /// <summary>The trash for rules whose files go there (null: they are deleted for good).</summary>
    public ITrashService? Trash { get; init; }

    /// <summary>Empties the system's trash (the trash rule).</summary>
    public Func<Task>? EmptyTrash { get; init; }

    /// <summary>Keeps the switches in the settings.</summary>
    public Action<CleanupOptions>? Save { get; init; }

    /// <summary>A cleaning by hand is over: into the history of the settings.</summary>
    public Action<CleanupRun>? Cleaned { get; init; }

    /// <summary>A delete is over (logged, Ctrl+Z).</summary>
    public Action<FileJob>? JobDone { get; init; }

    /// <summary>
    /// Cleans the system's rules (ids) with administrator / root rights, after the system's own question; null: not
    /// allowed; else the errors. Null callback: the system's rules are not offered.
    /// </summary>
    public Func<IReadOnlyList<string>, Task<IReadOnlyList<string>?>>? Elevate { get; init; }

    /// <summary>Opens Duplicate files over these folders for files of at least this size, searching at once; null: no button.</summary>
    public Action<IReadOnlyList<string>, long>? FindCopies { get; init; }

    /// <summary>The rules (tests give their own; null: <see cref="CleanupCatalog.For"/>).</summary>
    public IReadOnlyList<CleanupRule>? Rules { get; init; }
}

/// <summary>
/// Tools > Disk cleanup (user's request, 7 December 2026): every rule of this system measured, the findings grouped
/// with a switch each (the safe ones on at first), Clean asks inline and deletes caches for good, the user's own
/// files to the trash; then measures again and says how much was freed. Shown in place of the other panel.
/// </summary>
public sealed class DiskCleanupView : UserControl, IPanelTool
{
    private readonly DiskCleanupRequest _request;
    private readonly IReadOnlyList<CleanupRule> _rules;
    private readonly Dictionary<string, CleanupFinding> _findings = [];
    private readonly Dictionary<string, CheckBox> _switches = [];
    private readonly HashSet<string> _open = [];

    /// <summary>The items the user switched off in a list of a rule that <see cref="CleanupRule.PicksItems"/> (by path).</summary>
    private readonly HashSet<string> _left = new(StringComparer.Ordinal);
    private readonly StackPanel _list = new() { Spacing = 12, Margin = new Thickness(14, 4, 14, 14) };
    private readonly TextBlock _headline = new() { Classes = { "nc-title", "noloc" }, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _free = new() { Classes = { "nc-meta", "noloc" }, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _status = new() { Classes = { "noloc" }, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _last = new() { Classes = { "nc-meta", "noloc" }, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _showHistory = Nc.Button("History", "ghost");
    private readonly StackPanel _history = new() { Spacing = 2, Margin = new Thickness(14, 0, 14, 8), IsVisible = false };
    private readonly Button _scan = Nc.Button("Scan again", icon: Nc.Icons.Reset);
    private readonly ProgressBar _progress = new() { Minimum = 0, Maximum = 1, Height = 4, MinHeight = 4, Margin = new Thickness(0, 6, 0, 0), IsVisible = false };

    /// <summary>The groups drawn now, by category: their panel, switch, sizes (kept up to date without drawing them again).</summary>
    private readonly Dictionary<CleanupCategory, (NcDisclosure Panel, CheckBox Switch, TextBlock Found, TextBlock Chosen, string[] Rules)> _groups = [];

    /// <summary>
    /// The groups the user opened (they stay open when the list is drawn again); the others come folded (user's
    /// request, 7 December 2026), their header saying what they found and what is chosen.
    /// </summary>
    private readonly HashSet<CleanupCategory> _opened = [];
    private bool _settingGroup;
    private long _cleanTotal;
    private long _cleanDone;
    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly Button _clean = Nc.Button("Clean", "primary");
    private readonly Button _stop = Nc.Button("Stop", "stop");
    private readonly Button _keep = Nc.Button("Keep", "ghost");
    private readonly Button _yes = Nc.Button("Clean", "stop");
    private readonly Border _footer;
    private CancellationTokenSource? _cts;
    private FileJob? _job;
    private TaskCompletionSource<bool>? _answer;
    private bool _started;
    private bool _released;

    public DiskCleanupView(DiskCleanupRequest request)
    {
        _request = request;
        _left.UnionWith(request.Options.LeftItems);
        _rules = [.. (request.Rules ?? CleanupCatalog.For(request.Environment)).Where(r => r.Scope == CleanupScope.User || request.Elevate is not null)];
        Focusable = true;
        this[!BackgroundProperty] = new DynamicResourceExtension("NcSurfaceBrush");
        this[!ForegroundProperty] = new DynamicResourceExtension("NcTextBrush");

        _scan.Click += async (_, _) => await ScanAsync();
        ToolTip.SetTip(_scan, "F5");
        _progressTimer.Tick += (_, _) => ShowProgress();
        _clean.Click += async (_, _) => await CleanAsync();
        _stop.Click += (_, _) => Stop();
        _keep.Click += (_, _) => _answer?.TrySetResult(false);
        _yes.Click += (_, _) => _answer?.TrySetResult(true);
        _stop.IsVisible = _keep.IsVisible = _yes.IsVisible = false;

        var top = new DockPanel { Margin = new Thickness(14, 12, 14, 8) };
        DockPanel.SetDock(_scan, Dock.Right);
        _scan.VerticalAlignment = VerticalAlignment.Top;
        top.Children.Add(_scan);
        _showHistory.Padding = new Thickness(6, 0);
        _showHistory.Click += (_, _) => ShowHistory(!_history.IsVisible);
        var lastRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { _last, _showHistory } };
        top.Children.Add(new StackPanel { Spacing = 3, Children = { _headline, _free, lastRow } });

        _footer = Nc.Footer([new StackPanel { Children = { _status, _progress } }], _keep, _yes, _stop, _clean);
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_history, Dock.Top);
        DockPanel.SetDock(_footer, Dock.Bottom);
        root.Children.AddRange([top, _history, _footer, new ScrollViewer { Content = _list }]);
        Content = root;
        ShowFreeSpace();
        ShowLastRun();
        Update();

        AttachedToVisualTree += async (_, _) =>
        {
            if (!_started)
            {
                _started = true; // once: moving between the panel and its page attaches it again
                await ScanAsync();
            }
        };
    }

    public string ToolName => "Disk cleanup";

    public string ToolCommand => "nc_DiskCleanup";

    public string PageText => _headline.Text ?? string.Empty;

    public object Request => _request;

    public event EventHandler? CloseRequested;

    /// <summary>Ask before cleaning (tests turn it off).</summary>
    public bool Confirm { get; set; } = true;

    /// <summary>What each rule found (by rule id) in the last scan.</summary>
    public IReadOnlyDictionary<string, CleanupFinding> Findings => _findings;

    /// <summary>Scanning or cleaning.</summary>
    public bool Busy => _cts is not null;

    /// <summary>The space the last clean freed.</summary>
    public long Freed { get; private set; }

    public string StatusText => _status.Text ?? string.Empty;

    /// <summary>Whether a rule's switch is on.</summary>
    /// <summary>Leaves an item of a rule that picks its items out of the cleaning (its switch in the list), or takes it again.</summary>
    public void Leave(string path, bool left)
    {
        if (left ? _left.Add(path) : _left.Remove(path))
        {
            // kept for the next time, the newest last
            var kept = _request.Options.LeftItems;
            kept.Remove(path);
            if (left)
            {
                kept.Add(path);
                if (kept.Count > CleanupOptions.MaxLeftItems)
                {
                    kept.RemoveRange(0, kept.Count - CleanupOptions.MaxLeftItems);
                }
            }
            _request.Save?.Invoke(_request.Options.Clone());
            Update();
        }
    }

    /// <summary>Whether an item was switched off (tests).</summary>
    public bool IsLeft(string path) => _left.Contains(path);

    public bool IsChosen(string ruleId) =>
        _switches.TryGetValue(ruleId, out var check) ? check.IsChecked == true : _request.Options.IsChosen(_rules.First(r => r.Id == ruleId));

    /// <summary>Turns a rule's switch (as the user does; kept in the settings).</summary>
    public void Choose(string ruleId, bool on)
    {
        _request.Options.Choices[ruleId] = on;
        _request.Save?.Invoke(_request.Options.Clone());
        if (_switches.TryGetValue(ruleId, out var check))
        {
            check.IsChecked = on;
        }
        Update();
    }

    public void Release()
    {
        if (_released)
        {
            return;
        }
        _released = true;
        _progressTimer.Stop();
        Stop();
        _answer?.TrySetResult(false);
    }

    private void Stop()
    {
        _cts?.Cancel();
        _job?.Cancel();
    }

    // ---------------------------------------------------------------- scanning

    /// <summary>Measures every rule; the list grows as they come.</summary>
    public async Task ScanAsync()
    {
        if (_cts is not null)
        {
            return;
        }
        _cts = new CancellationTokenSource();
        _findings.Clear();
        Freed = 0;
        _status.Text = L.T("Looking for files to clean…");
        Update();
        try
        {
            await CleanupScanner.ScanAsync(_rules, _request.Environment,
                finding => Dispatcher.UIThread.Post(() =>
                {
                    if (!_released)
                    {
                        _findings[finding.Rule.Id] = finding;
                        Render();
                    }
                }), _cts.Token);
            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background); // the posted findings first
            _status.Text = string.Empty;
        }
        catch (OperationCanceledException)
        {
            _status.Text = L.T("Stopped.");
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            Render();
        }
    }

    // ---------------------------------------------------------------- the list

    private static string CategoryName(CleanupCategory category) => category switch
    {
        CleanupCategory.Trash => "Trash",
        CleanupCategory.AppOwn => "NextCommander",
        CleanupCategory.Browser => "Browsers",
        CleanupCategory.SystemCache => "System caches",
        CleanupCategory.AppCache => "App caches",
        CleanupCategory.Logs => "Logs",
        CleanupCategory.CrashReports => "Crash reports",
        CleanupCategory.OsUpdates => "System updates",
        CleanupCategory.Drivers => "Old drivers",
        CleanupCategory.Developer => "Developer files",
        CleanupCategory.OldDownloads => "Old downloads",
        _ => "Large files",
    };

    private void Render()
    {
        _list.Children.Clear();
        _switches.Clear();
        _groups.Clear();
        foreach (var group in _rules.Where(r => _findings.TryGetValue(r.Id, out var f) && (f.Items.Count > 0 || f.Incomplete || f.Problem is not null)).GroupBy(r => r.Category).OrderBy(g => g.Key))
        {
            _list.Children.Add(Group(group.Key, [.. group]));
        }
        if (_findings.Count == _rules.Count && _list.Children.Count == 0)
        {
            _list.Children.Add(new TextBlock { Text = "Nothing to clean: no caches, temp files or logs were found.", Classes = { "nc-hint" }, Margin = new Thickness(0, 20) });
        }
        Update();
    }

    /// <summary>
    /// A category as a panel that folds (user's request, 7 December 2026): its name, what it found and a switch for all
    /// its rules in the header (in the middle when some are on), the rules inside, what will be deleted at its end.
    /// </summary>
    private NcDisclosure Group(CleanupCategory category, IReadOnlyList<CleanupRule> rules)
    {
        var rows = rules.Select(rule => Row(rule, _findings[rule.Id])).ToArray();
        var chosen = new TextBlock { Classes = { "noloc" }, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 4, 0) };
        var found = new TextBlock { Classes = { "noloc", "nc-meta" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var all = new CheckBox { VerticalAlignment = VerticalAlignment.Center };
        all.Classes.Add("nc-switch");
        var name = CategoryName(category);
        Avalonia.Automation.AutomationProperties.SetName(all, F("Everything in {0}", L.T(name)));
        ToolTip.SetTip(all, F("Everything in {0}", L.T(name)));
        all.IsCheckedChanged += (_, _) =>
        {
            if (_settingGroup || all.IsChecked is null)
            {
                return;
            }
            ChooseGroup(category, all.IsChecked == true);
        };
        var panel = new NcDisclosure(name, new StackPanel { Children = { Nc.Options(rows), chosen } }, found, all);
        panel.IsOpen = _opened.Contains(category);
        panel.OpenChanged += (_, _) =>
        {
            if (panel.IsOpen)
            {
                _opened.Add(category);
            }
            else
            {
                _opened.Remove(category);
            }
        };
        _groups[category] = (panel, all, found, chosen, [.. rules.Select(r => r.Id)]);
        return panel;
    }

    /// <summary>Turns every rule of a group that found something on or off (kept in the settings).</summary>
    public void ChooseGroup(CleanupCategory category, bool on)
    {
        if (!_groups.TryGetValue(category, out var group))
        {
            return;
        }
        foreach (var id in group.Rules.Where(id => _findings.TryGetValue(id, out var f) && !f.IsEmpty))
        {
            _request.Options.Choices[id] = on;
            if (_switches.TryGetValue(id, out var check))
            {
                check.IsChecked = on;
            }
        }
        _request.Save?.Invoke(_request.Options.Clone());
        Update();
    }

    /// <summary>The groups drawn, by category (tests).</summary>
    internal IReadOnlyDictionary<CleanupCategory, (NcDisclosure Panel, CheckBox Switch, TextBlock Found, TextBlock Chosen, string[] Rules)> Groups => _groups;

    private Border Row(CleanupRule rule, CleanupFinding finding)
    {
        var check = new CheckBox { IsChecked = _request.Options.IsChosen(rule), IsEnabled = !finding.IsEmpty && _cts is null };
        _switches[rule.Id] = check;
        check.IsCheckedChanged += (_, _) =>
        {
            if (_request.Options.IsChosen(rule) != (check.IsChecked == true))
            {
                _request.Options.Choices[rule.Id] = check.IsChecked == true;
                _request.Save?.Invoke(_request.Options.Clone());
            }
            Update();
        };
        var tags = new List<string>();
        if (rule.Delete == CleanupDelete.Trash)
        {
            tags.Add("To the trash");
        }
        if (rule.Scope == CleanupScope.System)
        {
            tags.Add("Administrator");
        }
        if (rule.Risk == CleanupRisk.Review)
        {
            tags.Add("Check first");
        }
        var row = Nc.Option(check, rule.Name, rule.Description, tags.Count > 0 ? string.Join(" · ", tags.Select(L.T)) : null);
        var dock = (DockPanel)row.Child!;
        var texts = (StackPanel)dock.Children[1];
        if (tags.Count > 0 && texts.Children[0] is StackPanel { Children: [.., Border { Child: TextBlock tagLine }] })
        {
            // Already translated tag by tag; the joined line has no key of its own.
            tagLine.Classes.Add("noloc");
        }

        var size = new TextBlock
        {
            Text = finding.Problem is not null ? "—" : finding.SizeUnknown ? L.T("size not known") : (finding.Incomplete ? "≥ " : string.Empty) + SizeFormatter.Human(finding.Size),
            Classes = { "noloc" },
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };
        DockPanel.SetDock(size, Dock.Right);
        dock.Children.Insert(1, size);

        if (finding.Problem is { } problem)
        {
            texts.Children.Add(Warning(L.T(problem)));
        }
        else if (finding.RunningProgram is { } program)
        {
            texts.Children.Add(Warning(F("{0} is open: close it to clean its cache.", program)));
        }
        else if (finding.Incomplete)
        {
            texts.Children.Add(Warning(L.T("Some folders could not be read: at least this much.")));
        }
        if (finding.Items.Count > 0 && rule is not TrashRule && (rule.FindsFiles || finding.Items.Any(i => i.Label is not null)))
        {
            var more = rule.FindsFiles
                ? Nc.Button(_open.Contains(rule.Id) ? "Hide the files" : "Show the files", "ghost sm")
                : Nc.Button(_open.Contains(rule.Id) ? "Hide the list" : "Show the list", "ghost sm");
            more.HorizontalAlignment = HorizontalAlignment.Left;
            more.Click += (_, _) =>
            {
                if (!_open.Remove(rule.Id))
                {
                    _open.Add(rule.Id);
                }
                Render();
            };
            if (rule.Category == CleanupCategory.LargeFiles && rule.FindsFiles && _request.FindCopies is { } findCopies)
            {
                // copies of large files are found by their size first: fast
                var copies = Nc.Button("Look for copies", "ghost sm");
                ToolTip.SetTip(copies, L.T("Duplicate files over the home folder, the files of this size and up."));
                copies.Click += (_, _) => findCopies([_request.Environment.Home], _request.Environment.LargeFileSize);
                texts.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { more, copies } });
            }
            else
            {
                texts.Children.Add(more);
            }
            if (_open.Contains(rule.Id))
            {
                texts.Children.Add(Items(finding));
            }
        }
        return row;
    }

    private static TextBlock Warning(string text)
    {
        var block = new TextBlock { Text = text, Classes = { "nc-hint", "noloc" }, TextWrapping = TextWrapping.Wrap };
        block[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcWarnBrush");
        return block;
    }

    /// <summary>The largest items of a finding; a click shows one in the panel.</summary>
    private StackPanel Items(CleanupFinding finding)
    {
        // every item of a list picked one by one has its switch (up to a bound)
        var shown = finding.Rule.PicksItems ? 500 : 30;
        var stack = new StackPanel { Spacing = 1, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var item in finding.Items.OrderByDescending(i => i.Size).Take(shown))
        {
            if (item.Path.Length == 0)
            {
                // what a program removes (a driver package, a snapshot): told, not shown in the panel
                stack.Children.Add(new DockPanel
                {
                    Margin = new Thickness(10, 3),
                    Children =
                    {
                        new TextBlock { Text = item.Size > 0 ? SizeFormatter.Human(item.Size) : string.Empty, Classes = { "noloc", "nc-meta" }, [DockPanel.DockProperty] = Dock.Right, Margin = new Thickness(10, 0, 0, 0) },
                        new TextBlock { Text = L.T(item.Label ?? string.Empty), Classes = { "noloc" }, TextTrimming = TextTrimming.CharacterEllipsis },
                    },
                });
                continue;
            }
            var link = new Button
            {
                [DockPanel.DockProperty] = Dock.Left,
                Classes = { "nc", "ghost", "sm" },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = new DockPanel
                {
                    Children =
                    {
                        new TextBlock { Text = SizeFormatter.Human(item.Size), Classes = { "noloc", "nc-meta" }, [DockPanel.DockProperty] = Dock.Right, Margin = new Thickness(10, 0, 0, 0) },
                        new TextBlock { Text = item.Label ?? item.Path, Classes = { "noloc" }, TextTrimming = TextTrimming.PathSegmentEllipsis },
                    },
                },
            };
            ToolTip.SetTip(link, item.Path);
            link.Click += async (_, _) => await ShowAsync(item);
            if (!finding.Rule.PicksItems)
            {
                stack.Children.Add(link);
                continue;
            }
            var pick = new CheckBox { IsChecked = !_left.Contains(item.Path), IsEnabled = _cts is null, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            pick.Classes.Add("nc-switch");
            Avalonia.Automation.AutomationProperties.SetName(pick, item.Path);
            pick.IsCheckedChanged += (_, _) => Leave(item.Path, pick.IsChecked != true);
            DockPanel.SetDock(pick, Dock.Right);
            stack.Children.Add(new DockPanel { LastChildFill = true, Children = { pick, link } });
        }
        if (finding.Items.Count > shown)
        {
            stack.Children.Add(new TextBlock
            {
                Text = F("… and {0} more", finding.Items.Count - shown),
                Classes = { "nc-hint", "noloc" },
            });
        }
        return stack;
    }

    private Task ShowAsync(CleanupItem item)
    {
        var path = VfsPath.Local(item.Path);
        return _request.GoToFile(new VfsEntry { Name = path.Name, Path = path, IsDirectory = item.IsDirectory, Size = item.Size, LastWriteTime = item.LastWriteTime });
    }

    /// <summary>The findings switched on that can be cleaned now.</summary>
    private List<CleanupFinding> Chosen() =>
        [.. _rules.Where(r => _findings.TryGetValue(r.Id, out var f) && !f.IsEmpty && IsChosen(r.Id)).Select(r => Picked(_findings[r.Id])).Where(f => f.Items.Count > 0)];

    /// <summary>A finding without the items the user switched off.</summary>
    private CleanupFinding Picked(CleanupFinding finding) =>
        finding.Rule.PicksItems && finding.Items.Any(i => _left.Contains(i.Path)) ? finding with { Items = [.. finding.Items.Where(i => !_left.Contains(i.Path))] } : finding;

    private void Update()
    {
        var chosen = Chosen();
        var total = _findings.Values.Where(f => !f.IsEmpty).Sum(f => f.Size);
        _headline.Text = _cts is not null && _findings.Count < _rules.Count && _job is null
            ? L.T("Looking for files to clean…")
            : F("{0} can be freed", SizeFormatter.Human(total));
        var asking = _answer is not null;
        _clean.IsVisible = !asking && _cts is null;
        _clean.IsEnabled = chosen.Count > 0;
        _clean.Content = new TextBlock
        {
            Text = chosen.Count > 0 ? F("Clean {0}", SizeFormatter.Human(chosen.Sum(f => f.Size))) : L.T("Clean"),
            Classes = { "noloc" },
        };
        _stop.IsVisible = !asking && _cts is not null;
        _scan.IsEnabled = _cts is null && !asking;
        _keep.IsVisible = _yes.IsVisible = asking;
        foreach (var (id, check) in _switches)
        {
            check.IsEnabled = _cts is null && !asking && _findings.TryGetValue(id, out var f) && !f.IsEmpty;
        }
        UpdateGroups(chosen);
    }

    /// <summary>Each group's switch (on, off, or in the middle), what it found and what will be deleted of it.</summary>
    private void UpdateGroups(List<CleanupFinding> chosen)
    {
        _settingGroup = true;
        try
        {
            foreach (var (category, group) in _groups)
            {
                var cleanable = group.Rules.Where(id => _findings.TryGetValue(id, out var f) && !f.IsEmpty).ToList();
                var on = cleanable.Count(IsChosen);
                group.Switch.IsChecked = on == 0 ? false : on == cleanable.Count ? true : null;
                group.Switch.IsEnabled = cleanable.Count > 0 && _cts is null && _answer is null;
                var found = group.Rules.Where(id => _findings.TryGetValue(id, out var f) && !f.IsEmpty).Sum(id => _findings[id].Size);
                group.Found.Text = SizeFormatter.Human(found);
                var toDelete = chosen.Where(f => f.Rule.Category == category).Sum(f => f.Size);
                group.Chosen.Text = F("To delete in this group: {0}", SizeFormatter.Human(toDelete));
                group.Panel.Summary = toDelete > 0 ? F("{0} chosen", SizeFormatter.Human(toDelete)) : L.T("nothing chosen");
            }
        }
        finally
        {
            _settingGroup = false;
        }
    }

    // ---------------------------------------------------------------- progress

    /// <summary>The cleaning's progress over everything chosen: finished parts plus the running delete's share.</summary>
    private void ShowProgress()
    {
        if (_cleanTotal <= 0)
        {
            return;
        }
        var running = _job is { } job ? (long)(job.Progress.Snapshot().Fraction * _jobBytes) : 0;
        var done = Math.Min(_cleanTotal, _cleanDone + running);
        _progress.Value = (double)done / _cleanTotal;
        _progressText = F("{0} of {1}", SizeFormatter.Human(done), SizeFormatter.Human(_cleanTotal));
        _status.Text = string.IsNullOrEmpty(_stepText) ? _progressText : _stepText + " " + _progressText;
    }

    private long _jobBytes;
    private string _stepText = string.Empty;
    private string _progressText = string.Empty;

    /// <summary>A step of the cleaning begins (its text before the progress).</summary>
    private void Step(string text)
    {
        _stepText = text;
        ShowProgress();
    }

    /// <summary>The cleaning's progress (tests): 0 to 1.</summary>
    internal double ProgressValue => _progress.Value;

    internal bool ProgressShown => _progress.IsVisible;

    // ---------------------------------------------------------------- history

    /// <summary>The history's list is shown (tests).</summary>
    public bool HistoryShown => _history.IsVisible;

    /// <summary>The lines of the history's list, the newest first (tests).</summary>
    public IReadOnlyList<string> HistoryLines => [.. _history.Children.OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];

    /// <summary>The line of the last cleaning (tests).</summary>
    public string LastRunText => _last.Text ?? string.Empty;

    /// <summary>The line of the last cleaning, with the bytes freed in the last 30 days.</summary>
    private void ShowLastRun()
    {
        var history = _request.Options.History;
        _showHistory.IsVisible = history.Count > 0;
        if (history.Count == 0)
        {
            _last.Text = L.T("Not cleaned yet.");
            _history.IsVisible = false;
            return;
        }
        var last = history[^1];
        var month = _request.Options.FreedSince(DateTime.Now.AddDays(-30));
        _last.Text = F("Last cleaned {0}: {1} freed ({2}). In the last 30 days: {3}.",
            When(last.Time), SizeFormatter.Human(last.Freed), KindText(last.Kind), SizeFormatter.Human(month));
        if (_history.IsVisible)
        {
            FillHistory();
        }
    }

    /// <summary>Shows or hides the list of the last cleanings.</summary>
    public void ShowHistory(bool show)
    {
        _history.IsVisible = show && _request.Options.History.Count > 0;
        if (_history.IsVisible)
        {
            FillHistory();
        }
    }

    private void FillHistory()
    {
        _history.Children.Clear();
        foreach (var run in Enumerable.Reverse(_request.Options.History))
        {
            _history.Children.Add(new TextBlock
            {
                Classes = { "nc-meta", "noloc" },
                Text = string.Join(" · ", When(run.Time), SizeFormatter.Human(run.Freed), KindText(run.Kind)),
            });
        }
    }

    private static string When(DateTime time) => time.ToString("g", CultureInfo.CurrentCulture);

    private static string KindText(CleanupRunKind kind) => kind switch
    {
        CleanupRunKind.ByItself => L.T("by itself"),
        CleanupRunKind.WhileClosed => L.T("while the program was closed"),
        _ => L.T("by hand"),
    };

    /// <summary>The free and total bytes of the home folder's disk instead of the machine's (documentation screenshots).</summary>
    internal static (long Free, long Total)? FreeSpaceOverride { get; set; }

    private void ShowFreeSpace()
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(_request.Environment.Home) ?? "/");
            var (free, total) = FreeSpaceOverride ?? (drive.AvailableFreeSpace, drive.TotalSize);
            _free.Text = _request.Environment.Os == CleanupOs.Windows
                ? F("{0} free of {1} on {2}", SizeFormatter.Human(free), SizeFormatter.Human(total), drive.Name)
                : F("{0} free of {1}", SizeFormatter.Human(free), SizeFormatter.Human(total));
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            _free.Text = string.Empty;
        }
    }

#pragma warning disable CA1863 // the pattern is the translation of the running language
    /// <summary>A text of the language files with its holes filled.</summary>
    private static string F(string pattern, params object[] values) => string.Format(CultureInfo.CurrentCulture, L.T(pattern), values);
#pragma warning restore CA1863

    // ---------------------------------------------------------------- cleaning

    /// <summary>
    /// Asks inline, then deletes what is switched on: one job for the files deleted for good, one for those going to the
    /// trash (each undone with Ctrl+Z as far as the trash allows), the trash emptied; then the rules are measured again.
    /// </summary>
    public async Task CleanAsync()
    {
        var chosen = Chosen();
        if (chosen.Count == 0 || _cts is not null)
        {
            return;
        }
        var total = chosen.Sum(f => f.Size);
        if (Confirm)
        {
            var toTrash = chosen.Where(f => f.Rule.Delete == CleanupDelete.Trash && _request.Trash is not null).Sum(f => f.Size);
            _status.Text = toTrash > 0
                ? F("Clean {0}? {1} of it goes to the trash; the rest is deleted for good.", SizeFormatter.Human(total), SizeFormatter.Human(toTrash))
                : F("Delete {0} for good? Caches and temp files cannot come back, but the programs make them again.", SizeFormatter.Human(total));
            if (chosen.Any(f => f.Rule.Scope == CleanupScope.System))
            {
                _status.Text += " " + L.T("The system's files need administrator rights: the system asks for them once.");
            }
            _answer = new TaskCompletionSource<bool>();
            Update();
            _keep.Focus();
            var yes = await _answer.Task;
            _answer = null;
            _status.Text = string.Empty;
            Update();
            if (!yes || _released)
            {
                return;
            }
        }

        _cts = new CancellationTokenSource();
        _cleanTotal = total;
        _cleanDone = 0;
        _stepText = string.Empty;
        _progress.Value = 0;
        _progress.IsVisible = true;
        _progressTimer.Start();
        Update();
        try
        {
            var notes = new List<string>();
            foreach (var group in chosen.Where(f => f.Rule.FindsFiles && f.Rule.Scope == CleanupScope.User).GroupBy(f => f.Rule.Delete == CleanupDelete.Trash && _request.Trash is not null))
            {
                _cts.Token.ThrowIfCancellationRequested();
                var entries = group.SelectMany(f => f.Items).Select(item =>
                {
                    var path = VfsPath.Local(item.Path);
                    return new VfsEntry { Name = path.Name, Path = path, IsDirectory = item.IsDirectory, Size = item.Size, LastWriteTime = item.LastWriteTime };
                }).ToList();
                _jobBytes = group.Sum(f => f.Size);
                _job = new DeleteJob(_request.Registry, entries, group.Key ? _request.Trash : null);
                Step(L.T(group.Key ? "Moving to the trash…" : "Deleting…"));
                await Task.Run(_job.RunAsync);
                _request.JobDone?.Invoke(_job);
                _job = null;
                _cleanDone += _jobBytes;
                ShowProgress();
            }
            if (chosen.Any(f => f.Rule is TrashRule) && _request.EmptyTrash is { } empty && !_cts.IsCancellationRequested)
            {
                Step(L.T("Emptying the trash…"));
                await empty();
                _cleanDone += chosen.Where(f => f.Rule is TrashRule).Sum(f => f.Size);
                ShowProgress();
            }
            var problems = 0;
            foreach (var finding in chosen.Where(f => f.Rule is CommandRule && f.Rule.Scope == CleanupScope.User))
            {
                _cts.Token.ThrowIfCancellationRequested();
                Step(L.T(finding.Rule.Name));
                problems += (await finding.Rule.CleanAsync(_request.Environment, finding, _cts.Token)).Count;
                _cleanDone += finding.Size;
                ShowProgress();
            }
            var system = chosen.Where(f => f.Rule.Scope == CleanupScope.System).Select(f => f.Rule.Id).ToList();
            if (system.Count > 0 && _request.Elevate is { } elevate && !_cts.IsCancellationRequested)
            {
                Step(L.T("Cleaning the system's files…"));
                var errors = await elevate(system);
                _cleanDone += chosen.Where(f => f.Rule.Scope == CleanupScope.System).Sum(f => f.Size);
                ShowProgress();
                if (errors is null)
                {
                    notes.Add(L.T("Administrator rights were not given: the system's files stay."));
                }
                else
                {
                    problems += errors.Count;
                }
            }
            if (problems > 0)
            {
                notes.Add(problems == 1 ? L.T("1 item could not be removed.") : F("{0} items could not be removed.", problems));
            }
            _progressTimer.Stop();
            _progress.Value = 1;
            _status.Text = L.T("Measuring again…");
            var again = await CleanupScanner.ScanAsync([.. chosen.Select(f => f.Rule)], _request.Environment, null, CancellationToken.None);
            foreach (var finding in again)
            {
                _findings[finding.Rule.Id] = finding;
            }
            Freed = Math.Max(0, total - again.Sum(f => Picked(f).Size)); // what was left out is still there
            if (problems == 0 && again.Any(f => f.Size > 0 && f.Rule.Scope == CleanupScope.User))
            {
                notes.Add(L.T("Files in use were left."));
            }
            _status.Text = string.Join(" ", [F("{0} freed.", SizeFormatter.Human(Freed)), .. notes]);
            var run = new CleanupRun(DateTime.Now, Freed, CleanupRunKind.ByHand);
            _request.Options.AddRun(run);
            _request.Cleaned?.Invoke(run);
            ShowLastRun();
        }
        catch (OperationCanceledException)
        {
            _status.Text = L.T("Stopped.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _status.Text = ex.Message;
        }
        finally
        {
            _progressTimer.Stop();
            _progress.IsVisible = false;
            _cleanTotal = 0;
            _job = null;
            _cts.Dispose();
            _cts = null;
            ShowFreeSpace();
            Render();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
        {
            return;
        }
        if (e.Key == Key.F5 && _cts is null && _answer is null)
        {
            _ = ScanAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (_answer is not null)
            {
                _answer.TrySetResult(false);
            }
            else if (_cts is not null)
            {
                Stop();
            }
            else
            {
                CloseRequested?.Invoke(this, EventArgs.Empty);
            }
            e.Handled = true;
        }
    }
}
