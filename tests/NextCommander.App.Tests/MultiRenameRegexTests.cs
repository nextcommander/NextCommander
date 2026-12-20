using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Rename;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The live regex helper of the multi-rename tool: marked matches and groups, the legend, invalid patterns, the ready-made patterns.</summary>
public sealed class MultiRenameRegexTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private async Task<MultiRenameWindow> OpenAsync(params string[] names)
    {
        var (_, vm) = await _fx.OpenAsync();
        var dir = _fx.L("regex");
        Directory.CreateDirectory(dir);
        foreach (var name in names)
        {
            File.WriteAllText(Path.Combine(dir, name), "x");
        }
        var folder = VfsPath.Local(dir);
        var entries = (await vm.Tools.Registry.Resolve(folder).ListAsync(folder, CancellationToken.None))
            .Where(e => !e.IsDirectory).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
        var window = _fx.Track(new MultiRenameWindow(entries, vm.Tools, () => Task.CompletedTask));
        window.Show();
        await SettleAsync(4);
        return window;
    }

    private static object? Brush(Window window, string key) =>
        window.TryFindResource(key, window.ActualThemeVariant, out var value) ? value : null;

    private static TextBox SearchBox(MultiRenameWindow window) =>
        window.GetVisualDescendants().OfType<TextBox>().Single(b => b.PlaceholderText == "Text, or a|b for several");

    [AvaloniaFact]
    public async Task Regex_preview_marks_groups_and_refuses_an_invalid_pattern()
    {
        var window = await OpenAsync("Queen - Innuendo.mp3", "notes.txt");
        window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
            .Single(t => t.Content as string == "Regex")
            .IsChecked = true;
        var search = SearchBox(window);
        search.Text = "(\\w+) - (\\w+)";
        window.GetVisualDescendants().OfType<TextBox>().Single(b => b.PlaceholderText == "Leave empty to remove").Text = "$2 - $1";
        await SettleAsync(4);

        var row = window.Rows.Single(r => r.OldName == "Queen - Innuendo.mp3");
        Assert.Equal("Innuendo - Queen.mp3", row.NewName);
        Assert.Equal<RegexRun>([new("Queen", 1), new(" - ", 0), new("Innuendo", 2), new(".mp3", -1)], row.OldRuns!);
        Assert.Equal<RegexRun>([new("notes", -1), new(".txt", -1)], window.Rows.Single(r => r.OldName == "notes.txt").OldRuns!);

        // the preview draws the runs: the groups in their own colors, the rest of the match in the accent
        var cell = window.GetVisualDescendants().OfType<TextBlock>()
            .First(b => b.Inlines is { Count: > 0 } inlines && string.Concat(inlines.OfType<Run>().Select(r => r.Text)) == "Queen - Innuendo.mp3");
        var runs = cell.Inlines!.OfType<Run>().ToList();
        Assert.Equal(4, runs.Count);
        Assert.Equal(Brush(window, "NcGroup1Brush"), runs[0].Background);
        Assert.Equal(Brush(window, "NcAccentSoftBrush"), runs[1].Background);
        Assert.Equal(Brush(window, "NcGroup2Brush"), runs[2].Background);
        Assert.Null(runs[3].Background);

        // the legend: what each group captured in the first file
        var legend = window.GroupLegend.Children.OfType<StackPanel>().ToList();
        Assert.True(window.GroupLegend.IsVisible);
        Assert.Equal(["$1", "$2"], legend.Select(l => (string)l.Tag!));
        Assert.Contains(legend[0].GetLogicalChildrenText(), t => t.Contains("Queen", StringComparison.Ordinal));
        Assert.True(window.CanRename);
        Assert.Null(window.PatternError);

        // an invalid pattern: the box red with the parser's message, the names unchanged, nothing to rename
        search.Text = "(\\w+ - (\\w+)";
        await SettleAsync(4);
        Assert.NotNull(window.PatternError);
        Assert.Equal(window.PatternError, ToolTip.GetTip(search));
        Assert.Contains(search.GetVisualAncestors().OfType<Border>(), b => b.Classes.Contains("nc-combo") && b.Classes.Contains("err"));
        Assert.All(window.Rows, r => Assert.Equal(r.OldName, r.NewName));
        Assert.False(window.CanRename);
        Assert.False(window.GroupLegend.IsVisible);
        Assert.StartsWith("Regex error", window.StatusText, StringComparison.Ordinal);

        // fixed again
        search.Text = "(\\w+) - (\\w+)";
        await SettleAsync(4);
        Assert.Null(window.PatternError);
        Assert.True(window.CanRename);
    }

    [AvaloniaFact]
    public async Task A_ready_made_pattern_fills_find_and_replace()
    {
        var window = await OpenAsync("IMG_1234.jpg", "beachTrip.jpg");
        Assert.NotNull(window.PatternsMenu);
        Assert.Equal(RenamePatterns.All.Count, window.PatternsMenu!.Items.Count);

        window.ApplyPattern(RenamePatterns.All.Single(p => p.Id == "photo"));
        await SettleAsync(2);
        Assert.True(window.Options.SearchIsRegex);
        Assert.Contains("photo 1234.jpg", window.Rows.Select(r => r.NewName));
        Assert.Contains("beachTrip.jpg", window.Rows.Select(r => r.NewName));

        // a click on the menu item does the same
        var camel = window.PatternsMenu.Items.OfType<MenuItem>().ElementAt(RenamePatterns.All.ToList().FindIndex(p => p.Id == "camel"));
        camel.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        await SettleAsync(2);
        Assert.Contains("beach Trip.jpg", window.Rows.Select(r => r.NewName));
        Assert.Contains(Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(MultiRenameWindow.ReplaceHelp()).OfType<TextBlock>(), t => t.Text == "${name}");
    }
}

internal static class LegendText
{
    public static IEnumerable<string> GetLogicalChildrenText(this StackPanel panel) =>
        panel.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty);
}
