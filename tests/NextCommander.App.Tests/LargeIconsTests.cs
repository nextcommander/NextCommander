using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;
using NextCommander.App.Controls;
using NextCommander.App.Services.Icons;
using NextCommander.App.ViewModels;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The thumbnail view's icons grow with the tile, from a picture of the pixels they need (user's request, 13 December 2026).</summary>
[Collection("Appearance")]
public sealed class LargeIconsTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        LargeIcons.LoaderOverride = null;
        LargeIcons.Clear();
        _fx.Dispose();
    }

    [AvaloniaFact]
    public void Sizes_and_keys()
    {
        Assert.Equal(64, LargeIcons.Bucket(10));
        Assert.Equal(128, LargeIcons.Bucket(65));
        Assert.Equal(256, LargeIcons.Bucket(256));
        Assert.Equal(512, LargeIcons.Bucket(2000));
        var file = new VfsEntry { Name = "Report.PDF", Path = VfsPath.Local(_fx.L("Report.PDF")), IsDirectory = false };
        Assert.Equal("ext:.pdf", LargeIcons.KeyOf(file));
        var folder = new VfsEntry { Name = "plain", Path = VfsPath.Local(_fx.L("plain")), IsDirectory = true };
        Assert.Equal("folder", LargeIcons.KeyOf(folder));
        var app = new VfsEntry { Name = "Demo.app", Path = VfsPath.Local(_fx.L("Demo.app")), IsDirectory = true };
        Assert.Equal("path:" + _fx.L("Demo.app"), LargeIcons.KeyOf(app));

        // Windows: programs, shortcuts and icon files have their own icon; Linux tells a name without an extension apart
        var program = new VfsEntry { Name = "tool.exe", Path = VfsPath.Local(_fx.L("tool.exe")), IsDirectory = false };
        var plain = new VfsEntry { Name = "Makefile", Path = VfsPath.Local(_fx.L("Makefile")), IsDirectory = false };
        Assert.Equal(OperatingSystem.IsWindows() ? "path:" + _fx.L("tool.exe") : "ext:.exe", LargeIcons.KeyOf(program));
        Assert.Equal(OperatingSystem.IsLinux() ? "name:Makefile" : "file:", LargeIcons.KeyOf(plain));
    }

    [AvaloniaFact]
    public void Windows_gives_the_shell_icon_at_the_size_asked()
    {
        // user's request, 20 December 2026: the thumbnail view's large icons on Windows too
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Explorer's icons are Windows' own.");
        }
        File.WriteAllText(_fx.L("notes.txt"), "x");
        var icon = NextCommander.App.Services.ThumbnailSources.ShellIcon(_fx.L("notes.txt"), 256);
        Assert.NotNull(icon);
        Assert.True(icon!.PixelSize.Width >= 64, $"{icon.PixelSize}");
        var folderIcon = NextCommander.App.Services.ThumbnailSources.ShellIcon(_fx.L(), 128);
        Assert.NotNull(folderIcon);
    }

    [AvaloniaFact]
    public async Task A_file_without_a_preview_gets_a_large_icon_for_its_tile()
    {
        var asked = new List<string>();
        LargeIcons.Clear();
        LargeIcons.LoaderOverride = (key, _, pixels) =>
        {
            lock (asked)
            {
                asked.Add(key);
            }
            return new WriteableBitmap(new PixelSize(pixels, pixels), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        };
        File.WriteAllText(_fx.L("notes.txt"), "x");
        var (w, vm) = await _fx.OpenAsync();
        vm.Left.ViewMode = PanelViewMode.Thumbnails;
        await SettleAsync(4);
        var list = w.GetVisualDescendants().OfType<ThumbnailListControl>().First(c => c.IsEffectivelyVisible);
        list.TileSize = 200;
        await WaitUntilAsync(() =>
        {
            lock (asked)
            {
                return asked.Contains("ext:.txt@128");
            }
        });
        // drawn again with the picture once it came, and asked only once for the size
        await SettleAsync(4);
        Assert.NotNull(w.CaptureRenderedFrame());
        lock (asked)
        {
            Assert.Single(asked, k => k == "ext:.txt@128");
        }
    }
}
