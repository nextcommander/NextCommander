namespace NextCommander.Core.Text;

/// <summary>
/// The bytes changed in the Lister's hex editor (user's request, 6 December 2026): kept beside the file, which stays
/// unchanged until saved, so a file of any size can be edited; overwriting only (the length stays). Every change is a
/// step of the undo list.
/// </summary>
public sealed class ByteEdits
{
    private readonly SortedDictionary<long, byte> _changed = [];
    private readonly Stack<Step> _undo = new();
    private readonly Stack<Step> _redo = new();

    /// <summary>Raised after any change, undo or redo.</summary>
    public event EventHandler? Changed;

    /// <summary>How many bytes differ from the file.</summary>
    public int Count => _changed.Count;

    public bool IsModified => _changed.Count > 0;

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

    /// <summary>The changed offsets, in order.</summary>
    public IEnumerable<long> Offsets => _changed.Keys;

    /// <summary>Whether the byte at <paramref name="offset"/> was changed (to the value it now has).</summary>
    public bool TryGet(long offset, out byte value) => _changed.TryGetValue(offset, out value);

    /// <summary>
    /// Sets a byte. <paramref name="original"/> is the file's byte there: setting it back removes the change.
    /// Returns false when nothing changed.
    /// </summary>
    public bool Set(long offset, byte value, byte original)
    {
        var had = _changed.TryGetValue(offset, out var before);
        var now = had ? before : original;
        if (now == value)
        {
            return false;
        }
        _undo.Push(new Step(offset, had, before, original));
        _redo.Clear();
        Put(offset, value, original);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Takes the last change back; returns its offset (null: nothing to undo).</summary>
    public long? Undo() => Swap(_undo, _redo);

    /// <summary>Makes the last undone change again; returns its offset (null: nothing to redo).</summary>
    public long? Redo() => Swap(_redo, _undo);

    /// <summary>Forgets every change (after saving, or when they are thrown away).</summary>
    public void Clear()
    {
        _changed.Clear();
        _undo.Clear();
        _redo.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Puts the changed bytes into <paramref name="data"/>, which holds the file's bytes from <paramref name="offset"/>.</summary>
    public void Apply(long offset, Span<byte> data)
    {
        if (_changed.Count == 0 || data.IsEmpty)
        {
            return;
        }
        var end = offset + data.Length;
        if (_changed.Count < data.Length)
        {
            foreach (var (at, value) in _changed)
            {
                if (at >= offset && at < end)
                {
                    data[(int)(at - offset)] = value;
                }
            }
            return;
        }
        for (var i = 0; i < data.Length; i++)
        {
            if (_changed.TryGetValue(offset + i, out var value))
            {
                data[i] = value;
            }
        }
    }

    /// <summary>The changes as runs of neighboring bytes (offset, bytes), in order: what saving in place writes.</summary>
    public IEnumerable<(long Offset, byte[] Bytes)> Runs()
    {
        var run = new List<byte>();
        long start = -1;
        foreach (var (offset, value) in _changed)
        {
            if (run.Count > 0 && offset != start + run.Count)
            {
                yield return (start, run.ToArray());
                run.Clear();
            }
            if (run.Count == 0)
            {
                start = offset;
            }
            run.Add(value);
        }
        if (run.Count > 0)
        {
            yield return (start, run.ToArray());
        }
    }

    /// <summary>Writes the changes into a seekable, writable stream over the same file (saving in place).</summary>
    public void WriteTo(Stream stream)
    {
        foreach (var (offset, bytes) in Runs())
        {
            stream.Position = offset;
            stream.Write(bytes);
        }
        stream.Flush();
    }

    private long? Swap(Stack<Step> from, Stack<Step> to)
    {
        if (!from.TryPop(out var step))
        {
            return null;
        }
        var had = _changed.TryGetValue(step.Offset, out var current);
        to.Push(step with { Had = had, Value = current });
        if (step.Had)
        {
            Put(step.Offset, step.Value, step.Original);
        }
        else
        {
            _changed.Remove(step.Offset);
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return step.Offset;
    }

    private void Put(long offset, byte value, byte original)
    {
        if (value == original)
        {
            _changed.Remove(offset);
        }
        else
        {
            _changed[offset] = value;
        }
    }

    /// <summary>One change: what the byte was before it (changed to <see cref="Value"/>, or the file's own).</summary>
    private readonly record struct Step(long Offset, bool Had, byte Value, byte Original);
}

/// <summary>A source showing a file with its unsaved changes (the hex editor's view, its search and copy).</summary>
public sealed class EditedSource(IRandomAccessSource inner, ByteEdits edits) : IRandomAccessSource
{
    public IRandomAccessSource Inner => inner;

    public ByteEdits Edits => edits;

    public long Length => inner.Length;

    public int Read(long offset, Span<byte> buffer)
    {
        var read = inner.Read(offset, buffer);
        if (read > 0)
        {
            edits.Apply(offset, buffer[..read]);
        }
        return read;
    }

    public bool Refresh() => inner.Refresh();

    /// <summary>Not the owner of the file's source: the Lister disposes that.</summary>
    public void Dispose()
    {
    }
}
