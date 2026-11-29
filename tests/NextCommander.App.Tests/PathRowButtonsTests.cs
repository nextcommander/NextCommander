using Avalonia.Headless;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NextCommander.App.Views;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The root ("\") and parent ("..") buttons beside the folder history in the path row (user's request, 29 November 2026).</summary>
public sealed class PathRowButtonsTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task The_root_and_parent_buttons_move_their_own_panel()
    {
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("sub")));
        await SettleAsync(2);
        FilePanelView View(ViewModels.PanelViewModel panel) => w.GetVisualDescendants().OfType<FilePanelView>().Single(v => ReferenceEquals(v.DataContext, panel));
        var left = View(vm.Left);

        // next to the history, with drawn icons and tooltips
        var buttons = ((StackPanel)left.ParentButton.Parent!).Children.OfType<Button>().ToList();
        Assert.Equal(buttons.IndexOf(left.RootButton) + 1, buttons.IndexOf(left.ParentButton));
        Assert.True(buttons.IndexOf(left.RootButton) > buttons.FindIndex(b => Equals(b.Tag, "nc_DirectoryHistory")));
        // the icon pack's glyphs made of "\\" and "..", a little smaller than the history's icon
        var history = buttons.Single(b => Equals(b.Tag, "nc_DirectoryHistory"));
        Assert.Equal(("path.root", "path.parent"), (left.RootButton.Tag, left.ParentButton.Tag));
        Assert.True(Assert.IsType<Viewbox>(left.RootButton.Content).Width < ((Viewbox)history.Content!).Width);
        Assert.IsType<Viewbox>(left.ParentButton.Content);
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(dir, "path-row-buttons.png"));
        }
        Assert.Equal("Parent folder (Ctrl+PageUp)", ToolTip.GetTip(left.ParentButton));

        left.ParentButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntilAsync(() => vm.Left.CurrentPath?.Path == _fx.L());
        left.RootButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntilAsync(() => vm.Left.CurrentPath?.Path == Path.GetPathRoot(_fx.L()));

        // the other panel's button moves that panel (and makes it active)
        var rightBefore = vm.Right.CurrentPath!.Path;
        View(vm.Right).ParentButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await WaitUntilAsync(() => vm.Right.CurrentPath?.Path == Path.GetDirectoryName(rightBefore));
        Assert.Same(vm.Right, vm.ActivePanel);
        Assert.Equal(Path.GetPathRoot(_fx.L()), vm.Left.CurrentPath!.Path);
    }
}
