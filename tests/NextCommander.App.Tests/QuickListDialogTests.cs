using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The quick list in the Add to pool look (user's request, 12 December 2026): search, keys, actions, translations.</summary>
[Collection("Appearance")]
public sealed class QuickListDialogTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        NextCommander.Core.Localization.Localizer.Current = null;
        UiLocalization.Untranslated = null;
        App.ApplyColorTheme(null);
        _fx.Dispose();
    }

    private static readonly QuickListItem[] s_items =
    [
        new("Documents", @"~/Documents", 1), new("Downloads", "~/Downloads", 2), new("Projects", "~/Projects/NextCommander", 3),
        new("Pictures", null, 4), new("Music", "~/Music", 5),
    ];

    private async Task<QuickListDialog> ShowAsync(IReadOnlyList<string>? actions = null)
    {
        await _fx.OpenAsync();
        var dialog = new QuickListDialog("Workspaces", s_items, actions);
        _fx.Track(dialog);
        dialog.Show();
        await SettleAsync(4);
        return dialog;
    }

    private static void Press(Window w, Key key)
    {
        w.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private static List<string> Texts(Control root) => [.. root.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];

    [AvaloniaFact]
    public async Task Typing_filters_the_keys_move_and_enter_chooses()
    {
        var dialog = await ShowAsync();
        Assert.Equal(5, dialog.Shown.Count);
        Assert.Equal("5 items", dialog.CountText);
        Assert.Contains("Workspaces", Texts(dialog));

        dialog.Filter.Text = "pro"; // the text or the detail
        await SettleAsync(2);
        Assert.Equal(["Projects"], dialog.Shown.Select(i => i.Text));
        Assert.Equal("1 of 5", dialog.CountText);

        dialog.Filter.Text = "c*s"; // * and ? allowed
        await SettleAsync(2);
        Assert.Equal(["Documents", "Projects", "Pictures"], dialog.Shown.Select(i => i.Text));
        dialog.Filter.Focus();
        Press(dialog, Key.Down);
        Press(dialog, Key.Down);
        Assert.Equal(2, dialog.Active);
        Press(dialog, Key.Up);
        Press(dialog, Key.Enter);
        Assert.Equal(new QuickListResult(s_items[2], -1), dialog.Result);
    }

    [AvaloniaFact]
    public async Task An_action_button_answers_with_its_index_and_escape_empties_then_closes()
    {
        var dialog = await ShowAsync(["Delete"]);
        var delete = dialog.GetLogicalDescendants().OfType<Button>().Single(b => NextCommander.App.Services.Design.Nc.TextOf(b) == "Delete");
        delete.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(new QuickListResult(s_items[0], 0), dialog.Result);

        var other = await ShowAsync();
        other.Filter.Text = "zzz";
        await SettleAsync(2);
        Assert.Empty(other.Shown);
        Assert.Contains("No matches", Texts(other));
        other.Filter.Focus();
        Press(other, Key.Enter); // nothing to choose
        Assert.Null(other.Result);
        Press(other, Key.Escape);
        Assert.Equal(string.Empty, other.Filter.Text);
        Assert.True(other.IsVisible);
        Press(other, Key.Escape);
        Assert.False(other.IsVisible);
    }

    [AvaloniaFact]
    public async Task It_is_translated_in_both_themes()
    {
        await _fx.OpenAsync();
        var shots = Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR");
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        UiLocalization.Install();
        var turkish = UiLocalization.Read("tr")!;
        foreach (var (theme, language) in new[] { ((string?)null, "en"), ("dark", "tr"), ((string?)null, "tr") })
        {
            App.ApplyColorTheme(theme);
            NextCommander.Core.Localization.Localizer.Current = language == "tr" ? turkish : null;
            UiLocalization.Untranslated = language == "tr" ? t => missing.Add(t) : null;
            foreach (var step in new[] { "list", "search", "empty" })
            {
                var dialog = new QuickListDialog("Encoding", s_items, ["Delete"]);
                _fx.Track(dialog);
                dialog.Show();
                await SettleAsync(4);
                dialog.Filter.Text = step switch { "search" => "o", "empty" => "zzz", _ => string.Empty };
                await SettleAsync(4);
                if (shots is { Length: > 0 })
                {
                    Directory.CreateDirectory(shots);
                    dialog.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, $"quick-list-{step}-{theme ?? "light"}-{language}.png"));
                }
                dialog.Close();
            }
            UiLocalization.Untranslated = null;
        }
        NextCommander.Core.Localization.Localizer.Current = null;
        string[] data = ["Documents", "Downloads", "Projects", "Pictures", "Music", "~/Documents", "~/Downloads", "~/Projects/NextCommander", "~/Music",
            "o", "zzz", "esc", "↑", "↓", "↵", "D", "P", "M"];
        var untranslated = missing.Where(t => !data.Contains(t) && t.Any(char.IsLetter)).ToList();
        Assert.True(untranslated.Count == 0, "Untranslated: " + string.Join(" | ", untranslated));
    }

    [AvaloniaFact]
    public async Task A_searching_list_shows_the_rows_of_the_last_text_typed()
    {
        await _fx.OpenAsync();
        var asked = new List<string>();
        var dialog = new QuickListDialog("Quick open", [new("recent.txt", "~/", 0)], ["Open"], async (text, ct) =>
        {
            asked.Add(text);
            await Task.Yield();
            return [.. Enumerable.Range(1, text.Length).Select(i => new QuickListItem($"{text}{i}.txt", "~/", i))];
        });
        _fx.Track(dialog);
        dialog.Show();
        await SettleAsync(4);
        Assert.Equal(["recent.txt"], dialog.Shown.Select(r => r.Text)); // the empty box: the given rows

        var done = 0;
        dialog.SearchDone += () => done++;
        dialog.Filter.Text = "a";
        dialog.Filter.Text = "ab"; // the first question is cancelled before it is asked
        await WaitUntilAsync(() => done > 0);
        Assert.Equal(["ab"], asked);
        Assert.Equal(["ab1.txt", "ab2.txt"], dialog.Shown.Select(r => r.Text));
        Assert.Equal("2 items", dialog.CountText);

        Press(dialog, Key.Down);
        Press(dialog, Key.Enter);
        Assert.Equal(2, dialog.Result?.Item.Value);
        Assert.Equal(-1, dialog.Result?.Action);
    }
}
