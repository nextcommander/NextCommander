using System.Buffers.Binary;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using NextCommander.App.Views.Tools;
using NextCommander.Core.Rename;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>The smart presets of the multi-rename tool: one click fills the options, the values are read in the background.</summary>
public sealed class SmartRenamePresetTests : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    /// <summary>An MP3 of an ID3v2.3 tag (TIT2, TPE1, TALB, TRCK) and silent MPEG frames.</summary>
    private static byte[] Mp3(string title, string artist, string album, string track)
    {
        static byte[] Frame(string id, string text)
        {
            byte[] body = [0, .. Encoding.Latin1.GetBytes(text)];
            var frame = new byte[10 + body.Length];
            Encoding.ASCII.GetBytes(id).CopyTo(frame, 0);
            BinaryPrimitives.WriteInt32BigEndian(frame.AsSpan(4), body.Length);
            body.CopyTo(frame, 10);
            return frame;
        }
        byte[] frames = [.. Frame("TIT2", title), .. Frame("TPE1", artist), .. Frame("TALB", album), .. Frame("TRCK", track)];
        var size = frames.Length;
        byte[] header = [(byte)'I', (byte)'D', (byte)'3', 3, 0, 0, (byte)((size >> 21) & 0x7F), (byte)((size >> 14) & 0x7F), (byte)((size >> 7) & 0x7F), (byte)(size & 0x7F)];
        var audio = new List<byte>();
        for (var i = 0; i < 4; i++)
        {
            audio.AddRange([0xFF, 0xFB, 0x90, 0x00]);
            audio.AddRange(new byte[413]);
        }
        return [.. header, .. frames, .. audio];
    }

    [AvaloniaFact]
    public async Task A_smart_preset_fills_the_options_and_reads_the_values_in_the_background()
    {
        var (_, vm) = await _fx.OpenAsync();
        var dir = _fx.L("smart");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "track3.mp3"), Mp3("Innuendo", "Queen", "Innuendo", "3/12"));
        File.WriteAllBytes(Path.Combine(dir, "untagged.mp3"), Mp3(string.Empty, string.Empty, string.Empty, string.Empty));
        File.WriteAllText(Path.Combine(dir, "notes.txt"), "\n# ignored\nShopping: list\nmilk\n");
        var folder = VfsPath.Local(dir);
        var entries = (await vm.Tools.Registry.Resolve(folder).ListAsync(folder, CancellationToken.None))
            .Where(e => !e.IsDirectory).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
        var window = _fx.Track(new MultiRenameWindow(entries, vm.Tools, () => Task.CompletedTask));
        window.Show();
        await SettleAsync(4);

        // the menu lists every preset; choosing one fills the masks and the numbering of same names
        var menu = window.SmartPresetsMenu!;
        Assert.Equal(SmartRenamePresets.All.Count, menu.Items.Count);
        var music = menu.Items.OfType<MenuItem>().Single(i => (string?)i.Header == "Music from tags: 01 Artist - Title");
        music.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal("[Track:2] [Artist] - [Title]", window.Options.NameMask);
        Assert.Equal(RenameDuplicates.Number, window.Options.Duplicates);
        await window.ValuesRead;
        await SettleAsync(4);

        Assert.False(window.ReadingValues);
        Assert.Equal("03 Queen - Innuendo.mp3", window.Rows.Single(r => r.OldName == "track3.mp3").NewName);
        var untagged = window.Rows.Single(r => r.OldName == "untagged.mp3");
        Assert.Equal(RenameIssue.NoValue, untagged.Item.Issue);
        Assert.Equal("no value", untagged.Note);
        Assert.Equal(RenameIssue.NoValue, window.Rows.Single(r => r.OldName == "notes.txt").Item.Issue);
        Assert.Equal("2 files have no value for a placeholder: they are not renamed.", window.FieldNote);
        Assert.True(window.CanRename);

        // documents by their title: the text file's first line, cleaned for a name
        window.ApplySmartPreset(SmartRenamePresets.All.Single(p => p.Id == "doctitle"));
        await window.ValuesRead;
        await SettleAsync(4);
        Assert.Equal("ignored.txt", window.Rows.Single(r => r.OldName == "notes.txt").NewName); // a .txt: its first line, "#" left out
        Assert.Equal(RenameIssue.NoValue, window.Rows.Single(r => r.OldName == "track3.mp3").Item.Issue);

        // renaming: only the rows with values; the values follow the renamed file
        window.ApplySmartPreset(SmartRenamePresets.All.Single(p => p.Id == "musictrack"));
        await SettleAsync(4);
        await window.RunAsync();
        Assert.True(File.Exists(Path.Combine(dir, "03 Queen - Innuendo.mp3")));
        Assert.True(File.Exists(Path.Combine(dir, "untagged.mp3")));
        Assert.True(File.Exists(Path.Combine(dir, "notes.txt")));
        Assert.Equal("03 Queen - Innuendo.mp3", window.Rows.Single(r => r.OldName == "03 Queen - Innuendo.mp3").NewName);
    }
}
