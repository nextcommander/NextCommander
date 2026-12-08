using NextCommander.Core.Text;
using NextCommander.Core.Vfs;
using Xunit;

namespace NextCommander.Core.Tests;

/// <summary>The Lister's source of a non-local file: the entry's size is only a hint (memory audit, 4 December 2026).</summary>
public class RandomAccessSourceTests
{
    [Fact]
    public async Task A_small_file_is_kept_in_memory()
    {
        var provider = new GeneratedProvider(1000);
        using var source = await RandomAccessSource.OpenAsync(provider, provider.Entry(size: 1000), CancellationToken.None);
        Assert.IsType<MemorySource>(source);
        Assert.Equal(1000, source.Length);
        Assert.Equal(GeneratedStream.ByteAt(999), source.ReadBytes(999, 1)[0]);
    }

    [Fact]
    public async Task A_file_that_says_it_is_empty_but_is_big_goes_to_a_temp_file()
    {
        var length = RandomAccessSource.MaxInMemory + 300_000;
        var provider = new GeneratedProvider(length);
        using var source = await RandomAccessSource.OpenAsync(provider, provider.Entry(size: 0), CancellationToken.None);
        Assert.IsType<FileSource>(source);
        Assert.Equal(length, source.Length);
        foreach (var offset in new[] { 0L, RandomAccessSource.MaxInMemory - 1, RandomAccessSource.MaxInMemory, length - 1 })
        {
            Assert.Equal(GeneratedStream.ByteAt(offset), source.ReadBytes(offset, 1)[0]);
        }
    }

    private sealed class GeneratedProvider(long length) : IFileSystemProvider
    {
        public string Scheme => "generated";

        public ProviderCapabilities Capabilities => ProviderCapabilities.Read;

        public VfsEntry Entry(long size)
        {
            Assert.True(VfsPath.TryParse("generated://host/data.xz", out var path));
            return new VfsEntry { Name = "data.xz", Path = path!, Size = size };
        }

        public Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) => Task.FromResult<Stream>(new GeneratedStream(length));

        public Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>A read-only stream of a known pattern that cannot tell its length (like a decompressor).</summary>
    private sealed class GeneratedStream(long length) : Stream
    {
        private long _position;

        public static byte ByteAt(long offset) => (byte)(offset * 31 % 251);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, length - _position);
            for (var i = 0; i < n; i++)
            {
                buffer[offset + i] = ByteAt(_position + i);
            }
            _position += n;
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
