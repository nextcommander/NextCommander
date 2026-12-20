using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.App.Views.Dialogs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>
/// The commands the user runs: the palette's recently and frequently used, the ranking, the shortcut suggestion (the
/// palette's Assign a key..., the strip, Not now) and the key given through Commands and shortcuts.
/// </summary>
public sealed class CommandUsageTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private static PaletteItem Item(string id, string title, int uses = 0) =>
        new(id, PaletteKind.Command, title, id[4..], null, null, null, () => Task.CompletedTask) { UseCount = uses, CommandName = id[4..] };

    [AvaloniaFact]
    public void Frequently_used_commands_come_first_and_rank_higher_among_equal_matches()
    {
        var items = new[]
        {
            Item("cmd:nc_PackA", "Pack files"),
            Item("cmd:nc_PackB", "Pack folders", uses: 12),
            Item("cmd:nc_Other", "Other thing", uses: 3),
            Item("cmd:nc_Once", "Once", uses: 1),
        };
        // typed: equal matches, the used one first
        var best = CommandPaletteSource.Rows("pack", PaletteScope.All, items, []).First(r => r.Match is not null).Match!.Item.Id;
        Assert.Equal("cmd:nc_PackB", best);

        // nothing typed: the recently used (with Clear), then the frequently used (2 runs or more) by count
        var rows = CommandPaletteSource.Rows("", PaletteScope.All, items, ["cmd:nc_Other"]);
        Assert.Equal(["Recently used", "Frequently used", "Commands"], rows.Where(r => r.Group is not null).Select(r => r.Group));
        Assert.True(rows[0].Clearable);
        var frequent = rows.SkipWhile(r => r.Group != "Frequently used").Skip(1).TakeWhile(r => r.Match is not null).Select(r => r.Match!.Item.Id);
        Assert.Equal(["cmd:nc_PackB"], frequent);
    }

    [AvaloniaFact]
    public async Task A_command_run_often_without_a_key_is_offered_one_and_the_key_is_given()
    {
        var (w, vm) = await _fx.OpenAsync();
        var runs = 0;
        vm.Commands.Register("nc_TestOften", "Test often", () => runs++);
        vm.Commands.Register("nc_TestDeclined", "Test declined", () => { });
        vm.Commands.Register("uc_TestWrapper", "Wrapper", _ => vm.Commands.ExecuteAsync("nc_TestDeclined"));

        // a nested command is not counted
        await vm.ExecuteAsync("uc_TestWrapper");
        Assert.Equal(0, Core.Commands.CommandUsage.CountOf(vm.Settings.CommandUsage, "nc_TestDeclined"));
        Assert.Equal("cmd:uc_TestWrapper", vm.Settings.CommandPaletteRecent[0]); // the palette's recently used follow every run

        for (var i = 0; i < Core.Commands.CommandUsage.HintAfter - 1; i++)
        {
            await vm.ExecuteAsync("nc_TestOften");
        }
        Assert.Null(vm.Notice);
        Assert.False(vm.WantsShortcut("nc_TestOften"));
        await vm.ExecuteAsync("nc_TestOften");
        Assert.Equal(Core.Commands.CommandUsage.HintAfter, runs);
        Assert.True(vm.WantsShortcut("nc_TestOften"));
        Assert.Equal("nc_AssignShortcut nc_TestOften", vm.Notice!.Command);
        Assert.Equal("nc_DismissShortcutHint nc_TestOften", vm.Notice.SecondCommand);

        // the palette: nothing typed, recently used first; the row offers Assign a key...
        w.OpenCommandPalette();
        await SettleAsync(2);
        var palette = w.Palette!;
        Assert.Equal("Recently used", palette.Groups[0]);
        Assert.Equal("cmd:nc_TestOften", palette.Shown[0].Id);
        Assert.True(palette.Shown[0].WantsKey);
        Assert.Contains("Assign a key...", palette.FooterText, StringComparison.Ordinal);
        palette.Close();

        // Assign...: Commands and shortcuts opens on the command, waiting for the keys
        await vm.RunNoticeAsync();
        Assert.Null(vm.Notice);
        var request = _fx.Dialogs.LastCommandBrowser!;
        Assert.Equal("nc_TestOften", request.RecordFor);
        var browser = _fx.Track(new CommandBrowserWindow(request));
        browser.Show();
        await SettleAsync(4);
        Assert.Equal("nc_TestOften", browser.Current);
        Assert.True(browser.IsRecording);
        browser.AssignShortcut("Ctrl+Alt+Shift+F12");
        Assert.NotNull(vm.Hotkeys.GestureFor("nc_TestOften"));
        Assert.False(vm.WantsShortcut("nc_TestOften"));
        browser.Close();

        // Not now: never offered again; the setting turns the suggestions off
        for (var i = 0; i < Core.Commands.CommandUsage.HintAfter; i++)
        {
            await vm.ExecuteAsync("nc_TestDeclined");
        }
        Assert.Equal("nc_DismissShortcutHint nc_TestDeclined", vm.Notice!.SecondCommand);
        await vm.RunNoticeAsync(second: true);
        Assert.Contains("nc_TestDeclined", vm.Settings.DismissedKeyHints);
        await vm.ExecuteAsync("nc_TestDeclined");
        Assert.Null(vm.Notice);
        Assert.False(vm.WantsShortcut("nc_TestDeclined"));
        vm.Settings.DismissedKeyHints.Clear();
        vm.Settings.SuggestShortcuts = false;
        Assert.False(vm.WantsShortcut("nc_TestDeclined"));

        // Clear in the palette forgets the runs and the recently used
        w.OpenCommandPalette();
        await SettleAsync(2);
        palette.ClearRecent();
        Assert.Empty(vm.Settings.CommandUsage);
        Assert.Empty(vm.Settings.CommandPaletteRecent);
        Assert.DoesNotContain("Recently used", palette.Groups);
        palette.Close();
        vm.Dispose();
    }
}
