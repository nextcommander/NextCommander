using System.Text;
using NextCommander.Core.Search;
using NextCommander.Core.Text;

namespace NextCommander.Core.Tests;

/// <summary>Reading whole streams stays within bounds (memory audit, 3 December 2026).</summary>
public sealed class MemoryBoundsTests
{
    /// <summary>A stream that cannot seek, as a file in an archive or on a server gives one.</summary>
    private sealed class ForwardOnly(byte[] data) : Stream
    {
        private readonly MemoryStream _inner = new(data);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task A_small_copy_stays_in_memory_a_big_one_goes_to_a_temp_file()
    {
        var small = new byte[1000];
        await using (var copy = await SpooledCopy.CopyAsync(new ForwardOnly(small), CancellationToken.None, memoryLimit: 4096))
        {
            Assert.IsType<MemoryStream>(copy);
            Assert.Equal(1000, copy.Length);
        }
        var big = Enumerable.Range(0, 300_000).Select(i => (byte)i).ToArray();
        string path;
        await using (var copy = await SpooledCopy.CopyAsync(new ForwardOnly(big), CancellationToken.None, memoryLimit: 4096))
        {
            var file = Assert.IsType<FileStream>(copy);
            path = file.Name;
            Assert.Equal(0, copy.Position);
            Assert.Equal(big.Length, copy.Length);
            var back = new byte[big.Length];
            copy.ReadExactly(back);
            Assert.Equal(big, back); // the part kept in memory first and the rest, in order
        }
        Assert.False(File.Exists(path)); // deleted when closed
    }

    [Fact]
    public async Task Whole_reads_refuse_what_is_over_the_limit()
    {
        Assert.Equal(10, (await LimitedRead.ReadAllAsync(new ForwardOnly(new byte[10]), 10, "a.txt")).Length);
        var error = await Assert.ThrowsAsync<IOException>(() => LimitedRead.ReadAllAsync(new ForwardOnly(new byte[11]), 10, "big.txt"));
        Assert.Contains("big.txt", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Text_is_found_in_a_big_stream_that_cannot_seek()
    {
        // the search reads a forward-only stream once per encoding: through a temp file, not all of it in memory
        var text = new string('x', 20 * 1024 * 1024) + "needle";
        var stream = new ForwardOnly(Encoding.UTF8.GetBytes(text));
        var hit = await StreamTextScanner.FindFirstAsync(stream, new TextMatcher("needle", caseSensitive: true),
            [Encoding.Unicode, Encoding.UTF8], CancellationToken.None);
        Assert.NotNull(hit);
        Assert.Equal(Encoding.UTF8.WebName, hit.Value.Encoding.WebName);
    }
}
