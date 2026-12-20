using Avalonia.Media;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NextCommander.App.Controls;
using NextCommander.App.Services;
using NextCommander.App.Views;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The macOS look of the main window, phase 1 (user's request, 12 December 2026).</summary>
[Collection("Appearance")]
public sealed class MacLookTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose()
    {
        MacLook.Set(null);
        _fx.Dispose();
    }

    [AvaloniaFact]
    public void Dates_are_written_as_Finder_writes_them()
    {
        var culture = CultureInfo.GetCultureInfo("en-GB");
        var now = new DateTime(2026, 12, 12, 15, 0, 0);
        Assert.Equal("Today 14:02", MacLook.DateText(new DateTime(2026, 12, 12, 14, 2, 0), now, culture));
        Assert.Equal("Yesterday 09:15", MacLook.DateText(new DateTime(2026, 12, 11, 9, 15, 0), now, culture));
        Assert.Equal("3 Dec 2026 18:40", MacLook.DateText(new DateTime(2026, 12, 3, 18, 40, 0), now, culture));
        Assert.Equal("MMM d, yyyy", MacLook.MediumDatePattern(CultureInfo.GetCultureInfo("en-US")));
    }

    [AvaloniaFact]
    public async Task The_panels_look_like_Finder_and_go_back()
    {
        Directory.CreateDirectory(_fx.L("mac", "Folder"));
        Directory.CreateDirectory(_fx.L("mac", "Demo.app", "Contents"));
        File.WriteAllText(_fx.L("mac", "a.txt"), "hello");
        File.WriteAllText(_fx.L("mac", "b.pdf"), "x");
        MacLook.Set(true);
        var (w, vm) = await _fx.OpenAsync();
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("mac")));
        await SettleAsync();

        var folder = vm.Left.Items.Single(i => i.FullName == "Folder");
        Assert.Equal("Folder", folder.ShownName);
        Assert.Equal("a.txt", vm.Left.Items.Single(i => i.FullName == "a.txt").ShownName);
        Assert.Equal("—", folder.SizeText);
        Assert.StartsWith("Today ", vm.Left.Items.Single(i => i.FullName == "a.txt").DateText, StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(vm.Left.Items.Single(i => i.FullName == "b.pdf").KindText));
        if (OperatingSystem.IsMacOS())
        {
            // an app is an application, not a folder (VfsEntry.Extension is empty for folders)
            Assert.NotEqual(vm.Left.Items.Single(i => i.FullName == "Folder").KindText, vm.Left.Items.Single(i => i.FullName == "Demo.app").KindText);
        }
        if (vm.Left.Items.FirstOrDefault(i => i.IsParent) is { } parent)
        {
            Assert.Equal(string.Empty, parent.SizeText);
        }
        Assert.Equal(["Name", "Date", "Size", DetailColumns.KindKey], DetailColumns.For(vm.Left).Select(c => c.Key));
        Assert.Equal("4 items", vm.Left.StatusText);

        var view = w.GetVisualDescendants().OfType<FilePanelView>().First(p => ReferenceEquals(p.DataContext, vm.Left));
        Assert.Equal(Dock.Bottom, DockPanel.GetDock(view.PathRow)); // the path bar under the list

        Assert.False(vm.ShowFunctionKeys);
        Assert.False(vm.ShowCommandLine); // only while used
        Assert.True(vm.CommandLineAvailable);
        vm.CommandLineText = "ls";
        Assert.True(vm.ShowCommandLine);
        vm.CommandLineText = string.Empty;
        Assert.False(vm.ShowCommandLine);

        // phase 2: the unified toolbar in the title bar instead of the button bar
        var toolbar = w.MacToolbar;
        Assert.NotNull(toolbar);
        Assert.True(toolbar.IsEffectivelyVisible);
        Assert.False(w.TopBarHost.IsVisible);
        Assert.False(w.VerticalBarHost.IsVisible);
        Assert.True(w.ExtendClientAreaToDecorationsHint);
        var texts = toolbar.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("mac", texts); // the active panel's folder
        Assert.Contains("4 items", texts);
        // the function keys as icon and text (option B), Shift shows the Shift commands
        Assert.True(toolbar.ShowsKeys);
        Assert.Equal(MacToolbar.KeysBarHeight, toolbar.Height);
        Assert.Contains("F5 Copy", toolbar.KeyTexts);
        Assert.All(toolbar.KeyStrokes, k => Assert.True(k.Value is not null, k.Key + " has no stroke"));
        Assert.False(toolbar.ShowsAssistant); // the AI is off
        vm.Settings.AiEnabled = true;
        vm.Settings.AiAssistantEnabled = true;
        vm.ApplyOperationSettings();
        Assert.True(toolbar.ShowsAssistant); // shown while the assistant is offered
        vm.Settings.AiEnabled = false;
        vm.ApplyOperationSettings();
        Assert.False(toolbar.ShowsAssistant);
        Assert.Contains("F4 Edit", toolbar.KeyTexts);
        toolbar.SetShift(true);
        Assert.Contains("⇧F4 New file", toolbar.KeyTexts);
        Assert.Contains("⇧F8 Delete permanently", toolbar.KeyTexts);
        Assert.Contains("F5 Copy", toolbar.KeyTexts); // no Shift command of its own
        toolbar.SetShift(false);
        Assert.Contains("F8 Delete", toolbar.KeyTexts);
        // The terminal and hidden files after the function keys
        Assert.Contains(toolbar.KeyTexts, t => t.EndsWith(" Terminal", StringComparison.Ordinal));
        Assert.Contains("⌃H Hidden", toolbar.KeyTexts);
        var search = toolbar.GetVisualDescendants().OfType<TextBox>().Single();
        search.Text = "a.t";
        Assert.Equal("a.t", vm.Left.Filter);
        Assert.Single(vm.Left.Items, i => !i.IsParent);
        search.Text = string.Empty;
        Assert.Null(vm.Left.Filter);
        // phase 3: the sidebar instead of the drive buttons, a tag filters the active panel
        var sidebar = w.MacSidebar;
        Assert.NotNull(sidebar);
        Assert.Contains("Trash", sidebar.RowTexts);
        Assert.Contains("Red", sidebar.RowTexts);
        Assert.False(vm.Left.ShowDriveButtons);
        sidebar.Click("Red");
        Assert.Equal("Red", vm.Left.TagFilter);
        sidebar.Click("Red");
        Assert.Null(vm.Left.TagFilter);
        // Recent at the top (Finder's Recents): the recent files as a list in the panel (user's request, 12 December 2026)
        Assert.Equal("Recents", sidebar.RowTexts.First());
        vm.RecordRecentFile(VfsPath.Local(_fx.L("mac", "a.txt")));
        vm.SharedFilesOverride = _ => Task.FromResult<IReadOnlyList<string>>([_fx.L("mac", "b.pdf")]);
        sidebar.Rebuild();
        sidebar.Click("Shared");
        await WaitUntilAsync(() => vm.Left.VirtualTitle == "Shared");
        Assert.Contains(vm.Left.Items, i => i.Entry?.Path == VfsPath.Local(_fx.L("mac", "b.pdf")));
        sidebar.Click("Recents");
        await WaitUntilAsync(() => vm.Left.VirtualTitle == "Recent");
        Assert.Contains(vm.Left.Items, i => i.Entry?.Path == VfsPath.Local(_fx.L("mac", "a.txt")));
        // the list by its name in the toolbar and its menu, not "[folder]" (user's report, 12 December 2026)
        Assert.Contains(toolbar.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Recent");
        var listMenu = toolbar.PathMenuItems(vm.Left.CurrentPath!, vm.Left.VirtualTitle);
        Assert.Equal("✓  Recent", (string)listMenu[0].Header!);
        Assert.DoesNotContain(listMenu.Skip(1), m => ((string)m.Header!).StartsWith('✓'));
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L("mac")));
        // Recent above the groups, the saved connections as Remotes before Tags
        vm.Settings.Connections.Add(new Core.Config.RemoteConnection { Name = "Build server", Host = "example.invalid" });
        sidebar.Rebuild();
        var rows = sidebar.RowTexts.ToList();
        Assert.Equal("Recents", rows[0]);
        Assert.Equal("Shared", rows[1]);
        Assert.True(rows.IndexOf("Build server") > rows.IndexOf("Trash") && rows.IndexOf("Build server") < rows.IndexOf("Red"));
        Assert.True(sidebar.HeaderTexts.ToList().IndexOf("Remotes") == sidebar.HeaderTexts.ToList().IndexOf("Tags") - 1);
        Assert.DoesNotContain("Disconnect", sidebar.ButtonTips("Build server")); // not open
        // the folder's menu only on its name, not on the bar's empty part (user's report, 13 December 2026)
        await SettleAsync();
        Assert.InRange(toolbar.TitleArea.Bounds.Width, 0, 200); // (at this width the name may be hidden altogether)
        // an application without its .app, the see-through menus while the look is on
        Assert.Equal("Demo", vm.Left.Items.Single(i => i.FullName == "Demo.app").ShownName);
        Assert.Equal("Demo", vm.Left.Items.Single(i => i.FullName == "Demo.app").ThumbnailName);
        Assert.True(MacMenus.Applied);
        // a folder made a favorite shows in the sidebar at once, not when the panel is left (user's report, 13 December 2026)
        Assert.DoesNotContain("mac", sidebar.RowTexts);
        vm.ToggleFavorite(vm.Left);
        await SettleAsync();
        Assert.Contains("mac", sidebar.RowTexts);
        vm.ToggleFavorite(vm.Left);
        await SettleAsync();
        Assert.DoesNotContain("mac", sidebar.RowTexts);
        // a section folds at its header and unfolds again
        sidebar.ToggleSection("Locations");
        Assert.DoesNotContain("Trash", sidebar.RowTexts);
        Assert.Contains("Red", sidebar.RowTexts);
        Assert.Contains("Locations", vm.Settings.MacSidebarCollapsed);
        sidebar.ToggleSection("Locations");
        Assert.Contains("Trash", sidebar.RowTexts);
        Assert.Empty(vm.Settings.MacSidebarCollapsed);
        // Quick View after the thumbnails (user's request, 13 December 2026)
        var tips = toolbar.GetVisualDescendants().OfType<Button>().Select(b => ToolTip.GetTip(b) as string).ToList();
        Assert.Equal(tips.IndexOf("Brief view") + 1, tips.IndexOf("Thumbnails"));
        Assert.Equal(tips.IndexOf("Thumbnails") + 1, tips.IndexOf("Quick view"));
        // the folder's icon beside its name (the mouse over it; no system icons headless, so only that it does not fail)
        toolbar.ShowFolderIcon();
        // the folder's menu: from the folder up to the disk, then the computer
        var menu = toolbar.PathMenuItems(VfsPath.Local(_fx.L("mac")));
        Assert.StartsWith("✓", (string)menu[0].Header!, StringComparison.Ordinal);
        Assert.EndsWith("mac", (string)menu[0].Header!, StringComparison.Ordinal);
        Assert.Equal(Path.GetFileName(_fx.L()), (string)menu[1].Header!);
        Assert.True(menu.Count >= 4);
        // the filter box is wider while it has the focus
        double Wanted() => toolbar.SearchBox.GetBaseValue(Layoutable.WidthProperty).Value; // the width it goes to (animated)
        var narrow = Wanted();
        toolbar.FocusSearch();
        Assert.True(Wanted() > narrow);
        vm.RequestPaneFocus();
        await SettleAsync();
        Assert.Equal(narrow, Wanted());
        // the toolbar's row above the sidebar has the sidebar's color, beside it the bar's own (user's report, 12 December 2026)
        await SettleAsync();
        var (above, beside) = w.MacTopPlates;
        Assert.NotNull(above);
        Assert.NotNull(beside);
        Assert.Equal(((ISolidColorBrush)sidebar.Background!).Color, ((ISolidColorBrush)above.Background!).Color);
        Assert.Equal(toolbar.Height, above.Bounds.Height, 1);
        Assert.Equal(sidebar.Bounds.Width + 5, above.Bounds.Width, 1);
        Assert.Equal(above.Bounds.Width, beside.Margin.Left, 1);
        Assert.Equal(Colors.Transparent, ((ISolidColorBrush)toolbar.Background!).Color);
        // Finder's places: the sidebar's button at the sidebar's right edge, back / forward and the folder right after it
        double LeftOf(Control c) => Avalonia.VisualExtensions.TranslatePoint(c, default, w)!.Value.X;
        var back = toolbar.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == "Back");
        var sidebarRight = LeftOf(toolbar.SidebarButton) + toolbar.SidebarButton.Bounds.Width;
        Assert.InRange(sidebarRight, above.Bounds.Width - 40, above.Bounds.Width);
        Assert.InRange(LeftOf(back), above.Bounds.Width, above.Bounds.Width + 30);
        if (Environment.GetEnvironmentVariable("FM_SCREENSHOT_DIR") is { Length: > 0 } shots)
        {
            Directory.CreateDirectory(shots);
            await SettleAsync();
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, "maclook.png"));
            var width = w.Width;
            w.Width = 1440;
            await SettleAsync();
            w.CaptureRenderedFrame()!.SavePng(Path.Combine(shots, "maclook-wide.png"));
            w.Width = width;
            await SettleAsync();
        }

        await vm.ExecuteAsync("nc_ToggleSidebar");
        await SettleAsync();
        Assert.Null(w.MacSidebar);
        Assert.InRange(LeftOf(toolbar.SidebarButton), 70, 100); // after the window's buttons
        Assert.InRange(LeftOf(back), LeftOf(toolbar.SidebarButton) + toolbar.SidebarButton.Bounds.Width, 200);
        Assert.True(vm.Left.ShowDriveButtons || !vm.Settings.TwoDriveBars);
        await vm.ExecuteAsync("nc_ToggleSidebar");
        await SettleAsync();
        Assert.NotNull(w.MacSidebar);

        // back to the classic look
        MacLook.Set(false);
        vm.ApplySettings();
        await SettleAsync();
        Assert.Null(w.MacToolbar);
        Assert.False(MacMenus.Applied);
        Assert.True(w.TopBarHost.IsVisible);
        Assert.False(w.ExtendClientAreaToDecorationsHint);
        Assert.Equal(Dock.Top, DockPanel.GetDock(view.PathRow));
        Assert.True(vm.ShowCommandLine);
        Assert.Contains("Attributes", DetailColumns.For(vm.Left).Select(c => c.Key));
        Assert.NotEqual("—", vm.Left.Items.Single(i => i.FullName == "Folder").SizeText);
    }
}
