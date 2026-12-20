using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using NextCommander.App.Controls;
using NextCommander.App.Views;
using NextCommander.Core.Plugins;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>
/// The plugins' badges on the icons and their folder state after the path (user's request, 20 December 2026: Git in the
/// file panel), with a fake plugin.
/// </summary>
public sealed class PluginBadgesTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    /// <summary>Badges by name for every folder, a state with an action counting its runs.</summary>
    private sealed class FakeGit : IPluginFileBadges, IPluginFolderStatus
    {
        public Dictionary<string, FileBadge> Badges { get; } = [];

        public string Text { get; set; } = "main* ↑1";

        public int Runs { get; private set; }

        public event Action<VfsPath?>? StateChanged;

        public void Change(VfsPath? folder) => StateChanged?.Invoke(folder);

        public Task<IReadOnlyDictionary<string, FileBadge>?> BadgesForAsync(VfsPath folder, IReadOnlyList<VfsEntry> entries, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, FileBadge>?>(entries.Where(e => Badges.ContainsKey(e.Name)).ToDictionary(e => e.Name, e => Badges[e.Name]));

        public Task<PluginFolderStatus?> StatusForAsync(VfsPath folder, IPluginDialogs dialogs, CancellationToken cancellationToken) =>
            Task.FromResult<PluginFolderStatus?>(new PluginFolderStatus(Text, "Branch: main", new PluginAction("Switch", PluginActionIcon.Restart, _ =>
            {
                Runs++;
                return Task.FromResult<string?>(null);
            })));
    }

    [AvaloniaFact]
    public async Task Badges_and_the_folder_state_come_from_the_plugin_and_follow_its_changes()
    {
        var (w, vm) = await _fx.OpenAsync();
        var git = new FakeGit();
        git.Badges["a.txt"] = new FileBadge(FileBadgeKind.Modified, "Changed");
        vm.PluginState.Extra.Add(git);
        vm.AttachPluginState(); // as after the plugins are loaded: every panel asked
        await UiFixture.WaitUntilAsync(() => vm.Left.FolderStatusText is not null);

        var a = vm.Left.Items.Single(i => i.FullName == "a.txt");
        Assert.Equal(FileBadgeKind.Modified, a.Badge?.Kind);
        Assert.All(vm.Left.Items.Where(i => i.FullName != "a.txt"), i => Assert.Null(i.Badge));
        Assert.Equal("main* ↑1", vm.Left.FolderStatusText);
        Assert.Equal("Branch: main", vm.Left.FolderStatusTip);

        // the chip after the path, and a click runs its action
        var panel = w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, vm.Left));
        await UiFixture.SettleAsync();
        var chip = panel.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "FolderStatusChip");
        Assert.True(chip.IsEffectivelyVisible);
        Assert.Equal("main* ↑1", panel.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "FolderStatusLabel").Text);
        chip.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await UiFixture.WaitUntilAsync(() => git.Runs == 1);
        await UiFixture.SettleAsync(); // the folder read again after the action, and its badges
        await vm.Left.PluginStateTask;
        await UiFixture.SettleAsync();

        // the badge's text in the name's tool tip
        var detail = panel.GetVisualDescendants().OfType<DetailListControl>().First();
        a = vm.Left.Items.Single(i => i.FullName == "a.txt"); // the folder was read again after the action
        var name = Assert.NotNull(detail.NameRect(a));
        Assert.Contains("Changed", panel.TipAt(name.Center) ?? string.Empty, StringComparison.Ordinal);

        // the plugin says the folder changed: asked again; a change elsewhere is not this panel's
        git.Badges.Clear();
        git.Badges["b.log"] = new FileBadge(FileBadgeKind.Untracked, "Untracked");
        git.Text = "main";
        git.Change(VfsPath.Local(Path.Combine(_fx.Root, "elsewhere")));
        await UiFixture.SettleAsync();
        await vm.Left.PluginStateTask;
        await UiFixture.SettleAsync();
        Assert.Equal(FileBadgeKind.Modified, a.Badge?.Kind);
        git.Change(VfsPath.Local(_fx.Root));
        await UiFixture.WaitUntilAsync(() => vm.Left.FolderStatusText == "main");
        Assert.Null(vm.Left.Items.Single(i => i.FullName == "a.txt").Badge);
        Assert.Equal(FileBadgeKind.Untracked, vm.Left.Items.Single(i => i.FullName == "b.log").Badge?.Kind);

        // another folder: the old state is not shown meanwhile, the new one comes
        git.Text = "sub state";
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("sub")));
        await UiFixture.WaitUntilAsync(() => vm.Left.FolderStatusText == "sub state");
    }

    [AvaloniaFact]
    public async Task A_badge_is_drawn_at_the_icons_bottom_left_in_its_color()
    {
        var (w, vm) = await _fx.OpenAsync();
        var item = vm.Left.Items.Single(i => i.FullName == "a.txt");
        var box = new Rect(0, 0, 32, 32);
        foreach (var (kind, color) in new[] { (FileBadgeKind.Modified, Color.FromRgb(0xE8, 0x8A, 0x1A)), (FileBadgeKind.Conflict, Color.FromRgb(0xE5, 0x48, 0x4D)), (FileBadgeKind.Added, Color.FromRgb(0x2E, 0xA0, 0x43)) })
        {
            item.Badge = new FileBadge(kind, null);
            using var bitmap = new RenderTargetBitmap(new PixelSize(32, 32));
            using (var context = bitmap.CreateDrawingContext())
            {
                FileIconControl.DrawPluginBadge(context, item, box, w, w.ActualThemeVariant);
            }
            var rect = FileIconControl.BadgeRect(item, box, kind);
            Assert.True(rect.X < 4 && rect.Bottom > 28, "bottom left");
            Assert.Equal(color, Pixel(bitmap, rect.Center));
            Assert.Equal(0, Pixel(bitmap, new Point(28, 4)).A); // nothing elsewhere
        }
        item.Badge = null;
    }

    private static Color Pixel(Bitmap bitmap, Point at)
    {
        var buffer = new byte[4];
        unsafe
        {
            fixed (byte* p = buffer)
            {
                bitmap.CopyPixels(new PixelRect((int)at.X, (int)at.Y, 1, 1), (nint)p, 4, 4);
            }
        }
        return bitmap.Format == Avalonia.Platform.PixelFormat.Rgba8888
            ? Color.FromArgb(buffer[3], buffer[0], buffer[1], buffer[2])
            : Color.FromArgb(buffer[3], buffer[2], buffer[1], buffer[0]);
    }
}
