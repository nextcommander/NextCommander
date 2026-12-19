using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.App.ViewModels;
using NextCommander.Core.Vfs;
using NextCommander.Platform;

namespace NextCommander.App.Tests;

/// <summary>nc_CreateLink (user's request, 19 December 2026): a relative link to a file made in the other panel's folder.</summary>
public sealed class CreateLinkUiTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task A_link_is_made_in_the_other_panels_folder()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var (_, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        vm.Activate(vm.Left);
        Assert.True(MainWindowViewModel.LinksAvailable(vm.Left));
        _fx.Dialogs.QuickListHandler = items => new QuickListResult(items.First(i => i.Value is LinkKind.SymbolicRelative), -1);
        _fx.Dialogs.NextPrompt = Path.Combine(_fx.R(), "a link.txt");

        await vm.ExecuteAsync("nc_CreateLink");
        var link = new FileInfo(_fx.R("a link.txt"));
        Assert.Equal(Path.GetRelativePath(_fx.R(), _fx.L("a.txt")), link.LinkTarget);
        Assert.Contains(vm.Right.Items, i => i.FullName == "a link.txt");
    }
}
