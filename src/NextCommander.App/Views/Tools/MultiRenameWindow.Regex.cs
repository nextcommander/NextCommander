using System.Globalization;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using NextCommander.App.Services;
using NextCommander.App.Services.Design;
using NextCommander.Core.Localization;
using NextCommander.Core.Rename;

namespace NextCommander.App.Views.Tools;

/// <summary>
/// The live regex helper (user's request, 20 December 2026): while Regex is on the preview marks the matches of every
/// current name in the accent color and its capture groups in soft colors of their own, a legend under the search box
/// shows what each group captured in the selected (else the first) file, an invalid pattern marks the box red with the
/// parser's message; the Patterns menu fills in ready-made patterns, the "?" of the replacement lists what it can hold.
/// </summary>
public sealed partial class MultiRenameWindow
{
    /// <summary>The colors of the groups, in the legend's order (repeated after the last).</summary>
    private static readonly string[] s_groupBrushes = ["NcGroup1Brush", "NcGroup2Brush", "NcGroup3Brush", "NcGroup4Brush"];

    private readonly WrapPanel _groupLegend = new() { IsVisible = false };
    private Border _searchBox = new();
    private Regex? _regexShown;
    private string? _patternError;
    private readonly Dictionary<MenuItem, string> _patternIcons = [];

    /// <summary>The parser's message of the pattern typed, or null when it is valid (tests).</summary>
    public string? PatternError => _patternError;

    /// <summary>Whether Rename can be pressed (tests).</summary>
    public bool CanRename => _run.IsEnabled;

    /// <summary>The legend under the search box: each group with what it captured (tests).</summary>
    public WrapPanel GroupLegend => _groupLegend;

    /// <summary>The Patterns menu (tests).</summary>
    public MenuFlyout? PatternsMenu { get; private set; }

    /// <summary>The brush key of the n-th group (1, 2 …) of the legend and the preview.</summary>
    public static string GroupBrush(int index) => s_groupBrushes[(Math.Max(1, index) - 1) % s_groupBrushes.Length];

    /// <summary>Checks the regex of <paramref name="options"/>; false (and the box marked) when it cannot be read.</summary>
    private bool CheckPattern(MultiRenameOptions options, out Regex? regex)
    {
        regex = null;
        _patternError = null;
        if (options.SearchIsRegex && !string.IsNullOrEmpty(options.Search)
            && !RenameRegex.TryCreate(options.Search, options.SearchCaseSensitive, out regex, out _patternError))
        {
            _searchBox.Classes.Set("err", true);
            ToolTip.SetTip(_search, _patternError);
            _findError.Text = Localizer.T("Regex is not valid");
            ShowLegend(null);
            return false;
        }
        _searchBox.Classes.Set("err", false);
        ToolTip.SetTip(_search, null);
        _findError.Text = null;
        return true;
    }

    /// <summary>The preview's rows, the current names cut into the regex's runs while there is one.</summary>
    private void FillRows(Regex? regex, MultiRenameOptions options)
    {
        Rows.Clear();
        var number = 1;
        foreach (var item in Plan)
        {
            IReadOnlyList<RegexRun>? runs = null;
            if (regex is not null)
            {
                var searched = RenameRegex.SearchedText(item.Source, options);
                var list = RenameRegex.Runs(regex, searched, options.ReplaceFirstOnly).ToList();
                if (searched.Length < item.Source.Name.Length)
                {
                    list.Add(new RegexRun(item.Source.Name[searched.Length..], -1)); // the extension, not searched
                }
                runs = list;
            }
            Rows.Add(new RenameRow(item, number++) { OldRuns = runs, Reading = item.Issue == RenameIssue.NoValue && ReadingValues });
        }
        ShowRows();
        ShowLegend(regex);
    }

    /// <summary>The legend of the groups for the selected row, else the first one.</summary>
    private void ShowLegend(Regex? regex)
    {
        _regexShown = regex;
        _groupLegend.Children.Clear();
        var groups = regex is null ? [] : RenameRegex.Groups(regex);
        var row = _list.SelectedItem as RenameRow ?? Rows.FirstOrDefault();
        if (regex is null || groups.Count == 0 || row is null)
        {
            _groupLegend.IsVisible = false;
            return;
        }
        var options = Options;
        var text = RenameRegex.SearchedText(row.Item.Source, options);
        var captures = RenameRegex.Captures(regex, text);
        var head = new TextBlock
        {
            Text = string.Format(CultureInfo.CurrentCulture, Localizer.T(captures.Count == 0 ? "No match in {0}" : "Groups in {0}:"), row.OldName),
            Classes = { "nc-hint", "noloc" },
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 220,
            Margin = new Thickness(0, 0, 8, 4),
        };
        _groupLegend.Children.Add(head);
        foreach (var capture in captures)
        {
            var label = new Border
            {
                Padding = new Thickness(5, 1),
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(0, 0, 0, 1.5),
                Child = new TextBlock { Text = capture.Group.Label, FontWeight = FontWeight.SemiBold, Classes = { "nc-mono", "noloc" }, FontSize = 12 },
            };
            label[!Border.BackgroundProperty] = new DynamicResourceExtension(GroupBrush(capture.Group.Index));
            label[!Border.BorderBrushProperty] = new DynamicResourceExtension("NcTextBrush");
            var value = new TextBlock
            {
                Text = capture.Value is null ? "—" : "\u201C" + capture.Value + "\u201D",
                Classes = { "nc-mono", "noloc" },
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 180,
            };
            _groupLegend.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                Margin = new Thickness(0, 0, 10, 4),
                Children = { label, value },
                Tag = capture.Group.Label,
            });
        }
        _groupLegend.IsVisible = true;
    }

    /// <summary>The current name of a row: plain, or with the regex's matches and groups marked.</summary>
    private static TextBlock OldNameCell(TextBlock cell, RenameRow row)
    {
        if (row.OldRuns is not { } runs || !runs.Any(r => r.Matched))
        {
            return cell;
        }
        cell.Text = null;
        cell.Inlines ??= [];
        foreach (var piece in runs)
        {
            var run = new Run(piece.Text);
            if (piece.Group == 0)
            {
                run.FontWeight = FontWeight.SemiBold;
                run[!TextElement.ForegroundProperty] = new DynamicResourceExtension("NcAccentBrush");
                run[!TextElement.BackgroundProperty] = new DynamicResourceExtension("NcAccentSoftBrush");
            }
            else if (piece.Group > 0)
            {
                run.FontWeight = FontWeight.SemiBold;
                run.TextDecorations = TextDecorations.Underline;
                run[!TextElement.ForegroundProperty] = new DynamicResourceExtension("NcTextBrush");
                run[!TextElement.BackgroundProperty] = new DynamicResourceExtension(GroupBrush(piece.Group));
            }
            cell.Inlines.Add(run);
        }
        ToolTip.SetTip(cell, row.OldName);
        return cell;
    }

    /// <summary>The Patterns drop-down of the search box: each fills Find and Replace and turns Regex on.</summary>
    private Button PatternsButton()
    {
        var button = new Button { Content = new TextBlock { Text = "Patterns ▾" }, Classes = { "nc-tail" } };
        Avalonia.Automation.AutomationProperties.SetName(button, "Ready-made patterns");
        ToolTip.SetTip(button, "Ready-made patterns");
        var flyout = new MenuFlyout();
        foreach (var pattern in RenamePatterns.All)
        {
            var item = new MenuItem { Header = pattern.Title };
            ToolTip.SetTip(item, new TextBlock { Text = pattern.Search + "  →  " + (pattern.Replace.Length == 0 ? "∅" : pattern.Replace), Classes = { "nc-mono", "noloc" } });
            item.Click += (_, _) => ApplyPattern(pattern);
            _patternIcons[item] = pattern.IconKey;
            flyout.Items.Add(item);
        }
        flyout.Opening += (_, _) => SetPatternIcons();
        flyout.Opened += (_, _) => SetPatternIcons();
        button.Flyout = flyout;
        PatternsMenu = flyout;
        return button;
    }

    private void SetPatternIcons()
    {
        var show = _context.Settings.ShowMenuIcons;
        foreach (var (item, key) in _patternIcons)
        {
            item.Icon = show ? MenuIcons.Create(key) : null;
        }
    }

    /// <summary>Puts a ready-made pattern into the window (the other settings stay).</summary>
    public void ApplyPattern(RenamePattern pattern)
    {
        Apply(pattern.ApplyTo(Options));
        _search.Focus();
    }

    /// <summary>The "?" of the replacement: what it can hold, as a tip and, for the keyboard, on a click.</summary>
    private static Button ReplaceHelpButton()
    {
        var button = new Button { Content = new TextBlock { Text = "?", Classes = { "noloc" } }, Classes = { "nc-tail" } };
        Avalonia.Automation.AutomationProperties.SetName(button, "What the replacement can hold");
        ToolTip.SetTip(button, ReplaceHelp());
        button.Click += (_, _) => new Flyout { Content = ReplaceHelp(), Placement = PlacementMode.BottomEdgeAlignedRight }.ShowAt(button);
        return button;
    }

    /// <summary>The help of the replacement: the references to the groups, the case escapes and the masks' placeholders.</summary>
    public static Control ReplaceHelp()
    {
        (string Code, string Text)[] lines =
        [
            ("$0", "the whole match"),
            ("$1, $2 …", "the groups by their number"),
            ("${name}", "a named group (?<name>…)"),
            ("$$", "a dollar sign"),
            (@"\U$1\E  \L$1\E", "the group in upper / lower case"),
            ("${1:000}", "the group's number padded with zeros (7 → 007)"),
            ("[N] [E] [C] [YMD] [P] …", "the placeholders of the masks: Find & replace works on the masks' result"),
        ];
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12, RowSpacing = 4, MaxWidth = 460 };
        for (var i = 0; i < lines.Length; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var code = new TextBlock { Text = lines[i].Code, Classes = { "nc-mono", "noloc" }, FontWeight = FontWeight.SemiBold };
            var text = new TextBlock { Text = lines[i].Text, TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(code, i);
            Grid.SetRow(text, i);
            Grid.SetColumn(text, 1);
            grid.Children.AddRange([code, text]);
        }
        return new StackPanel
        {
            Spacing = 8,
            Children = { new TextBlock { Text = "In the replacement (with Regex on)", FontWeight = FontWeight.SemiBold }, grid },
        };
    }
}
