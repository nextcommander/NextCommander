using Avalonia.Headless.XUnit;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>Shift+Delete permanently deletes the cursor's file (user's report, 3 December 2026: it did not work).</summary>
[Collection("Appearance")]
public sealed class DeletePermanentTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task Shift_Delete_is_bound_to_delete_permanently()
    {
        var (_, vm) = await _fx.OpenAsync();
        Assert.Equal("nc_DeletePermanent", vm.Hotkeys.CommandFor("Shift+Delete"));
        Assert.Equal("nc_DeletePermanent", vm.Hotkeys.CommandFor("Shift+F8"));
    }

    [AvaloniaFact]
    public async Task The_command_deletes_the_cursor_file_for_good()
    {
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllText(_fx.L("gone.txt"), "x");
        await vm.Left.RefreshAsync();
        vm.Left.CursorItem = vm.Left.Items.First(i => i.FullName == "gone.txt");
        _fx.Dialogs.ConfirmAnswer = true; // "Delete permanently? ..."
        await vm.ExecuteAsync("nc_DeletePermanent");
        await WaitUntilAsync(() => !File.Exists(_fx.L("gone.txt")));
        Assert.False(File.Exists(_fx.L("gone.txt")));
        Assert.DoesNotContain(vm.Left.Items, i => i.FullName == "gone.txt");
    }

    [AvaloniaFact]
    public async Task A_shell_operation_refreshes_when_the_window_is_active_again()
    {
        // Explorer's delete confirmation takes the focus; its delete finishes after the window is active again, so the
        // refresh waits for that, not for a timer (user's report, 3 December 2026)
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllText(_fx.L("shell.txt"), "x");
        await vm.Left.RefreshAsync();
        Assert.Contains(vm.Left.Items, i => i.FullName == "shell.txt");

        vm.ShellOperationPending = true; // set by the panel after Explorer's context menu ran
        vm.OnWindowDeactivated();        // the confirmation window took the focus
        File.Delete(_fx.L("shell.txt")); // Explorer deleted it while NextCommander was in the background
        await vm.OnWindowActivatedAsync();   // the focus comes back
        await WaitUntilAsync(() => !vm.Left.Items.Any(i => i.FullName == "shell.txt"));
        Assert.DoesNotContain(vm.Left.Items, i => i.FullName == "shell.txt");
        Assert.False(vm.ShellOperationPending);
    }
}
