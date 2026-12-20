using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using NextCommander.App.Services;
using NextCommander.App.ViewModels;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Tests;

/// <summary>Edit > Clipboard history (Ctrl+Shift+V; user's request, 19 December 2026).</summary>
public sealed class ClipboardHistoryTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task Copied_files_and_texts_are_kept_and_pasted_again_from_the_list()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.Settings.ClipboardHistory.Clear();
        var right = Directory.CreateDirectory(_fx.R("target")).FullName;

        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        await vm.ExecuteAsync("nc_CopyToClipboard");
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "b.log");
        await vm.ExecuteAsync("nc_CopyNamesToClip");
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        await vm.ExecuteAsync("nc_CopyToClipboard"); // the same files again: moved to the top, not kept twice

        var entries = vm.ClipboardHistoryEntries;
        Assert.Equal(2, entries.Count);
        Assert.Equal(ClipboardEntryKind.Files, entries[0].Kind);
        Assert.Equal([_fx.L("a.txt")], entries[0].Items);
        Assert.Equal(ClipboardEntryKind.Text, entries[1].Kind);
        Assert.Equal("b.log", entries[1].Text);

        // choosing the files pastes them into the active panel
        await vm.Right.NavigateAsync(VfsPath.Local(right));
        await vm.ExecuteAsync("nc_FocusSide right");
        IReadOnlyList<QuickListItem>? shown = null;
        _fx.Dialogs.QuickListHandler = items =>
        {
            shown = items;
            return new QuickListResult(items[0], -1);
        };
        await vm.ExecuteAsync("nc_ClipboardHistory");
        Assert.NotNull(shown);
        Assert.Equal(["a.txt", "b.log"], shown!.Select(i => i.Text));
        Assert.StartsWith("Copied from ", shown![0].Detail, StringComparison.Ordinal);
        Assert.StartsWith("Text · ", shown![1].Detail, StringComparison.Ordinal);
        await UiFixture.WaitUntilAsync(() => File.Exists(Path.Combine(right, "a.txt")));
        Assert.True(File.Exists(_fx.L("a.txt"))); // copied, not moved

        // choosing the text puts it on the clipboard again
        _fx.Dialogs.QuickListHandler = items => new QuickListResult(items.Single(i => i.Text == "b.log"), -1);
        await vm.ExecuteAsync("nc_ClipboardHistory");
        Assert.Equal("b.log", await vm.Clipboard!.TryGetTextAsync());
        Assert.Equal("b.log", vm.ClipboardHistoryEntries[0].Text);

        // Clear history asks, then empties the list
        _fx.Dialogs.QuickListHandler = items => new QuickListResult(items[0], 1);
        _fx.Dialogs.ConfirmAnswer = true;
        await vm.ExecuteAsync("nc_ClipboardHistory");
        Assert.Empty(vm.ClipboardHistoryEntries);

        await vm.ExecuteAsync("nc_ClipboardHistory");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("Nothing was copied yet", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Cut_files_are_moved_and_files_that_are_gone_are_said()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.Settings.ClipboardHistory.Clear();
        var right = Directory.CreateDirectory(_fx.R("moved")).FullName;

        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "file2.txt");
        await vm.ExecuteAsync("nc_CutToClipboard");
        Assert.True(vm.ClipboardHistoryEntries[0].Cut);

        await vm.Right.NavigateAsync(VfsPath.Local(right));
        await vm.ExecuteAsync("nc_FocusSide right");
        _fx.Dialogs.QuickListHandler = items => new QuickListResult(items[0], -1);
        await vm.ExecuteAsync("nc_ClipboardHistory");
        await UiFixture.WaitUntilAsync(() => File.Exists(Path.Combine(right, "file2.txt")) && !File.Exists(_fx.L("file2.txt")));

        await vm.ExecuteAsync("nc_ClipboardHistory");
        Assert.Contains(_fx.Dialogs.Messages, m => m.Contains("no longer there", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task The_length_is_a_setting()
    {
        var (_, vm) = await _fx.OpenAsync();
        vm.Settings.ClipboardHistory.Clear();
        vm.Settings.ClipboardHistoryLength = 1;
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "a.txt");
        await vm.ExecuteAsync("nc_CopyNamesToClip");
        await vm.ExecuteAsync("nc_CopyFullNamesToClip");
        Assert.Equal([_fx.L("a.txt")], vm.ClipboardHistoryEntries.Select(e => e.Text));

        vm.Settings.ClipboardHistoryLength = 0;
        await vm.ExecuteAsync("nc_CopySrcPathToClip");
        Assert.Empty(vm.ClipboardHistoryEntries);
    }
    [AvaloniaFact]
    public async Task What_other_programs_copy_is_kept_unless_it_is_concealed()
    {
        // user's request, 20 December 2026: the history also takes other programs' copies, never a password manager's
        var (w, vm) = await _fx.OpenAsync();
        vm.Settings.ClipboardHistory.Clear();
        long count = 1;
        vm.StartClipboardWatch(() => count, timer: false);
        var watcher = vm.ClipboardWatcher!;
        var clipboard = vm.Clipboard!;

        // a text another program copied
        await clipboard.SetTextAsync("from another program");
        count++;
        await watcher.CheckAsync();
        Assert.Equal("from another program", vm.ClipboardHistoryEntries[0].Text);

        // no change: nothing read again
        vm.Settings.ClipboardHistory.Clear();
        await watcher.CheckAsync();
        Assert.Empty(vm.ClipboardHistoryEntries);

        // files another program copied (a file manager)
        var entry = (await vm.Left.GetEntryAsync(VfsPath.Local(_fx.L("a.txt"))))!;
        await clipboard.SetDataAsync(await FileClipboard.CreateTransferAsync(w.StorageProvider, [entry]));
        count++;
        await watcher.CheckAsync();
        Assert.Equal(ClipboardEntryKind.Files, vm.ClipboardHistoryEntries[0].Kind);
        Assert.Equal([_fx.L("a.txt")], vm.ClipboardHistoryEntries[0].Items);

        // a password manager's copy: marked concealed, not kept
        var secret = new Avalonia.Input.DataTransfer();
        var item = Avalonia.Input.DataTransferItem.CreateText("hunter2");
        item.Set(Avalonia.Input.DataFormat.CreateStringPlatformFormat("org.nspasteboard.ConcealedType"), string.Empty);
        secret.Add(item);
        await clipboard.SetDataAsync(secret);
        count++;
        await watcher.CheckAsync();
        Assert.DoesNotContain(vm.ClipboardHistoryEntries, e => e.Text == "hunter2");

        // the program's own copy is recorded where it is made, once
        await vm.Left.NavigateAsync(VfsPath.Local(_fx.L()), "b.log");
        count++;
        await vm.ExecuteAsync("nc_CopyNamesToClip");
        await watcher.CheckAsync();
        Assert.Single(vm.ClipboardHistoryEntries, e => e.Text == "b.log");

        // the switch off: nothing taken
        vm.Settings.ClipboardWatchOthers = false;
        await clipboard.SetTextAsync("not kept");
        count++;
        await watcher.CheckAsync();
        Assert.DoesNotContain(vm.ClipboardHistoryEntries, e => e.Text == "not kept");
    }

    [AvaloniaFact]
    public void Files_cut_in_a_gnome_file_manager_are_told_apart()
    {
        Assert.True(NextCommander.App.Services.FileClipboard.IsGnomeCut("cut\nfile:///home/a/x.txt"u8));
        Assert.False(NextCommander.App.Services.FileClipboard.IsGnomeCut("copy\nfile:///home/a/x.txt"u8));
        Assert.False(NextCommander.App.Services.FileClipboard.IsGnomeCut(""u8));
    }
}

