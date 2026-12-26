using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.App.ViewModels;
using NextCommander.Core.Config;

namespace NextCommander.App.Tests;

/// <summary>Panel layouts (Show > Panels > Layouts; user's request, 20 December 2026).</summary>
public sealed class PanelLayoutTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task The_built_in_layouts_arrange_the_panels_and_have_keys()
    {
        var (_, vm) = await _fx.OpenAsync();
        Assert.Equal("nc_PanelLayout one", vm.Hotkeys.CommandFor("Ctrl+Alt+D2"));

        await vm.ExecuteAsync("nc_PanelLayout one");
        Assert.True(vm.IsSinglePanel);
        Assert.True(vm.IsPanelLayout(PanelLayout.BuiltIn[1]));

        await vm.ExecuteAsync("nc_PanelLayout four");
        Assert.False(vm.IsSinglePanel);
        Assert.Equal(SideSplit.Stacked, vm.LeftSide.Split);
        Assert.Equal(SideSplit.Stacked, vm.RightSide.Split);

        await vm.ExecuteAsync("nc_PanelLayout With the folder tree"); // by its name too
        Assert.True(vm.ShowTreePane);
        Assert.Equal(SideSplit.None, vm.LeftSide.Split);

        await vm.ExecuteAsync("nc_PanelLayout quickview");
        Assert.NotNull(vm.QuickViewSide);
        Assert.False(vm.ShowTreePane);

        await vm.ExecuteAsync("nc_PanelLayout two");
        Assert.Null(vm.QuickViewSide);
        Assert.True(vm.IsPanelLayout(PanelLayout.BuiltIn[0]));

        await vm.ExecuteAsync("nc_PanelLayout nothing");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("nothing", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task An_own_layout_is_saved_with_a_free_key_and_deleted()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.VerticalPanels = true;
        vm.LeftPanelPercent = 30;
        await vm.RightSide.SplitAsync(SideSplit.SideBySide);
        vm.RightSide.SplitPercent = 70;

        _fx.Dialogs.NextPrompt = "Review";
        await vm.ExecuteAsync("nc_SavePanelLayout");
        var saved = Assert.Single(vm.Settings.PanelLayouts);
        Assert.Equal("Review", saved.Name);
        Assert.True(saved.Vertical);
        Assert.Equal(30, saved.LeftPercent);
        Assert.Equal(LayoutSplit.SideBySide, saved.RightSplit);
        Assert.Equal(70, saved.RightSplitPercent);
        Assert.Equal("Ctrl+Alt+D7", saved.Hotkey);
        Assert.Equal("nc_PanelLayout Review", vm.Hotkeys.CommandFor("Ctrl+Alt+D7"));

        // a built-in name is refused
        _fx.Dialogs.NextPrompt = "One panel";
        await vm.ExecuteAsync("nc_SavePanelLayout");
        Assert.Single(vm.Settings.PanelLayouts);

        await vm.ExecuteAsync("nc_PanelLayout two");
        Assert.False(vm.VerticalPanels);
        await vm.ExecuteAsync("nc_PanelLayout review");
        Assert.True(vm.VerticalPanels);
        Assert.Equal(30, vm.LeftPanelPercent);
        Assert.Equal(SideSplit.SideBySide, vm.RightSide.Split);
        Assert.Equal(70, vm.RightSide.SplitPercent);
        Assert.True(vm.IsPanelLayout(saved));
        vm.RightSide.SplitPercent = 40;
        Assert.False(vm.IsPanelLayout(saved)); // the splitter moved: another arrangement

        // the settings page checks names and keys
        Assert.Null(Views.Dialogs.SettingsView.PanelLayoutProblem(saved));
        Assert.NotNull(Views.Dialogs.SettingsView.PanelLayoutProblem(saved.Named("Four panels")));
        var badKey = saved.Named("Other");
        badKey.Hotkey = "Ctrl+Nothing";
        Assert.NotNull(Views.Dialogs.SettingsView.PanelLayoutProblem(badKey));

        // the share is kept between starts and bounded
        vm.RightSide.SplitPercent = 99;
        Assert.Equal(90, vm.RightSide.SplitPercent);

        _fx.Dialogs.QuickListHandler = items => new QuickListResult(items[0], -1);
        await vm.ExecuteAsync("nc_DeletePanelLayout");
        Assert.Empty(vm.Settings.PanelLayouts);
        Assert.Null(vm.Hotkeys.CommandFor("Ctrl+Alt+D7"));
    }
}
