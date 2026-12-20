using System.Security.Cryptography;

namespace NextCommander.Core.Vault;

/// <summary>
/// Reads an encrypted file's cleartext. Only the chunks read are decrypted, one kept; seeking works when the stored
/// stream can seek (previews read at offsets).
/// </summary>
public sealed class DecryptingStream : Stream
{
    private readonly Stream _inner;
    private readonly byte[] _headerNonce;
    private readonly AesGcm _cipher;
    private readonly byte[] _cipherChunk = new byte[VaultCryptor.CiphertextChunkSize];
    private readonly byte[] _chunk = new byte[VaultCryptor.ChunkSize];
    private readonly long _length;
    private long _chunkNumber = -1;
    private int _chunkLength;
    private long _position;

    /// <summary>The position of <paramref name="inner"/> (right after the header when it cannot seek).</summary>
    private long _innerPosition = VaultCryptor.HeaderSize;

    private bool _disposed;

    /// <param name="inner">The stored file, positioned right after its header.</param>
    /// <param name="ciphertextSize">The stored file's size (when the stream cannot tell).</param>
    public DecryptingStream(Stream inner, byte[] headerNonce, byte[] contentKey, long ciphertextSize)
    {
        _inner = inner;
        _headerNonce = headerNonce;
        _cipher = new AesGcm(contentKey, VaultCryptor.TagSize);
        CryptographicOperations.ZeroMemory(contentKey);
        _length = VaultCryptor.CleartextSize(inner.CanSeek ? inner.Length : ciphertextSize);
    }

    /// <summary>Opens a stored file: reads and decrypts its header.</summary>
    public static async Task<DecryptingStream> OpenAsync(VaultCryptor cryptor, Stream inner, long ciphertextSize, CancellationToken cancellationToken)
    {
        try
        {
            var header = new byte[VaultCryptor.HeaderSize];
            if (inner.CanSeek)
            {
                inner.Position = 0;
            }
            var read = await inner.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
            if (read < header.Length)
            {
                throw new InvalidDataException("The encrypted file is too short.");
            }
            var (nonce, key) = cryptor.DecryptHeader(header);
            return new DecryptingStream(inner, nonce, key, ciphertextSize);
        }
        catch
        {
            await inner.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    public override bool CanRead => !_disposed;

    public override bool CanSeek => !_disposed && _inner.CanSeek;

    public override bool CanWrite => false;

    public override long Length => _length;

    public override long Position
    {
        get => _position;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            if (!_inner.CanSeek && value != _position)
            {
                throw new NotSupportedException("The stored file cannot seek.");
            }
            _position = value;
        }
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => _length + offset,
            _ => throw new ArgumentOutOfRangeException(nameof(origin)),
        };
        return _position;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.Length == 0 || _position >= _length)
        {
            return 0;
        }
        var number = _position / VaultCryptor.ChunkSize;
        if (number != _chunkNumber)
        {
            var stored = PrepareRead(number);
            var read = _inner.ReadAtLeast(_cipherChunk.AsSpan(0, stored), stored, throwOnEndOfStream: false);
            FinishRead(number, read);
        }
        return CopyOut(buffer);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (buffer.Length == 0 || _position >= _length)
        {
            return 0;
        }
        var number = _position / VaultCryptor.ChunkSize;
        if (number != _chunkNumber)
        {
            var stored = PrepareRead(number);
            var read = await _inner.ReadAtLeastAsync(_cipherChunk.AsMemory(0, stored), stored, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
            FinishRead(number, read);
        }
        return CopyOut(buffer.Span);
    }

    /// <summary>Moves the stored stream to the chunk; returns the chunk's stored length.</summary>
    private int PrepareRead(long number)
    {
        var start = VaultCryptor.HeaderSize + number * VaultCryptor.CiphertextChunkSize;
        if (start != _innerPosition)
        {
            if (!_inner.CanSeek)
            {
                throw new NotSupportedException("The stored file cannot seek.");
            }
            _inner.Position = start;
            _innerPosition = start;
        }
        var cleartext = Math.Min(VaultCryptor.ChunkSize, _length - number * VaultCryptor.ChunkSize);
        return (int)cleartext + VaultCryptor.ChunkOverhead;
    }

    private void FinishRead(long number, int read)
    {
        _innerPosition += read;
        _chunkNumber = -1;
        _chunkLength = VaultCryptor.DecryptChunk(_cipher, _headerNonce, number, _cipherChunk.AsSpan(0, read), _chunk);
        _chunkNumber = number;
    }

    private int CopyOut(Span<byte> buffer)
    {
        var inChunk = (int)(_position - _chunkNumber * VaultCryptor.ChunkSize);
        var n = Math.Min(buffer.Length, _chunkLength - inChunk);
        if (n <= 0)
        {
            return 0;
        }
        _chunk.AsSpan(inChunk, n).CopyTo(buffer);
        _position += n;
        return n;
    }

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;
            _cipher.Dispose();
            CryptographicOperations.ZeroMemory(_chunk);
            _inner.Dispose();
        }
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            _cipher.Dispose();
            CryptographicOperations.ZeroMemory(_chunk);
            await _inner.DisposeAsync().ConfigureAwait(false);
        }
        await base.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}

/// <summary>
/// Writes an encrypted file: the header at once, then a chunk each time 32 KiB are written; the last one when the
/// stream is closed. Only one chunk is held in memory.
/// </summary>
public sealed class EncryptingStream : Stream
{
    private readonly Stream _inner;
    private readonly byte[] _headerNonce;
    private readonly AesGcm _cipher;
    private readonly byte[] _chunk = new byte[VaultCryptor.ChunkSize];
    private readonly byte[] _cipherChunk = new byte[VaultCryptor.CiphertextChunkSize];
    private readonly Action? _closed;
    private int _filled;
    private long _chunkNumber;
    private long _length;
    private bool _headerWritten;
    private readonly byte[] _header;
    private bool _disposed;

    /// <param name="closed">Called once the file is complete (after the last chunk is written and the stored stream closed).</param>
    public EncryptingStream(VaultCryptor cryptor, Stream inner, Action? closed = null)
    {
        _inner = inner;
        _closed = closed;
        var (header, nonce, key) = cryptor.NewHeader();
        _header = header;
        _headerNonce = nonce;
        _cipher = new AesGcm(key, VaultCryptor.TagSize);
        CryptographicOperations.ZeroMemory(key);
    }

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => !_disposed;

    public override long Length => _length;

    public override long Position
    {
        get => _length;
        set => throw new NotSupportedException();
    }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_headerWritten)
        {
            _inner.Write(_header);
            _headerWritten = true;
        }
        while (buffer.Length > 0)
        {
            var n = Fill(buffer);
            buffer = buffer[n..];
            if (_filled == VaultCryptor.ChunkSize)
            {
                _inner.Write(_cipherChunk, 0, Seal());
            }
        }
    }

    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_headerWritten)
        {
            await _inner.WriteAsync(_header, cancellationToken).ConfigureAwait(false);
            _headerWritten = true;
        }
        while (buffer.Length > 0)
        {
            var n = Fill(buffer.Span);
            buffer = buffer[n..];
            if (_filled == VaultCryptor.ChunkSize)
            {
                await _inner.WriteAsync(_cipherChunk.AsMemory(0, Seal()), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private int Fill(ReadOnlySpan<byte> buffer)
    {
        var n = Math.Min(buffer.Length, VaultCryptor.ChunkSize - _filled);
        buffer[..n].CopyTo(_chunk.AsSpan(_filled));
        _filled += n;
        _length += n;
        return n;
    }

    /// <summary>Encrypts the filled chunk into <see cref="_cipherChunk"/>; returns its stored length.</summary>
    private int Seal()
    {
        VaultCryptor.EncryptChunk(_cipher, _headerNonce, _chunkNumber, _chunk.AsSpan(0, _filled), _cipherChunk);
        var stored = _filled + VaultCryptor.ChunkOverhead;
        _chunkNumber++;
        _filled = 0;
        return stored;
    }

    public override void Flush()
    {
        // chunks are written whole: a partial one waits for more data or the end
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (!_disposed && disposing)
        {
            _disposed = true;
            try
            {
                if (!_headerWritten)
                {
                    _inner.Write(_header);
                }
                if (_filled > 0)
                {
                    _inner.Write(_cipherChunk, 0, Seal());
                }
            }
            finally
            {
                Release();
                _inner.Dispose();
            }
            _closed?.Invoke();
        }
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        if (!_disposed)
        {
            _disposed = true;
            try
            {
                if (!_headerWritten)
                {
                    await _inner.WriteAsync(_header).ConfigureAwait(false);
                }
                if (_filled > 0)
                {
                    var stored = Seal();
                    await _inner.WriteAsync(_cipherChunk.AsMemory(0, stored)).ConfigureAwait(false);
                }
            }
            finally
            {
                Release();
                await _inner.DisposeAsync().ConfigureAwait(false);
            }
            _closed?.Invoke();
        }
        await base.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    private void Release()
    {
        _cipher.Dispose();
        CryptographicOperations.ZeroMemory(_chunk);
    }
}
