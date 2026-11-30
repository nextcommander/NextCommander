using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using NextCommander.Core.Ai;
using NextCommander.Core.Localization;
using NextCommander.Core.Formatting;
using NextCommander.Core.Tools;

namespace NextCommander.App.Views.Tools;

/// <summary>
/// Build output and caches pointed out by the AI (user's request, 29 November 2026): the largest folders of the folder
/// shown (paths relative to it, sizes, file counts, dates) go to the AI, shown first; the folders it names are listed
/// with the reason and highlighted in the map. Selecting one leaves deleting to the user (to the trash, asked first).
/// </summary>
public sealed partial class DiskUsageView
{
    private readonly Button _aiFind = new() { Classes = { "tb" }, IsVisible = false };
    private readonly Border _findingsBox = new() { IsVisible = false, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(16, 8) };
    private readonly List<(UsageNode Node, CleanupFinding Finding)> _findings = [];

    /// <summary>The folders found by the last request, still in the tree (tests).</summary>
    public IReadOnlyList<(UsageNode Node, CleanupFinding Finding)> Findings => _findings;

    private void InitAi()
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        content.Children.AddRange([new Viewbox { Width = 14, Height = 14, Child = Icon("MiStar") }, new TextBlock { Text = "Find build output and caches (AI)", VerticalAlignment = VerticalAlignment.Center }]);
        _aiFind.Content = content;
        ToolTip.SetTip(_aiFind, "The largest folders (names, sizes, dates) are sent to the AI, shown first; the folders it takes for build output, caches and the like are listed here. Nothing is deleted.");
        _aiFind.Click += async (_, _) => await FindCleanupAsync();
        _aiFind.IsVisible = _request.Context.Ai is { Enabled: true };
        _findingsBox[!Border.BorderBrushProperty] = new DynamicResourceExtension("SystemControlForegroundBaseLowBrush");
        _findingsBox[!Border.BackgroundProperty] = new DynamicResourceExtension("FmToolBarBrush");
    }

    /// <summary>The largest folders under the folder shown, with paths relative to it.</summary>
    private static List<(UsageNode Node, CleanupFolder Folder)> Candidates(UsageNode view)
    {
        var all = new List<UsageNode>();
        var queue = new Queue<UsageNode>(view.Children.Where(c => c.IsDirectory));
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            all.Add(node);
            foreach (var child in node.Children.Where(c => c.IsDirectory))
            {
                queue.Enqueue(child);
            }
        }
        string Relative(UsageNode node)
        {
            var names = new List<string>();
            for (var n = node; n is not null && !ReferenceEquals(n, view); n = n.Parent)
            {
                names.Add(n.Name);
            }
            names.Reverse();
            return string.Join('/', names);
        }
        return [.. all.Where(n => n.Size > 0).OrderByDescending(n => n.Size).Take(AiTasks.CleanupFolderCount)
            .Select(n => (n, new CleanupFolder(Relative(n), n.Size, n.Files, n.LastWriteTime)))];
    }

    /// <summary>Asks the AI which of the largest folders are build output, caches and the like, and lists them.</summary>
    public async Task FindCleanupAsync()
    {
        if (_request.Context.Ai is not { } ai || ViewRoot is not { } view)
        {
            return;
        }
        var candidates = Candidates(view);
        if (candidates.Count == 0)
        {
            return;
        }
        var folders = candidates.Select(c => c.Folder).ToList();
        _aiFind.IsEnabled = false;
        try
        {
            if (await ai.AskAsync(AiTasks.FindCleanupFolders(folders, AiTasks.LanguageName(Localizer.CurrentLanguage))) is not { } answer)
            {
                return;
            }
            IReadOnlyList<CleanupFinding> found;
            try
            {
                found = AiTasks.ReadCleanupFindings(answer.Text, folders);
            }
            catch (AiException ex)
            {
                _status.Text = ex.Message;
                return;
            }
            var byPath = candidates.ToDictionary(c => c.Folder.Path, c => c.Node, StringComparer.Ordinal);
            _findings.Clear();
            _findings.AddRange(found.Select(f => (byPath[f.Path], f)).OrderByDescending(f => f.Item1.Size));
            RenderFindings(answer.UsageText);
            ApplyHighlight();
        }
        finally
        {
            _aiFind.IsEnabled = true;
        }
    }

    /// <summary>The folders found: kind, path, size, reason; a click selects one in the tree and the map.</summary>
    private void RenderFindings(string? usage = null)
    {
        var rows = new StackPanel { Spacing = 2 };
        var total = _findings.Sum(f => f.Node.Size);
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
        var hide = new Button { Content = "Hide", Classes = { "tb", "ghost" }, Height = 24, MinHeight = 24, Padding = new Thickness(8, 0), FontSize = 12 };
        hide.Click += (_, _) => ClearFindings();
        DockPanel.SetDock(hide, Dock.Right);
        var title = _findings.Count == 0
            ? Localizer.T("No folder looks like build output or a cache.")
            : Localizer.T($"Probably build output or caches: {_findings.Count} folders, {SizeFormatter.Human(total)}. Select one to see it; deleting is up to you.");
        head.Children.AddRange([hide, new TextBlock { Text = title, FontSize = 12.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }]);
        rows.Children.Add(head);
        foreach (var (node, finding) in _findings)
        {
            var kind = new Border
            {
                CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(48, 240, 160, 40)),
                Child = new TextBlock { Text = finding.Kind, FontSize = 11, Classes = { "noloc" } },
            };
            var path = new TextBlock { Text = finding.Path, FontSize = 12.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } };
            var size = new TextBlock { Text = SizeFormatter.Human(node.Size), FontSize = 12, Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } };
            var reason = new TextBlock { Text = finding.Reason, FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Classes = { "noloc" } };
            ToolTip.SetTip(reason, finding.Reason);
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,2*,Auto,3*"), ColumnSpacing = 10 };
            Grid.SetColumn(path, 1);
            Grid.SetColumn(size, 2);
            Grid.SetColumn(reason, 3);
            line.Children.AddRange([kind, path, size, reason]);
            var row = new Button { Content = line, Classes = { "tb", "ghost" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, MinHeight = 26, Height = 26, Padding = new Thickness(6, 0) };
            var target = node;
            row.Click += (_, _) => Reveal(target);
            rows.Children.Add(row);
        }
        if (usage is not null)
        {
            _status.Text = usage;
        }
        _findingsBox.Child = new ScrollViewer { Content = rows, MaxHeight = 190, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        _findingsBox.IsVisible = true;
    }

    private void ClearFindings()
    {
        _findings.Clear();
        _findingsBox.IsVisible = false;
        _findingsBox.Child = null;
        ApplyHighlight();
    }

    /// <summary>A deleted item: the findings in it go (the list stays open with the others).</summary>
    private void ForgetFindings(UsageNode deleted)
    {
        if (_findings.RemoveAll(f => IsUnder(f.Node, deleted)) > 0 && _findingsBox.IsVisible)
        {
            RenderFindings();
            ApplyHighlight();
        }
    }

    /// <summary>The map's highlight of the findings (when no type is highlighted).</summary>
    private Func<UsageNode, bool>? FindingsMatch() =>
        _findings.Count == 0 ? null : n => _findings.Any(f => IsUnder(n, f.Node));
}
