using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using NextCommander.App.Views.Dialogs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The Add to pool window (the user's template, 12 December 2026): the pools, the search, a new pool named in it.</summary>
[Collection("Appearance")]
public sealed class AddToPoolDialogTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        NextCommander.Core.Localization.Localizer.Current = null;
        Services.UiLocalization.Untranslated = null;
        App.ApplyColorTheme(null);
        _fx.Dispose();
    }

    private static readonly RawInputModifiers s_command = OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static AddToPoolRequest Request() => new(
        [("report.pdf", false), ("photos", true), ("notes.txt", false), ("a.log", false), ("b.log", false)],
        [new PoolChoice("Photos", 12, 2, false), new PoolChoice("Default Pool", 1, 0, true), new PoolChoice("Reports", 3, 0, false)],
        name => string.Equals(name, "Photos", StringComparison.OrdinalIgnoreCase) ? "A pool named Photos exists." : null,
        "Pool 4");

    private async Task<AddToPoolDialog> ShowAsync()
    {
        await _fx.OpenAsync();
        var dialog = new AddToPoolDialog(Request());
        _fx.Track(dialog);
        dialog.Show();
        await SettleAsync(4);
        return dialog;
    }

    private static List<string> Texts(Control root) => [.. root.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? string.Empty)];

    private static void Press(Window w, Key key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPress(key, mods, PhysicalKey.None, null);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task The_pools_come_with_their_sizes_and_what_they_hold_already_and_enter_takes_the_first()
    {
        var dialog = await ShowAsync();
        Assert.Equal(["Photos", "Default Pool", "Reports", "New pool…"], dialog.RowTexts);
        var texts = Texts(dialog);
        Assert.Contains("5 items selected", texts);
        Assert.Contains("report.pdf", texts);
        Assert.Contains("+2 more", texts);
        Assert.Contains("12 items", texts);
        Assert.Contains("1 item", texts);
        Assert.Contains("2 already here", texts);
        Assert.Contains("Default", texts);
        Assert.Contains("3 pools", texts);
        Assert.Equal("Add to pool", dialog.OkText);

        dialog.Search.Focus();
        Press(dialog, Key.Down);
        Assert.Equal(1, dialog.Active);
        Press(dialog, Key.Enter);
        Assert.Equal(new AddToPoolAnswer("Default Pool", false), dialog.Result);
    }

    [AvaloniaFact]
    public async Task Typing_filters_the_pools_and_a_new_name_is_made_with_enter()
    {
        var dialog = await ShowAsync();
        dialog.Search.Text = "rep";
        await SettleAsync(2);
        Assert.Equal(["Reports", "Create “rep”"], dialog.RowTexts);
        Assert.Contains("Matching pools", Texts(dialog));

        dialog.Search.Text = "Archive";
        await SettleAsync(2);
        Assert.Equal(["Create “Archive”"], dialog.RowTexts);
        Assert.Equal("Create & add", dialog.OkText);
        dialog.Search.Focus();
        Press(dialog, Key.Enter);
        Assert.Equal(new AddToPoolAnswer("Archive", true), dialog.Result);
    }

    [AvaloniaFact]
    public async Task The_new_pool_key_opens_the_name_box_which_refuses_a_taken_name()
    {
        var dialog = await ShowAsync();
        Press(dialog, Key.N, s_command);
        await SettleAsync(2);
        Assert.NotNull(dialog.NewName);
        Assert.Equal("Pool 4", dialog.NewName!.Text); // offered
        Assert.Equal(3, dialog.Active);

        dialog.NewName.Text = "photos";
        await SettleAsync(2);
        Assert.Contains("A pool named Photos exists.", Texts(dialog));
        dialog.Choose();
        Assert.Null(dialog.Result);

        dialog.NewName.Text = "Travel";
        await SettleAsync(2);
        dialog.Choose();
        Assert.Equal(new AddToPoolAnswer("Travel", true), dialog.Result);
    }

    [AvaloniaFact]
    public async Task The_first_escape_empties_the_box_the_next_closes()
    {
        var dialog = await ShowAsync();
        dialog.Search.Text = "x";
        await SettleAsync(2);
        Press(dialog, Key.Escape);
        Assert.Equal(string.Empty, dialog.Search.Text);
        Assert.True(dialog.IsVisible);
        Press(dialog, Key.Escape);
        Assert.False(dialog.IsVisible);
        Assert.Null(dialog.Result);
    }

    [AvaloniaFact]
    public async Task It_is_translated_in_both_themes()
    {
        await _fx.OpenAsync();
        var shots = Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR");
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        Services.UiLocalization.Install();
        var turkish = Services.UiLocalization.Read("tr")!;
        foreach (var (theme, language) in new[] { ((string?)null, "en"), ("dark", "tr"), ((string?)null, "tr") })
        {
            App.ApplyColorTheme(theme);
            NextCommander.Core.Localization.Localizer.Current = language == "tr" ? turkish : null;
            Services.UiLocalization.Untranslated = language == "tr" ? t => missing.Add(t) : null;
            foreach (var step in new[] { "list", "search", "name" })
            {
                var dialog = new AddToPoolDialog(Request());
                _fx.Track(dialog);
                dialog.Show();
                await SettleAsync(4);
                if (step == "search")
                {
                    dialog.Search.Text = "o";
                }
                else if (step == "name")
                {
                    Press(dialog, Key.N, s_command);
                    dialog.NewName!.Text = "Photos";
                }
                await SettleAsync(4);
                if (shots is { Length: > 0 })
                {
                    Directory.CreateDirectory(shots);
                    dialog.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, $"add-to-pool-{step}-{theme ?? "light"}-{language}.png"));
                }
                if (language == "tr")
                {
                    Assert.Contains("5 öğe seçili", Texts(dialog));
                }
                dialog.Close();
            }
            Services.UiLocalization.Untranslated = null;
        }
        NextCommander.Core.Localization.Localizer.Current = null;
        string[] data = ["report.pdf", "photos", "notes.txt", "Photos", "Default Pool", "Reports", "Pool 4", "A pool named Photos exists.", "o", "esc", "↑", "↓", "⌘N", "Ctrl+N"];
        var untranslated = missing.Where(t => !data.Contains(t) && t.Any(char.IsLetter)).ToList();
        Assert.True(untranslated.Count == 0, "Untranslated: " + string.Join(" | ", untranslated));
    }
}
