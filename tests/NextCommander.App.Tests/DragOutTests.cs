using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NextCommander.App.Views;

namespace NextCommander.App.Tests;

/// <summary>
/// A drag out of a panel offers other programs the files only on macOS and Linux (user's report, 12 December 2026: Teams
/// refused a macOS drag that also held a text item with the paths and a marker of the program's own).
/// </summary>
public sealed class DragOutTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task A_drag_out_holds_one_file_item_per_file_and_text_only_on_windows()
    {
        var (w, vm) = await _fx.OpenAsync();
        var entries = vm.Left.Items.Where(i => i.FullName is "a.txt" or "b.log").Select(i => i.Entry!).ToList();
        var data = await FilePanelView.DragTransferAsync(TopLevel.GetTopLevel(w)!.StorageProvider, entries);

        var files = data.Items.Where(i => i.Formats.Contains(DataFormat.File)).ToList();
        Assert.Equal(2, files.Count);
        Assert.All(files, i => Assert.Equal([DataFormat.File], i.Formats));
        var others = data.Items.Count - files.Count;
        Assert.Equal(OperatingSystem.IsWindows() ? 1 : 0, others);
    }
}
