using System.Text;
using NextCommander.Core.Vfs;
using NextCommander.Platform.Ios;
using NextCommander.Platform.Ios.LibIMobileDevice;
using NextCommander.Platform.Mtp.LibMtp;

namespace NextCommander.Core.Tests;

public sealed class IosProviderTests : IDisposable
{
    private const string Udid = "00008110-001A2C3E0E12801E";

    private readonly FakeIosSource _source = new();
    private readonly IosFileSystemProvider _provider;

    public IosProviderTests()
    {
        _provider = new IosFileSystemProvider(_source);
        var phone = _source.Add(Udid, "Alex's iPhone");
        phone.AddFile(null, "/DCIM/100APPLE/IMG_0001.JPG", "photo");
        phone.AddFolder(null, "/Downloads");
        phone.Apps.Add(new IosApp("com.example.notes", "Notes Plus"));
        phone.Apps.Add(new IosApp("org.videolan.vlc-ios", "VLC"));
        phone.AddFile("com.example.notes", "/Documents/todo.txt", "milk");
        phone.AddFolder("org.videolan.vlc-ios", "/Documents");
    }

    public void Dispose() => _provider.Dispose();

    private static VfsPath P(string path) => VfsPath.Parse("ios://" + Udid + path);

    private FakeIosDevice Phone => _source.Devices[Udid];

    [Fact]
    public async Task Ios_lists_devices_places_media_and_apps()
    {
        var devices = await _provider.ListAsync(IosFileSystemProvider.Root, CancellationToken.None);
        var device = Assert.Single(devices);
        Assert.Equal("Alex's iPhone", device.Name);
        Assert.Equal(IosFileSystemProvider.DeviceRoot(Udid), device.Path);

        var places = await _provider.ListAsync(P("/"), CancellationToken.None);
        Assert.Equal(["Media", "Apps"], places.Select(e => e.Name));

        var media = await _provider.ListAsync(P("/Media"), CancellationToken.None);
        Assert.Equal(["DCIM", "Downloads"], media.Select(e => e.Name).Order());
        var photo = Assert.Single(await _provider.ListAsync(P("/Media/DCIM/100APPLE"), CancellationToken.None));
        Assert.Equal(5, photo.Size);
        Assert.False(photo.IsDirectory);

        var apps = await _provider.ListAsync(P("/Apps"), CancellationToken.None);
        Assert.Equal(["Notes Plus", "VLC"], apps.Select(e => e.Name));
        Assert.Equal(P("/Apps/com.example.notes"), apps[0].Path); // the bundle id in the path, the display name shown

        Assert.Equal(["Documents"], (await _provider.ListAsync(P("/Apps/com.example.notes"), CancellationToken.None)).Select(e => e.Name));
        var todo = Assert.Single(await _provider.ListAsync(P("/Apps/com.example.notes/Documents"), CancellationToken.None));
        Assert.Equal("todo.txt", todo.Name);

        Assert.Equal("Notes Plus", (await _provider.GetEntryAsync(P("/Apps/com.example.notes"), CancellationToken.None))?.Name);
        Assert.Null(await _provider.GetEntryAsync(P("/Media/nothing.txt"), CancellationToken.None));
        Assert.Null(await _provider.GetEntryAsync(VfsPath.Parse("ios://other/Media"), CancellationToken.None));
    }

    [Fact]
    public async Task Ios_reads_writes_and_seeks()
    {
        await using (var write = await _provider.OpenWriteAsync(P("/Apps/org.videolan.vlc-ios/Documents/movie.txt"), overwrite: false, CancellationToken.None))
        {
            await write.WriteAsync(Encoding.UTF8.GetBytes("0123456789"));
        }
        Assert.Equal("0123456789", Phone.Text("org.videolan.vlc-ios", "/Documents/movie.txt"));
        Assert.Null(Phone.Text(null, "/Documents/movie.txt")); // another place

        await using (var read = await _provider.OpenReadAsync(P("/Apps/org.videolan.vlc-ios/Documents/movie.txt"), CancellationToken.None))
        {
            Assert.True(read.CanSeek);
            Assert.Equal(10, read.Length);
            read.Seek(6, SeekOrigin.Begin);
            var buffer = new byte[4];
            Assert.Equal(4, await read.ReadAsync(buffer));
            Assert.Equal("6789", Encoding.UTF8.GetString(buffer));
        }

        await Assert.ThrowsAsync<IOException>(() => _provider.OpenWriteAsync(P("/Apps/com.example.notes/Documents/todo.txt"), overwrite: false, CancellationToken.None));
        var when = new DateTime(2026, 5, 4, 3, 2, 1, DateTimeKind.Local);
        _provider.PrepareUpload(P("/Apps/com.example.notes/Documents/todo.txt"), when);
        await using (var write = await _provider.OpenWriteAsync(P("/Apps/com.example.notes/Documents/todo.txt"), overwrite: true, CancellationToken.None))
        {
            await write.WriteAsync(Encoding.UTF8.GetBytes("eggs"));
        }
        var entry = await _provider.GetEntryAsync(P("/Apps/com.example.notes/Documents/todo.txt"), CancellationToken.None);
        Assert.Equal(4, entry?.Size);
        Assert.Equal(when, entry?.LastWriteTime);

        await Assert.ThrowsAsync<IOException>(() => _provider.OpenWriteAsync(P("/Media"), overwrite: true, CancellationToken.None));
    }

    [Fact]
    public async Task Ios_makes_deletes_and_renames()
    {
        await _provider.CreateDirectoryAsync(P("/Media/Books/New/Deep"), CancellationToken.None);
        Assert.True(Phone.Stat(null, "/Books/New/Deep")?.IsDirectory);
        await Assert.ThrowsAsync<IOException>(() => _provider.CreateDirectoryAsync(P("/Apps/new"), CancellationToken.None));

        await _provider.MoveAsync(P("/Media/Books/New"), P("/Media/Books/Old"), overwrite: false, CancellationToken.None);
        Assert.Null(Phone.Stat(null, "/Books/New"));
        Assert.True(Phone.Stat(null, "/Books/Old/Deep")?.IsDirectory);
        await Assert.ThrowsAsync<CrossDeviceMoveException>(() =>
            _provider.MoveAsync(P("/Media/DCIM/100APPLE/IMG_0001.JPG"), P("/Apps/com.example.notes/Documents/IMG_0001.JPG"), overwrite: false, CancellationToken.None));

        await Assert.ThrowsAsync<IOException>(() => _provider.DeleteAsync(P("/Media/Books"), recursive: false, CancellationToken.None));
        await _provider.DeleteAsync(P("/Media/Books"), recursive: true, CancellationToken.None);
        Assert.Null(Phone.Stat(null, "/Books"));
        await _provider.DeleteAsync(P("/Apps/com.example.notes/Documents/todo.txt"), recursive: false, CancellationToken.None);
        Assert.Null(Phone.Stat("com.example.notes", "/Documents/todo.txt"));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _provider.DeleteAsync(P("/Media"), recursive: true, CancellationToken.None));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _provider.DeleteAsync(P("/Apps/com.example.notes"), recursive: true, CancellationToken.None));
    }

    [Fact]
    public async Task Ios_a_locked_device_says_to_unlock_and_trust()
    {
        Phone.Locked = true;
        var refused = await Assert.ThrowsAsync<IosNotTrustedException>(() => _provider.ListAsync(P("/Media"), CancellationToken.None));
        Assert.Contains("tap Trust", refused.Message, StringComparison.Ordinal);
        Assert.Equal(1, _source.Opens);

        Phone.Locked = false; // unlocked and trusted: opened again
        Assert.Equal(2, (await _provider.ListAsync(P("/Media"), CancellationToken.None)).Count);
        Assert.Equal(2, _source.Opens);

        _source.Devices.Remove(Udid); // unplugged
        Phone2Gone();
        await Assert.ThrowsAsync<DirectoryNotFoundException>(() => _provider.ListAsync(P("/"), CancellationToken.None));
    }

    private void Phone2Gone() => _provider.CloseDisconnected();

    [Fact]
    public void Ios_source_asks_usbmuxd_only_with_an_apple_device_on_usb()
    {
        var usb = new FakeUsb();
        var library = new FakeLibrary();
        var source = new IosDeviceSource(library, usb);
        Assert.Empty(source.GetDevices());
        Assert.Equal(0, library.Lists); // no Apple device: the library is not even asked

        usb.Devices = [new UsbDeviceInfo(1, 4, IosDeviceSource.AppleVendorId, 0x12a8, "Apple Inc.", "iPhone", "00008110001A2C3E0E12801E")];
        library.Udids = [(Udid, false), (Udid, true)];
        var device = Assert.Single(source.GetDevices()); // over USB and Wi-Fi: once
        Assert.Equal("iPhone of " + Udid, device.Name);
        Assert.Equal(1, library.Describes);

        source.Rescan();
        Assert.Single(source.GetDevices());
        Assert.Equal(1, library.Describes); // the name is kept per device
    }

    [Fact]
    public void Ios_native_library_that_is_missing_is_not_available()
    {
        var missing = Path.Combine(Path.GetTempPath(), "fm-no-" + Guid.NewGuid().ToString("N"), "libimobiledevice-1.0.6.dylib");
        var library = new NativeLibIMobileDevice(missing);
        Assert.False(library.IsAvailable);
        Assert.NotNull(library.Problem);
        Assert.Throws<IOException>(() => library.ListUdids());
        Assert.Null(LibIMobileDeviceNative.Load(missing, AppContext.BaseDirectory, out var problem));
        Assert.NotNull(problem);
        Assert.Empty(new IosDeviceSource(library, null).GetDevices());
    }

    [Fact]
    public void Ios_file_info_of_afc_is_read()
    {
        var info = NativeIosDevice.AfcConnection.InfoOf(new Dictionary<string, string>
        {
            ["st_size"] = "1234", ["st_ifmt"] = "S_IFREG", ["st_mtime"] = "1700000000123456789", ["st_birthtime"] = "1600000000000000000",
        });
        Assert.False(info.IsDirectory);
        Assert.Equal(1234, info.Size);
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1700000000123).LocalDateTime, info.Modified);
        Assert.True(NativeIosDevice.AfcConnection.InfoOf(new Dictionary<string, string> { ["st_ifmt"] = "S_IFDIR" }).IsDirectory);
        var link = NativeIosDevice.AfcConnection.InfoOf(new Dictionary<string, string> { ["st_ifmt"] = "S_IFLNK", ["LinkTarget"] = "/var/x" });
        Assert.True(link.IsLink);
        Assert.Equal("/var/x", link.LinkTarget);
    }

    /// <summary>A real libimobiledevice (<c>FM_TEST_IOS_LIB=&lt;file&gt;</c>): every function is found and usbmuxd answers.</summary>
    [Fact]
    public void Ios_real_library_loads()
    {
        if (Environment.GetEnvironmentVariable("FM_TEST_IOS_LIB") is not { Length: > 0 } file)
        {
            return;
        }
        var library = new NativeLibIMobileDevice(file);
        Assert.True(library.IsAvailable, library.Problem);
        _ = library.ListUdids(); // only the list of usbmuxd: nothing is written to a device
    }

    /// <summary>A real device, read only: <c>FM_TEST_IOS=1</c> with libimobiledevice installed and an iPhone connected.</summary>
    [Fact]
    public async Task Ios_real_device_is_listed()
    {
        if (Environment.GetEnvironmentVariable("FM_TEST_IOS") != "1")
        {
            return;
        }
        using var provider = new IosFileSystemProvider(IosDeviceSource.ForSystem());
        var devices = await provider.ListAsync(IosFileSystemProvider.Root, CancellationToken.None);
        Assert.NotEmpty(devices);
        Assert.NotEmpty(await provider.ListAsync(devices[0].Path.Combine("Media"), CancellationToken.None));
    }

    // ---------------------------------------------------------------- fakes

    private sealed class FakeUsb : IUsbDevices
    {
        public IReadOnlyList<UsbDeviceInfo> Devices { get; set; } = [];

        public string Signature() => string.Join('|', Devices.Select(d => d.Bus + ":" + d.Address));

        public IReadOnlyList<UsbDeviceInfo> List() => Devices;
    }

    private sealed class FakeLibrary : ILibIMobileDevice
    {
        public IReadOnlyList<(string Udid, bool OverNetwork)> Udids { get; set; } = [];

        public int Lists { get; private set; }

        public int Describes { get; private set; }

        public bool IsAvailable => true;

        public IReadOnlyList<(string Udid, bool OverNetwork)> ListUdids()
        {
            Lists++;
            return Udids;
        }

        public IosDeviceInfo Describe(string udid, bool overNetwork)
        {
            Describes++;
            return new IosDeviceInfo(udid, "iPhone of " + udid, "iPhone15,2", overNetwork);
        }

        public IIosDevice Open(string udid) => throw new NotSupportedException();
    }

    private sealed class FakeIosSource : IIosDeviceSource
    {
        public Dictionary<string, FakeIosDevice> Devices { get; } = new(StringComparer.OrdinalIgnoreCase);

        public int Opens { get; private set; }

        public FakeIosDevice Add(string udid, string name) => Devices[udid] = new FakeIosDevice(udid, name);

        public IReadOnlyList<IosDeviceInfo> GetDevices() => [.. Devices.Values.Select(d => new IosDeviceInfo(d.Udid, d.Name, d.ProductType))];

        public IIosDevice Open(string udid)
        {
            Opens++;
            return Devices.TryGetValue(udid, out var device) ? device : throw new DirectoryNotFoundException(udid);
        }
    }

    /// <summary>An in-memory iPhone: a tree per place (the media folder, each app's container with its Documents).</summary>
    private sealed class FakeIosDevice(string udid, string name) : IIosDevice
    {
        private sealed class Node
        {
            public bool IsDirectory;
            public byte[] Data = [];
            public DateTime Modified = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Local);
        }

        private readonly Dictionary<string, Dictionary<string, Node>> _places = new(StringComparer.Ordinal);

        public string Udid => udid;

        public string Name => name;

        public string? ProductType => "iPhone15,2";

        public List<IosApp> Apps { get; } = [];

        public bool Locked { get; set; }

        private Dictionary<string, Node> Place(string? app)
        {
            if (Locked)
            {
                throw new IosNotTrustedException("the device is locked");
            }
            if (app is not null && !Apps.Any(a => a.BundleId == app))
            {
                throw new IOException("The app does not share its documents: " + app);
            }
            var key = app ?? string.Empty;
            if (!_places.TryGetValue(key, out var place))
            {
                place = new Dictionary<string, Node>(StringComparer.Ordinal) { ["/"] = new Node { IsDirectory = true } };
                _places[key] = place;
            }
            return place;
        }

        private static string ParentOf(string path)
        {
            var i = path.LastIndexOf('/');
            return i <= 0 ? "/" : path[..i];
        }

        public void AddFolder(string? app, string path)
        {
            var place = Place(app);
            for (var p = path; p != "/"; p = ParentOf(p))
            {
                place.TryAdd(p, new Node { IsDirectory = true });
            }
        }

        public void AddFile(string? app, string path, string text)
        {
            AddFolder(app, ParentOf(path));
            Place(app)[path] = new Node { Data = Encoding.UTF8.GetBytes(text) };
        }

        public string? Text(string? app, string path) => Place(app).TryGetValue(path, out var node) && !node.IsDirectory ? Encoding.UTF8.GetString(node.Data) : null;

        public IReadOnlyList<IosApp> ListApps() => Locked ? throw new IosNotTrustedException() : Apps;

        public IReadOnlyList<IosEntry> List(string? app, string path)
        {
            var place = Place(app);
            if (!place.TryGetValue(path, out var folder) || !folder.IsDirectory)
            {
                throw new FileNotFoundException(path);
            }
            return [.. place.Where(p => p.Key != "/" && ParentOf(p.Key) == path).Select(p => new IosEntry(p.Key[(p.Key.LastIndexOf('/') + 1)..], InfoOf(p.Value)))];
        }

        private static IosFileInfo InfoOf(Node node) => new(node.IsDirectory, node.Data.Length, node.Modified, null);

        public IosFileInfo? Stat(string? app, string path) => Place(app).TryGetValue(path, out var node) ? InfoOf(node) : null;

        public Stream OpenRead(string? app, string path) => new MemoryStream(Place(app)[path].Data, writable: false);

        public Stream OpenWrite(string? app, string path)
        {
            var place = Place(app);
            if (!place.ContainsKey(ParentOf(path)))
            {
                throw new FileNotFoundException(path);
            }
            return new WriteBack(data => place[path] = new Node { Data = data });
        }

        public void MakeDirectory(string? app, string path)
        {
            var place = Place(app);
            if (!place.ContainsKey(ParentOf(path)))
            {
                throw new FileNotFoundException(path);
            }
            place[path] = new Node { IsDirectory = true };
        }

        public void Remove(string? app, string path, bool recursive)
        {
            var place = Place(app);
            var inside = place.Keys.Where(k => k.StartsWith(path + "/", StringComparison.Ordinal)).ToList();
            if (inside.Count > 0 && !recursive)
            {
                throw new IOException("The folder is not empty: " + path);
            }
            foreach (var key in inside)
            {
                place.Remove(key);
            }
            if (!place.Remove(path))
            {
                throw new FileNotFoundException(path);
            }
        }

        public void Rename(string? app, string from, string to)
        {
            var place = Place(app);
            foreach (var key in place.Keys.Where(k => k == from || k.StartsWith(from + "/", StringComparison.Ordinal)).ToList())
            {
                var node = place[key];
                place.Remove(key);
                place[to + key[from.Length..]] = node;
            }
        }

        public void SetModified(string? app, string path, DateTime time) => Place(app)[path].Modified = time;

        public void Dispose()
        {
        }

        private sealed class WriteBack(Action<byte[]> done) : MemoryStream
        {
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    done(ToArray());
                }
                base.Dispose(disposing);
            }
        }
    }
}
