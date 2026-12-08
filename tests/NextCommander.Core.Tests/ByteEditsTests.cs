using NextCommander.Core.Text;

namespace NextCommander.Core.Tests;

/// <summary>
/// The hex editor's changes (user's request, 6 December 2026): a piece table over the file; overwriting, inserting and
/// deleting, undone and saved.
/// </summary>
public sealed class ByteEditsTests
{
    private static readonly byte[] s_file = [.. Enumerable.Range(0, 64).Select(i => (byte)i)];

    private static byte[] All(ByteEdits edits)
    {
        var bytes = new byte[edits.Length];
        Assert.Equal(bytes.Length, edits.Read(0, bytes));
        return bytes;
    }

    [Fact]
    public void Changes_show_through_the_source_and_go_back_with_undo()
    {
        var edits = new ByteEdits(new MemorySource(s_file));
        var source = new EditedSource(new MemorySource(s_file), edits);
        Assert.True(edits.Set(2, 0xAA));
        Assert.True(edits.Set(3, 0xBB));
        Assert.False(edits.Set(4, 4)); // the same byte: nothing
        Assert.Equal(new byte[] { 1, 0xAA, 0xBB, 4 }, source.ReadBytes(1, 4));
        Assert.Equal(2, edits.Count);
        Assert.True(edits.IsChanged(2));
        Assert.False(edits.IsChanged(4));

        Assert.Equal(3, edits.Undo());
        Assert.Equal(new byte[] { 0xAA, 3 }, source.ReadBytes(2, 2));
        Assert.Equal(3, edits.Redo());
        Assert.Equal(new byte[] { 0xAA, 0xBB }, source.ReadBytes(2, 2));
        Assert.Null(edits.Redo());

        // changed twice: undo goes back one change at a time
        edits.Set(2, 0xCC);
        Assert.Equal(0xCC, source.ReadBytes(2, 1)[0]);
        edits.Undo();
        Assert.Equal(0xAA, source.ReadBytes(2, 1)[0]);
        edits.Undo();
        edits.Undo();
        Assert.False(edits.IsModified);
        Assert.Equal(s_file, All(edits));
        Assert.Null(edits.Undo());
    }

    [Fact]
    public void Inserting_and_deleting_change_the_length()
    {
        var edits = new ByteEdits(new MemorySource(s_file));
        edits.Insert(0, [0xF0, 0xF1]);
        edits.Insert(66, [0xEE]); // at the end
        edits.Delete(10, 5);
        Assert.Equal(64 + 3 - 5, edits.Length);
        Assert.Equal(-2, edits.SizeChange);
        Assert.False(edits.InPlace);
        var expected = new List<byte> { 0xF0, 0xF1 };
        expected.AddRange(s_file);
        expected.Add(0xEE);
        expected.RemoveRange(10, 5);
        Assert.Equal(expected, All(edits));
        Assert.Throws<InvalidOperationException>(() => edits.Runs().ToList());

        edits.Undo();
        edits.Undo();
        edits.Undo();
        Assert.Equal(s_file, All(edits));
        Assert.True(edits.InPlace);
    }

    [Fact]
    public void Replacing_a_selection_with_more_or_fewer_bytes()
    {
        var edits = new ByteEdits(new MemorySource(s_file));
        edits.Replace(4, 4, [9, 9]);
        Assert.Equal(new byte[] { 3, 9, 9, 8 }, All(edits)[3..7]);
        edits.Replace(0, 0, []); // nothing
        Assert.True(edits.CanUndo);
        edits.Undo();
        Assert.False(edits.CanUndo);
    }

    [Fact]
    public void Typing_in_a_row_stays_one_piece_and_counts_its_bytes()
    {
        var edits = new ByteEdits(new MemorySource(s_file));
        for (var i = 0; i < 1000; i++)
        {
            edits.Set(i % 64, (byte)(0x80 + i % 64));
        }
        Assert.Equal(64, edits.Count);
        Assert.True(edits.InPlace);
    }

    [Fact]
    public void Random_changes_match_a_plain_list_and_undo_all_the_way()
    {
        var random = new Random(1234);
        var edits = new ByteEdits(new MemorySource(s_file));
        var model = new List<byte>(s_file);
        var history = new Stack<List<byte>>();
        for (var step = 0; step < 2000; step++)
        {
            history.Push([.. model]);
            var at = random.Next(model.Count + 1);
            switch (random.Next(4))
            {
                case 0 when at < model.Count:
                    var value = (byte)random.Next(256);
                    if (!edits.Set(at, value))
                    {
                        history.Pop(); // the same byte: no step
                    }
                    model[at] = value;
                    break;
                case 1:
                    var inserted = Enumerable.Range(0, random.Next(1, 5)).Select(_ => (byte)random.Next(256)).ToArray();
                    edits.Insert(at, inserted);
                    model.InsertRange(at, inserted);
                    break;
                case 2 when at < model.Count:
                    var count = Math.Min(random.Next(1, 4), model.Count - at);
                    edits.Delete(at, count);
                    model.RemoveRange(at, count);
                    break;
                case 3 when history.Count > 1:
                    history.Pop();
                    edits.Undo();
                    model = history.Pop();
                    break;
                default:
                    history.Pop();
                    break;
            }
            Assert.Equal(model.Count, edits.Length);
            if (step % 50 == 0)
            {
                Assert.Equal(model, All(edits));
                var at2 = random.Next(Math.Max(1, model.Count));
                var part = new byte[Math.Min(7, model.Count - at2)];
                edits.Read(at2, part);
                Assert.Equal(model.Skip(at2).Take(part.Length), part);
            }
        }
        Assert.Equal(model, All(edits));
        while (edits.Undo() is not null)
        {
        }
        Assert.Equal(s_file, All(edits));
    }

    [Fact]
    public void Saving_in_place_writes_only_the_runs_of_changed_bytes()
    {
        var edits = new ByteEdits(new MemorySource(s_file));
        foreach (var offset in new long[] { 5, 6, 7, 20, 63 })
        {
            edits.Set(offset, 0xEE);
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
        var edits = new ByteEdits(new MemorySource(s_file));
        edits.Set(0, 0x7F);
        edits.Insert(40, [0x01, 0x02]);
        IRandomAccessSource source = new EditedSource(new MemorySource(s_file), edits);
        using var copy = new MemoryStream();
        source.OpenStream(0).CopyTo(copy);
        var bytes = copy.ToArray();
        Assert.Equal(66, bytes.Length);
        Assert.Equal(0x7F, bytes[0]);
        Assert.Equal(new byte[] { 0x01, 0x02 }, bytes[40..42]);
        Assert.Equal(s_file[1..40], bytes[1..40]);
        Assert.Equal(s_file[40..], bytes[42..]);
    }

    [Fact]
    public void An_empty_file_can_be_filled()
    {
        var edits = new ByteEdits(new MemorySource([]));
        Assert.Equal(0, edits.Length);
        edits.Insert(0, [1, 2, 3]);
        Assert.Equal(new byte[] { 1, 2, 3 }, All(edits));
        edits.Delete(0, 3);
        Assert.Equal(0, edits.Length);
    }
}

/// <summary>What is typed into the hex editor: bytes in hex, offsets in hex or decimal.</summary>
public sealed class HexInputTests
{
    [Theory]
    [InlineData("4D 5A", new byte[] { 0x4D, 0x5A })]
    [InlineData("4d5a90", new byte[] { 0x4D, 0x5A, 0x90 })]
    [InlineData("0x4D, 0x5A", new byte[] { 0x4D, 0x5A })]
    [InlineData("0xA", new byte[] { 0x0A })]
    [InlineData("DE-AD:BE EF", new byte[] { 0xDE, 0xAD, 0xBE, 0xEF })]
    public void Hex_bytes(string text, byte[] expected)
    {
        Assert.True(HexInput.TryParseBytes(text, out var bytes));
        Assert.Equal(expected, bytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("4D5")]
    [InlineData("Hi")]
    [InlineData("4D zz")]
    public void Not_hex_bytes(string text) => Assert.False(HexInput.TryParseBytes(text, out _));

    [Theory]
    [InlineData("0x1F0", 0, 0x1F0)]
    [InlineData("1F0h", 0, 0x1F0)]
    [InlineData("$1f0", 0, 0x1F0)]
    [InlineData("1F0", 0, 0x1F0)]
    [InlineData("496", 0, 496)]
    [InlineData("+10", 100, 110)]
    [InlineData("-0x10", 100, 84)]
    public void Offsets(string text, long current, long expected)
    {
        Assert.True(HexInput.TryParseOffset(text, current, out var offset));
        Assert.Equal(expected, offset);
    }

    [Theory]
    [InlineData("")]
    [InlineData("-200")]
    [InlineData("12 34x")]
    public void Not_offsets(string text) => Assert.False(HexInput.TryParseOffset(text, 100, out _));
}
