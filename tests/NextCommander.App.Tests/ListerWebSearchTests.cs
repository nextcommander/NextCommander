using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input.Platform;
using NextCommander.Core.Tools;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The Lister's "Search the web" (user's request, 1 December 2026): Google, Bing, Yandex for the selected text.</summary>
public sealed class ListerWebSearchTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    [AvaloniaFact]
    public async Task The_menu_offers_the_engines_only_with_a_selection()
    {
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllText(_fx.L("notes.txt"), "First line\nNextCommander file manager\n");
        var entry = (await new NextCommander.Vfs.Local.LocalFileSystemProvider().GetEntryAsync(VfsPath.Local(_fx.L("notes.txt")), CancellationToken.None))!;
        var window = _fx.Track(new Views.Lister.ListerWindow(new Services.ListerRequest([entry], 0, vm.Tools)));
        window.Show();
        await WaitUntilAsync(() => window.View.Entry is not null && window.View.Loading is { IsCompleted: true });
        await SettleAsync(2);
        Assert.True(window.View.UsesEditor);

        MenuItem SearchItem()
        {
            var menu = window.View.ContextMenu!;
            menu.Open(window.View);
            var item = menu.Items.OfType<MenuItem>().Single(m => Equals(m.Header, "Search the web"));
            menu.Close();
            return item;
        }

        Assert.False(SearchItem().IsVisible); // nothing selected
        Assert.Null(window.View.SelectedTextForSearch());

        var editor = window.View.Editor;
        var start = editor.Document.Text.IndexOf("NextCommander", StringComparison.Ordinal);
        editor.Select(start, "NextCommander file manager".Length);
        var item = SearchItem();
        Assert.True(item.IsVisible);
        Assert.Equal(["Google", "Bing", "Yandex"], item.Items.OfType<MenuItem>().Select(m => (string)m.Header!));
        Assert.True(item.Icon is Control);
        Assert.Equal("NextCommander file manager", window.View.SelectedTextForSearch());
        Assert.Equal("https://www.bing.com/search?q=NextCommander%20file%20manager",
            WebSearch.UrlFor(WebSearch.Engines[1], window.View.SelectedTextForSearch()));
    }

    [AvaloniaFact]
    public async Task Copy_in_the_menu_puts_the_selected_text_on_the_clipboard()
    {
        // user's request, 19 December 2026: Copy in the Lister's right-click menu
        var (_, vm) = await _fx.OpenAsync();
        File.WriteAllText(_fx.L("notes.txt"), "First line\nNextCommander file manager\n");
        var entry = (await new NextCommander.Vfs.Local.LocalFileSystemProvider().GetEntryAsync(VfsPath.Local(_fx.L("notes.txt")), CancellationToken.None))!;
        var window = _fx.Track(new Views.Lister.ListerWindow(new Services.ListerRequest([entry], 0, vm.Tools)));
        window.Show();
        await WaitUntilAsync(() => window.View.Entry is not null && window.View.Loading is { IsCompleted: true });
        await SettleAsync(2);

        MenuItem CopyItem()
        {
            var menu = window.View.ContextMenu!;
            menu.Open(window.View);
            var item = menu.Items.OfType<MenuItem>().First();
            menu.Close();
            return item;
        }

        Assert.Equal("Copy", CopyItem().Header);
        Assert.False(CopyItem().IsEnabled); // nothing selected
        Assert.True(CopyItem().Icon is Control);

        var editor = window.View.Editor;
        editor.Select(editor.Document.Text.IndexOf("NextCommander", StringComparison.Ordinal), "NextCommander".Length);
        var copy = CopyItem();
        Assert.True(copy.IsEnabled);
        copy.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
        await SettleAsync(2);
        Assert.Equal("NextCommander", await window.Clipboard!.TryGetTextAsync());
    }
}
