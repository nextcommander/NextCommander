using System.Collections.Concurrent;
using NextCommander.Core.Vfs;

namespace NextCommander.Platform.Ios;

/// <summary>
/// iPhones and iPads: <c>ios:///</c> = the connected devices; <c>ios://&lt;udid&gt;/</c> = "Media" and "Apps";
/// <c>ios://&lt;udid&gt;/Media/...</c> the device's media folder (AFC: DCIM, Downloads ...);
/// <c>ios://&lt;udid&gt;/Apps/&lt;bundle id&gt;/Documents/...</c> the documents an app shares (house_arrest), the app's
/// folder shown with its display name. Files are read and written directly (AFC is a file protocol: no size needed
/// first); a rename or a move inside one place is the device's own; between places it is a copy and a delete.
/// </summary>
public sealed class IosFileSystemProvider(IIosDeviceSource source) : IFileSystemProvider, IUploadTimeSupport, IVolumeSpaceProvider, IDisposable
{
    public const string IosScheme = "ios";

    /// <summary>The first-level folder of the media files.</summary>
    public const string MediaFolder = "Media";

    /// <summary>The first-level folder of the apps that share documents.</summary>
    public const string AppsFolder = "Apps";

    /// <summary>The device list root: <c>ios:///</c>.</summary>
    public static VfsPath Root { get; } = VfsPath.Create(IosScheme, string.Empty, "/");

    /// <summary>The root folder of a device: <c>ios://udid/</c>.</summary>
    public static VfsPath DeviceRoot(string udid) => VfsPath.Create(IosScheme, udid, "/");

    private readonly ConcurrentDictionary<string, IIosDevice> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, IReadOnlyList<IosApp>> _apps = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<VfsPath, DateTime> _uploadTimes = new();

    public string Scheme => IosScheme;

    public ProviderCapabilities Capabilities =>
        ProviderCapabilities.Read | ProviderCapabilities.Write | ProviderCapabilities.Rename | ProviderCapabilities.SetTimes | ProviderCapabilities.Watch;

    /// <summary>Where a path points: the device list, a device's root, the apps list, or a path inside a place.</summary>
    private enum Level
    {
        Devices,
        Device,
        Apps,
        Place,
    }

    /// <summary>A path taken apart: the place (null app = Media) and the path inside it ("/" = its root).</summary>
    private readonly record struct Target(Level Level, string? App, string Inner);

    private static Target Parse(VfsPath path)
    {
        if (path.Authority.Length == 0)
        {
            return new Target(Level.Devices, null, "/");
        }
        var segments = path.Path.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return new Target(Level.Device, null, "/");
        }
        if (string.Equals(segments[0], MediaFolder, StringComparison.OrdinalIgnoreCase))
        {
            return new Target(Level.Place, null, "/" + string.Join('/', segments.Skip(1)));
        }
        if (string.Equals(segments[0], AppsFolder, StringComparison.OrdinalIgnoreCase))
        {
            return segments.Length == 1
                ? new Target(Level.Apps, null, "/")
                : new Target(Level.Place, segments[1], "/" + string.Join('/', segments.Skip(2)));
        }
        throw new DirectoryNotFoundException($"Not found: {path.ToDisplayString()}");
    }

    // ---------------------------------------------------------------- reading

    public Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var target = Parse(directory);
        switch (target.Level)
        {
            case Level.Devices:
                return (IReadOnlyList<VfsEntry>)[.. source.GetDevices().Select(d => Folder(d.Name, DeviceRoot(d.Udid)))];
            case Level.Device:
                EnsureConnected(directory.Authority);
                return [Folder(MediaFolder, directory.Combine(MediaFolder)), Folder(AppsFolder, directory.Combine(AppsFolder))];
            case Level.Apps:
                return [.. Apps(directory.Authority, fresh: true).Select(a => Folder(a.DisplayName, directory.Combine(a.BundleId)))];
            default:
                return Use(directory.Authority, device =>
                {
                    var info = device.Stat(target.App, target.Inner) ?? throw new DirectoryNotFoundException($"Not found: {directory.ToDisplayString()}");
                    if (!info.IsDirectory)
                    {
                        throw new IOException($"Not a folder: {directory.ToDisplayString()}");
                    }
                    IReadOnlyList<VfsEntry> entries = [.. device.List(target.App, target.Inner).Select(e => EntryOf(directory.Combine(e.Name), e.Name, e.Info))];
                    return entries;
                });
        }
    }, cancellationToken);

    public Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken) => Task.Run(() =>
    {
        Target target;
        try
        {
            target = Parse(path);
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
        if (target.Level == Level.Devices)
        {
            return Folder("iPhones and iPads", Root);
        }
        if (source.GetDevices().FirstOrDefault(d => string.Equals(d.Udid, path.Authority, StringComparison.OrdinalIgnoreCase)) is not { } device)
        {
            return null;
        }
        switch (target.Level)
        {
            case Level.Device:
                return Folder(device.Name, path);
            case Level.Apps:
                return Folder(AppsFolder, path);
        }
        if (target.Inner == "/")
        {
            if (target.App is null)
            {
                return Folder(MediaFolder, path);
            }
            var app = Apps(path.Authority, fresh: false).FirstOrDefault(a => string.Equals(a.BundleId, target.App, StringComparison.OrdinalIgnoreCase))
                ?? Apps(path.Authority, fresh: true).FirstOrDefault(a => string.Equals(a.BundleId, target.App, StringComparison.OrdinalIgnoreCase));
            return app is null ? null : Folder(app.DisplayName, path);
        }
        return Use(path.Authority, d => d.Stat(target.App, target.Inner) is { } info ? EntryOf(path, path.Name, info) : null);
    }, cancellationToken);

    public Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var target = PlaceOf(path);
        return Use(path.Authority, device =>
        {
            var info = device.Stat(target.App, target.Inner) ?? throw new FileNotFoundException($"Not found: {path.ToDisplayString()}");
            if (info.IsDirectory)
            {
                throw new IOException($"Not a file: {path.ToDisplayString()}");
            }
            return device.OpenRead(target.App, target.Inner);
        });
    }, cancellationToken);

    private static VfsEntry Folder(string name, VfsPath path) => new() { Name = name, Path = path, IsDirectory = true, LastWriteTime = DateTime.MinValue };

    private static VfsEntry EntryOf(VfsPath path, string name, IosFileInfo info) => new()
    {
        Name = name,
        Path = path,
        IsDirectory = info.IsDirectory,
        IsLink = info.IsLink,
        LinkTarget = info.LinkTarget,
        Size = info.IsDirectory ? 0 : info.Size,
        LastWriteTime = info.Modified ?? DateTime.MinValue,
        CreationTime = info.Created,
        Attributes = name.StartsWith('.') ? EntryAttributes.Hidden : EntryAttributes.None,
    };

    // ---------------------------------------------------------------- writing

    public void PrepareUpload(VfsPath path, DateTime lastWriteTime) => _uploadTimes[path] = lastWriteTime;

    public Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var target = PlaceOf(path);
        if (target.Inner == "/")
        {
            throw new IOException("Files are written into Media or into an app's folder, not next to them.");
        }
        _uploadTimes.TryRemove(path, out var time);
        return Use(path.Authority, device =>
        {
            var parent = ParentOf(target.Inner);
            if (device.Stat(target.App, parent) is not { IsDirectory: true })
            {
                throw new DirectoryNotFoundException($"Not found: {path.Parent?.ToDisplayString()}");
            }
            if (device.Stat(target.App, target.Inner) is { } existing && (existing.IsDirectory || !overwrite))
            {
                throw new IOException($"Already exists: {path.Name}");
            }
            var stream = device.OpenWrite(target.App, target.Inner);
            return time == default ? stream : new AfterCloseStream(stream, () =>
            {
                try
                {
                    device.SetModified(target.App, target.Inner, time);
                }
                catch (IOException)
                {
                    // the file is written; only its time is the device's own
                }
            });
        });
    }, cancellationToken);

    public Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var target = Parse(path);
        if (target.Level != Level.Place)
        {
            throw new IOException("Folders are made inside Media or inside an app's folder.");
        }
        Use(path.Authority, device =>
        {
            if (device.Stat(target.App, "/") is not { IsDirectory: true })
            {
                throw new DirectoryNotFoundException($"Not found: {path.ToDisplayString()}");
            }
            var current = "/";
            foreach (var segment in target.Inner.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                current = current == "/" ? "/" + segment : current + "/" + segment;
                var info = device.Stat(target.App, current);
                if (info is null)
                {
                    device.MakeDirectory(target.App, current);
                }
                else if (!info.IsDirectory)
                {
                    throw new IOException($"A file has this name: {segment}");
                }
            }
            return 0;
        });
    }, cancellationToken);

    public Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var target = Parse(path);
        if (target.Level != Level.Place || target.Inner == "/")
        {
            throw new UnauthorizedAccessException("A device, its Media folder, its Apps folder or an app's folder cannot be deleted.");
        }
        Use(path.Authority, device =>
        {
            var info = device.Stat(target.App, target.Inner) ?? throw new FileNotFoundException($"Not found: {path.ToDisplayString()}");
            if (info.IsDirectory && !info.IsLink && !recursive && device.List(target.App, target.Inner).Count > 0)
            {
                throw new IOException($"The folder is not empty: {path.Name}");
            }
            device.Remove(target.App, target.Inner, recursive && info.IsDirectory && !info.IsLink);
            return 0;
        });
    }, cancellationToken);

    public Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken) => Task.Run(() =>
    {
        if (source.Scheme != destination.Scheme || !string.Equals(source.Authority, destination.Authority, StringComparison.OrdinalIgnoreCase))
        {
            throw new CrossDeviceMoveException("Another device: the move copies and deletes.");
        }
        var from = PlaceOf(source);
        var to = PlaceOf(destination);
        if (!string.Equals(from.App, to.App, StringComparison.OrdinalIgnoreCase))
        {
            throw new CrossDeviceMoveException("Between Media and an app's folder, or two apps, a move copies and deletes.");
        }
        if (from.Inner == "/" || to.Inner == "/")
        {
            throw new UnauthorizedAccessException("The Media folder or an app's folder cannot be renamed.");
        }
        Use(source.Authority, device =>
        {
            var item = device.Stat(from.App, from.Inner) ?? throw new FileNotFoundException($"Not found: {source.ToDisplayString()}");
            var same = string.Equals(from.Inner, to.Inner, StringComparison.OrdinalIgnoreCase); // a change of case only
            if (!same && device.Stat(to.App, to.Inner) is { } existing)
            {
                if (!overwrite || existing.IsDirectory || item.IsDirectory)
                {
                    throw new IOException($"Already exists: {destination.Name}");
                }
                device.Remove(to.App, to.Inner, recursive: false);
            }
            device.Rename(from.App, from.Inner, to.Inner);
            return 0;
        });
    }, cancellationToken);

    /// <summary>The device keeps the modification time it is given (AFC SetFileModTime); the creation time is its own.</summary>
    public Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken) => Task.Run(() =>
    {
        if (lastWriteTime is not { } time)
        {
            return;
        }
        var target = PlaceOf(path);
        Use(path.Authority, device =>
        {
            device.SetModified(target.App, target.Inner, time);
            return 0;
        });
    }, cancellationToken);

    private static Target PlaceOf(VfsPath path)
    {
        var target = Parse(path);
        return target.Level == Level.Place ? target : throw new IOException($"Not a file or folder of the device: {path.ToDisplayString()}");
    }

    private static string ParentOf(string inner)
    {
        var i = inner.LastIndexOf('/');
        return i <= 0 ? "/" : inner[..i];
    }

    // ---------------------------------------------------------------- free space, watching

    public Task<VolumeSpace?> GetSpaceAsync(VfsPath path, CancellationToken cancellationToken) => Task.Run(() =>
    {
        if (path.Scheme != IosScheme || path.Authority.Length == 0 || !IsConnected(path.Authority))
        {
            return null;
        }
        return Use(path.Authority, device => device.Space() is { } space ? new VolumeSpace(device.Name, space.Total, space.Free) : null);
    }, cancellationToken);

    /// <summary>How often a watched folder of a device is read again (AFC has no change notices).</summary>
    public TimeSpan WatchInterval { get; init; } = TimeSpan.FromSeconds(3);

    public IDisposable? Watch(VfsPath directory, Action onChanged) =>
        directory.Scheme == IosScheme && directory.Authority.Length > 0 && Parse(directory) is { Level: Level.Place } target
            ? new FolderWatch(() => Use(directory.Authority, d => d.Stat(target.App, target.Inner) is { IsDirectory: true }
                ? string.Join('|', d.List(target.App, target.Inner).Select(e => e.Name + ":" + e.Info.Size).Order(StringComparer.Ordinal))
                : null), onChanged, WatchInterval)
            : null;

    private sealed class FolderWatch : IDisposable
    {
        private readonly Func<string?> _read;
        private readonly Action _changed;
        private readonly TimeSpan _interval;
        private readonly Timer _timer;
        private readonly Lock _lock = new();
        private string? _last;
        private bool _disposed;

        public FolderWatch(Func<string?> read, Action changed, TimeSpan interval)
        {
            _read = read;
            _changed = changed;
            _interval = interval;
            _timer = new Timer(_ => Tick(), null, TimeSpan.Zero, Timeout.InfiniteTimeSpan); // one reading at a time
        }

        private void Tick()
        {
            var reading = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var now = _read();
                if (now is not null && _last is not null && now != _last)
                {
                    _changed();
                }
                _last = now ?? _last;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                // unplugged or locked: the drive watch handles a device that is gone
            }
            finally
            {
                lock (_lock)
                {
                    if (!_disposed)
                    {
                        _timer.Change(Mtp.MtpFileSystemProvider.NextWatchDelay(_interval, reading.Elapsed), Timeout.InfiniteTimeSpan);
                    }
                }
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                _disposed = true;
            }
            _timer.Dispose();
        }
    }

    // ---------------------------------------------------------------- sessions

    private IReadOnlyList<IosApp> Apps(string udid, bool fresh)
    {
        if (!fresh && _apps.TryGetValue(udid, out var known))
        {
            return known;
        }
        var apps = Use(udid, device => device.ListApps());
        _apps[udid] = apps;
        return apps;
    }

    private void EnsureConnected(string udid)
    {
        if (!IsConnected(udid))
        {
            source.Rescan();
            if (!IsConnected(udid))
            {
                throw new DirectoryNotFoundException($"The device is not connected: {udid}");
            }
        }
    }

    /// <summary>
    /// Runs one call on the opened device. A device that is not trusted (locked, "Trust This Computer?" not answered)
    /// is not kept: it is opened again at the next call. A device that is gone is closed.
    /// </summary>
    private T Use<T>(string udid, Func<IIosDevice, T> action)
    {
        var device = _sessions.GetOrAdd(udid, Open);
        try
        {
            return action(device);
        }
        catch (IosNotTrustedException)
        {
            Close(udid);
            throw;
        }
        catch (IOException) when (!IsConnected(udid))
        {
            Close(udid);
            throw new IOException($"The device was disconnected: {udid}");
        }
    }

    private bool IsConnected(string udid) =>
        source.GetDevices().Any(d => string.Equals(d.Udid, udid, StringComparison.OrdinalIgnoreCase));

    private IIosDevice Open(string udid)
    {
        EnsureConnected(udid);
        return source.Open(udid);
    }

    private void Close(string udid)
    {
        if (_sessions.TryRemove(udid, out var device))
        {
            device.Dispose();
        }
        _apps.TryRemove(udid, out _);
    }

    /// <summary>Closes the devices that are no longer connected (drives changed).</summary>
    public void CloseDisconnected()
    {
        foreach (var udid in _sessions.Keys.ToList())
        {
            if (!IsConnected(udid))
            {
                Close(udid);
            }
        }
    }

    public void Dispose()
    {
        foreach (var udid in _sessions.Keys.ToList())
        {
            Close(udid);
        }
    }

    /// <summary>A stream that runs an action after it is closed (the modification time of a written file).</summary>
    private sealed class AfterCloseStream(Stream inner, Action afterClose) : Stream
    {
        private bool _closed;

        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => inner.CanSeek;

        public override bool CanWrite => inner.CanWrite;

        public override long Length => inner.Length;

        public override long Position { get => inner.Position; set => inner.Position = value; }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);

        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_closed)
            {
                _closed = true;
                inner.Dispose();
                afterClose();
            }
            base.Dispose(disposing);
        }
    }
}
