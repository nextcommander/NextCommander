using Avalonia.Headless.XUnit;
using NextCommander.App.ViewModels;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>iCloud Drive's Download now / Remove download (user's request, 19 December 2026), with a made-up cloud.</summary>
public sealed class CloudFilesTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        MainWindowViewModel.IsInCloudOverride = null;
        MainWindowViewModel.CloudCallOverride = null;
        MainWindowViewModel.CloudRefreshDelays = [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(8)];
        _fx.Dispose();
    }

    [AvaloniaFact]
    public async Task The_selection_in_the_cloud_is_downloaded_or_removed()
    {
        var (_, vm) = await _fx.OpenAsync();
        var cloud = _fx.L("a.txt");
        MainWindowViewModel.IsInCloudOverride = path => path == cloud;
        var calls = new List<(string Path, bool Download)>();
        MainWindowViewModel.CloudCallOverride = (path, download) =>
        {
            calls.Add((path, download));
            return null;
        };
        MainWindowViewModel.CloudRefreshDelays = [];
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");

        // a downloaded file kept in the cloud: Remove download only
        vm.Left.MarkNames(["a.txt"]);
        Assert.Equal((false, true), MainWindowViewModel.CloudChoices(vm.Left));
        await vm.ExecuteAsync("nc_CloudRemoveDownload");
        Assert.Equal([(cloud, false)], calls);

        // a file of this disk only: neither, and the command says so
        calls.Clear();
        vm.Left.MarkNames(["b.log"]);
        Assert.Equal((false, false), MainWindowViewModel.CloudChoices(vm.Left));
        await vm.ExecuteAsync("nc_CloudDownload");
        Assert.Empty(calls);
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("None of the selected files is kept", StringComparison.Ordinal));

        // the system's error is said
        MainWindowViewModel.CloudCallOverride = (_, _) => "The operation couldn't be completed.";
        vm.Left.MarkNames(["a.txt"]);
        await vm.ExecuteAsync("nc_CloudDownload");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("a.txt: The operation couldn't be completed.", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task A_file_only_in_the_cloud_shows_a_cloud()
    {
        var (_, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        var item = vm.Left.Items.First(i => i.Entry?.Name == "a.txt");
        Assert.False(item.IsCloudOnly);
        var offline = new FileItemViewModel(item.Entry! with { Attributes = item.Entry!.Attributes | EntryAttributes.Offline });
        Assert.True(offline.IsCloudOnly);
    }
}
