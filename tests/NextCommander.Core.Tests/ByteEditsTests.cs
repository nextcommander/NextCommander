using NextCommander.Core.Text;

namespace NextCommander.Core.Tests;

/// <summary>The hex editor's changes (user's request, 6 December 2026): kept beside the file, undone, saved in place.</summary>
public sealed class ByteEditsTests
{
    private static readonly byte[] s_file = [.. Enumerable.Range(0, 64).Select(i => (byte)i)];

    [Fact]
    public void Changes_show_through_the_source_and_go_back_with_undo()
    {
        var edits = new ByteEdits();
        var source = new EditedSource(new MemorySource(s_file), edits);
        Assert.True(edits.Set(2, 0xAA, s_file[2]));
        Assert.True(edits.Set(3, 0xBB, s_file[3]));
        Assert.False(edits.Set(4, 4, s_file[4])); // the same byte: nothing
        Assert.Equal(new byte[] { 1, 0xAA, 0xBB, 4 }, source.ReadBytes(1, 4));
        Assert.Equal(2, edits.Count);

        Assert.Equal(3, edits.Undo());
        Assert.Equal(new byte[] { 0xAA, 3 }, source.ReadBytes(2, 2));
        Assert.Equal(3, edits.Redo());
        Assert.Equal(new byte[] { 0xAA, 0xBB }, source.ReadBytes(2, 2));
        Assert.Null(edits.Redo());

        // changed twice: undo goes back one change at a time
        edits.Set(2, 0xCC, s_file[2]);
        Assert.Equal(0xCC, source.ReadBytes(2, 1)[0]);
        edits.Undo();
        Assert.Equal(0xAA, source.ReadBytes(2, 1)[0]);
        edits.Undo();
        edits.Undo();
        Assert.False(edits.IsModified);
        Assert.Null(edits.Undo());
    }

    [Fact]
    public void Setting_the_file_byte_again_is_no_change()
    {
        var edits = new ByteEdits();
        edits.Set(10, 0xFF, s_file[10]);
        edits.Set(10, s_file[10], s_file[10]);
        Assert.False(edits.IsModified);
        Assert.True(edits.CanUndo); // still a step: back to 0xFF
        edits.Undo();
        Assert.True(edits.TryGet(10, out var value));
        Assert.Equal(0xFF, value);
    }

    [Fact]
    public void Saving_writes_only_the_runs_of_changed_bytes()
    {
        var edits = new ByteEdits();
        foreach (var offset in new long[] { 5, 6, 7, 20, 63 })
        {
            edits.Set(offset, 0xEE, s_file[offset]);
        }
        Assert.Equal([(5L, 3), (20L, 1), (63L, 1)], edits.Runs().Select(r => (r.Offset, r.Bytes.Length)));

        var file = Path.Combine(Path.GetTempPath(), "nc-byteedits-" + Guid.NewGuid().ToString("N")[..8] + ".bin");
        File.WriteAllBytes(file, s_file);
        try
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Write))
            {
                edits.WriteTo(stream);
            }
            var saved = File.ReadAllBytes(file);
            Assert.Equal(64, saved.Length);
            var expected = s_file.ToArray();
            foreach (var offset in new[] { 5, 6, 7, 20, 63 })
            {
                expected[offset] = 0xEE;
            }
            Assert.Equal(expected, saved);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void A_whole_copy_carries_the_changes()
    {
        var edits = new ByteEdits();
        edits.Set(0, 0x7F, s_file[0]);
        edits.Set(40, 0x01, s_file[40]);
        IRandomAccessSource source = new EditedSource(new MemorySource(s_file), edits);
        using var copy = new MemoryStream();
        source.OpenStream(0).CopyTo(copy);
        var bytes = copy.ToArray();
        Assert.Equal(64, bytes.Length);
        Assert.Equal(0x7F, bytes[0]);
        Assert.Equal(0x01, bytes[40]);
        Assert.Equal(s_file[1..40], bytes[1..40]);
    }
}
