using Avalonia.Headless.XUnit;

namespace NextCommander.App.Tests;

/// <summary>A watched local folder is patched by the changed names instead of being read again whole.</summary>
public sealed class WatchPatchTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task Changed_names_are_added_changed_and_removed_in_place()
    {
        File.WriteAllText(_fx.L("keep.txt"), "a");
        File.WriteAllText(_fx.L("gone.txt"), "b");
        var (_, vm) = await _fx.OpenAsync();
        var panel = vm.Left;
        Assert.Contains(panel.Items, i => i.Entry?.Name == "gone.txt");

        File.WriteAllText(_fx.L("new.txt"), "hello");
        File.Delete(_fx.L("gone.txt"));
        File.WriteAllText(_fx.L("keep.txt"), "a longer text");
        Assert.True(await panel.PatchFromWatchAsync(["new.txt", "gone.txt", "keep.txt"]));

        Assert.Contains(panel.Items, i => i.Entry?.Name == "new.txt");
        Assert.DoesNotContain(panel.Items, i => i.Entry?.Name == "gone.txt");
        Assert.Equal(13, panel.Items.Single(i => i.Entry?.Name == "keep.txt").Entry!.Size);

        // a name the listing spells in another case is the listed entry, not a second one
        if (!OperatingSystem.IsLinux())
        {
            Assert.True(await panel.PatchFromWatchAsync(["KEEP.TXT"]));
            Assert.Single(panel.Items, i => (i.Entry?.Name ?? "").Equals("keep.txt", StringComparison.OrdinalIgnoreCase));
        }
    }
}
