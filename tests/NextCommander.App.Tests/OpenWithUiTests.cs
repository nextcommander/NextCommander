using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NextCommander.App.Services;
using NextCommander.App.ViewModels;
using NextCommander.App.Views;
using NextCommander.Core.Vfs;
using NextCommander.Platform.OpenWith;

namespace NextCommander.App.Tests;

/// <summary>"Open with" with the system's apps (user's request, 12 December 2026): the file list's submenu, Shift+Enter, the commands.</summary>
public sealed class OpenWithUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    private readonly List<(OpenWithApp App, IReadOnlyList<string> Paths)> _opened = [];

    private IReadOnlyList<string>? _asked;

    public OpenWithUiTests()
    {
        PanelViewModel.OpenWithOverride = (app, paths) => _opened.Add((app, paths));
        PanelViewModel.AppsOverride = paths =>
        {
            _asked = paths;
            return OpenWithApp.Common(
                [.. paths.Select(_ => (IReadOnlyList<OpenWithApp>)[new("Viewer", "/Apps/Viewer.app", false), new("Editor", "/Apps/Editor.app", true)])],
                StringComparer.Ordinal);
        };
    }

    public void Dispose()
    {
        PanelViewModel.OpenWithOverride = null;
        PanelViewModel.AppsOverride = null;
        _fx.Dispose();
    }

    [AvaloniaFact]
    public async Task The_submenu_lists_the_apps_with_the_default_first_and_opens_the_selection()
    {
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        var panel = w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, vm.Left));

        Assert.Equal(["Editor (default)", "Viewer", "Other..."], await panel.OpenWithTextsAsync());
        Assert.Equal([_fx.L("a.txt")], _asked);

        // a marked selection of one kind is asked about once and opened together
        vm.Left.MarkNames(["a.txt", "file2.txt", "file10.txt"]);
        await panel.OpenWithTextsAsync();
        Assert.Single(_asked!);
        await vm.ExecuteAsync("nc_OpenWithApp \"/Apps/Viewer.app\"");
        var (app, paths) = Assert.Single(_opened);
        Assert.Equal("Viewer", app.Name);
        Assert.Equal(3, paths.Count);
        Assert.Contains(_fx.L("file2.txt"), paths);
    }

    [AvaloniaFact]
    public async Task Shift_enter_offers_the_system_apps_and_other_programs()
    {
        var (_, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "b.log");
        _fx.Dialogs.QuickListHandler = items => new QuickListResult(items.First(i => i.Text == "Editor"), -1);

        await vm.ExecuteAsync("nc_OpenWith");

        var texts = _fx.Dialogs.LastQuickList!.Select(i => i.Text).ToList();
        Assert.Equal(["Editor", "Viewer", "Lister (F3)", "Editor (F4)", "Other..."], texts);
        Assert.Equal("default", _fx.Dialogs.LastQuickList![0].Detail);
        var (app, paths) = Assert.Single(_opened);
        Assert.Equal("/Apps/Editor.app", app.Id);
        Assert.Equal([_fx.L("b.log")], paths);

        // Other...: a program picked in the dialog opens the file
        _opened.Clear();
        _fx.Dialogs.NextOpenFile = "/Apps/Other.app";
        _fx.Dialogs.QuickListHandler = items => new QuickListResult(items[^1], -1);
        if (!OperatingSystem.IsWindows()) // Windows shows its own dialog
        {
            await vm.ExecuteAsync("nc_OpenWith");
            Assert.Equal("/Apps/Other.app", Assert.Single(_opened).App.Id);
        }
    }
}
