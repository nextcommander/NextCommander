using System.Globalization;

namespace NextCommander.Platform.Ios.LibIMobileDevice;

/// <summary>An AFC call failed because its connection is gone (afc.h AFC_E_MUX_ERROR, AFC_E_SERVICE_NOT_CONNECTED).</summary>
internal sealed class AfcConnectionLostException(string message) : IOException(message);

/// <summary>
/// One iPhone / iPad through libimobiledevice: an <c>idevice_t</c>, one AFC connection for the media folder and one per
/// app (house_arrest "VendDocuments"), each opened at its first use. libimobiledevice is not thread-safe per client:
/// every call of a connection runs under that connection's lock. A connection that is lost (the cable, the device
/// locked for long) is opened again once, with a new <c>idevice_t</c> (its usbmuxd id changes when the device comes back).
/// </summary>
internal sealed unsafe class NativeIosDevice(LibIMobileDeviceNative native, IosDeviceInfo info) : IIosDevice
{
    private const string MediaKey = "";
    private const uint MaxChunk = 1 << 20;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, AfcConnection> _connections = new(StringComparer.Ordinal);
    private IntPtr _device;
    private bool _disposed;

    public string Udid => info.Udid;

    public string Name => info.Name;

    public string? ProductType => info.ProductType;

    // ---------------------------------------------------------------- connecting

    /// <summary>An <c>idevice_t</c> for the UDID, over USB or the network (idevice_new_with_options).</summary>
    internal static IntPtr Connect(LibIMobileDeviceNative native, string udid)
    {
        IntPtr device = IntPtr.Zero;
        int error;
        fixed (byte* id = LibIMobileDeviceNative.Utf8(udid))
        {
            error = native.DeviceNewWithOptions(&device, id, LibIMobileDeviceNative.LookupUsbmux | LibIMobileDeviceNative.LookupNetwork);
        }
        if (error != 0 || device == IntPtr.Zero)
        {
            throw error == LibIMobileDeviceNative.IdeviceNoDevice
                ? new DirectoryNotFoundException("The iPhone or iPad is not connected: " + udid)
                : new IOException($"The iPhone or iPad could not be opened (libimobiledevice error {error}).");
        }
        return device;
    }

    /// <summary>A lockdownd error as an exception: the ones that mean "unlock it and tap Trust" as <see cref="IosNotTrustedException"/>.</summary>
    internal static IOException LockdownError(int error, string what) => error switch
    {
        LibIMobileDeviceNative.LockdownPasswordProtected => new IosNotTrustedException("the device is locked"),
        LibIMobileDeviceNative.LockdownPairingDialogResponsePending => new IosNotTrustedException("waiting for \"Trust\" on the device"),
        LibIMobileDeviceNative.LockdownUserDeniedPairing => new IosNotTrustedException("\"Don't Trust\" was chosen on the device"),
        LibIMobileDeviceNative.LockdownPairingFailed or LibIMobileDeviceNative.LockdownSslError
            or LibIMobileDeviceNative.LockdownMissingHostId or LibIMobileDeviceNative.LockdownInvalidHostId
            or LibIMobileDeviceNative.LockdownMissingPairRecord or LibIMobileDeviceNative.LockdownInvalidPairRecord
            or LibIMobileDeviceNative.LockdownEscrowLocked => new IosNotTrustedException($"lockdown error {error}"),
        LibIMobileDeviceNative.LockdownServiceProhibited => new IOException($"{what}: the device does not allow this service (lockdown error {error})."),
        LibIMobileDeviceNative.LockdownMuxError => new AfcConnectionLostException($"{what}: the connection to the device was lost."),
        _ => new IOException($"{what} (lockdown error {error})."),
    };

    /// <summary>A string value of the device (lockdownd_get_value without a domain: DeviceName, ProductType ...); null when missing.</summary>
    internal static string? GetString(LibIMobileDeviceNative native, IntPtr lockdown, string key)
    {
        IntPtr value = IntPtr.Zero;
        int error;
        fixed (byte* k = LibIMobileDeviceNative.Utf8(key))
        {
            error = native.LockdownGetValue(lockdown, null, k, &value);
        }
        if (error != 0 || value == IntPtr.Zero)
        {
            return null;
        }
        try
        {
            return native.PlistString(value);
        }
        finally
        {
            native.PlistFree(value);
        }
    }

    private IntPtr Device
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_device == IntPtr.Zero)
            {
                _device = Connect(native, Udid);
            }
            return _device;
        }
    }

    /// <summary>Starts a service through a lockdownd session (the pairing: a device not trusted yet shows "Trust This Computer?").</summary>
    private IntPtr StartService(string service)
    {
        var device = Device;
        IntPtr lockdown = IntPtr.Zero;
        int error;
        fixed (byte* label = LibIMobileDeviceNative.Utf8(NativeLibIMobileDevice.Label))
        {
            error = native.LockdownClientNewWithHandshake(device, &lockdown, label);
        }
        if (error != 0)
        {
            throw LockdownError(error, "The device could not be opened");
        }
        try
        {
            IntPtr descriptor = IntPtr.Zero;
            fixed (byte* name = LibIMobileDeviceNative.Utf8(service))
            {
                error = native.LockdownStartService(lockdown, name, &descriptor);
            }
            if (error != 0 || descriptor == IntPtr.Zero)
            {
                throw LockdownError(error, $"The service {service} could not be started");
            }
            return descriptor;
        }
        finally
        {
            native.LockdownClientFree(lockdown);
        }
    }

    private AfcConnection Connection(string? app)
    {
        lock (_gate)
        {
            var key = app ?? MediaKey;
            if (_connections.TryGetValue(key, out var open))
            {
                return open;
            }
            var made = app is null ? OpenMedia() : OpenApp(app);
            _connections[key] = made;
            return made;
        }
    }

    private AfcConnection OpenMedia()
    {
        var descriptor = StartService(LibIMobileDeviceNative.AfcService);
        try
        {
            IntPtr client = IntPtr.Zero;
            var error = native.AfcClientNew(_device, descriptor, &client);
            if (error != 0 || client == IntPtr.Zero)
            {
                throw new IOException($"The media folder could not be opened (AFC error {error}).");
            }
            return new AfcConnection(native, client, IntPtr.Zero);
        }
        finally
        {
            native.LockdownServiceDescriptorFree(descriptor);
        }
    }

    private AfcConnection OpenApp(string bundleId)
    {
        var descriptor = StartService(LibIMobileDeviceNative.HouseArrestService);
        IntPtr houseArrest = IntPtr.Zero;
        try
        {
            var error = native.HouseArrestClientNew(_device, descriptor, &houseArrest);
            if (error != 0 || houseArrest == IntPtr.Zero)
            {
                throw new IOException($"The app's documents could not be opened (house_arrest error {error}).");
            }
        }
        finally
        {
            native.LockdownServiceDescriptorFree(descriptor);
        }
        try
        {
            int sent;
            fixed (byte* command = LibIMobileDeviceNative.Utf8("VendDocuments"))
            fixed (byte* id = LibIMobileDeviceNative.Utf8(bundleId))
            {
                sent = native.HouseArrestSendCommand(houseArrest, command, id);
            }
            IntPtr result = IntPtr.Zero;
            if (sent != 0 || native.HouseArrestGetResult(houseArrest, &result) != 0)
            {
                throw new IOException($"The app's documents could not be opened: {bundleId}");
            }
            try
            {
                if (native.PlistDictString(result, "Error") is { } refused)
                {
                    throw new IOException($"The app does not share its documents ({refused}): {bundleId}");
                }
            }
            finally
            {
                native.PlistFree(result);
            }
            IntPtr client = IntPtr.Zero;
            var error = native.AfcClientNewFromHouseArrestClient(houseArrest, &client);
            if (error != 0 || client == IntPtr.Zero)
            {
                throw new IOException($"The app's documents could not be opened (AFC error {error}): {bundleId}");
            }
            return new AfcConnection(native, client, houseArrest);
        }
        catch
        {
            native.HouseArrestClientFree(houseArrest);
            throw;
        }
    }

    /// <summary>Closes every connection and the device handle (opened again at the next call).</summary>
    private void Reset()
    {
        lock (_gate)
        {
            foreach (var connection in _connections.Values)
            {
                connection.Dispose();
            }
            _connections.Clear();
            if (_device != IntPtr.Zero)
            {
                native.DeviceFree(_device);
                _device = IntPtr.Zero;
            }
        }
    }

    /// <summary>Runs a call on the place's connection; a lost connection is opened again and the call repeated once.</summary>
    private T Run<T>(string? app, Func<AfcConnection, T> call)
    {
        try
        {
            return call(Connection(app));
        }
        catch (AfcConnectionLostException)
        {
            Reset();
            return call(Connection(app));
        }
    }

    // ---------------------------------------------------------------- IIosDevice

    public IReadOnlyList<IosApp> ListApps()
    {
        lock (_gate)
        {
            try
            {
                return BrowseApps();
            }
            catch (AfcConnectionLostException)
            {
                Reset();
                return BrowseApps();
            }
        }
    }

    private List<IosApp> BrowseApps()
    {
        var descriptor = StartService(LibIMobileDeviceNative.InstallationProxyService);
        IntPtr client = IntPtr.Zero;
        try
        {
            var error = native.InstproxyClientNew(_device, descriptor, &client);
            if (error != 0 || client == IntPtr.Zero)
            {
                throw new IOException($"The apps could not be listed (installation_proxy error {error}).");
            }
        }
        finally
        {
            native.LockdownServiceDescriptorFree(descriptor);
        }
        var options = native.PlistNewDict();
        IntPtr result = IntPtr.Zero;
        try
        {
            native.PlistDictSet(options, "ApplicationType", native.PlistStringNode("User"));
            var attributes = native.PlistNewArray();
            foreach (var name in (string[])["CFBundleIdentifier", "CFBundleDisplayName", "CFBundleName", "UIFileSharingEnabled"])
            {
                native.PlistArrayAppendItem(attributes, native.PlistStringNode(name));
            }
            native.PlistDictSet(options, "ReturnAttributes", attributes);
            var error = native.InstproxyBrowse(client, options, &result);
            if (error != 0)
            {
                throw new IOException($"The apps could not be listed (installation_proxy error {error}).");
            }
            var apps = new List<IosApp>();
            var count = result == IntPtr.Zero ? 0 : native.PlistArrayGetSize(result);
            for (uint i = 0; i < count; i++)
            {
                var app = native.PlistArrayGetItem(result, i);
                if (native.PlistDictBool(app, "UIFileSharingEnabled") != true || native.PlistDictString(app, "CFBundleIdentifier") is not { Length: > 0 } id)
                {
                    continue;
                }
                var shown = native.PlistDictString(app, "CFBundleDisplayName") is { Length: > 0 } display ? display
                    : native.PlistDictString(app, "CFBundleName") is { Length: > 0 } bundleName ? bundleName : id;
                apps.Add(new IosApp(id, shown.Replace('/', ' ').Trim()));
            }
            return [.. apps.OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
        }
        finally
        {
            native.PlistFree(options); // frees the array and strings in it too
            if (result != IntPtr.Zero)
            {
                native.PlistFree(result);
            }
            native.InstproxyClientFree(client);
        }
    }

    public IReadOnlyList<IosEntry> List(string? app, string path) => Run(app, c => c.List(path));

    public IosFileInfo? Stat(string? app, string path) => Run(app, c => c.Stat(path));

    public Stream OpenRead(string? app, string path) => Run(app, c =>
    {
        var length = c.Stat(path)?.Size ?? 0;
        return (Stream)new AfcReadStream(c, c.Open(path, LibIMobileDeviceNative.AfcFopenRdonly), length);
    });

    public Stream OpenWrite(string? app, string path) => Run(app, c => (Stream)new AfcWriteStream(c, c.Open(path, LibIMobileDeviceNative.AfcFopenWronly)));

    public void MakeDirectory(string? app, string path) => Run(app, c => c.Call(path, (client, p) => native.AfcMakeDirectory(client, (byte*)p)));

    public void Remove(string? app, string path, bool recursive) => Run(app, c =>
    {
        if (!recursive)
        {
            return c.Call(path, (client, p) => native.AfcRemovePath(client, (byte*)p));
        }
        if (native.AfcRemovePathAndContents != null)
        {
            return c.Call(path, (client, p) => native.AfcRemovePathAndContents(client, (byte*)p));
        }
        RemoveTree(c, path);
        return 0;
    });

    private void RemoveTree(AfcConnection c, string path)
    {
        if (c.Stat(path) is { IsDirectory: true, IsLink: false })
        {
            foreach (var child in c.List(path))
            {
                RemoveTree(c, path.TrimEnd('/') + "/" + child.Name);
            }
        }
        c.Call(path, (client, p) => native.AfcRemovePath(client, (byte*)p));
    }

    public void Rename(string? app, string from, string to) => Run(app, c =>
    {
        c.Locked(client =>
        {
            int error;
            fixed (byte* f = LibIMobileDeviceNative.Utf8(from))
            fixed (byte* t = LibIMobileDeviceNative.Utf8(to))
            {
                error = native.AfcRenamePath(client, f, t);
            }
            AfcConnection.Check(error, from);
            return 0;
        });
        return 0;
    });

    public void SetModified(string? app, string path, DateTime time)
    {
        var nanoseconds = (ulong)Math.Max(0, (time.ToUniversalTime() - DateTime.UnixEpoch).Ticks) * 100;
        Run(app, c => c.Call(path, (client, p) => native.AfcSetFileTime(client, (byte*)p, nanoseconds)));
    }

    public (long Total, long Free)? Space()
    {
        try
        {
            var values = Run(null, c => c.DeviceInfo());
            return values.TryGetValue("FSTotalBytes", out var total) && values.TryGetValue("FSFreeBytes", out var free)
                && long.TryParse(total, NumberStyles.Integer, CultureInfo.InvariantCulture, out var t)
                && long.TryParse(free, NumberStyles.Integer, CultureInfo.InvariantCulture, out var f)
                ? (t, f) : null;
        }
        catch (IosNotTrustedException)
        {
            throw;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            Reset();
            _disposed = true;
        }
    }

    // ---------------------------------------------------------------- AFC

    /// <summary>One AFC client (and the house_arrest client it came from), used under its own lock.</summary>
    internal sealed class AfcConnection(LibIMobileDeviceNative native, IntPtr client, IntPtr houseArrest) : IDisposable
    {
        private readonly Lock _lock = new();
        private bool _closed;

        public T Locked<T>(Func<IntPtr, T> call)
        {
            lock (_lock)
            {
                if (_closed)
                {
                    throw new AfcConnectionLostException("The connection to the device was closed.");
                }
                return call(client);
            }
        }

        /// <summary>A call taking one path; its error checked.</summary>
        public int Call(string path, Func<IntPtr, IntPtr, int> call) => Locked(c =>
        {
            int error;
            fixed (byte* p = LibIMobileDeviceNative.Utf8(path))
            {
                error = call(c, (IntPtr)p);
            }
            Check(error, path);
            return 0;
        });

        public static void Check(int error, string path)
        {
            switch (error)
            {
                case LibIMobileDeviceNative.AfcSuccess:
                    return;
                case LibIMobileDeviceNative.AfcObjectNotFound:
                    throw new FileNotFoundException("Not found: " + path);
                case LibIMobileDeviceNative.AfcPermDenied:
                    throw new UnauthorizedAccessException("The device does not allow this: " + path);
                case LibIMobileDeviceNative.AfcObjectExists:
                    throw new IOException("Already exists: " + path);
                case LibIMobileDeviceNative.AfcDirNotEmpty:
                    throw new IOException("The folder is not empty: " + path);
                case LibIMobileDeviceNative.AfcNoSpaceLeft:
                    throw new IOException("The device is full.");
                case LibIMobileDeviceNative.AfcObjectBusy:
                    throw new IOException("The device is using this file: " + path);
                case LibIMobileDeviceNative.AfcObjectIsDir:
                    throw new IOException("Not a file: " + path);
                case LibIMobileDeviceNative.AfcMuxError or LibIMobileDeviceNative.AfcServiceNotConnected:
                    throw new AfcConnectionLostException("The connection to the device was lost.");
                default:
                    throw new IOException($"The device answered with AFC error {error}: {path}");
            }
        }

        /// <summary>A key / value list (afc_get_file_info, afc_get_device_info), freed after it is read.</summary>
        private Dictionary<string, string> Pairs(IntPtr list)
        {
            try
            {
                var items = LibIMobileDeviceNative.Strings(list);
                var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
                for (var i = 0; i + 1 < items.Count; i += 2)
                {
                    pairs[items[i]] = items[i + 1];
                }
                return pairs;
            }
            finally
            {
                if (list != IntPtr.Zero)
                {
                    native.AfcDictionaryFree(list);
                }
            }
        }

        public IosFileInfo? Stat(string path) => Locked(c =>
        {
            IntPtr list = IntPtr.Zero;
            int error;
            fixed (byte* p = LibIMobileDeviceNative.Utf8(path))
            {
                error = native.AfcGetFileInfo(c, p, &list);
            }
            if (error == LibIMobileDeviceNative.AfcObjectNotFound)
            {
                return null;
            }
            if (error != LibIMobileDeviceNative.AfcSuccess)
            {
                if (list != IntPtr.Zero)
                {
                    native.AfcDictionaryFree(list);
                }
                Check(error, path);
            }
            return list == IntPtr.Zero ? null : InfoOf(Pairs(list));
        });

        /// <summary>afc_get_file_info's keys: st_ifmt (S_IFDIR / S_IFREG / S_IFLNK), st_size, st_mtime and st_birthtime in ns, LinkTarget.</summary>
        internal static IosFileInfo InfoOf(IReadOnlyDictionary<string, string> pairs)
        {
            var kind = pairs.GetValueOrDefault("st_ifmt");
            var link = kind == "S_IFLNK";
            var target = pairs.GetValueOrDefault("LinkTarget");
            long.TryParse(pairs.GetValueOrDefault("st_size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var size);
            // a link is shown as what it points to when the device says so; AFC does not follow it, so a link is a file
            return new IosFileInfo(kind == "S_IFDIR", size, Time(pairs.GetValueOrDefault("st_mtime")), Time(pairs.GetValueOrDefault("st_birthtime")), link, link ? target : null);
        }

        private static DateTime? Time(string? nanoseconds) =>
            long.TryParse(nanoseconds, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ns) && ns > 0
                ? DateTimeOffset.FromUnixTimeMilliseconds(ns / 1_000_000).LocalDateTime
                : null;

        public IReadOnlyList<IosEntry> List(string path)
        {
            var names = Locked(c =>
            {
                IntPtr list = IntPtr.Zero;
                int error;
                fixed (byte* p = LibIMobileDeviceNative.Utf8(path))
                {
                    error = native.AfcReadDirectory(c, p, &list);
                }
                try
                {
                    Check(error, path);
                    return LibIMobileDeviceNative.Strings(list);
                }
                finally
                {
                    if (list != IntPtr.Zero)
                    {
                        native.AfcDictionaryFree(list);
                    }
                }
            });
            var folder = path.TrimEnd('/');
            var entries = new List<IosEntry>(names.Count);
            foreach (var name in names)
            {
                if (name is "." or ".." || name.Length == 0)
                {
                    continue;
                }
                try
                {
                    if (Stat(folder + "/" + name) is { } info)
                    {
                        entries.Add(new IosEntry(name, info));
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    entries.Add(new IosEntry(name, new IosFileInfo(false, 0, null, null))); // listed, not readable
                }
            }
            return entries;
        }

        public Dictionary<string, string> DeviceInfo() => Locked(c =>
        {
            IntPtr list = IntPtr.Zero;
            var error = native.AfcGetDeviceInfo(c, &list);
            if (error != LibIMobileDeviceNative.AfcSuccess)
            {
                if (list != IntPtr.Zero)
                {
                    native.AfcDictionaryFree(list);
                }
                Check(error, "/");
            }
            return Pairs(list);
        });

        public ulong Open(string path, int mode) => Locked(c =>
        {
            ulong handle = 0;
            int error;
            fixed (byte* p = LibIMobileDeviceNative.Utf8(path))
            {
                error = native.AfcFileOpen(c, p, mode, &handle);
            }
            Check(error, path);
            return handle;
        });

        public int Read(ulong handle, long position, Span<byte> buffer)
        {
            lock (_lock)
            {
                ThrowIfClosed();
                var error = native.AfcFileSeek(client, handle, position, LibIMobileDeviceNative.SeekSet);
                Check(error, "(open file)");
                uint read = 0;
                fixed (byte* b = buffer)
                {
                    error = native.AfcFileRead(client, handle, b, (uint)Math.Min(buffer.Length, MaxChunk), &read);
                }
                if (error == LibIMobileDeviceNative.AfcEndOfData)
                {
                    return 0;
                }
                Check(error, "(open file)");
                return (int)read;
            }
        }

        public void Write(ulong handle, ReadOnlySpan<byte> data)
        {
            while (!data.IsEmpty)
            {
                var chunk = data[..(int)Math.Min(data.Length, MaxChunk)];
                uint written = 0;
                lock (_lock)
                {
                    ThrowIfClosed();
                    int error;
                    fixed (byte* b = chunk)
                    {
                        error = native.AfcFileWrite(client, handle, b, (uint)chunk.Length, &written);
                    }
                    Check(error, "(open file)");
                }
                if (written == 0)
                {
                    throw new IOException("The device took no data.");
                }
                data = data[(int)written..];
            }
        }

        private void ThrowIfClosed()
        {
            if (_closed)
            {
                throw new AfcConnectionLostException("The connection to the device was closed.");
            }
        }

        public void Close(ulong handle)
        {
            lock (_lock)
            {
                if (!_closed)
                {
                    native.AfcFileClose(client, handle);
                }
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_closed)
                {
                    return;
                }
                _closed = true;
                native.AfcClientFree(client); // before house_arrest: in AFC mode it leaves the connection to the AFC client
                if (houseArrest != IntPtr.Zero)
                {
                    native.HouseArrestClientFree(houseArrest);
                }
            }
        }
    }

    /// <summary>A file read through AFC; seekable (afc_file_seek before each read).</summary>
    private sealed class AfcReadStream(AfcConnection connection, ulong handle, long length) : Stream
    {
        private long _position;
        private bool _closed;

        public override bool CanRead => !_closed;

        public override bool CanSeek => !_closed;

        public override bool CanWrite => false;

        public override long Length => length;

        public override long Position
        {
            get => _position;
            set => _position = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value));
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            if (buffer.IsEmpty)
            {
                return 0;
            }
            var read = connection.Read(handle, _position, buffer);
            _position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _position + offset,
            _ => length + offset,
        };

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (!_closed)
            {
                _closed = true;
                connection.Close(handle);
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>A file written through AFC as the data comes.</summary>
    private sealed class AfcWriteStream(AfcConnection connection, ulong handle) : Stream
    {
        private long _length;
        private bool _closed;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => !_closed;

        public override long Length => _length;

        public override long Position { get => _length; set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_closed, this);
            connection.Write(handle, buffer);
            _length += buffer.Length;
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (!_closed)
            {
                _closed = true;
                connection.Close(handle);
            }
            base.Dispose(disposing);
        }
    }
}
