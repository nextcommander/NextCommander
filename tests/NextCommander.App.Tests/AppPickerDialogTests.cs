using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Localization;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>
/// The macOS program picker after the user's template (3 December 2026): search order, the place filters, the keys and
/// the result. With FM_SCREENSHOT_DIR it is drawn in the light theme in English and the dark one in Turkish
/// (app-picker-*.png); no text may stay untranslated in Turkish.
/// </summary>
[Collection("Appearance")]
public sealed class AppPickerDialogTests : IDisposable
{
    private static readonly string[] Bundles =
    [
        "/Applications/Google Chrome.app",
        "/Applications/Safari.app",
        "/Applications/Visual Studio Code.app",
        "/Users/u/Applications/Slack.app",
        "/System/Applications/Calculator.app",
        "/System/Applications/Calendar.app",
        "/System/Applications/Chess.app",
        "/System/Applications/Utilities/Terminal.app",
        "/System/Applications/Utilities/Console.app",
        "/Applications/Utilities/Disk Helper.app",
    ];

    private readonly UiFixture _fx = new();

    public AppPickerDialogTests() => AppPickerDialog.IconOf = _ => null;

    public void Dispose()
    {
        Localizer.Current = null;
        App.ApplyColorTheme(null);
        _fx.Dispose();
    }

    private AppPickerDialog Open()
    {
        var dialog = _fx.Track(new AppPickerDialog(Bundles));
        dialog.Show();
        return dialog;
    }

    private static void Type(AppPickerDialog dialog, string text) => dialog.SearchText = text;

    [AvaloniaFact]
    public async Task Browse_comes_first_then_the_applications_by_name()
    {
        var dialog = Open();
        await SettleAsync();
        Assert.Equal(AppPickerDialog.Browse, dialog.ShownNames[0]);
        Assert.Equal(["Calculator", "Calendar", "Chess", "Console", "Disk Helper", "Google Chrome", "Safari", "Slack", "Terminal", "Visual Studio Code"], dialog.ShownNames.Skip(1));
        Assert.Equal(0, dialog.Active);

        dialog.ChooseAt(0);
        Assert.Equal(AppPickerDialog.Browse, dialog.Result);
    }

    [AvaloniaFact]
    public async Task Typing_puts_names_that_start_with_it_first_and_marks_the_first_result()
    {
        var dialog = Open();
        Type(dialog, "c");
        await SettleAsync();
        // starts with "c", then a word starting with it, then the rest that has it
        Assert.Equal(["Calculator", "Calendar", "Chess", "Console", "Google Chrome", "Visual Studio Code", "Slack"], dialog.ShownNames.Skip(1));
        Assert.Equal(1, dialog.Active);

        Type(dialog, "studio");
        await SettleAsync();
        Assert.Equal(["Visual Studio Code"], dialog.ShownNames.Skip(1));
        dialog.ChooseAt(dialog.Active);
        Assert.Equal("/Applications/Visual Studio Code.app", dialog.Result);
    }

    [AvaloniaFact]
    public async Task The_filters_follow_where_the_applications_live()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("The picker lists the applications of macOS; their folders have \"/\" paths.");
        }
        var dialog = Open();
        // Applications as Finder: the installed ones and Apple's own together, the utilities apart
        dialog.Filter(1);
        await SettleAsync();
        Assert.Equal(["Calculator", "Calendar", "Chess", "Google Chrome", "Safari", "Slack", "Visual Studio Code"], dialog.ShownNames.Skip(1));
        dialog.Filter(2);
        await SettleAsync();
        Assert.Equal(["Console", "Disk Helper", "Terminal"], dialog.ShownNames.Skip(1));
    }

    [AvaloniaFact]
    public async Task Arrows_move_the_mark_enter_chooses_and_escape_clears_the_search_first()
    {
        var dialog = Open();
        await SettleAsync();
        Press(dialog, Key.Down);
        Press(dialog, Key.Down);
        await SettleAsync();
        Assert.Equal(2, dialog.Active);

        Type(dialog, "zzz");
        await SettleAsync();
        Assert.Equal([AppPickerDialog.Browse], dialog.ShownNames);
        Press(dialog, Key.Escape);
        await SettleAsync();
        Assert.True(dialog.IsVisible);
        Assert.Equal(11, dialog.ShownNames.Count);

        Press(dialog, Key.Down);
        dialog.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null); // (Enter closes it: no key release after)
        await SettleAsync();
        Assert.Equal("/System/Applications/Calculator.app", dialog.Result);
    }

    [AvaloniaFact]
    public async Task It_is_translated_and_drawn_in_both_themes()
    {
        var shots = Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR");
        var missing = new SortedSet<string>(StringComparer.Ordinal);
        UiLocalization.Install();
        var turkish = UiLocalization.Read("tr")!;
        foreach (var (theme, language) in new[] { ((string?)null, "en"), ("dark", "tr") })
        {
            App.ApplyColorTheme(theme);
            Localizer.Current = language == "tr" ? turkish : null;
            UiLocalization.Untranslated = language == "tr" ? t => missing.Add(t) : null;
            var dialog = Open();
            await SettleAsync();
            foreach (var (name, search) in new[] { ("list", string.Empty), ("search", "ca"), ("empty", "zzz") })
            {
                Type(dialog, search);
                await SettleAsync();
                if (shots is { Length: > 0 })
                {
                    Directory.CreateDirectory(shots);
                    Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(dialog)!.SavePng(Path.Combine(shots, $"app-picker-{name}-{theme ?? "light"}-{language}.png"));
                }
            }
            UiLocalization.Untranslated = null;
            dialog.Close();
        }
        Localizer.Current = null;
        Assert.Empty(missing);
    }
}
