using Avalonia.Headless.XUnit;

namespace NextCommander.App.Tests;

/// <summary>A refresh keeps the cursor and the marks as they are when its list comes, not as they were when it started.</summary>
public sealed class PanelRefreshTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task Moving_and_marking_while_the_folder_is_read_is_kept()
    {
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        panel.CursorItem = panel.Items.First(i => i.IsParent || i.FullName == "a.txt");
        var reading = panel.RefreshAsync(); // the folder is read on a worker: the user goes on meanwhile
        panel.CursorItem = panel.Items.First(i => i.FullName == "b.log");
        panel.Items.First(i => i.FullName == "a.txt").IsMarked = true;
        await reading;
        Assert.Equal("b.log", panel.CursorItem?.FullName);
        Assert.True(panel.Items.First(i => i.FullName == "a.txt").IsMarked);
    }
}
