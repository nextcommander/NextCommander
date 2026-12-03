using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace NextCommander.Plugin.DiskImage;

/// <summary>
/// A DMG (UDIF) whose block table is rewritten, read-only and in memory, into blocks DiscUtils reads. DiscUtils 1.0.91
/// knows raw, zero (type 2), ADC, zlib, bzip2 and LZFSE blocks, but not the zero-fill blocks of type 0 (every
/// uncompressed UDRO / UDRW image has them) nor LZMA (ULMO, macOS 10.15 and later): opening such an image ended the
/// program (user's report, 2 December 2026). Here type 0 becomes type 2, and each LZMA block (an .xz stream) becomes a
/// raw block in a virtual region after the file's end whose bytes are unpacked when read. The new block table (plist
/// and trailer) follows that region, at the end where DiscUtils looks for it. The file itself is never changed.
/// </summary>
internal sealed partial class UdifStream : Stream
{
    private const int TrailerSize = 512;
    private const int SectorSize = 512;
    private const uint ZeroFill = 0x00000000;
    private const uint Zeros = 0x00000002;
    private const uint Raw = 0x00000001;
    private const uint Lzma = 0x80000008;

    /// <summary>An LZMA block: where its bytes appear unpacked, and where its .xz stream lies in the file.</summary>
    private sealed record Chunk(long VirtualStart, long Length, long SourceOffset, long SourceLength);

    private readonly SafeFileHandle _file;
    private readonly long _fileLength;
    private readonly List<Chunk> _chunks;
    private readonly byte[] _tail;
    private readonly long _tailStart;
    private readonly long _length;
    private long _position;

    // the last unpacked blocks (DiscUtils reads a block a sector at a time)
    private readonly LinkedList<(Chunk Chunk, byte[] Data)> _cache = new();
    private const int CacheSize = 4;

    private UdifStream(SafeFileHandle file, long fileLength, List<Chunk> chunks, long regionLength, byte[] tail)
    {
        _file = file;
        _fileLength = fileLength;
        _chunks = chunks;
        _tailStart = fileLength + regionLength;
        _tail = tail;
        _length = _tailStart + tail.Length;
    }

    /// <summary>
    /// The DMG to give DiscUtils: the file itself when DiscUtils reads all of its blocks, else the rewritten view.
    /// Images that are no UDIF (no "koly" trailer) are handed over as they are, for DiscUtils to say so.
    /// </summary>
    public static Stream Open(string path)
    {
        var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        try
        {
            if (TryRewrite(file) is { } rewritten)
            {
                return rewritten;
            }
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException or InvalidDataException)
        {
            // not a block table that can be read here: DiscUtils reads the file as it is (and reports what it finds)
        }
        catch
        {
            file.Dispose();
            throw;
        }
        file.Dispose();
        return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
    }

    private static UdifStream? TryRewrite(SafeFileHandle file)
    {
        var fileLength = RandomAccess.GetLength(file);
        if (fileLength < TrailerSize)
        {
            return null;
        }
        var trailer = new byte[TrailerSize];
        RandomAccess.Read(file, trailer, fileLength - TrailerSize);
        if (!trailer.AsSpan(0, 4).SequenceEqual("koly"u8))
        {
            return null;
        }
        var forkOffset = (long)BinaryPrimitives.ReadUInt64BigEndian(trailer.AsSpan(0x18));
        var xmlOffset = (long)BinaryPrimitives.ReadUInt64BigEndian(trailer.AsSpan(0xD8));
        var xmlLength = (long)BinaryPrimitives.ReadUInt64BigEndian(trailer.AsSpan(0xE0));
        if (xmlLength is <= 0 or > 64 * 1024 * 1024 || xmlOffset < 0 || xmlOffset + xmlLength > fileLength)
        {
            return null;
        }
        var xmlBytes = new byte[xmlLength];
        RandomAccess.Read(file, xmlBytes, xmlOffset);
        var xml = Encoding.UTF8.GetString(xmlBytes);

        var chunks = new List<Chunk>();
        var regionLength = 0L;
        var changed = false;
        var rewritten = DataElement().Replace(xml, match =>
        {
            var table = Convert.FromBase64String(match.Groups[1].Value);
            if (table.Length < 204 || !table.AsSpan(0, 4).SequenceEqual("mish"u8))
            {
                return match.Value;
            }
            var dataOffset = (long)BinaryPrimitives.ReadUInt64BigEndian(table.AsSpan(0x18));
            var count = BinaryPrimitives.ReadUInt32BigEndian(table.AsSpan(200));
            var tableChanged = false;
            for (var i = 0; i < count && 204 + (i + 1) * 40 <= table.Length; i++)
            {
                var run = table.AsSpan(204 + i * 40, 40);
                var type = BinaryPrimitives.ReadUInt32BigEndian(run);
                if (type == ZeroFill)
                {
                    BinaryPrimitives.WriteUInt32BigEndian(run, Zeros);
                    tableChanged = true;
                }
                else if (type == Lzma)
                {
                    var sectors = (long)BinaryPrimitives.ReadUInt64BigEndian(run[16..]);
                    var offset = (long)BinaryPrimitives.ReadUInt64BigEndian(run[24..]);
                    var length = (long)BinaryPrimitives.ReadUInt64BigEndian(run[32..]);
                    var source = forkOffset + dataOffset + offset;
                    if (sectors <= 0 || length <= 0 || source < 0 || source + length > fileLength)
                    {
                        throw new InvalidDataException("An LZMA block lies outside the file.");
                    }
                    var start = fileLength + regionLength;
                    chunks.Add(new Chunk(start, sectors * SectorSize, source, length));
                    regionLength += sectors * SectorSize;
                    BinaryPrimitives.WriteUInt32BigEndian(run, Raw);
                    BinaryPrimitives.WriteUInt64BigEndian(run[24..], (ulong)(start - forkOffset - dataOffset));
                    BinaryPrimitives.WriteUInt64BigEndian(run[32..], (ulong)(sectors * SectorSize));
                    tableChanged = true;
                }
            }
            if (!tableChanged)
            {
                return match.Value;
            }
            changed = true;
            return "<data>" + Convert.ToBase64String(table) + "</data>";
        });
        if (!changed)
        {
            return null;
        }

        // the new plist and trailer after the virtual region; the data fork reaches over the region
        var newXml = Encoding.UTF8.GetBytes(rewritten);
        var newXmlOffset = fileLength + regionLength;
        var newTrailer = (byte[])trailer.Clone();
        BinaryPrimitives.WriteUInt64BigEndian(newTrailer.AsSpan(0x20), (ulong)(newXmlOffset - forkOffset));
        BinaryPrimitives.WriteUInt64BigEndian(newTrailer.AsSpan(0xD8), (ulong)newXmlOffset);
        BinaryPrimitives.WriteUInt64BigEndian(newTrailer.AsSpan(0xE0), (ulong)newXml.Length);
        return new UdifStream(file, fileLength, chunks, regionLength, [.. newXml, .. newTrailer]);
    }

    [GeneratedRegex(@"<data>\s*([A-Za-z0-9+/=\s]+?)\s*</data>")]
    private static partial Regex DataElement();

    public override int Read(Span<byte> buffer)
    {
        var done = 0;
        while (done < buffer.Length && _position < _length)
        {
            var target = buffer[done..];
            int read;
            if (_position < _fileLength)
            {
                read = RandomAccess.Read(_file, target[..(int)Math.Min(target.Length, _fileLength - _position)], _position);
                if (read == 0)
                {
                    break;
                }
            }
            else if (_position >= _tailStart)
            {
                var from = (int)(_position - _tailStart);
                read = Math.Min(target.Length, _tail.Length - from);
                _tail.AsSpan(from, read).CopyTo(target);
            }
            else
            {
                var chunk = ChunkAt(_position);
                var data = Unpacked(chunk);
                var from = (int)(_position - chunk.VirtualStart);
                read = Math.Min(target.Length, data.Length - from);
                data.AsSpan(from, read).CopyTo(target);
            }
            done += read;
            _position += read;
        }
        return done;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    private Chunk ChunkAt(long position)
    {
        int low = 0, high = _chunks.Count - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (_chunks[middle].VirtualStart <= position)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }
        return _chunks[low];
    }

    /// <summary>A block's bytes, unpacked from its .xz stream (missing bytes at the end read as zeros).</summary>
    private byte[] Unpacked(Chunk chunk)
    {
        for (var node = _cache.First; node is not null; node = node.Next)
        {
            if (ReferenceEquals(node.Value.Chunk, chunk))
            {
                _cache.Remove(node);
                _cache.AddFirst(node);
                return node.Value.Data;
            }
        }
        var packed = new byte[chunk.SourceLength];
        RandomAccess.Read(_file, packed, chunk.SourceOffset);
        var data = new byte[chunk.Length];
        try
        {
            using var xz = new SharpCompress.Compressors.Xz.XZStream(new MemoryStream(packed));
            xz.ReadAtLeast(data, data.Length, throwOnEndOfStream: false);
        }
        catch (Exception ex) when (ex is not IOException and not OutOfMemoryException)
        {
            throw new IOException("A damaged LZMA block: " + ex.Message, ex);
        }
        _cache.AddFirst((chunk, data));
        if (_cache.Count > CacheSize)
        {
            _cache.RemoveLast();
        }
        return data;
    }

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set => _position = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }

    public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
    {
        SeekOrigin.Begin => offset,
        SeekOrigin.Current => _position + offset,
        _ => _length + offset,
    };

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _file.Dispose();
        }
        base.Dispose(disposing);
    }
}
