using Avalonia.Headless.XUnit;
using NextCommander.App.ViewModels;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>nc_Share (macOS, user's request, 19 December 2026): the system's share menu for the selected local files.</summary>
public sealed class ShareMenuTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task The_selected_local_files_go_to_the_systems_share_menu()
    {
        var (_, vm) = await _fx.OpenAsync();
        var shared = new List<IReadOnlyList<string>>();
        vm.ShowSharePicker = paths =>
        {
            shared.Add(paths);
            return true;
        };
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        vm.Left.MarkNames(["a.txt", "b.log"]);

        await vm.ExecuteAsync("nc_Share");

        if (!MainWindowViewModel.ShareAvailable)
        {
            Assert.Empty(shared); // no share menu on this system: the command does nothing (its items are hidden)
            return;
        }
        Assert.Equal([_fx.L("a.txt"), _fx.L("b.log")], shared.Single().Order(StringComparer.Ordinal));
        Assert.Empty(_fx.Dialogs.Messages);

        // the system refusing the menu is said
        vm.ShowSharePicker = _ => false;
        await vm.ExecuteAsync("nc_Share");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("could not be shown", StringComparison.Ordinal));
    }
}
