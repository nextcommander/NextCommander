using System.Buffers.Binary;
using System.Text;

namespace NextCommander.Core.Documents;

/// <summary>
/// A reader of Compound File Binary files (MS-CFB, "OLE2"): the container of the old Office formats (doc, xls, ppt).
/// The file is read through positional reads (a whole file in memory, or a file on disk: <see cref="Open(long, ReadAt)"/>);
/// streams are read by name (the first one of that name anywhere in the tree) or by their
/// path through the storages ("__attach_version1.0_#00000000/__substg1.0_3707001F" of an Outlook message).
/// </summary>
public sealed class CompoundFile
{
    /// <summary>Reads up to <c>buffer.Length</c> bytes of the file at <paramref name="offset"/>; returns the count.</summary>
    public delegate int ReadAt(long offset, Span<byte> buffer);

    private const uint EndOfChain = 0xFFFFFFFE;
    private const uint FreeSector = 0xFFFFFFFF;

    private static readonly byte[] s_signature = [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1];

    private readonly ReadAt _read;
    private readonly long _length;
    private readonly int _sectorSize;
    private readonly int _miniSectorSize;
    private readonly uint _miniCutoff;
    private readonly List<uint> _fat = [];
    private readonly List<uint> _miniFat = [];
    private readonly List<(string Name, int Type, uint Start, long Size)> _entries = [];

    /// <summary>Every directory entry by its number (empty ones too): name, type, the red-black tree links, start, size.</summary>
    private readonly List<(string Name, int Type, uint Left, uint Right, uint Child, uint Start, long Size)> _directory = [];
    private Dictionary<string, int>? _paths;
    private byte[] _miniStream = [];
    private uint _rootStart = EndOfChain;

    private readonly byte[] _header = new byte[512];

    private CompoundFile(long length, ReadAt read)
    {
        _read = read;
        _length = length;
        ReadExactly(0, _header);
        if (!IsCompoundFile(_header))
        {
            throw new InvalidDataException("Not a compound file.");
        }
        _sectorSize = 1 << BinaryPrimitives.ReadUInt16LittleEndian(_header.AsSpan(0x1E));
        _miniSectorSize = 1 << BinaryPrimitives.ReadUInt16LittleEndian(_header.AsSpan(0x20));
        _miniCutoff = BinaryPrimitives.ReadUInt32LittleEndian(_header.AsSpan(0x38));
        if (_sectorSize is not (512 or 4096) || _miniSectorSize is not 64)
        {
            throw new InvalidDataException("Not a compound file (bad sector size).");
        }
        ReadFat();
        ReadDirectory();
    }

    /// <summary>Whether the bytes start like a compound file.</summary>
    public static bool IsCompoundFile(ReadOnlySpan<byte> data) => data.Length >= 512 && data[..8].SequenceEqual(s_signature);

    /// <summary>Reads a compound file; an <see cref="InvalidDataException"/> when it is not one or it is damaged.</summary>
    public static CompoundFile Open(byte[] data) =>
        IsCompoundFile(data) ? new CompoundFile(data.Length, (offset, buffer) => ReadArray(data, offset, buffer)) : throw new InvalidDataException("Not a compound file.");

    /// <summary>
    /// Reads a compound file of <paramref name="length"/> bytes through positional reads: only the tables are kept, the
    /// streams are read when asked for (memory audit, 4 December 2026: an .msi was copied whole into memory).
    /// </summary>
    public static CompoundFile Open(long length, ReadAt read) =>
        length >= 512 ? new CompoundFile(length, read) : throw new InvalidDataException("Not a compound file.");

    private static int ReadArray(byte[] data, long offset, Span<byte> buffer)
    {
        if (offset < 0 || offset >= data.Length)
        {
            return 0;
        }
        var n = (int)Math.Min(buffer.Length, data.Length - offset);
        data.AsSpan((int)offset, n).CopyTo(buffer);
        return n;
    }

    private void ReadExactly(long offset, Span<byte> buffer)
    {
        var done = 0;
        while (done < buffer.Length)
        {
            var n = _read(offset + done, buffer[done..]);
            if (n <= 0)
            {
                throw new InvalidDataException("The compound file is damaged (it ends early).");
            }
            done += n;
        }
    }

    /// <summary>
    /// The parts of the file a big stream is stored in, in order (its last part may run past the stream's size: see
    /// <c>Size</c>), so it can be read in place; null when there is no such stream or it is a small one kept in the
    /// mini stream (<see cref="Read"/> it).
    /// </summary>
    public (IReadOnlyList<(long Offset, int Length)> Parts, long Size)? Extents(string name)
    {
        var entry = _entries.FirstOrDefault(e => e.Type == 2 && e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (entry.Name is null || entry.Size < _miniCutoff)
        {
            return null;
        }
        var parts = new List<(long Offset, int Length)>();
        long total = 0;
        var sector = entry.Start;
        for (var guard = 0; sector < EndOfChain - 2 && guard < _fat.Count + 1 && total < entry.Size; guard++)
        {
            CheckSector(sector);
            var offset = SectorOffset(sector);
            if (parts.Count > 0 && parts[^1].Offset + parts[^1].Length == offset)
            {
                parts[^1] = (parts[^1].Offset, parts[^1].Length + _sectorSize); // neighbours joined
            }
            else
            {
                parts.Add((offset, _sectorSize));
            }
            total += _sectorSize;
            sector = sector < _fat.Count ? _fat[(int)sector] : EndOfChain;
        }
        return (parts, Math.Min(entry.Size, total));
    }

    /// <summary>
    /// The parts of the file every stream of this name is stored in (big ones in sectors, small ones in the mini stream,
    /// found through the root's chain), so they can be changed in place with the same length; with each its size.
    /// </summary>
    public IReadOnlyList<(IReadOnlyList<(long Offset, int Length)> Parts, long Size)> FileExtents(string name)
    {
        var result = new List<(IReadOnlyList<(long Offset, int Length)> Parts, long Size)>();
        List<long>? root = null;
        foreach (var entry in _entries.Where(e => e.Type == 2 && e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            var parts = new List<(long Offset, int Length)>();
            void Add(long offset, int length)
            {
                if (parts.Count > 0 && parts[^1].Offset + parts[^1].Length == offset)
                {
                    parts[^1] = (parts[^1].Offset, parts[^1].Length + length);
                }
                else
                {
                    parts.Add((offset, length));
                }
            }
            long total = 0;
            if (entry.Size >= _miniCutoff)
            {
                var sector = entry.Start;
                for (var guard = 0; sector < EndOfChain - 2 && guard < _fat.Count + 1 && total < entry.Size; guard++)
                {
                    CheckSector(sector);
                    Add(SectorOffset(sector), _sectorSize);
                    total += _sectorSize;
                    sector = sector < _fat.Count ? _fat[(int)sector] : EndOfChain;
                }
            }
            else
            {
                root ??= RootSectors();
                var sector = entry.Start;
                for (var guard = 0; sector < EndOfChain - 2 && guard < _miniFat.Count + 1 && total < entry.Size; guard++)
                {
                    var inStream = (long)sector * _miniSectorSize;
                    var index = (int)(inStream / _sectorSize);
                    if (index >= root.Count)
                    {
                        throw new InvalidDataException("The compound file is damaged (a mini sector beyond the mini stream).");
                    }
                    Add(root[index] + inStream % _sectorSize, _miniSectorSize);
                    total += _miniSectorSize;
                    sector = sector < _miniFat.Count ? _miniFat[(int)sector] : EndOfChain;
                }
            }
            result.Add((parts, Math.Min(entry.Size, total)));
        }
        return result;
    }

    /// <summary>The file offsets of the root's sectors (the mini stream), in order.</summary>
    private List<long> RootSectors()
    {
        var offsets = new List<long>();
        var sector = _rootStart;
        for (var guard = 0; sector < EndOfChain - 2 && guard < _fat.Count + 1; guard++)
        {
            CheckSector(sector);
            offsets.Add(SectorOffset(sector));
            sector = sector < _fat.Count ? _fat[(int)sector] : EndOfChain;
        }
        return offsets;
    }

    /// <summary>The names of the streams.</summary>
    public IEnumerable<string> StreamNames => _entries.Where(e => e.Type == 2).Select(e => e.Name);

    public bool Has(string name) => _entries.Any(e => e.Type == 2 && e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The bytes of a stream, or null when there is none of that name.</summary>
    public byte[]? Read(string name)
    {
        var entry = _entries.FirstOrDefault(e => e.Type == 2 && e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (entry.Name is null)
        {
            return null;
        }
        return entry.Size < _miniCutoff ? ReadMini(entry.Start, entry.Size) : ReadChain(entry.Start, entry.Size);
    }

    /// <summary>The paths of every stream and storage below the root ("storage/stream").</summary>
    public IEnumerable<string> Paths => PathTable().Keys;

    /// <summary>The bytes of a stream by its path through the storages, or null when there is none.</summary>
    public byte[]? ReadPath(string path)
    {
        if (!PathTable().TryGetValue(path, out var index) || _directory[index].Type != 2)
        {
            return null;
        }
        var entry = _directory[index];
        return entry.Size < _miniCutoff ? ReadMini(entry.Start, entry.Size) : ReadChain(entry.Start, entry.Size);
    }

    /// <summary>The names of the streams and storages directly in a storage ("": the root).</summary>
    public IEnumerable<string> Children(string storage) =>
        PathTable().Keys.Where(p => storage.Length == 0
                ? !p.Contains('/', StringComparison.Ordinal)
                : p.StartsWith(storage + "/", StringComparison.OrdinalIgnoreCase) && p.IndexOf('/', storage.Length + 1) < 0)
            .Select(p => p[(p.LastIndexOf('/') + 1)..]);

    /// <summary>Path → directory number, made by walking each storage's red-black tree of children.</summary>
    private Dictionary<string, int> PathTable()
    {
        if (_paths is { } known)
        {
            return known;
        }
        var paths = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<uint>();
        void Walk(uint node, string parent)
        {
            // every node of a storage's tree is one of its children; links outside the directory or seen before end the walk
            var stack = new Stack<uint>();
            stack.Push(node);
            while (stack.Count > 0)
            {
                var id = stack.Pop();
                if (id >= _directory.Count || !visited.Add(id))
                {
                    continue;
                }
                var entry = _directory[(int)id];
                if (entry.Type is 1 or 2)
                {
                    var path = parent.Length == 0 ? entry.Name : parent + "/" + entry.Name;
                    paths.TryAdd(path, (int)id);
                    if (entry.Type == 1)
                    {
                        Walk(entry.Child, path);
                    }
                }
                stack.Push(entry.Left);
                stack.Push(entry.Right);
            }
        }
        if (_directory.Count > 0)
        {
            Walk(_directory[0].Child, string.Empty);
        }
        return _paths = paths;
    }

    private long SectorOffset(uint sector) => ((long)sector + 1) * _sectorSize;

    private uint Sector(uint sector, int index)
    {
        Span<byte> value = stackalloc byte[4];
        ReadExactly(SectorOffset(sector) + index * 4, value);
        return BinaryPrimitives.ReadUInt32LittleEndian(value);
    }

    private void ReadFat()
    {
        var header = _header.AsSpan();
        var fatSectors = new List<uint>();
        for (var i = 0; i < 109; i++)
        {
            var sector = BinaryPrimitives.ReadUInt32LittleEndian(header[(0x4C + i * 4)..]);
            if (sector < EndOfChain - 2)
            {
                fatSectors.Add(sector);
            }
        }
        // more FAT sectors are listed in the DIFAT chain
        var difat = BinaryPrimitives.ReadUInt32LittleEndian(header[0x44..]);
        var perSector = _sectorSize / 4 - 1;
        for (var guard = 0; difat < EndOfChain - 2 && guard < 1_000_000; guard++)
        {
            CheckSector(difat);
            for (var i = 0; i < perSector; i++)
            {
                var sector = Sector(difat, i);
                if (sector < EndOfChain - 2)
                {
                    fatSectors.Add(sector);
                }
            }
            difat = Sector(difat, perSector);
        }
        var fatSector = new byte[_sectorSize];
        foreach (var sector in fatSectors)
        {
            CheckSector(sector);
            ReadExactly(SectorOffset(sector), fatSector);
            for (var i = 0; i < _sectorSize / 4; i++)
            {
                _fat.Add(BinaryPrimitives.ReadUInt32LittleEndian(fatSector.AsSpan(i * 4)));
            }
        }
        var miniFatStart = BinaryPrimitives.ReadUInt32LittleEndian(header[0x3C..]);
        if (miniFatStart < EndOfChain - 2)
        {
            var miniFat = ReadChain(miniFatStart, -1);
            for (var i = 0; i + 4 <= miniFat.Length; i += 4)
            {
                _miniFat.Add(BinaryPrimitives.ReadUInt32LittleEndian(miniFat.AsSpan(i)));
            }
        }
    }

    private void ReadDirectory()
    {
        var directory = ReadChain(BinaryPrimitives.ReadUInt32LittleEndian(_header.AsSpan(0x30)), -1);
        for (var offset = 0; offset + 128 <= directory.Length; offset += 128)
        {
            var entry = directory.AsSpan(offset, 128);
            var type = entry[66];
            var nameLength = Math.Clamp(BinaryPrimitives.ReadUInt16LittleEndian(entry[64..]), (ushort)2, (ushort)64);
            var name = Encoding.Unicode.GetString(entry[..(nameLength - 2)]);
            var start = BinaryPrimitives.ReadUInt32LittleEndian(entry[116..]);
            var size = _sectorSize == 512 ? BinaryPrimitives.ReadUInt32LittleEndian(entry[120..]) : (long)BinaryPrimitives.ReadUInt64LittleEndian(entry[120..]);
            _directory.Add((name, type, BinaryPrimitives.ReadUInt32LittleEndian(entry[68..]), BinaryPrimitives.ReadUInt32LittleEndian(entry[72..]),
                BinaryPrimitives.ReadUInt32LittleEndian(entry[76..]), start, size));
            if (type is not (1 or 2 or 5))
            {
                continue;
            }
            _entries.Add((name, type, start, size));
            if (type == 5 && start < EndOfChain - 2)
            {
                _miniStream = ReadChain(start, size); // the root holds the mini stream
                _rootStart = start;
            }
        }
    }

    private void CheckSector(uint sector)
    {
        if (SectorOffset(sector) + _sectorSize > _length)
        {
            throw new InvalidDataException("The compound file is damaged (a sector beyond its end).");
        }
    }

    /// <summary>The sectors of a chain; <paramref name="size"/> -1: the whole chain.</summary>
    private byte[] ReadChain(uint start, long size)
    {
        using var result = new MemoryStream();
        var buffer = new byte[_sectorSize];
        var sector = start;
        for (var guard = 0; sector < EndOfChain - 2 && guard < _fat.Count + 1 && (size < 0 || result.Length < size); guard++)
        {
            CheckSector(sector);
            ReadExactly(SectorOffset(sector), buffer);
            result.Write(buffer);
            if (_fat.Count == 0)
            {
                break; // reading the FAT itself
            }
            sector = sector < _fat.Count ? _fat[(int)sector] : EndOfChain;
        }
        var bytes = result.ToArray();
        return size >= 0 && bytes.Length > size ? bytes[..(int)size] : bytes;
    }

    private byte[] ReadMini(uint start, long size)
    {
        using var result = new MemoryStream();
        var sector = start;
        for (var guard = 0; sector < EndOfChain - 2 && guard < _miniFat.Count + 1 && result.Length < size; guard++)
        {
            var offset = (long)sector * _miniSectorSize;
            if (offset + _miniSectorSize > _miniStream.Length)
            {
                throw new InvalidDataException("The compound file is damaged (a mini sector beyond its end).");
            }
            result.Write(_miniStream, (int)offset, _miniSectorSize);
            sector = sector < _miniFat.Count ? _miniFat[(int)sector] : EndOfChain;
        }
        var bytes = result.ToArray();
        return bytes.Length > size ? bytes[..(int)size] : bytes;
    }

    /// <summary>A sector number that is not a real sector (end of chain, free ...).</summary>
    internal static bool IsSpecial(uint sector) => sector is EndOfChain or FreeSector;
}
