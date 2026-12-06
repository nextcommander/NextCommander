using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using NextCommander.App.Views.Editor;
using NextCommander.App.Views.Lister;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The Lister's hex editor (user's request, 6 December 2026): Ctrl+E, typing over bytes, undo, Ctrl+S.</summary>
public sealed class HexEditorTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private static readonly byte[] s_bytes = [.. Enumerable.Range(0, 64).Select(i => (byte)i)];

    private Services.ToolContext? _tools;

    private async Task<ListerWindow> OpenAsync(params string[] names)
    {
        var (_, vm) = await _fx.OpenAsync();
        _tools = vm.Tools;
        var entries = new List<VfsEntry>();
        foreach (var name in names)
        {
            File.WriteAllBytes(_fx.L(name), s_bytes);
            entries.Add((await new NextCommander.Vfs.Local.LocalFileSystemProvider().GetEntryAsync(VfsPath.Local(_fx.L(name)), CancellationToken.None))!);
        }
        var window = _fx.Track(new ListerWindow(new Services.ListerRequest(entries, 0, vm.Tools)));
        window.Show();
        await WaitUntilAsync(() => window.View.Entry is not null && window.View.Loading is { IsCompleted: true });
        await SettleAsync(2);
        Assert.Equal(ListerMode.Hex, window.View.Mode);
        window.View.FocusContent();
        return window;
    }

    private static void Command(ListerWindow window, PhysicalKey key, RawInputModifiers more = RawInputModifiers.None) =>
        window.KeyPressQwerty(key, RawInputModifiers.Control | more);

    [AvaloniaFact]
    public async Task Typed_bytes_are_kept_until_saved_and_undo_takes_them_back()
    {
        var window = await OpenAsync("data.bin");
        var view = window.View;
        Command(window, PhysicalKey.E);
        await SettleAsync();
        Assert.True(view.IsEditingBytes);
        Assert.Equal(0, view.ByteView.Caret);

        window.KeyTextInput("ff");
        Assert.Equal(1, view.ByteView.Caret);
        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None); // the characters column
        Assert.True(view.ByteView.CaretInText);
        window.KeyTextInput("A");
        window.KeyTextInput("n"); // a letter is typed there, not the Lister's "next file"
        await SettleAsync();
        Assert.Equal(3, view.ByteView.Caret);
        Assert.Contains("3 bytes changed", view.StatusText, StringComparison.Ordinal);
        Assert.StartsWith("00000000  FF 41 6E 03", view.ByteView.VisibleText[0], StringComparison.Ordinal);
        Assert.Equal(s_bytes, File.ReadAllBytes(_fx.L("data.bin"))); // nothing written yet

        Command(window, PhysicalKey.Z);
        await SettleAsync();
        Assert.Equal(2, view.ByteView.Caret);
        Assert.Contains("2 bytes changed", view.StatusText, StringComparison.Ordinal);
        Command(window, PhysicalKey.Y);
        Assert.Contains("3 bytes changed", view.StatusText, StringComparison.Ordinal);

        Command(window, PhysicalKey.S);
        await WaitUntilAsync(() => !view.HasUnsavedBytes && view.IsEditingBytes && view.Loading is { IsCompleted: true });
        var saved = File.ReadAllBytes(_fx.L("data.bin"));
        Assert.Equal(64, saved.Length);
        Assert.Equal(new byte[] { 0xFF, 0x41, 0x6E }, saved[..3]);
        Assert.Equal(s_bytes[3..], saved[3..]);
        Assert.Equal(2, view.ByteView.Caret); // still editing at the same place (redo put the cursor on the byte it changed)
        Assert.StartsWith("00000000  FF 41 6E 03", view.ByteView.VisibleText[0], StringComparison.Ordinal);

        Command(window, PhysicalKey.E);
        await SettleAsync();
        Assert.False(view.IsEditingBytes);
    }

    [AvaloniaFact]
    public async Task Unsaved_changes_are_asked_about_before_closing_or_another_file()
    {
        var window = await OpenAsync("one.bin", "two.bin");
        var view = window.View;
        Assert.True(await view.StartEditingAsync());
        window.KeyTextInput("12");
        Assert.True(view.HasUnsavedBytes);

        var asked = 0;
        view.AskSaveBytes = _ =>
        {
            asked++;
            return Task.FromResult(SaveChoice.Cancel);
        };
        Assert.False(await window.MoveAsync(1)); // cancel: stays on the file
        Assert.Equal("one.bin", view.Entry!.Name);
        window.Close();
        await SettleAsync();
        Assert.True(window.IsVisible);
        Assert.Equal(2, asked);

        view.AskSaveBytes = _ => Task.FromResult(SaveChoice.Discard);
        Assert.True(await window.MoveAsync(1));
        Assert.Equal("two.bin", view.Entry!.Name);
        Assert.False(view.IsEditingBytes);
        Assert.Equal(s_bytes, File.ReadAllBytes(_fx.L("one.bin")));

        Assert.True(await view.StartEditingAsync());
        window.KeyTextInput("AB");
        view.AskSaveBytes = _ => Task.FromResult(SaveChoice.Save);
        window.Close();
        await WaitUntilAsync(() => !window.IsVisible);
        Assert.Equal(0xAB, File.ReadAllBytes(_fx.L("two.bin"))[0]);
    }

    [AvaloniaFact]
    public async Task Only_hex_digits_are_typed_in_the_hex_column_and_the_quick_view_does_not_edit()
    {
        var window = await OpenAsync("digits.bin");
        var view = window.View;
        Assert.True(await view.StartEditingAsync());
        window.KeyTextInput("xz-");
        Assert.False(view.HasUnsavedBytes);
        window.KeyTextInput("7");
        Assert.Equal(0, view.ByteView.Caret); // the first digit of the byte
        window.KeyTextInput("e");
        Assert.Equal(1, view.ByteView.Caret);
        Assert.StartsWith("00000000  7E 01", view.ByteView.VisibleText[0], StringComparison.Ordinal);

        // the cursor keys move by byte and by row
        window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
        Assert.Equal(17, view.ByteView.Caret);
        window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.Control);
        Assert.Equal(63, view.ByteView.Caret);
        window.KeyTextInput("99"); // the last byte: the cursor stays on it
        Assert.Equal(63, view.ByteView.Caret);
        view.AskSaveBytes = _ => Task.FromResult(SaveChoice.Discard);

        var quick = new ListerView(_tools!);
        Assert.False(quick.AllowsEditing);
        Assert.False(await quick.StartEditingAsync());
    }

    [AvaloniaFact]
    public async Task Insert_mode_puts_bytes_in_and_delete_takes_them_out()
    {
        var window = await OpenAsync("grow.bin");
        var view = window.View;
        Assert.True(await view.StartEditingAsync());
        window.KeyPressQwerty(PhysicalKey.Insert, RawInputModifiers.None);
        Assert.True(view.ByteView.InsertMode);
        window.KeyTextInput("ab"); // one new byte before 00
        window.KeyTextInput("c"); // the first digit of the next new byte
        await SettleAsync();
        Assert.StartsWith("00000000  AB C0 00 01", view.ByteView.VisibleText[0], StringComparison.Ordinal);
        Assert.Contains("2 bytes longer", view.StatusText, StringComparison.Ordinal);
        Assert.Contains("Insert", view.StatusText, StringComparison.Ordinal);

        window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None); // the byte before the cursor: AB
        await SettleAsync();
        Assert.StartsWith("00000000  C0 00 01", view.ByteView.VisibleText[0], StringComparison.Ordinal);
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None); // the byte at the cursor: C0
        Assert.Equal(0, view.ByteView.Caret);
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None); // 00
        await SettleAsync();
        Assert.StartsWith("00000000  01 02", view.ByteView.VisibleText[0], StringComparison.Ordinal);
        Assert.Contains("1 bytes shorter", view.StatusText, StringComparison.Ordinal);

        // the end of the file: the cursor stands after the last byte and typing appends
        window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.Control);
        Assert.Equal(63, view.ByteView.Caret);
        window.KeyTextInput("ee");
        Command(window, PhysicalKey.S);
        await WaitUntilAsync(() => !view.HasUnsavedBytes && view.Loading is { IsCompleted: true });
        var saved = File.ReadAllBytes(_fx.L("grow.bin"));
        Assert.Equal([.. s_bytes[1..], 0xEE], saved);

        // undo of a size change after saving starts again from the saved file
        Assert.False(view.HasUnsavedBytes);
        Assert.True(view.IsEditingBytes);
    }

    [AvaloniaFact]
    public async Task A_selection_is_deleted_filled_or_pasted_over()
    {
        var window = await OpenAsync("select.bin");
        var view = window.View;
        Assert.True(await view.StartEditingAsync());
        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        Assert.Equal((0L, 3L), view.ByteView.Selection);

        view.AskEditText = (_, _, _) => Task.FromResult<string?>("de ad");
        await view.FillSelectionAsync();
        await SettleAsync();
        Assert.StartsWith("00000000  DE AD DE 03", view.ByteView.VisibleText[0], StringComparison.Ordinal);

        view.ReadClipboardText = () => Task.FromResult<string?>("4D 5A 90");
        await view.PasteBytesAsync(); // over the selection, which is still the three filled bytes
        await SettleAsync();
        Assert.StartsWith("00000000  4D 5A 90 03", view.ByteView.VisibleText[0], StringComparison.Ordinal);
        Assert.Equal(3, view.ByteView.Caret);

        window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
        view.ReadClipboardText = () => Task.FromResult<string?>("Hi");
        await view.PasteBytesAsync(); // the characters column: the text, over the bytes from the cursor
        await SettleAsync();
        Assert.StartsWith("00000000  4D 5A 90 48 69 05", view.ByteView.VisibleText[0], StringComparison.Ordinal);

        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
        await SettleAsync();
        Assert.StartsWith("00000000  4D 5A 90 48 69 07", view.ByteView.VisibleText[0], StringComparison.Ordinal);
        Assert.Contains("2 bytes shorter", view.StatusText, StringComparison.Ordinal);

        Command(window, PhysicalKey.Z);
        await SettleAsync();
        Assert.StartsWith("00000000  4D 5A 90 48 69 05", view.ByteView.VisibleText[0], StringComparison.Ordinal);
        view.AskSaveBytes = _ => Task.FromResult(SaveChoice.Discard);
    }

    [AvaloniaFact]
    public async Task Go_to_offset_in_the_hex_view_and_the_editor()
    {
        var window = await OpenAsync("goto.bin");
        var view = window.View;
        view.AskEditText = (_, _, _) => Task.FromResult<string?>("0x20");
        Command(window, PhysicalKey.G);
        await SettleAsync();
        Assert.Equal((0x20L, 0x21L), view.ByteView.Selection);

        Assert.True(await view.StartEditingAsync());
        view.AskEditText = (_, _, _) => Task.FromResult<string?>("+10");
        await view.GoToOffsetAsync();
        Assert.Equal(0x20 + 10, view.ByteView.Caret);
        var told = new List<string>();
        view.ShowEditMessage = m =>
        {
            told.Add(m);
            return Task.CompletedTask;
        };
        view.AskEditText = (_, _, _) => Task.FromResult<string?>("1000");
        await view.GoToOffsetAsync();
        Assert.Single(told);
        Assert.Equal(0x20 + 10, view.ByteView.Caret);
    }

    [AvaloniaFact]
    public async Task An_empty_file_is_written_in_insert_mode()
    {
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllBytes(_fx.L("empty.bin"), []);
        var entry = (await new NextCommander.Vfs.Local.LocalFileSystemProvider().GetEntryAsync(VfsPath.Local(_fx.L("empty.bin")), CancellationToken.None))!;
        var window = _fx.Track(new ListerWindow(new Services.ListerRequest([entry], 0, vm.Tools)));
        window.Show();
        await WaitUntilAsync(() => window.View.Entry is not null && window.View.Loading is { IsCompleted: true });
        await SettleAsync(2);
        var view = window.View;
        if (view.Mode != ListerMode.Hex)
        {
            await view.SetModeAsync(ListerMode.Hex);
        }
        Assert.True(await view.StartEditingAsync());
        Assert.True(view.ByteView.InsertMode);
        window.KeyTextInput("0102");
        await view.SaveBytesAsync();
        Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(_fx.L("empty.bin")));
    }
}
