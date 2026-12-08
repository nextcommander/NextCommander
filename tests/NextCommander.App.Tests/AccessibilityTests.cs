using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using NextCommander.App.Controls;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Screen readers: every visible button has a name, the program's own file lists say the file under the cursor.</summary>
[Collection("Appearance")]
public sealed class AccessibilityTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    /// <summary>The visible buttons of <paramref name="root"/> that a screen reader could only call "button".</summary>
    internal static List<string> Unnamed(Control root) =>
        [.. root.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0)
            .Where(b => string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(b).GetName()))
            .Select(b => $"{b.GetType().Name} {b.Name} .{string.Join(".", b.Classes)} tip={ToolTip.GetTip(b)?.GetType().Name} dc={b.DataContext?.GetType().Name} content={b.Content?.GetType().Name} in {b.GetVisualAncestors().OfType<Control>().FirstOrDefault(a => a.Name is { Length: > 0 } && !a.Name.StartsWith("PART_", StringComparison.Ordinal))?.Name}")
            .Distinct()];

    [AvaloniaFact]
    public async Task Every_button_of_the_main_window_has_a_name()
    {
        var (w, vm) = await _fx.OpenAsync();
        await SettleAsync();
        var unnamed = Unnamed(w);
        Assert.True(unnamed.Count == 0, string.Join("\n", unnamed));
        // the brief view and the thumbnails: the list says the file under the cursor
        foreach (var mode in new[] { "nc_SrcShort", "nc_SrcThumbs" })
        {
            await vm.ExecuteAsync(mode);
            await SettleAsync();
            var list = w.GetVisualDescendants().OfType<Control>().First(c => c is BriefListControl or ThumbnailListControl && c.IsEffectivelyVisible);
            var peer = ControlAutomationPeer.CreatePeerForElement(list);
            Assert.Equal(Avalonia.Automation.Peers.AutomationControlType.List, peer.GetAutomationControlType());
            vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "a.txt");
            await SettleAsync();
            Assert.StartsWith("a.txt, file, ", peer.GetName(), StringComparison.Ordinal);
            vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "sub");
            await SettleAsync();
            Assert.StartsWith("sub, folder", peer.GetName(), StringComparison.Ordinal);
        }
        await vm.ExecuteAsync("nc_SrcLong");

        // the pages and the tools over a panel
        foreach (var command in new[] { "nc_Config", "nc_RemoteConnection", "nc_SyncDirs", "nc_FindDuplicates", "nc_DiskUsage", "nc_ToggleTerminal" })
        {
            await vm.ExecuteAsync(command);
            await SettleAsync();
            await Task.Delay(200);
            await SettleAsync();
            unnamed = Unnamed(w);
            Assert.True(unnamed.Count == 0, command + ":\n" + string.Join("\n", unnamed));
            w.SelectPage(Views.WorkspacePage.Files);
            await SettleAsync();
        }
    }

    [AvaloniaFact]
    public async Task F10_opens_the_main_menu_for_the_arrow_keys()
    {
        var (w, _) = await _fx.OpenAsync();
        await SettleAsync();
        var menu = w.FindControl<Menu>("MainMenu")!;
        Avalonia.Headless.HeadlessWindowExtensions.KeyPress(w, Avalonia.Input.Key.F10, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.F10, null);
        await SettleAsync();
        Assert.True(menu.IsOpen);
        var files = menu.Items.OfType<MenuItem>().First();
        Assert.True(files.IsKeyboardFocusWithin);
        Avalonia.Headless.HeadlessWindowExtensions.KeyPress(w, Avalonia.Input.Key.Down, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.ArrowDown, null);
        await SettleAsync();
        Assert.True(files.IsSubMenuOpen); // its items, made on the way
        Assert.Contains(files.Items.OfType<MenuItem>(), m => m.CommandParameter as string == "nc_SetAttrib");
        Avalonia.Headless.HeadlessWindowExtensions.KeyPress(w, Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
        Avalonia.Headless.HeadlessWindowExtensions.KeyPress(w, Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null);
        await SettleAsync();
        Assert.False(menu.IsOpen);
    }
}
