namespace NextCommander.Vfs.Archive;

/// <summary>
/// Opened archives (a zip's central directory, a tar's or a non-solid 7z's headers) kept for the next entry: copying N
/// entries out opened the archive N times and read every header each time (memory audit, 4 December 2026). An entry
/// stream holds its handle alone and gives it back when it is closed; <see cref="Reset"/> (the archive changed) lets
/// go of the idle ones, and handles out at that moment are disposed when they come back.
/// </summary>
internal sealed class HandlePool<T>(int capacity = 4) : IDisposable where T : class, IDisposable
{
    private readonly object _lock = new();
    private readonly Stack<T> _idle = new();
    private int _generation;

    /// <summary>An idle handle or a new one from <paramref name="open"/>, with what gives it back.</summary>
    public Lease Rent(Func<T> open)
    {
        int generation;
        lock (_lock)
        {
            if (_idle.TryPop(out var idle))
            {
                return new Lease(this, idle, _generation);
            }
            generation = _generation; // before opening: a reset meanwhile makes this handle a stale one
        }
        return new Lease(this, open(), generation);
    }

    public void Reset()
    {
        List<T> idle;
        lock (_lock)
        {
            _generation++;
            idle = [.. _idle];
            _idle.Clear();
        }
        foreach (var handle in idle)
        {
            handle.Dispose();
        }
    }

    public void Dispose() => Reset();

    private void Return(T handle, int generation)
    {
        lock (_lock)
        {
            if (generation == _generation && _idle.Count < capacity)
            {
                _idle.Push(handle);
                return;
            }
        }
        handle.Dispose();
    }

    /// <summary>One handle in use; disposing it gives the handle back (or disposes a broken one with <see cref="Discard"/>).</summary>
    public sealed class Lease(HandlePool<T> pool, T handle, int generation) : IDisposable
    {
        private int _done;

        public T Handle => handle;

        public void Discard()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                handle.Dispose();
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                pool.Return(handle, generation);
            }
        }
    }
}
