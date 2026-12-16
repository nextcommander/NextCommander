using Avalonia.Headless.XUnit;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Ctrl+B, the branch view: the files of every subfolder in one list.</summary>
public sealed class BranchViewTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task Rows_show_the_file_names_and_keep_their_paths_as_identity()
    {
        // user's request, 16 December 2026: the file's name, not its path below the folder
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        await panel.ToggleBranchViewAsync(selectedOnly: false);
        await WaitUntilAsync(() => panel.IsVirtual && panel.Items.Any(i => i.Entry?.Name == "inner.txt"));

        var inner = panel.Items.Single(i => i.Entry?.Name == "inner.txt");
        Assert.Equal("inner", inner.Name);
        Assert.Equal("inner.txt", inner.BriefName);
        Assert.Equal("inner.txt", inner.ThumbnailName);
        Assert.Equal(Path.Combine("sub", "inner.txt"), inner.FullName); // the cursor and the marks still tell rows apart

        // sorted by the names shown: "inner.txt" among the others, not after them as "sub/..."
        var files = panel.Items.Where(i => i.Entry is { IsDirectory: false }).Select(i => i.Entry!.Name).ToList();
        Assert.Equal(["a.txt", "b.log", "file2.txt", "file10.txt", "inner.txt"], files);

        // the quick filter matches the names shown
        panel.Filter = "inn";
        await WaitUntilAsync(() => panel.Items.Count(i => i.Entry is { IsDirectory: false }) == 1);
        Assert.Equal("inner.txt", panel.Items.Single(i => i.Entry is { IsDirectory: false }).Entry!.Name);
        panel.Filter = null;

        // back to the folder: its own names again
        await panel.ToggleBranchViewAsync(selectedOnly: false);
        await WaitUntilAsync(() => !panel.IsVirtual);
        Assert.Equal("a.txt", panel.Items.Single(i => i.Entry?.Name == "a.txt").FullName);
    }
}
