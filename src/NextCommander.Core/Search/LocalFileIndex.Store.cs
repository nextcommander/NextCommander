using System.Buffers;
using System.Text;

namespace NextCommander.Core.Search;

public sealed partial class LocalFileIndex
{
    /// <summary>
    /// The nodes of the index, packed (user's report, 1 December 2026: 1 GB while idle with C:\ indexed, 2.9 million
    /// entries). A node is one struct in arrays of 65,536 (no copy of the whole list when it grows, no half-empty
    /// doubled array); its name is UTF-8 in pages of 1 MB instead of a string object; a folder's children are a chain
    /// of node numbers (first child, next sibling) instead of a list per folder. About 40 bytes a node plus its name,
    /// against about 110 with three objects a folder and one a name, and the collector has almost nothing to walk.
    /// Not thread-safe: the index's lock guards it.
    /// </summary>
    private sealed class NodeStore
    {
        private const int ChunkBits = 16;
        private const int ChunkSize = 1 << ChunkBits;
        private const int ChunkMask = ChunkSize - 1;
        private const int PageBits = 20;
        private const int PageSize = 1 << PageBits;
        private const int PageMask = PageSize - 1;

        /// <summary>The longest name in UTF-8 bytes (255 UTF-16 units of a file system name, 3 bytes each at most, with room).</summary>
        internal const int MaxNameBytes = 4096;

        private const byte DirectoryFlag = 1;
        private const byte RemovedFlag = 2;
        private const byte ListedFlag = 4;

        private struct Node
        {
            public long Size;
            public long Modified; // ticks (UTC); folders: their own modification time; -1: a folder never read
            public int Parent;
            public int Name; // page << PageBits | offset
            public int FirstChild;
            public int NextSibling;
            public ushort NameLength;
            public byte Flags;
        }

        private readonly List<Node[]> _chunks = [];
        private readonly List<byte[]> _pages = [];
        private int _pageUsed = PageSize; // the first name opens a page

        public int Count { get; private set; }

        /// <summary>Bytes held by the nodes and names (status, tests).</summary>
        public long Bytes => ((long)_chunks.Count * ChunkSize * System.Runtime.CompilerServices.Unsafe.SizeOf<Node>()) + ((long)_pages.Count * PageSize);

        private ref Node At(int index) => ref _chunks[index >> ChunkBits][index & ChunkMask];

        public void Clear()
        {
            _chunks.Clear();
            _pages.Clear();
            _pageUsed = PageSize;
            Count = 0;
        }

        public int Add(int parent, string name, long size, long modified, bool isDirectory)
        {
            var length = Encoding.UTF8.GetByteCount(name);
            byte[]? rented = null;
            var bytes = length <= 512 ? stackalloc byte[length] : (rented = ArrayPool<byte>.Shared.Rent(length)).AsSpan(0, length);
            try
            {
                Encoding.UTF8.GetBytes(name, bytes);
                return Add(parent, bytes, size, modified, isDirectory);
            }
            finally
            {
                if (rented is not null)
                {
                    ArrayPool<byte>.Shared.Return(rented);
                }
            }
        }

        public int Add(int parent, ReadOnlySpan<byte> name, long size, long modified, bool isDirectory)
        {
            if (name.Length > MaxNameBytes)
            {
                throw new ArgumentException("The name is too long for the index.", nameof(name));
            }
            if (_pageUsed + name.Length > PageSize)
            {
                _pages.Add(new byte[PageSize]);
                _pageUsed = 0;
            }
            var page = _pages.Count - 1;
            name.CopyTo(_pages[page].AsSpan(_pageUsed));
            var index = Count;
            if ((index & ChunkMask) == 0)
            {
                _chunks.Add(new Node[ChunkSize]);
            }
            At(index) = new Node
            {
                Size = size,
                Modified = modified,
                Parent = parent,
                Name = (page << PageBits) | _pageUsed,
                NameLength = (ushort)name.Length,
                FirstChild = -1,
                NextSibling = -1,
                Flags = isDirectory ? DirectoryFlag : (byte)0,
            };
            _pageUsed += name.Length;
            Count++;
            return index;
        }

        public int Parent(int index) => At(index).Parent;

        public bool IsDirectory(int index) => (At(index).Flags & DirectoryFlag) != 0;

        public bool IsRemoved(int index) => (At(index).Flags & RemovedFlag) != 0;

        /// <summary>A folder whose entries were read (or found unreadable): its children are known.</summary>
        public bool IsListed(int index) => (At(index).Flags & ListedFlag) != 0;

        public long Size(int index) => At(index).Size;

        public long Modified(int index) => At(index).Modified;

        public void SetModified(int index, long modified) => At(index).Modified = modified;

        public void SetFile(int index, long size, long modified)
        {
            ref var node = ref At(index);
            node.Size = size;
            node.Modified = modified;
        }

        public int FirstChild(int index) => At(index).FirstChild;

        public int NextSibling(int index) => At(index).NextSibling;

        /// <summary>A folder's children are now these (in this order); the folder counts as listed.</summary>
        public void SetChildren(int parent, List<int> children)
        {
            ref var node = ref At(parent);
            node.Flags |= ListedFlag;
            node.FirstChild = children.Count > 0 ? children[0] : -1;
            for (var i = 0; i < children.Count; i++)
            {
                At(children[i]).NextSibling = i + 1 < children.Count ? children[i + 1] : -1;
            }
        }

        /// <summary>Links a child after <paramref name="last"/> (the parent's last child so far, or -1).</summary>
        public void Append(int parent, int child, int last)
        {
            if (last < 0)
            {
                At(parent).FirstChild = child;
            }
            else
            {
                At(last).NextSibling = child;
            }
            At(child).NextSibling = -1;
        }

        public void MarkListed(int index) => At(index).Flags |= ListedFlag;

        /// <summary>Marks a node removed (its children are not touched: the caller walks them first).</summary>
        public void Remove(int index)
        {
            ref var node = ref At(index);
            node.Flags = (byte)((node.Flags | RemovedFlag) & ~ListedFlag);
            node.FirstChild = -1;
        }

        public ReadOnlySpan<byte> NameBytes(int index)
        {
            ref var node = ref At(index);
            return _pages[node.Name >> PageBits].AsSpan(node.Name & PageMask, node.NameLength);
        }

        public string Name(int index) => Encoding.UTF8.GetString(NameBytes(index));

        /// <summary>The name into <paramref name="buffer"/> (at least <see cref="MaxNameBytes"/> long); its length.</summary>
        public int Name(int index, Span<char> buffer) => Encoding.UTF8.GetChars(NameBytes(index), buffer);

        public bool NameEquals(int index, ReadOnlySpan<char> other, StringComparison comparison)
        {
            var bytes = NameBytes(index);
            if (comparison == StringComparison.Ordinal && Ascii.IsValid(bytes) && bytes.Length != other.Length)
            {
                return false;
            }
            Span<char> buffer = stackalloc char[bytes.Length];
            var length = Encoding.UTF8.GetChars(bytes, buffer);
            return buffer[..length].Equals(other, comparison);
        }
    }
}
