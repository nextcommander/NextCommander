namespace NextCommander.Platform.Ios;

/// <summary>A connected iPhone / iPad as the system lists it: its UDID, its name ("Alex's iPhone"), its model ("iPhone15,2").</summary>
public sealed record IosDeviceInfo(string Udid, string Name, string? ProductType, bool OverNetwork = false);

/// <summary>An app that shares its Documents folder with computers (Info.plist UIFileSharingEnabled).</summary>
public sealed record IosApp(string BundleId, string DisplayName);

/// <summary>What a path on the device is (AFC's file info: st_ifmt, st_size, st_mtime, st_birthtime, LinkTarget).</summary>
public sealed record IosFileInfo(bool IsDirectory, long Size, DateTime? Modified, DateTime? Created, bool IsLink = false, string? LinkTarget = null);

/// <summary>A child of a folder on the device with what it is.</summary>
public sealed record IosEntry(string Name, IosFileInfo Info);

/// <summary>
/// The device is locked, has not been trusted yet, or the user is still answering "Trust This Computer?". The text
/// tells what to do; the device is opened again at the next try.
/// </summary>
public sealed class IosNotTrustedException(string? detail = null) : IOException(Text + (string.IsNullOrWhiteSpace(detail) ? string.Empty : " (" + detail.Trim() + ")"))
{
    /// <summary>What the user is told to do.</summary>
    public const string Text =
        "The iPhone or iPad does not let its files be read. Unlock it; when it asks \"Trust This Computer?\", tap Trust "
        + "and enter its passcode. Then open the device again.";
}

/// <summary>
/// One opened iPhone / iPad. Its files are in two kinds of places: the Media folder (AFC, <c>com.apple.afc</c>: DCIM,
/// Downloads, Books ...) when <c>app</c> is null, and the container of an app that shares its documents (house_arrest,
/// <c>com.apple.mobile.house_arrest</c> "VendDocuments": its root holds "Documents") when <c>app</c> is the bundle id.
/// Paths inside a place start with "/". The calls block (USB round trips through usbmuxd) and run on worker threads;
/// a device that is gone throws <see cref="IOException"/>.
/// </summary>
public interface IIosDevice : IDisposable
{
    string Udid { get; }

    string Name { get; }

    string? ProductType { get; }

    /// <summary>The user's apps that share their documents (installation_proxy Browse, UIFileSharingEnabled).</summary>
    IReadOnlyList<IosApp> ListApps();

    /// <summary>The children of a folder ("." and ".." left out).</summary>
    IReadOnlyList<IosEntry> List(string? app, string path);

    /// <summary>What the path is; null when it does not exist.</summary>
    IosFileInfo? Stat(string? app, string path);

    /// <summary>A file to read; seekable.</summary>
    Stream OpenRead(string? app, string path);

    /// <summary>A file made (or emptied) to write.</summary>
    Stream OpenWrite(string? app, string path);

    void MakeDirectory(string? app, string path);

    /// <summary>Removes a file or an empty folder; <paramref name="recursive"/>: a folder with what is inside.</summary>
    void Remove(string? app, string path, bool recursive);

    void Rename(string? app, string from, string to);

    void SetModified(string? app, string path, DateTime time);

    /// <summary>The size and the free space of the device's data volume; null when it does not tell.</summary>
    (long Total, long Free)? Space() => null;
}

/// <summary>The iPhones and iPads of the system (libimobiledevice through usbmuxd; tests use a fake).</summary>
public interface IIosDeviceSource
{
    /// <summary>The devices connected now.</summary>
    IReadOnlyList<IosDeviceInfo> GetDevices();

    IIosDevice Open(string udid);

    /// <summary>The next <see cref="GetDevices"/> looks for the devices again instead of using what it found last.</summary>
    void Rescan()
    {
    }
}

/// <summary>No iPhones (libimobiledevice not installed).</summary>
public sealed class NoIosDevices : IIosDeviceSource
{
    public static NoIosDevices Instance { get; } = new();

    public IReadOnlyList<IosDeviceInfo> GetDevices() => [];

    public IIosDevice Open(string udid) => throw new DirectoryNotFoundException("No iPhone or iPad: " + udid);
}
