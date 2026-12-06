namespace NextCommander.Core.Text;

/// <summary>
/// The changes of the Lister's hex editor (user's request, 6 December 2026; inserting and deleting the same day): a
/// piece table over the file, which stays unchanged until saved, so a file of any size can be edited. The file as it is
/// now is a list of pieces, each a range of the original file or of the bytes typed or pasted (kept in one growing
/// buffer). Every change replaces a few neighboring pieces and is a step of the undo list (the pieces it took away and
/// the ones it put in).
/// </summary>
public sealed class ByteEdits
{
    private readonly IRandomAccessSource _original;
    private readonly List<Piece> _pieces = [];
    private readonly Stack<Step> _undo = new();
    private readonly Stack<Step> _redo = new();
    private long[] _starts = [];
    private bool _startsDirty = true;
    private byte[] _added = new byte[256];
    private long _addedLength;

    public ByteEdits(IRandomAccessSource original)
    {
        _original = original;
        Reset();
    }

    /// <summary>Raised after any change, undo or redo.</summary>
    public event EventHandler? Changed;

    /// <summary>The length of the file with the changes.</summary>
    public long Length { get; private set; }

    /// <summary>How much longer (or shorter, below zero) the file is now.</summary>
    public long SizeChange => Length - _original.Length;

    /// <summary>How many bytes of the file are typed or pasted ones (changed or new).</summary>
    public long Count => _pieces.Where(p => p.Added).Sum(p => p.Length);

    /// <summary>Whether the file differs from the one read (there are steps to undo; the editor starts again after saving).</summary>
    public bool IsModified => _undo.Count > 0;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>
    /// Whether the changes can be written into the file where it is: the length is the same and every original byte is
    /// still at its own place (only overwriting was done).
    /// </summary>
    public bool InPlace
    {
        get
        {
            if (Length != _original.Length)
            {
                return false;
            }
            EnsureStarts();
            for (var i = 0; i < _pieces.Count; i++)
            {
                if (!_pieces[i].Added && _pieces[i].Source != _starts[i])
                {
                    return false;
                }
            }
            return true;
        }
    }

    /// <summary>Whether the byte at <paramref name="offset"/> (in the file as it is now) is a typed or pasted one.</summary>
    public bool IsChanged(long offset)
    {
        if (offset < 0 || offset >= Length)
        {
            return false;
        }
        EnsureStarts();
        return _pieces[IndexAt(offset)].Added;
    }

    /// <summary>Reads the file as it is now.</summary>
    public int Read(long offset, Span<byte> buffer)
    {
        if (offset < 0 || offset >= Length || buffer.IsEmpty)
        {
            return 0;
        }
        EnsureStarts();
        var done = 0;
        for (var i = IndexAt(offset); i < _pieces.Count && done < buffer.Length; i++)
        {
            var piece = _pieces[i];
            var skip = offset + done - _starts[i];
            var count = (int)Math.Min(piece.Length - skip, buffer.Length - done);
            var target = buffer.Slice(done, count);
            if (piece.Added)
            {
                _added.AsSpan((int)(piece.Source + skip), count).CopyTo(target);
            }
            else
            {
                var read = 0;
                while (read < count && _original.Read(piece.Source + skip + read, target[read..]) is var n and > 0)
                {
                    read += n;
                }
                if (read < count)
                {
                    return done + read; // the file got shorter under the editor
                }
            }
            done += count;
        }
        return done;
    }

    /// <summary>Overwrites one byte; false when it already has that value (or is past the end).</summary>
    public bool Set(long offset, byte value)
    {
        if (offset < 0 || offset >= Length)
        {
            return false;
        }
        Span<byte> current = stackalloc byte[1];
        if (Read(offset, current) == 1 && current[0] == value)
        {
            return false;
        }
        Replace(offset, 1, [value]);
        return true;
    }

    /// <summary>Puts bytes in before <paramref name="offset"/> (the end of the file: after it).</summary>
    public void Insert(long offset, ReadOnlySpan<byte> bytes) => Replace(offset, 0, bytes);

    /// <summary>Takes bytes out.</summary>
    public void Delete(long offset, long count) => Replace(offset, count, []);

    /// <summary>
    /// Replaces <paramref name="count"/> bytes at <paramref name="offset"/> with <paramref name="bytes"/> (a different
    /// number of them changes the length): one undo step.
    /// </summary>
    public void Replace(long offset, long count, ReadOnlySpan<byte> bytes)
    {
        offset = Math.Clamp(offset, 0, Length);
        count = Math.Clamp(count, 0, Length - offset);
        if (count == 0 && bytes.IsEmpty)
        {
            return;
        }
        EnsureStarts();
        var first = IndexAt(offset);
        var last = count > 0 ? IndexAt(offset + count - 1) : Math.Min(first, _pieces.Count - 1);
        var from = Math.Max(0, first - 1); // one neighbor on each side: merged with the new piece when they touch
        var to = Math.Min(_pieces.Count, Math.Max(first, last) + 2);
        var old = _pieces.GetRange(from, to - from).ToArray();
        var position = from < _pieces.Count ? _starts[from] : Length;
        var before = new List<Piece>();
        var after = new List<Piece>();
        var cut = offset + count;
        foreach (var piece in old)
        {
            var end = position + piece.Length;
            if (position < offset)
            {
                before.Add(piece with { Length = Math.Min(piece.Length, offset - position) });
            }
            if (end > cut)
            {
                var skip = Math.Max(0, cut - position);
                after.Add(new Piece(piece.Added, piece.Source + skip, piece.Length - skip));
            }
            position = end;
        }
        var pieces = before;
        if (!bytes.IsEmpty)
        {
            pieces.Add(new Piece(true, Append(bytes), bytes.Length));
        }
        pieces.AddRange(after);
        var merged = Merge(pieces);
        _pieces.RemoveRange(from, old.Length);
        _pieces.InsertRange(from, merged);
        Length += bytes.Length - count;
        _startsDirty = true;
        _undo.Push(new Step(from, old, merged, offset, bytes.Length - count));
        _redo.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes the last change back; returns its offset (null: nothing to undo).</summary>
    public long? Undo()
    {
        if (!_undo.TryPop(out var step))
        {
            return null;
        }
        Swap(step.Index, step.New.Length, step.Old);
        Length -= step.SizeChange;
        _redo.Push(step);
        Changed?.Invoke(this, EventArgs.Empty);
        return step.Offset;
    }

    /// <summary>Makes the last undone change again; returns its offset (null: nothing to redo).</summary>
    public long? Redo()
    {
        if (!_redo.TryPop(out var step))
        {
            return null;
        }
        Swap(step.Index, step.Old.Length, step.New);
        Length += step.SizeChange;
        _undo.Push(step);
        Changed?.Invoke(this, EventArgs.Empty);
        return step.Offset;
    }

    /// <summary>Forgets every change (they are thrown away, or the file was read again after saving).</summary>
    public void Clear()
    {
        Reset();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The typed bytes as runs (offset, bytes), in order: what saving in place writes (only when <see cref="InPlace"/>).</summary>
    public IEnumerable<(long Offset, byte[] Bytes)> Runs()
    {
        if (!InPlace)
        {
            throw new InvalidOperationException("The length or the order of the bytes changed: the file is written whole.");
        }
        EnsureStarts();
        var runs = new List<(long, byte[])>();
        for (var i = 0; i < _pieces.Count; i++)
        {
            if (_pieces[i].Added)
            {
                runs.Add((_starts[i], _added.AsSpan((int)_pieces[i].Source, (int)_pieces[i].Length).ToArray()));
            }
        }
        return runs;
    }

    /// <summary>Writes the changes into a seekable, writable stream over the same file (saving in place, <see cref="InPlace"/>).</summary>
    public void WriteTo(Stream stream)
    {
        foreach (var (offset, bytes) in Runs())
        {
            stream.Position = offset;
            stream.Write(bytes);
        }
        stream.Flush();
    }

    private void Reset()
    {
        _pieces.Clear();
        _undo.Clear();
        _redo.Clear();
        _addedLength = 0;
        Length = _original.Length;
        if (Length > 0)
        {
            _pieces.Add(new Piece(false, 0, Length));
        }
        _startsDirty = true;
    }

    private void Swap(int index, int count, Piece[] pieces)
    {
        _pieces.RemoveRange(index, count);
        _pieces.InsertRange(index, pieces);
        _startsDirty = true;
    }

    private long Append(ReadOnlySpan<byte> bytes)
    {
        var start = _addedLength;
        if (start + bytes.Length > _added.Length)
        {
            var size = (long)_added.Length;
            while (size < start + bytes.Length)
            {
                size *= 2;
            }
            if (size > Array.MaxLength)
            {
                throw new IOException("The hex editor holds too many typed or pasted bytes; save first.");
            }
            Array.Resize(ref _added, (int)size);
        }
        bytes.CopyTo(_added.AsSpan((int)start));
        _addedLength += bytes.Length;
        return start;
    }

    /// <summary>Neighboring pieces that continue each other (the same buffer, the next bytes) become one.</summary>
    private static Piece[] Merge(List<Piece> pieces)
    {
        var result = new List<Piece>(pieces.Count);
        foreach (var piece in pieces)
        {
            if (piece.Length == 0)
            {
                continue;
            }
            if (result.Count > 0 && result[^1] is var last && last.Added == piece.Added && last.Source + last.Length == piece.Source)
            {
                result[^1] = last with { Length = last.Length + piece.Length };
            }
            else
            {
                result.Add(piece);
            }
        }
        return [.. result];
    }

    private void EnsureStarts()
    {
        if (!_startsDirty)
        {
            return;
        }
        if (_starts.Length < _pieces.Count)
        {
            _starts = new long[Math.Max(_pieces.Count, _starts.Length * 2)];
        }
        long position = 0;
        for (var i = 0; i < _pieces.Count; i++)
        {
            _starts[i] = position;
            position += _pieces[i].Length;
        }
        _startsDirty = false;
    }

    /// <summary>The piece holding <paramref name="offset"/>; the piece count at the end of the file.</summary>
    private int IndexAt(long offset)
    {
        if (offset >= Length)
        {
            return _pieces.Count;
        }
        int low = 0, high = _pieces.Count - 1;
        while (low < high)
        {
            var middle = (low + high + 1) / 2;
            if (_starts[middle] <= offset)
            {
                low = middle;
            }
            else
            {
                high = middle - 1;
            }
        }
        return low;
    }

    /// <summary>A range of the original file, or of the typed bytes.</summary>
    private readonly record struct Piece(bool Added, long Source, long Length);

    /// <summary>One change: at <see cref="Index"/>, the pieces <see cref="Old"/> were replaced by <see cref="New"/>.</summary>
    private sealed record Step(int Index, Piece[] Old, Piece[] New, long Offset, long SizeChange);
}

/// <summary>A source showing a file with its unsaved changes (the hex editor's view, its search and copy).</summary>
public sealed class EditedSource(IRandomAccessSource inner, ByteEdits edits) : IRandomAccessSource
{
    public IRandomAccessSource Inner => inner;

    public ByteEdits Edits => edits;

    public long Length => edits.Length;

    public int Read(long offset, Span<byte> buffer) => edits.Read(offset, buffer);

    public bool Refresh() => inner.Refresh();

    /// <summary>Not the owner of the file's source: the Lister disposes that.</summary>
    public void Dispose()
    {
    }
}
