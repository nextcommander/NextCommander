using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The &lt; &gt; buttons beside the new tab button while the tabs do not fit (user's request, 13 December 2026).</summary>
public sealed class TabArrowsTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task The_arrows_show_while_the_tabs_overflow_and_bring_the_tab_into_view()
    {
        var (w, vm) = await _fx.OpenAsync();
        var side = w.LeftSideView;
        await SettleAsync();
        Assert.False(side.TabArrowsShown);

        for (var i = 0; i < 20; i++)
        {
            Directory.CreateDirectory(_fx.L($"a long folder name {i:D2}"));
            await vm.LeftSide.OpenTabAsync(VfsPath.Local(_fx.L($"a long folder name {i:D2}")));
        }
        await SettleAsync(4);
        Assert.True(side.TabArrowsShown);
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "tab-arrows.png"));
        }

        // the last tab is active and in view; the next one from there is the first, scrolled back to the start
        Assert.Equal(vm.LeftSide.Tabs.Count - 1, vm.LeftSide.ActiveIndex);
        Assert.True(side.TabScrollOffset > 0);
        side.StepTab(1);
        await SettleAsync();
        Assert.Equal(0, vm.LeftSide.ActiveIndex);
        Assert.Equal(0, side.TabScrollOffset);
        side.StepTab(-1);
        await SettleAsync();
        Assert.Equal(vm.LeftSide.Tabs.Count - 1, vm.LeftSide.ActiveIndex);
        Assert.True(side.TabScrollOffset > 0);

        // back to one tab: no arrows
        while (vm.LeftSide.Tabs.Count > 1)
        {
            vm.LeftSide.CloseTab(vm.LeftSide.ActiveTab);
        }
        await SettleAsync(4);
        Assert.False(side.TabArrowsShown);
    }
}
