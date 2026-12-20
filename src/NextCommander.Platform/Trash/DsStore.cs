using System.Buffers.Binary;
using System.Text;

namespace NextCommander.Platform.Trash;

/// <summary>
/// Reads Finder's ".DS_Store" files (the "Bud1" buddy-allocated B-tree) for the Trash's "Put Back" records: for each
/// item, <c>ptbL</c> (its folder, from the volume's root, as "Users/me/Downloads/") and <c>ptbN</c> (its original name).
/// Damaged or unknown data gives nothing rather than an error.
/// </summary>
public static class DsStore
{
    /// <summary>The put-back records by the item's name in the Trash: the original folder (from the volume's root) and name.</summary>
    public static IReadOnlyDictionary<string, (string? Folder, string? Name)> PutBack(byte[] data)
    {
        var result = new Dictionary<string, (string? Folder, string? Name)>(StringComparer.Ordinal);
        try
        {
            foreach (var (name, code, value) in Records(data))
            {
                if (value is not string text)
                {
                    continue;
                }
                result.TryGetValue(name, out var known);
                if (code == "ptbL")
                {
                    result[name] = (text, known.Name);
                }
                else if (code == "ptbN")
                {
                    result[name] = (known.Folder, text);
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or InvalidDataException or OverflowException)
        {
            return new Dictionary<string, (string? Folder, string? Name)>(StringComparer.Ordinal);
        }
        return result;
    }

    /// <summary>The original path of a Trash item from its record; <paramref name="volumeRoot"/> is "/" or "/Volumes/Name/".</summary>
    public static string? OriginalPath(string volumeRoot, (string? Folder, string? Name) record, string fallbackName)
    {
        if (record.Folder is not { } folder)
        {
            return null;
        }
        var name = string.IsNullOrEmpty(record.Name) ? fallbackName : record.Name;
        var root = volumeRoot.EndsWith('/') ? volumeRoot : volumeRoot + "/";
        return root + folder.TrimStart('/').TrimEnd('/') + (folder.Trim('/').Length > 0 ? "/" : string.Empty) + name;
    }

    /// <summary>Every record of the file: the item's name, the 4-letter code and its value (strings, numbers, else null).</summary>
    internal static IEnumerable<(string Name, string Code, object? Value)> Records(byte[] data)
    {
        if (data.Length < 36 || BinaryPrimitives.ReadUInt32BigEndian(data) != 1 || Encoding.ASCII.GetString(data, 4, 4) != "Bud1")
        {
            throw new InvalidDataException("Not a .DS_Store file.");
        }
        var rootOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8));
        var reader = new Reader(data, 4 + rootOffset);
        var blockCount = (int)reader.UInt32();
        reader.UInt32();
        var addresses = new uint[blockCount];
        for (var i = 0; i < blockCount; i++)
        {
            addresses[i] = reader.UInt32();
        }
        reader.Position += (256 - (blockCount % 256)) % 256 * 4;
        var directories = (int)reader.UInt32();
        var dsdb = -1;
        for (var i = 0; i < directories; i++)
        {
            var nameLength = reader.Byte();
            var name = Encoding.ASCII.GetString(reader.Bytes(nameLength));
            var block = (int)reader.UInt32();
            if (name == "DSDB")
            {
                dsdb = block;
            }
        }
        if (dsdb < 0 || dsdb >= blockCount)
        {
            throw new InvalidDataException("No DSDB.");
        }
        var header = new Reader(data, BlockOffset(addresses[dsdb], data.Length));
        var rootNode = (int)header.UInt32();
        var result = new List<(string, string, object?)>();
        var pending = new Stack<int>();
        pending.Push(rootNode);
        var seen = new HashSet<int>();
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node < 0 || node >= blockCount || !seen.Add(node))
            {
                throw new InvalidDataException("A bad node.");
            }
            var r = new Reader(data, BlockOffset(addresses[node], data.Length));
            var last = (int)r.UInt32();
            var count = (int)r.UInt32();
            for (var i = 0; i < count; i++)
            {
                if (last != 0)
                {
                    pending.Push((int)r.UInt32());
                }
                result.Add(Record(ref r));
            }
            if (last != 0)
            {
                pending.Push(last);
            }
        }
        return result;
    }

    private static int BlockOffset(uint address, int length)
    {
        var offset = 4 + (int)(address & ~0x1Fu);
        if (offset < 4 || offset >= length)
        {
            throw new InvalidDataException("A block outside the file.");
        }
        return offset;
    }

    private static (string, string, object?) Record(ref Reader r)
    {
        var nameLength = (int)r.UInt32();
        var name = Encoding.BigEndianUnicode.GetString(r.Bytes(checked(nameLength * 2)));
        var code = Encoding.ASCII.GetString(r.Bytes(4));
        var type = Encoding.ASCII.GetString(r.Bytes(4));
        object? value = type switch
        {
            "bool" => r.Byte() != 0,
            "long" or "shor" => r.UInt32(),
            "type" => Encoding.ASCII.GetString(r.Bytes(4)),
            "comp" or "dutc" => r.Bytes(8).Length,
            "blob" => r.Bytes((int)r.UInt32()).Length,
            "ustr" => Encoding.BigEndianUnicode.GetString(r.Bytes(checked((int)r.UInt32() * 2))),
            _ => throw new InvalidDataException("An unknown record type."),
        };
        return (name, code, value is int ? null : value);
    }

    private struct Reader(byte[] data, int position)
    {
        public int Position = position;

        public uint UInt32()
        {
            var value = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(Position, 4));
            Position += 4;
            return value;
        }

        public byte Byte() => data[Position++];

        public ReadOnlySpan<byte> Bytes(int count)
        {
            if (count < 0)
            {
                throw new InvalidDataException("A negative length.");
            }
            var span = data.AsSpan(Position, count);
            Position += count;
            return span;
        }
    }
}
