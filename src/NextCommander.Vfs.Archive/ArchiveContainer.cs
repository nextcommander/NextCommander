using System.IO.Compression;
using System.Text;
using NextCommander.Core.Text;
using NextCommander.Core.Vfs;
using SharpCompress.Archives;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace NextCommander.Vfs.Archive;

/// <summary>
/// One opened archive file: its folder index, entry streams, password and (zip) buffered changes. Changes are applied to
/// the index at once and written to the file in one pass later (<see cref="CommitAsync"/>), so copying many files into
/// an archive does not rewrite it once per file.
/// </summary>
internal sealed class ArchiveContainer : IAsyncDisposable
{
    private readonly ArchiveFileSystemProvider _owner;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private ArchiveIndex? _index;
    private string? _localPath;
    private bool _isTempCopy;
    private (long Size, DateTime Time) _stamp;
    private SequentialCache? _sequential;
    private readonly HandlePool<ZipArchive> _zips = new();
    private readonly HandlePool<OpenedArchive> _archives = new();
    private bool _solid;

    public ArchiveContainer(ArchiveFileSystemProvider owner, VfsPath file, ArchiveKind kind)
    {
        _owner = owner;
        File = file;
        Kind = kind;
    }

    /// <summary>The archive file.</summary>
    public VfsPath File { get; }

    public ArchiveKind Kind { get; }

    /// <summary>A zip without central directory, read from its local headers (Configuration > Zip > partial zip files).</summary>
    private bool _partialZip;

    /// <summary>Whether the archive was opened as a partial zip (read-only).</summary>
    public bool IsPartialZip => _partialZip;

    /// <summary>The first volume of a split archive (name.7z.001): read through all its volumes, read-only.</summary>
    public bool IsSplit => ArchiveFormats.SplitBaseName(File.Name) is not null;

    /// <summary>The volumes of a split archive on this computer (local only; others are joined into a temporary copy).</summary>
    private IReadOnlyList<string> _volumes = [];

    /// <summary>
    /// The volumes of a multi-volume RAR archive (user's request, 7 December 2026), first to last: next to the file, or
    /// temp copies of them when it is elsewhere; empty for a RAR in one file.
    /// </summary>
    private IReadOnlyList<string> _rarVolumes = [];

    /// <summary>Whether the archive is a RAR set of several volumes (read through all of them).</summary>
    public bool IsMultiVolumeRar => _rarVolumes.Count > 1;

    /// <summary>Why the archive cannot be changed; null when it can (zip).</summary>
    public string? ReadOnlyReason => ReasonFor(File.Name, Kind);

    /// <summary>Why an archive of this name and kind cannot be changed; null when it can (zip).</summary>
    public static string? ReasonFor(string name, ArchiveKind kind) => ArchiveFormats.SplitBaseName(name) is not null ? $"{name}: a split archive is read-only."
        : kind == ArchiveKind.Iso ? $"{name}: a disc image is read-only."
        : !ArchiveFormats.IsWritable(kind) ? $"{name}: this archive format is read-only (writable format: zip)."
        : null;

    /// <summary>
    /// The volumes of a split archive next to its first one: name.001, name.002 ... while they follow each other
    /// (a missing number ends the archive).
    /// </summary>
    public static IReadOnlyList<string> LocalVolumes(string firstVolume)
    {
        var all = PackJob.VolumesOf(firstVolume[..^4]);
        var result = new List<string>();
        foreach (var file in all)
        {
            if (!int.TryParse(Path.GetExtension(file).AsSpan(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)
                || number != result.Count + 1)
            {
                break;
            }
            result.Add(file);
        }
        return result.Count > 0 ? result : [firstVolume];
    }

    /// <summary>The size of the archive's data (all volumes of a split one).</summary>
    private long LocalLength() => _volumes.Count > 1 ? _volumes.Sum(v => new FileInfo(v).Length)
        : _rarVolumes.Count > 1 ? _rarVolumes.Sum(v => new FileInfo(v).Length)
        : new FileInfo(_localPath!).Length;

    public string? Password
    {
        get;
        set
        {
            if (field != value)
            {
                field = value;
                _archives.Reset(); // archives kept open read with the old password
            }
        }
    }

    /// <summary>Changes not written to the file yet.</summary>
    public bool IsDirty { get; private set; }

    public string DisplayName => File.ToDisplayString();

    // ---------------------------------------------------------------- idle trimming

    private long _lastUsed = Environment.TickCount64;
    private int _openStreams;
    private int _writers;

    /// <summary>Files being written into the archive: no commit while one is (it would rewrite the zip once per file).</summary>
    public bool HasWriters => Volatile.Read(ref _writers) > 0;

    public void BeginWrite() => Interlocked.Increment(ref _writers);

    public void EndWrite() => Interlocked.Decrement(ref _writers);

    /// <summary>Commits in a row that failed (<see cref="ArchiveFileSystemProvider.ScheduleCommit"/> waits longer after each).</summary>
    public int CommitFailures { get; set; }

    /// <summary>Whether the container holds anything worth letting go (index, decoded entries, a temp copy).</summary>
    internal bool HoldsData => _index is not null || _sequential is not null || _isTempCopy;

    /// <summary>
    /// Not used for <paramref name="idle"/>, no stream of it open, no change waiting: nothing would be lost by
    /// <see cref="TrimAsync"/>.
    /// </summary>
    internal bool IsIdleFor(TimeSpan idle) =>
        Volatile.Read(ref _openStreams) == 0 && !IsDirty && Environment.TickCount64 - Interlocked.Read(ref _lastUsed) >= (long)idle.TotalMilliseconds;

    private void Touch() => Interlocked.Exchange(ref _lastUsed, Environment.TickCount64);

    /// <summary>
    /// Lets go of the index, the decoded entries and a temp copy of an idle archive (memory audit, 4 December 2026: every
    /// archive opened stayed for the whole session); the next use reads it again. The password is kept.
    /// </summary>
    internal bool Trim(TimeSpan idle)
    {
        if (!_lock.Wait(0))
        {
            return false;
        }
        try
        {
            if (!IsIdleFor(idle) || !HoldsData)
            {
                return false;
            }
            ResetSequentialCache();
            _index = null;
            if (_isTempCopy)
            {
                DeleteTempCopy();
                _localPath = null;
                _rarVolumes = [];
            }
            return true;
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Counts an open entry stream until it is closed, so the container is not trimmed under it.</summary>
    private sealed class OpenLease(ArchiveContainer container) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                container.Touch();
                Interlocked.Decrement(ref container._openStreams);
            }
        }
    }

    // ---------------------------------------------------------------- access

    public async Task<T> WithIndexAsync<T>(Func<ArchiveIndex, T> action, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Touch();
            var index = await EnsureIndexAsync(cancellationToken).ConfigureAwait(false);
            return action(index);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Applies a change to the index (zip only) and schedules writing it to the file.</summary>
    public async Task ModifyAsync(Func<ArchiveIndex, Task> change, CancellationToken cancellationToken)
    {
        if (ReadOnlyReason is { } reason)
        {
            throw new NotSupportedException(reason);
        }
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Touch();
            var index = await EnsureIndexAsync(cancellationToken).ConfigureAwait(false);
            await change(index).ConfigureAwait(false);
            IsDirty = true;
        }
        finally
        {
            _lock.Release();
        }
        _owner.ScheduleCommit(this);
    }

    private async Task<ArchiveIndex> EnsureIndexAsync(CancellationToken cancellationToken)
    {
        if (_index is not null && (IsDirty || await CurrentStampAsync(cancellationToken).ConfigureAwait(false) == _stamp))
        {
            return _index;
        }
        await PrepareLocalCopyAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ResetSequentialCache();
            _index = await _owner.WithPasswordAsync(this, encrypted: false, () => BuildIndex(), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (OwningStream.IsDataError(ex) && ex is not UnauthorizedAccessException and not NotSupportedException)
        {
            throw OwningStream.AsIOException(ex);
        }
        return _index;
    }

    private async Task<(long, DateTime)> CurrentStampAsync(CancellationToken cancellationToken)
    {
        if (File.IsLocal)
        {
            var info = new FileInfo(File.Path);
            if (!info.Exists)
            {
                return (-1, default);
            }
            if (IsSplit || Kind == ArchiveKind.Rar)
            {
                // a volume added, removed or changed changes the archive
                var volumes = (IsSplit ? LocalVolumes(File.Path) : LocalRarVolumes(File.Path)).Select(v => new FileInfo(v)).Where(v => v.Exists).ToList();
                return volumes.Count == 0 ? (-1, default) : (volumes.Sum(v => v.Length) + volumes.Count, volumes.Max(v => v.LastWriteTimeUtc));
            }
            return (info.Length, info.LastWriteTimeUtc);
        }
        var entry = await _owner.Registry.Resolve(File).GetEntryAsync(File, cancellationToken).ConfigureAwait(false);
        return entry is null ? (-1, default) : (entry.Size, entry.LastWriteTime);
    }

    /// <summary>Libraries need a seekable local file: archives inside archives (or on remote providers) are copied to temp.</summary>
    private async Task PrepareLocalCopyAsync(CancellationToken cancellationToken)
    {
        _stamp = await CurrentStampAsync(cancellationToken).ConfigureAwait(false);
        if (_stamp.Size < 0)
        {
            throw new FileNotFoundException("Archive not found: " + DisplayName);
        }
        if (File.IsLocal)
        {
            _volumes = IsSplit ? LocalVolumes(File.Path) : [];
            _rarVolumes = Kind == ArchiveKind.Rar && LocalRarVolumes(File.Path) is { Count: > 1 } set ? set : [];
            _localPath = _rarVolumes.Count > 0 ? _rarVolumes[0] : File.Path;
            return;
        }
        var provider = _owner.Registry.Resolve(File);
        if (Kind == ArchiveKind.Rar && await RemoteRarVolumesAsync(provider, cancellationToken).ConfigureAwait(false) is { Count: > 1 } remote)
        {
            // a RAR set elsewhere: each volume into a temp file of its own name, next to the others
            DeleteTempCopy();
            var first = _owner.NewTempFile(remote[0].Name);
            var copies = new List<string>();
            foreach (var volume in remote)
            {
                var copy = copies.Count == 0 ? first : Path.Combine(Path.GetDirectoryName(first)!, EntryNames.Leaf(volume.Name));
                await using (var source = await provider.OpenReadAsync(volume, cancellationToken).ConfigureAwait(false))
                await using (var target = System.IO.File.Create(copy))
                {
                    await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
                }
                copies.Add(copy);
            }
            _volumes = [];
            _rarVolumes = copies;
            _localPath = first;
            _isTempCopy = true;
            return;
        }
        var temp = _owner.NewTempFile(File.Name);
        await using (var target = System.IO.File.Create(temp))
        {
            // a split archive elsewhere: its volumes one after the other into one file
            foreach (var volume in IsSplit ? await RemoteVolumesAsync(provider, cancellationToken).ConfigureAwait(false) : [File])
            {
                await using var source = await provider.OpenReadAsync(volume, cancellationToken).ConfigureAwait(false);
                await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }
        }
        _volumes = [];
        DeleteTempCopy();
        _rarVolumes = [];
        _localPath = temp;
        _isTempCopy = true;
    }

    /// <summary>The volumes of a RAR set next to <paramref name="file"/> (any of them), first to last; the file alone when it is one.</summary>
    internal static IReadOnlyList<string> LocalRarVolumes(string file)
    {
        var folder = Path.GetDirectoryName(file) ?? string.Empty;
        var first = RarVolumes.FirstName(Path.GetFileName(file));
        var names = RarVolumes.Names(first, name => System.IO.File.Exists(Path.Combine(folder, name)));
        return names.Count > 1 || !first.Equals(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(Path.Combine(folder, first))
            ? [.. names.Select(n => Path.Combine(folder, n))]
            : [file];
    }

    /// <summary>The volumes of a RAR set on another provider, first to last (one: not a set).</summary>
    private async Task<List<VfsPath>> RemoteRarVolumesAsync(IFileSystemProvider provider, CancellationToken cancellationToken)
    {
        var folder = File.Parent ?? throw new FileNotFoundException("Archive not found: " + DisplayName);
        var first = RarVolumes.FirstName(File.Name);
        var exists = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in await provider.ListAsync(folder, cancellationToken).ConfigureAwait(false))
        {
            if (!entry.IsDirectory)
            {
                exists[entry.Name] = true;
            }
        }
        if (!exists.ContainsKey(first))
        {
            return [File];
        }
        return [.. RarVolumes.Names(first, exists.ContainsKey).Select(folder.Combine)];
    }

    /// <summary>Deletes the temp copy of an archive kept elsewhere (every volume of a RAR set).</summary>
    private void DeleteTempCopy()
    {
        if (!_isTempCopy)
        {
            return;
        }
        foreach (var path in _rarVolumes.Count > 0 ? _rarVolumes : _localPath is { } single ? [single] : [])
        {
            TryDelete(path);
        }
        _isTempCopy = false;
    }

    /// <summary>The volumes of a split archive on another provider: name.001, name.002 ... while they exist.</summary>
    private async Task<List<VfsPath>> RemoteVolumesAsync(IFileSystemProvider provider, CancellationToken cancellationToken)
    {
        var baseName = File.Name[..^4];
        var folder = File.Parent ?? throw new FileNotFoundException("Archive not found: " + DisplayName);
        var volumes = new List<VfsPath> { File };
        for (var number = 2; number < 10000; number++)
        {
            var next = folder.Combine(baseName + "." + number.ToString("D3", System.Globalization.CultureInfo.InvariantCulture));
            if (await provider.GetEntryAsync(next, cancellationToken).ConfigureAwait(false) is not { IsDirectory: false })
            {
                break;
            }
            volumes.Add(next);
        }
        return volumes;
    }

    /// <summary>The archive's bytes: the file, or all volumes of a split archive as one stream.</summary>
    private Stream OpenFile() => _volumes.Count > 1
        ? new VolumeStream(_volumes)
        : new FileStream(_localPath!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.RandomAccess);

    /// <summary>The archive through SharpCompress: a RAR set over all its volumes, else the file.</summary>
    private IArchive OpenSharpArchive()
    {
        if (_rarVolumes.Count < 2)
        {
            return ArchiveFactory.OpenArchive(OpenFile(), Options());
        }
        var streams = _rarVolumes.Select(v => (Stream)new FileStream(v, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024, FileOptions.RandomAccess)).ToList();
        try
        {
            return SharpCompress.Archives.Rar.RarArchive.OpenArchive(streams, Options());
        }
        catch
        {
            foreach (var stream in streams)
            {
                stream.Dispose();
            }
            throw;
        }
    }

    private ReaderOptions Options() => new()
    {
        Password = Password,
        LeaveStreamOpen = false,
        ArchiveEncoding = new ArchiveEncoding { Default = EncodingDetector.Oem, Password = Encoding.UTF8 },
    };

    // ---------------------------------------------------------------- listing

    private ArchiveIndex BuildIndex()
    {
        var index = new ArchiveIndex { ImpliedTime = new FileInfo(_localPath!).LastWriteTime };
        switch (Kind)
        {
            case ArchiveKind.Zip:
                try
                {
                    ListZip(index);
                }
                catch (InvalidDataException) when (ArchiveSettings.OpenPartialZip)
                {
                    // no central directory (unfinished download, one part of a split zip): the local headers are read one by one
                    _partialZip = true;
                    index = new ArchiveIndex { ImpliedTime = index.ImpliedTime };
                    using var reader = ReaderFactory.OpenReader(OpenFile(), Options());
                    try
                    {
                        while (reader.MoveToNextEntry())
                        {
                            AddEntry(index, reader.Entry, -1);
                        }
                    }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or EndOfStreamException or SharpCompress.Common.ArchiveException or SharpCompress.Common.InvalidFormatException)
                    {
                        // the archive ends inside an entry: what came before stays listed
                    }
                }
                break;
            case ArchiveKind.CompressedTar:
            {
                using var reader = ReaderFactory.OpenReader(OpenFile(), Options());
                while (reader.MoveToNextEntry())
                {
                    AddEntry(index, reader.Entry, -1);
                }
                break;
            }
            case ArchiveKind.Iso:
            {
                using var file = OpenFile();
                using var disc = DiscImage.Open(file);
                foreach (var (key, isDirectory, size, modified) in DiscImage.Entries(disc))
                {
                    if (ArchiveFormats.NormalizeEntryPath(key) is { } path)
                    {
                        index.Add(new ArchiveItem
                        {
                            Path = path,
                            Key = key,
                            IsDirectory = isDirectory,
                            ExplicitDirectory = isDirectory,
                            Size = size,
                            CompressedSize = size,
                            Modified = modified == DateTime.MinValue ? index.ImpliedTime : modified,
                        });
                    }
                }
                break;
            }
            case ArchiveKind.SingleGZip or ArchiveKind.SingleBZip2 or ArchiveKind.SingleXz or ArchiveKind.SingleZstd:
                index.Add(new ArchiveItem
                {
                    Path = "/" + ArchiveFormats.SingleEntryName(File.Name),
                    Key = ArchiveFormats.SingleEntryName(File.Name),
                    Size = Kind == ArchiveKind.SingleGZip ? GZipOriginalSize() : 0,
                    CompressedSize = LocalLength(),
                    Modified = new FileInfo(_localPath!).LastWriteTime,
                });
                break;
            default:
            {
                using var archive = OpenSharpArchive();
                _solid = archive.IsSolid;
                foreach (var entry in archive.Entries)
                {
                    AddEntry(index, entry, -1, withCrc: Kind is ArchiveKind.SevenZip or ArchiveKind.Rar);
                }
                break;
            }
        }
        return index;
    }

    private void ListZip(ArchiveIndex index)
    {
        using var zip = new ZipArchive(OpenFile(), ZipArchiveMode.Read, leaveOpen: false, EncodingDetector.Oem);
        var i = 0;
        foreach (var entry in zip.Entries)
        {
            var isDirectory = entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\');
            if (ArchiveFormats.NormalizeEntryPath(entry.FullName) is { } path)
            {
                index.Add(new ArchiveItem
                {
                    Path = path,
                    Key = entry.FullName,
                    EntryIndex = i,
                    IsDirectory = isDirectory,
                    ExplicitDirectory = isDirectory,
                    Size = entry.Length,
                    CompressedSize = entry.CompressedLength,
                    Modified = entry.LastWriteTime.LocalDateTime,
                    Encrypted = entry.IsEncrypted,
                    Crc32 = StoredCrc(entry.IsEncrypted || isDirectory, entry.Length, entry.Crc32),
                });
            }
            i++;
        }
    }

    /// <summary>
    /// A stored CRC worth trusting: not for folders or encrypted entries (AES zips and RAR 5 store none or a keyed one),
    /// and not a zero for a file with contents (formats without a CRC, or one written after the data, give 0).
    /// </summary>
    internal static uint? StoredCrc(bool skip, long size, long crc) =>
        skip || (crc == 0 && size != 0) || crc < 0 || crc > uint.MaxValue ? null : (uint)crc;

    private static void AddEntry(ArchiveIndex index, IEntry entry, int position, bool withCrc = false)
    {
        if (ArchiveFormats.NormalizeEntryPath(entry.Key) is not { } path)
        {
            return;
        }
        index.Add(new ArchiveItem
        {
            Path = path,
            Key = entry.Key,
            EntryIndex = position,
            IsDirectory = entry.IsDirectory,
            ExplicitDirectory = entry.IsDirectory,
            Size = entry.Size,
            CompressedSize = entry.CompressedSize,
            Modified = entry.LastModifiedTime ?? index.ImpliedTime,
            Encrypted = entry.IsEncrypted,
            Crc32 = withCrc ? StoredCrc(entry.IsEncrypted || entry.IsDirectory, entry.Size, entry.Crc) : null,
        });
    }

    /// <summary>gzip stores the original size (mod 4 GB) in its last four bytes.</summary>
    private long GZipOriginalSize()
    {
        using var fs = OpenFile();
        if (fs.Length < 18)
        {
            return 0;
        }
        fs.Seek(-4, SeekOrigin.End);
        Span<byte> b = stackalloc byte[4];
        fs.ReadExactly(b);
        return BitConverter.ToUInt32(b);
    }

    // ---------------------------------------------------------------- reading entries

    /// <summary>Opens an entry for reading; the returned stream owns the archive objects.</summary>
    public async Task<Stream> OpenEntryAsync(string path, CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        // counted while the lock is held, so a trim cannot take the file away between the lock and the open
        Touch();
        Interlocked.Increment(ref _openStreams);
        var lease = new OpenLease(this);
        try
        {
            var stream = await OpenEntryCoreAsync(path, cancellationToken).ConfigureAwait(false);
            return new OwningStream(stream, lease);
        }
        catch
        {
            lease.Dispose();
            throw;
        }
    }

    /// <summary><see cref="OpenEntryAsync"/> after the lock was taken (it is released here).</summary>
    private async Task<Stream> OpenEntryCoreAsync(string path, CancellationToken cancellationToken)
    {
        ArchiveItem item;
        try
        {
            var index = await EnsureIndexAsync(cancellationToken).ConfigureAwait(false);
            item = index.Get(path) ?? throw new FileNotFoundException("Not found in archive: " + path);
            if (item.IsDirectory)
            {
                throw new IOException(path + " is a folder.");
            }
            if (item.PendingFile is { } pending)
            {
                return new FileStream(pending, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            }
        }
        finally
        {
            _lock.Release();
        }
        if (!item.Encrypted)
        {
            return await _owner.WithPasswordAsync(this, encrypted: false, () => OpenCommitted(item), cancellationToken).ConfigureAwait(false);
        }
        var temp = _owner.NewTempFile(item.Name);
        await _owner.WithPasswordAsync(this, encrypted: true, () =>
        {
            using var source = OpenCommitted(item);
            using var target = System.IO.File.Create(temp);
            source.CopyTo(target);
            return true;
        }, cancellationToken).ConfigureAwait(false);
        return new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 64 * 1024, FileOptions.DeleteOnClose);
    }

    /// <summary>Formats whose entries can only be decoded front to back.</summary>
    private bool UsesSequentialReads => Kind == ArchiveKind.CompressedTar || (Kind == ArchiveKind.Zip && _partialZip)
        || (Kind is ArchiveKind.SevenZip or ArchiveKind.Rar && _solid);

    /// <summary>Lets go of the decoded entries and the archives kept open: the file changed or is not needed now.</summary>
    private void ResetSequentialCache()
    {
        _sequential?.Dispose();
        _sequential = null;
        _zips.Reset();
        _archives.Reset();
    }

    private Stream OpenCommitted(ArchiveItem item)
    {
        if (UsesSequentialReads)
        {
            _sequential ??= new SequentialCache(() =>
            {
                var file = OpenFile();
                if (Kind is ArchiveKind.CompressedTar or ArchiveKind.Zip)
                {
                    return (ReaderFactory.OpenReader(file, Options()), file);
                }
                if (_rarVolumes.Count > 1)
                {
                    file.Dispose(); // the set opens its volumes itself
                    var set = OpenSharpArchive();
                    return (set.ExtractAllEntries(), set);
                }
                var archive = ArchiveFactory.OpenArchive(file, Options());
                return (archive.ExtractAllEntries(), archive);
            }, Path.GetDirectoryName(_owner.NewTempFile("sequential"))!);
            return _sequential.Open(item.Key!, CancellationToken.None)
                ?? throw new FileNotFoundException("Not found in archive: " + item.Path);
        }
        var file = OpenFile();
        try
        {
            switch (Kind)
            {
                case ArchiveKind.Zip when !item.Encrypted:
                {
                    file.Dispose(); // the pool opens its own
                    var lease = _zips.Rent(() => new ZipArchive(OpenFile(), ZipArchiveMode.Read, leaveOpen: false, EncodingDetector.Oem));
                    try
                    {
                        var zip = lease.Handle;
                        var entry = item.EntryIndex >= 0 && item.EntryIndex < zip.Entries.Count ? zip.Entries[item.EntryIndex] : zip.GetEntry(item.Key!)
                            ?? throw new FileNotFoundException("Not found in archive: " + item.Path);
                        return new OwningStream(entry.Open(), lease);
                    }
                    catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
                    {
                        // Compression the .NET reader lacks (LZMA, BZip2, PPMd...): fall back to SharpCompress.
                        lease.Dispose();
                        return OpenWithSharpCompress(item);
                    }
                    catch
                    {
                        lease.Discard();
                        throw;
                    }
                }
                case ArchiveKind.Zip:
                {
                    // Encrypted zip (AES or ZipCrypto): SharpZipLib, which also reads what our packer writes.
                    var zip = new ICSharpCode.SharpZipLib.Zip.ZipFile(file, leaveOpen: false) { Password = Password };
                    var entry = item.EntryIndex >= 0 && item.EntryIndex < zip.Count ? zip[item.EntryIndex] : zip.GetEntry(item.Key);
                    if (entry is null)
                    {
                        ((IDisposable)zip).Dispose();
                        throw new FileNotFoundException("Not found in archive: " + item.Path);
                    }
                    return new OwningStream(zip.GetInputStream(entry), zip);
                }
                case ArchiveKind.CompressedTar:
                {
                    var reader = ReaderFactory.OpenReader(file, Options());
                    while (reader.MoveToNextEntry())
                    {
                        if (reader.Entry.Key == item.Key && !reader.Entry.IsDirectory)
                        {
                            return new OwningStream(reader.OpenEntryStream(), reader);
                        }
                    }
                    reader.Dispose();
                    throw new FileNotFoundException("Not found in archive: " + item.Path);
                }
                case ArchiveKind.Iso:
                {
                    var disc = DiscImage.Open(file);
                    try
                    {
                        return new OwningStream(disc.OpenFile(item.Key!, FileMode.Open, FileAccess.Read), disc, file);
                    }
                    catch
                    {
                        disc.Dispose();
                        throw;
                    }
                }
                case ArchiveKind.SingleGZip:
                    return new OwningStream(new GZipStream(file, CompressionMode.Decompress, leaveOpen: false));
                case ArchiveKind.SingleBZip2:
                    return new OwningStream(SharpCompress.Compressors.BZip2.BZip2Stream.Create(file, SharpCompress.Compressors.CompressionMode.Decompress,
                        decompressConcatenated: true, leaveOpen: false, tolerateTruncatedStream: false));
                case ArchiveKind.SingleXz:
                    return new OwningStream(new SharpCompress.Compressors.Xz.XZStream(file), file);
                case ArchiveKind.SingleZstd:
                    return new OwningStream(new SharpCompress.Compressors.ZStandard.DecompressionStream(file, 128 * 1024, checkEndOfStream: true, leaveOpen: false));
                default:
                    file.Dispose(); // the pool opens its own
                    return OpenWithSharpCompress(item);
            }
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    private Stream OpenWithSharpCompress(ArchiveItem item)
    {
        var lease = _archives.Rent(() => new OpenedArchive(OpenSharpArchive()));
        try
        {
            var entry = lease.Handle.Find(item.Key!) ?? throw new FileNotFoundException("Not found in archive: " + item.Path);
            return new OwningStream(entry.OpenEntryStream(), lease);
        }
        catch
        {
            lease.Discard(); // a wrong password or a broken header: open it again next time
            throw;
        }
    }

    /// <summary>A SharpCompress archive kept open with its file entries by key.</summary>
    private sealed class OpenedArchive(IArchive archive) : IDisposable
    {
        private Dictionary<string, IArchiveEntry>? _byKey;

        public IArchiveEntry? Find(string key)
        {
            _byKey ??= archive.Entries.Where(e => !e.IsDirectory && e.Key is not null)
                .GroupBy(e => e.Key!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            return _byKey.GetValueOrDefault(key);
        }

        public void Dispose() => archive.Dispose();
    }

    // ---------------------------------------------------------------- writing (zip)

    /// <summary>Writes the buffered changes in one pass (zip update mode) and, for nested archives, stores the result in the outer archive.</summary>
    public async Task CommitAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        List<string> obsoleteTemps;
        try
        {
            if (!IsDirty || _index is null || _localPath is null)
            {
                return;
            }
            ResetSequentialCache(); // no reader of the old file kept open while it is rewritten
            obsoleteTemps = WriteZipChanges(_index);
            IsDirty = false;
            if (_isTempCopy)
            {
                var provider = _owner.Registry.Resolve(File);
                await using (var source = System.IO.File.OpenRead(_localPath))
                await using (var target = await provider.OpenWriteAsync(File, overwrite: true, cancellationToken).ConfigureAwait(false))
                {
                    await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
                }
            }
            _stamp = await CurrentStampAsync(cancellationToken).ConfigureAwait(false);
            // Re-read so keys and entry positions match the file again.
            _index = BuildIndex();
        }
        finally
        {
            _lock.Release();
        }
        foreach (var temp in obsoleteTemps)
        {
            TryDelete(temp);
        }
    }

    private List<string> WriteZipChanges(ArchiveIndex index)
    {
        var temps = new List<string>();
        var keep = new HashSet<int>(index.Items.Where(i => i.PendingFile is null && i.EntryIndex >= 0).Select(i => i.EntryIndex));
        using var stream = new FileStream(_localPath!, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: false, EncodingDetector.Oem);
        var entries = zip.Entries.ToList();
        var byIndex = new Dictionary<int, ZipArchiveEntry>();
        for (var i = 0; i < entries.Count; i++)
        {
            if (keep.Contains(i))
            {
                byIndex[i] = entries[i];
            }
            else
            {
                entries[i].Delete(); // removed, replaced or moved
            }
        }
        foreach (var item in index.Items.OrderBy(i => i.Path, StringComparer.Ordinal))
        {
            var name = item.Path.TrimStart('/');
            if (item.PendingFile is { } pending)
            {
                var entry = zip.CreateEntryFromFile(pending, name, CompressionLevel.Optimal);
                entry.LastWriteTime = item.Modified;
                temps.Add(pending);
                item.PendingFile = null;
            }
            else if (item.IsDirectory && item.ExplicitDirectory && item.EntryIndex < 0)
            {
                zip.CreateEntry(name + "/").LastWriteTime = item.Modified == default ? DateTime.Now : item.Modified;
            }
            else if (item.TimeDirty && byIndex.TryGetValue(item.EntryIndex, out var existing))
            {
                existing.LastWriteTime = item.Modified;
            }
            item.TimeDirty = false;
        }
        return temps;
    }

    /// <summary>Copies a committed entry to a temp file (moving it inside the archive).</summary>
    public async Task<string> ExtractToTempAsync(ArchiveItem item, CancellationToken cancellationToken)
    {
        if (item.PendingFile is { } pending)
        {
            return pending;
        }
        var temp = _owner.NewTempFile(item.Name);
        await using var source = await _owner.WithPasswordAsync(this, item.Encrypted, () => OpenCommitted(item), cancellationToken).ConfigureAwait(false);
        await using var target = System.IO.File.Create(temp);
        await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
        return temp;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await CommitAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Serilog.Log.Warning(ex, "Archive changes could not be written: {Archive}", DisplayName);
        }
        ResetSequentialCache();
        DeleteTempCopy();
        _lock.Dispose();
    }

    internal static void TryDelete(string path)
    {
        try
        {
            System.IO.File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // temp file, best effort
        }
    }
}

/// <summary>A stream that disposes the archive/reader objects it came from.</summary>
internal sealed class OwningStream(Stream inner, params IDisposable[] owners) : Stream
{
    public override bool CanRead => inner.CanRead;

    public override bool CanSeek => inner.CanSeek;

    public override bool CanWrite => false;

    public override long Length => inner.Length;

    public override long Position
    {
        get => inner.Position;
        set => inner.Position = value;
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        try
        {
            return inner.Read(buffer);
        }
        catch (Exception ex) when (IsDataError(ex))
        {
            throw AsIOException(ex);
        }
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        try
        {
            return await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsDataError(ex))
        {
            throw AsIOException(ex);
        }
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    /// <summary>Corrupt data (CRC, bad format, wrong password) from the compression libraries.</summary>
    public static bool IsDataError(Exception ex) => ex is not (IOException or OperationCanceledException or ObjectDisposedException or ArgumentException);

    /// <summary>File operations treat <see cref="IOException"/> as a per-file error (skip / retry) instead of failing the whole job.</summary>
    public static IOException AsIOException(Exception ex) => new($"Could not read archive data (corrupt or wrong password): {ex.Message}", ex);

    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
            foreach (var owner in owners)
            {
                owner.Dispose();
            }
        }
        base.Dispose(disposing);
    }
}
