using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NextCommander.App.Services;
using NextCommander.Core.Ai;

namespace NextCommander.App.Views.Dialogs;

/// <summary>
/// A theme from a description (user's request, 5 December 2026): the side panel's box asks the AI for the colors
/// (<see cref="AiTasks.DescribeTheme"/>); they are put into the editor, colors that fail the readability checks are moved
/// toward black or white until they pass, and the preview shows the result. Nothing is saved until Save; "Undo" takes
/// the colors from before.
/// </summary>
public sealed partial class ThemeEditorDialog
{
    /// <summary>Makes a theme from a description (set by the main window while the AI features are on; null: off).</summary>
    public static Func<string, IReadOnlyList<(string Key, string Description)>, Task<ThemeSuggestion?>>? AskAi { get; set; }

    private readonly TextBox _describe = new()
    {
        PlaceholderText = "e.g. navy, high-contrast dark theme",
        TextWrapping = TextWrapping.Wrap,
        AcceptsReturn = false,
        MinHeight = 56,
        Classes = { "noloc" },
    };

    private readonly TextBlock _aiStatus = new() { FontSize = 12, Opacity = 0.75, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Classes = { "noloc" } };
    private readonly Button _aiUndo = new() { Content = "Undo", IsVisible = false, Padding = new Thickness(10, 2), Margin = new Thickness(8, 0, 0, 0) };
    private readonly Button _aiCreate = new() { Content = "Create", Padding = new Thickness(12, 3) };
    private (string Base, Dictionary<string, string> Colors, string? Name)? _beforeAi;

    /// <summary>The AI's note on the theme it made, and what was fixed (tests).</summary>
    public string AiStatus => _aiStatus.Text ?? string.Empty;

    private void AddAiSection(StackPanel side)
    {
        if (AskAi is null)
        {
            return;
        }
        _describe.KeyDown += async (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true; // not Save
                await CreateFromDescriptionAsync(_describe.Text ?? string.Empty);
            }
        };
        _aiCreate.Click += async (_, _) => await CreateFromDescriptionAsync(_describe.Text ?? string.Empty);
        _aiUndo.Click += (_, _) => UndoAiTheme();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.AddRange([_aiCreate, _aiUndo]);
        // at the top of the side: seen first
        _aiStatus.Margin = new Thickness(0, 6, 0, 22);
        side.Children.InsertRange(0, [
            SideTitle("Describe a theme (AI)"),
            SideText("The AI picks the colors; hard-to-read ones are fixed, the preview shows them. Only the description and the names of the areas are sent."),
            _describe, buttons, _aiStatus,
        ]);
    }

    /// <summary>Asks the AI for a theme and puts it into the editor (readability fixed).</summary>
    public async Task CreateFromDescriptionAsync(string description)
    {
        if (AskAi is not { } ask || string.IsNullOrWhiteSpace(description))
        {
            return;
        }
        _aiCreate.IsEnabled = false;
        _aiStatus.Text = Core.Localization.Localizer.T("Asking the AI...");
        ThemeSuggestion? theme;
        try
        {
            theme = await ask(description, [.. ColorThemes.Keys.Select(k => (k.Key, k.Description))]);
        }
        finally
        {
            _aiCreate.IsEnabled = true;
        }
        if (theme is null)
        {
            _aiStatus.Text = string.Empty;
            return;
        }
        _beforeAi = (_theme.Base, new Dictionary<string, string>(_theme.Colors, StringComparer.OrdinalIgnoreCase), _name.Text);
        _theme.Colors.Clear();
        SetLook(theme.Dark);
        foreach (var (key, color) in theme.Colors)
        {
            _theme.Colors[key] = color;
        }
        LeaveDefaultsToTheLook();
        var fixedCount = FixReadability();
        if (theme.Name.Length > 0 && (string.IsNullOrWhiteSpace(_name.Text) || _name.Text == "My theme"))
        {
            _name.Text = theme.Name;
        }
        SyncPickers();
        Refresh();
        var (passed, total) = ContrastChecks;
        _aiStatus.Text = theme.Reply
            + (fixedCount > 0 ? (theme.Reply.Length > 0 ? " " : string.Empty) + Core.Localization.Localizer.T($"{fixedCount} colors were made easier to read.") : string.Empty)
            + " " + Core.Localization.Localizer.T($"Readability: {passed} of {total} checks passed.");
        _aiUndo.IsVisible = true;
    }

    /// <summary>The colors from before the AI's theme.</summary>
    private void UndoAiTheme()
    {
        if (_beforeAi is not { } before)
        {
            return;
        }
        _theme.Colors.Clear();
        foreach (var (key, color) in before.Colors)
        {
            _theme.Colors[key] = color;
        }
        SetLook(string.Equals(before.Base, "Dark", StringComparison.OrdinalIgnoreCase));
        _name.Text = before.Name;
        _beforeAi = null;
        _aiUndo.IsVisible = false;
        _aiStatus.Text = string.Empty;
        SyncPickers();
        Refresh();
    }

    /// <summary>
    /// Every readability check that fails: the text color moved step by step toward white or black (whichever stands out
    /// more from its background) until it passes. How many colors changed.
    /// </summary>
    private int FixReadability()
    {
        var changed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, on, minimum) in s_checks)
        {
            if (Contrast(key, on) is not { } ratio || ratio >= minimum || Effective(key) is not { } start)
            {
                continue;
            }
            var background = Seen(on);
            var target = Ratio(Colors.White, background) >= Ratio(Colors.Black, background) ? Colors.White : Colors.Black;
            for (var step = 1; step <= 10; step++)
            {
                var t = step / 10.0;
                var color = Color.FromRgb((byte)(start.R + (target.R - start.R) * t), (byte)(start.G + (target.G - start.G) * t), (byte)(start.B + (target.B - start.B) * t));
                _theme.Colors[key] = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
                if (Contrast(key, on) >= minimum)
                {
                    break;
                }
            }
            changed.Add(key);
        }
        return changed.Count;
    }

    /// <summary>The rows' pickers show the colors in effect (after many colors changed at once).</summary>
    private void SyncPickers()
    {
        _syncing = true;
        foreach (var (key, picker) in _pickerOf)
        {
            picker.Color = Effective(key) ?? Colors.Gray;
        }
        _syncing = false;
    }
}
