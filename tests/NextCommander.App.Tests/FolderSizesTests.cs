using Avalonia.Headless.XUnit;
using NextCommander.App.Services;
using NextCommander.Core.Config;
using NextCommander.Core.Search;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Shown folder sizes: the Size column of local folders without Space, from the file index or added up.</summary>
public sealed class FolderSizesTests(ITestOutputHelper output) : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private async Task<LocalFileIndex> IndexAsync()
    {
        var index = new LocalFileIndex([_fx.L()], Path.Combine(_fx.Root, "index", "files.idx"));
        await index.StartAsync();
        return index;
    }

    [AvaloniaFact]
    public async Task A_folder_row_gets_its_size_from_the_index_with_the_setting_on()
    {
        File.WriteAllText(_fx.L("sub", "more.bin"), new string('m', 999)); // sub: 1 + 999 bytes
        Directory.CreateDirectory(_fx.L("big"));
        File.WriteAllText(_fx.L("big", "f.bin"), new string('b', 5000));
        using var index = await IndexAsync();
        _fx.Configure = s => s.ShowFolderSizes = true;
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        panel.FolderSizeIndexOverride = index;
        await panel.RefreshAsync();
        await panel.FolderSizesTask;
        await WaitUntilAsync(() => panel.Items.Single(i => i.Entry?.Name == "sub").DirectorySize == 1000);
        Assert.Equal(5000, panel.Items.Single(i => i.Entry?.Name == "big").DirectorySize);

        // sorted by size, the biggest first: the folders by their sizes too
        panel.SetSort(SortColumn.Size);
        var folders = panel.Items.Where(i => i.Entry is { IsDirectory: true }).Select(i => i.Entry!.Name).ToList();
        Assert.Equal(["big", "sub"], folders);

        // the status line's selection counts a marked folder's size
        panel.ToggleMark(panel.Items.Single(i => i.Entry?.Name == "big"));
        Assert.Contains(panel.FooterSize(5000), panel.StatusText, StringComparison.Ordinal);

        // turned off: the sizes go again
        vm.Settings.ShowFolderSizes = false;
        panel.ApplyFolderSizes();
        Assert.Null(panel.Items.Single(i => i.Entry?.Name == "sub").DirectorySize);
    }

    [AvaloniaFact]
    public async Task Two_thousand_folders_get_their_sizes_without_holding_the_window()
    {
        for (var i = 0; i < 2000; i++)
        {
            Directory.CreateDirectory(_fx.L($"k{i:D4}", "iç"));
            File.WriteAllText(_fx.L($"k{i:D4}", "iç", "f.txt"), new string('x', 1 + (i % 50)));
        }
        using var index = await IndexAsync();
        _fx.Configure = s => s.ShowFolderSizes = true;
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        panel.FolderSizeIndexOverride = index;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await panel.RefreshAsync();
        var listed = watch.Elapsed; // the listing itself: the sizes come afterwards
        await panel.FolderSizesTask;
        var sized = watch.Elapsed;
        Assert.Equal(2000 + 1, panel.Items.Count(i => i.Entry is { IsDirectory: true } && i.DirectorySize is > 0)); // and "sub"
        Assert.Equal(50, panel.Items.Single(i => i.Entry?.Name == "k0049").DirectorySize);
        Assert.True(sized < TimeSpan.FromSeconds(5), $"{sized.TotalMilliseconds} ms");
        output.WriteLine($"2,000 folders: listed {listed.TotalMilliseconds:F0} ms, sized {sized.TotalMilliseconds:F0} ms");
    }

    [AvaloniaFact]
    public async Task No_size_with_the_setting_off()
    {
        using var index = await IndexAsync();
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        panel.FolderSizeIndexOverride = index;
        await panel.RefreshAsync();
        await panel.FolderSizesTask;
        await SettleAsync();
        Assert.Null(panel.Items.Single(i => i.Entry?.Name == "sub").DirectorySize);
    }

    [AvaloniaFact]
    public async Task Folders_the_index_does_not_cover_are_added_up_only_with_the_second_switch()
    {
        FolderSizeCache.Clear();
        _fx.Configure = s => s.ShowFolderSizes = true; // no index at all
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        panel.FolderSizeIndexOverride = null;
        await panel.RefreshAsync();
        await panel.FolderSizesTask;
        await SettleAsync();
        if (FileIndexes.Local is null)
        {
            Assert.Null(panel.Items.Single(i => i.Entry?.Name == "sub").DirectorySize);
        }

        vm.Settings.ShowFolderSizesCalculate = true;
        panel.ApplyFolderSizes();
        await panel.FolderSizesTask;
        await WaitUntilAsync(() => panel.Items.Single(i => i.Entry?.Name == "sub").DirectorySize == 1);
        Assert.True(FolderSizeCache.Count > 0 || FileIndexes.Local is not null); // kept for the next time
    }
}
